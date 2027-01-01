using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// Main menu → "Nach Updates suchen": shows the installed version, checks the latest release
/// of the game's GitHub repository, and on request downloads it, installs it over this copy
/// and restarts the game. The work itself is done by <see cref="Updater"/> off the main thread.
/// Test hooks (after "--"): --update-test-zip=PATH, --update-dry-run, --update-no-restart,
/// --update-dir=DIR, --update-no-gh; 0.35: --update-auto (opens the dialog at the start and installs a newer
/// version without a click), --update-test-mbps=N (slow local copy), --update-shots=DIR (screenshots of the steps),
/// --update-test-url=URL (download the test package over HTTP).
/// </summary>
public partial class UpdateDialog : Control
{
    internal enum Phase { Idle, Checking, UpToDate, NoReleases, Available, Confirm, Opening, Downloading, Installing, Restarting, Error }

    public event Action Closed;

    const int MaxNotesChars = 6000;

    readonly Label _installed;
    readonly Label _state;
    readonly Label _detail;
    readonly Label _warning;
    readonly ProgressBar _bar;
    readonly Label _notesTitle;
    readonly RichTextLabel _notes;
    readonly BoundedScroll _texts;
    readonly Button _recheck;
    readonly Button _help;
    readonly Button _abort;
    readonly Button _close;
    readonly Button _install;

    Updater _updater;
    Phase _phase = Phase.Idle;
    ReleaseInfo _release;           // latest known release, null if none
    string _message;                // replaces the default text of the state line
    string _info;                   // text below the state line
    string _blocker;                // why this copy cannot install (null = it can)
    bool _unreachable;              // 0.49: the check failed (not the installation): no "Fehler", the download page is offered
    int _worlds;                    // 0.49: worlds the new version does not load (Phase.Confirm)
    bool _confirmed;                // 0.49: "Trotzdem aktualisieren" was chosen
    PreparedUpdate _prepared;       // 0.49: ready to install, waiting for the answer
    CancellationTokenSource _cts;
    int _generation;                // bumped whenever a running operation becomes obsolete
    double _time;
    (long Done, long Total, string Step)? _previewProgress;
    double _rateTime, _rateBytesPerSec;  // 0.35: download speed (smoothed)
    long _rateDone;
    bool _auto;                          // 0.35: --update-auto test run
    string _shotDir;                     // 0.35: --update-shots
    bool _shotMid;

    public UpdateDialog()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        var box = UiTheme.CenteredPanel(this, 780, 12);
        box.AddChild(UiTheme.Label("Nach Updates suchen", 30, UiTheme.Text, bold: true));
        _installed = UiTheme.Label("", 15, UiTheme.TextDim);
        box.AddChild(_installed);
        box.AddChild(UiTheme.Spacer(6));

        _state = Wrapped(UiTheme.Label("", 22, UiTheme.Text, bold: true));
        box.AddChild(_state);
        // 0.38: a long error or hint scrolls in a bounded area; the notes shrink on small screens (FitNotes), so the
        // buttons below never leave the screen.
        var texts = UiTheme.VBox(8);
        _detail = Wrapped(UiTheme.Label("", 15, UiTheme.TextDim));
        texts.AddChild(_detail);
        _warning = Wrapped(UiTheme.Label("", 15, UiTheme.Warning));
        texts.AddChild(_warning);
        _texts = UiDialogs.Scroll(texts, 0.22f);
        _texts.Name = "TextScroll";
        box.AddChild(_texts);
        _bar = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0.001, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 16) };
        box.AddChild(_bar);

        _notesTitle = UiTheme.Label("Versionshinweise", 15, UiTheme.TextDim, bold: true);
        box.AddChild(_notesTitle);
        _notes = new RichTextLabel
        {
            BbcodeEnabled = true,
            ScrollActive = true,
            SelectionEnabled = true,
            CustomMinimumSize = new Vector2(0, 250),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _notes.AddThemeStyleboxOverride("normal", UiTheme.Box((UiTheme.Field with { A = 0.9f }), 6, UiTheme.Line(0.07f), 1, 16, 12));
        _notes.AddThemeFontSizeOverride("normal_font_size", 16);
        _notes.AddThemeFontSizeOverride("bold_font_size", 16);
        _notes.AddThemeFontOverride("bold_font", UiTheme.Bold);
        _notes.AddThemeColorOverride("default_color", new Color(0.85f, 0.9f, 0.93f));
        box.AddChild(_notes);

        box.AddChild(UiTheme.Spacer(4));
        var row = UiTheme.HBox(12);
        _recheck = UiTheme.Button("Erneut prüfen", 180);
        _recheck.Pressed += StartCheck;
        row.AddChild(_recheck);
        _help = UiTheme.Button("Download-Seite öffnen", 240);
        _help.Pressed += () => OpenPage(_release?.PageUrl ?? Updater.ReleasesUrl);
        row.AddChild(_help);
        _abort = UiTheme.Button("Download abbrechen", 230);
        _abort.Pressed += AbortDownload;
        row.AddChild(_abort);
        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _close = UiTheme.Button("Schließen", 150);
        _close.Pressed += () =>
        {
            if (_phase == Phase.Confirm) KeepVersion();
            else HandleCancel();
        };
        row.AddChild(_close);
        _install = UiTheme.Button("Jetzt aktualisieren", 240);
        _install.AddThemeStyleboxOverride("normal", UiTheme.Box(UiTheme.Accent.Darkened(0.2f), 6, UiTheme.AccentHover, 1));
        _install.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Accent, 6, UiTheme.AccentHover, 1));
        _install.Pressed += () =>
        {
            if (_phase == Phase.Confirm) InstallAnyway();
            else StartInstall();
        };
        row.AddChild(_install);
        box.AddChild(row);

        Render();
    }

    static Label Wrapped(Label label)
    {
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return label;
    }

    /// <summary>0.38: the notes box is 250 high, less when the rest of the dialog needs the room (small screen, long error).</summary>
    void FitNotes()
    {
        if (_notes.GetParent()?.GetParent()?.GetParent() is not PanelContainer panel) return;
        float rest = panel.GetCombinedMinimumSize().Y - _notes.CustomMinimumSize.Y;
        float h = Mathf.Round(Mathf.Clamp(GetViewportRect().Size.Y - 2 * UiDialogs.ScreenRoom - rest, 90, 250));
        if (Mathf.Abs(_notes.CustomMinimumSize.Y - h) > 0.5f) _notes.CustomMinimumSize = new Vector2(0, h);
    }

    /// <summary>0.38 tests: the scrolling hint/error area and the "Schließen" button.</summary>
    internal BoundedScroll TextScroll => _texts;
    internal Button CloseButton => _close;
    internal Button InstallButton => _install;
    internal Button RecheckButton => _recheck;
    internal Button PageButton => _help;
    internal Phase Shown => _phase;
    internal string StateText => _state.Text;
    internal string DetailText => _detail.Text;
    /// <summary>0.49 tests: another updater (test folder, own release answer) and what "Download-Seite öffnen" does.</summary>
    internal void UseUpdater(Updater updater) => _updater = updater;
    internal Action<string> OpenPage { get; set; } = url => OS.ShellOpen(url);
    /// <summary>0.49 tests: number of worlds that load now.</summary>
    internal Func<int> PlayableWorlds { get; set; } = () => SaveSystem.ListWorlds().Count(w => w.FormatProblem == null);
    internal void ShowTestError(string state, string detail)
    {
        _phase = Phase.Idle;
        _state.Text = state;
        _detail.Text = detail;
        _detail.Visible = true;
        _warning.Visible = false;
    }

    /// <summary>0.49: a check ended: the version found when it is newer than this one, else null (the main menu shows it).</summary>
    public event Action<string> Checked;

    /// <summary>Opens the dialog and starts the check right away.</summary>
    public void Open()
    {
        Visible = true;
        StartCheck();
        _close.GrabFocus();
    }

    /// <summary>Esc: closes the dialog unless an installation is running. True if Esc was used.</summary>
    public bool HandleCancel()
    {
        if (!Visible) return false;
        if (_phase == Phase.Confirm)
        {
            KeepVersion();
            return true;
        }
        if (IsBusy) return true; // download/installation running: Esc is swallowed ("Download abbrechen" stops a download)
        CancelRunning();
        _phase = Phase.Idle;
        _previewProgress = null;
        Visible = false;
        Closed?.Invoke();
        return true;
    }

    bool IsBusy => _phase is Phase.Opening or Phase.Downloading or Phase.Installing or Phase.Restarting;

    public override void _ExitTree() => CancelRunning();

    public override void _Ready()
    {
        // 0.35 test hook: check and install right after the start (exported builds have no other automation).
        var args = new CmdArgs(OS.GetCmdlineUserArgs());
        if (OS.HasFeature("template")) Updater.RemoveOldBinaries(System.IO.Path.GetDirectoryName(OS.GetExecutablePath()));
        _auto = args.Has("update-auto");
        _shotDir = args.Get("update-shots");
        if (_auto) GetTree().CreateTimer(1.5).Timeout += () =>
        {
            if (!IsInstanceValid(this)) return;
            GD.Print("[update] auto: opening the update dialog");
            Open();
        };
    }

    async void AutoShot(string name)
    {
        if (string.IsNullOrEmpty(_shotDir)) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (!IsInstanceValid(this)) return;
        System.IO.Directory.CreateDirectory(_shotDir);
        string path = System.IO.Path.Combine(_shotDir, name + ".png");
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"[update] auto: screenshot {path}");
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        FitNotes();
        _time += delta;
        if (_phase == Phase.Checking) _state.Text = CheckingText();
        else if (_phase is Phase.Opening or Phase.Downloading or Phase.Installing) ShowProgress();
        if (_auto && !_shotMid && _phase == Phase.Downloading && _updater != null && _updater.ProgressTotal > 0
            && _updater.ProgressDone * 2 > _updater.ProgressTotal)
        {
            _shotMid = true;
            AutoShot("update_2_download");
        }
    }

    // ---------------------------------------------------------------- flow

    Updater EnsureUpdater()
    {
        if (_updater != null) return _updater;
        _updater = Updater.FromEngine(new CmdArgs(OS.GetCmdlineUserArgs()));
        _updater.LogSink = m => GD.Print("[update] " + m);
        return _updater;
    }

    (int Generation, CancellationToken Token) BeginOperation()
    {
        CancelRunning();
        _cts = new CancellationTokenSource();
        return (_generation, _cts.Token);
    }

    void CancelRunning()
    {
        _generation++;
        _cts?.Cancel();
        _cts = null;
    }

    bool IsCurrent(int generation) => IsInstanceValid(this) && generation == _generation;

    async void StartCheck()
    {
        if (IsBusy) return;
        var updater = EnsureUpdater();
        var (generation, token) = BeginOperation();
        _release = null;
        _blocker = null;
        _message = null;
        _info = null;
        _unreachable = false;
        _confirmed = false;
        _prepared = null;
        _previewProgress = null;
        _time = 0;
        SetPhase(Phase.Checking);
        try
        {
            var result = await updater.CheckAsync(token);
            if (IsCurrent(generation)) ApplyCheck(result);
        }
        catch (OperationCanceledException)
        {
            // Dialog closed or check restarted.
        }
        catch (Exception e)
        {
            if (IsCurrent(generation)) Fail(e);
        }
    }

    void ApplyCheck(CheckResult result)
    {
        _release = result.Release;
        _message = result.Message;
        _info = result.Detail;
        _unreachable = result.Status is not (CheckStatus.UpToDate or CheckStatus.NoReleases or CheckStatus.UpdateAvailable);
        if (!_unreachable) Checked?.Invoke(result.Status == CheckStatus.UpdateAvailable ? result.Release.Version : null);
        switch (result.Status)
        {
            case CheckStatus.UpToDate:
                SetPhase(Phase.UpToDate);
                break;
            case CheckStatus.NoReleases:
                SetPhase(Phase.NoReleases);
                break;
            case CheckStatus.UpdateAvailable:
                _blocker = result.Release.AssetName == null ? result.Detail : _updater.InstallBlocker();
                _info = null;
                SetPhase(Phase.Available);
                if (_install.Visible && !_install.Disabled) _install.GrabFocus();
                if (_auto)
                {
                    GD.Print($"[update] auto: {result.Release.Version} available, asset {result.Release.AssetName ?? "-"}, blocker {_blocker ?? "-"}");
                    AutoShot("update_1_available");
                    if (_blocker == null && result.Release.AssetName != null) GetTree().CreateTimer(1.0).Timeout += StartInstall;
                }
                break;
            default:
                SetPhase(Phase.Error);
                break;
        }
    }

    /// <summary>
    /// 0.49: worlds that do not load in the new version: the player decides before anything is downloaded, and once more after
    /// unpacking when only the package itself shows it. True = the question is open.
    /// </summary>
    bool AskAboutWorlds(int? format)
    {
        if (_confirmed) return false;
        _worlds = PlayableWorlds();
        if (!UpdateRules.BreaksWorlds(format, _worlds)) return false;
        _updater?.Log($"Weltformat {format} statt {WorldFormat.Current}: {_worlds} Welten betroffen, frage nach.");
        SetPhase(Phase.Confirm);
        _close.GrabFocus();
        AutoShot("update_1b_confirm");
        return true;
    }

    /// <summary>"Trotzdem aktualisieren".</summary>
    internal void InstallAnyway()
    {
        if (_phase != Phase.Confirm) return;
        _confirmed = true;
        _updater?.Log("Trotzdem aktualisieren gewählt.");
        if (_prepared is { } ready) Launch(ready);
        else StartInstall();
    }

    /// <summary>"Bei dieser Version bleiben" (also Esc): nothing is installed.</summary>
    internal void KeepVersion()
    {
        if (_phase != Phase.Confirm) return;
        _prepared = null;
        _updater?.Log("Bei dieser Version geblieben, nichts installiert.");
        _info = "Nichts wurde installiert, du spielst weiter mit deiner Version.";
        SetPhase(Phase.Available);
        _close.GrabFocus();
    }

    /// <summary>"Jetzt aktualisieren": download, prepare, start the helper, quit.</summary>
    internal async void StartInstall()
    {
        if (IsBusy || _release == null) return;
        var updater = EnsureUpdater();
        _blocker = _release.AssetName == null ? _blocker : updater.InstallBlocker();
        if (_blocker != null || _release.AssetName == null)
        {
            Render();
            return;
        }
        if (AskAboutWorlds(_release.WorldFormat)) return;
        var release = _release;
        var (generation, token) = BeginOperation();
        _message = null;
        _info = null;
        if (updater.IsExportedBuild)
        {
            OpenWindow(updater, release, generation, token);
            return;
        }
        _previewProgress = null;
        _rateTime = 0;
        _rateDone = 0;
        SetPhase(Phase.Downloading);
        try
        {
            string zip = await updater.DownloadAsync(release, token);
            if (!IsCurrent(generation)) return;
            SetPhase(Phase.Installing);
            var prepared = await updater.PrepareAsync(release, zip, token);
            if (!IsCurrent(generation)) return;
            _prepared = prepared;
            if (AskAboutWorlds(prepared.WorldFormat)) return; // the release notes did not say it
            Launch(prepared);
        }
        catch (OperationCanceledException)
        {
            if (!IsCurrent(generation)) return;
            _info = "Download abgebrochen.";
            SetPhase(Phase.Available);
        }
        catch (Exception e)
        {
            if (IsCurrent(generation)) Fail(e);
        }
    }

    /// <summary>A player build: the update window (a copy of the game, MainUpdateWindow.cs) takes over, the game ends once it is on the screen.</summary>
    async void OpenWindow(Updater updater, ReleaseInfo release, int generation, CancellationToken token)
    {
        SetPhase(Phase.Opening);
        try
        {
            var job = new UpdateJob { Release = release, Worlds = PlayableWorlds(), Confirmed = _confirmed, GameArgs = OS.GetCmdlineUserArgs() };
            using var window = await updater.OpenWindowAsync(job, hidden: _auto, token);
            for (double waited = 0; !updater.WindowReady; waited += 0.1)
            {
                if (window.HasExited || waited > 60) throw new UpdaterException("Das Update-Fenster ließ sich nicht öffnen.");
                await ToSignal(GetTree().CreateTimer(0.1), SceneTreeTimer.SignalName.Timeout);
                if (!IsCurrent(generation)) return;
            }
            updater.Log("Das Update-Fenster ist offen, das Spiel wird beendet.");
            CrashLog.End(); // the updater ends the game, no crash
            GetTree().Quit();
        }
        catch (Exception e)
        {
            if (IsCurrent(generation)) Fail(e);
        }
    }

    /// <summary>Starts the helper of a source copy and ends the game.</summary>
    async void Launch(PreparedUpdate prepared)
    {
        _prepared = prepared;
        try
        {
            _updater.LaunchHelper(prepared);
        }
        catch (UpdaterException e)
        {
            Fail(e);
            return;
        }
        SetPhase(Phase.Restarting);
        if (_auto) AutoShot("update_3_restarting");
        await ToSignal(GetTree().CreateTimer(1.5), SceneTreeTimer.SignalName.Timeout);
        if (!IsInstanceValid(this)) return;
        _updater.Log("Spiel wird für das Update beendet.");
        CrashLog.End(); // 0.39: the updater ends the game, no crash
        GetTree().Quit();
    }

    void AbortDownload()
    {
        if (_phase == Phase.Downloading) _cts?.Cancel();
    }

    void Fail(Exception e)
    {
        bool expected = e is UpdaterException;
        _updater?.Log("Fehler: " + (expected ? e.Message : e.ToString()));
        if (!expected) GD.PushError($"[update] {e}");
        _message = expected ? e.Message : $"{e.GetType().Name}: {e.Message}";
        _unreachable = false;
        _info = _updater != null ? $"Details im Protokoll:\n{_updater.LogPath}" : null;
        SetPhase(Phase.Error);
    }

    void SetPhase(Phase phase)
    {
        _phase = phase;
        Render();
    }

    // ---------------------------------------------------------------- view

    void Render()
    {
        string installed = _updater?.InstalledVersion ?? ProjectSettings.GetSetting("application/config/version", "0.0.0").AsString();
        _installed.Text = $"Installierte Version: {installed}   ·   Quelle: github.com/{Updater.Repo}";
        bool newer = _release != null && Updater.CompareVersions(_release.Version, installed) > 0;

        Color color = UiTheme.Text;
        string state, detail = _info, warning = null;
        switch (_phase)
        {
            case Phase.Checking:
                state = CheckingText();
                detail ??= "Das Spiel fragt bei GitHub nach der neuesten Version.";
                break;
            case Phase.UpToDate:
                state = _message ?? "Aktuell – das ist die neueste Version";
                detail ??= $"Du spielst die neueste veröffentlichte Version ({installed}).";
                color = UiTheme.Positive;
                break;
            case Phase.NoReleases:
                state = _message ?? "Noch keine Version veröffentlicht";
                detail ??= "Sobald es eine gibt, findest du sie hier.";
                break;
            case Phase.Available:
                state = $"Neue Version {_release?.Version} verfügbar";
                detail = _release == null ? detail : ReleaseLine(_release) + (string.IsNullOrEmpty(_info) ? "" : "\n" + _info);
                warning = _blocker;
                if (_release?.WorldFormat == WorldFormat.Current) detail += "\nDeine Welten laufen in dieser Version weiter.";
                color = UiTheme.AccentHover;
                break;
            case Phase.Confirm:
                state = UpdateRules.WarningTitle(_worlds, _release?.Version);
                detail = UpdateRules.WarningText(_worlds, installed, _release?.Version);
                color = UiTheme.Warning;
                break;
            case Phase.Opening:
                state = "Öffne das Update-Fenster …";
                break;
            case Phase.Downloading:
                state = "Lade herunter …";
                break;
            case Phase.Installing:
                state = "Installiere …";
                break;
            case Phase.Restarting:
                state = "Update wird installiert – das Spiel startet neu";
                detail = _updater is { DryRun: true }
                    ? "Probelauf: Das Spiel wird beendet, der Update-Helfer schreibt nur ins Protokoll, was er tun würde."
                    : "Das Spiel wird gleich beendet. Ein Konsolenfenster kopiert die neue Version in den Spielordner " +
                          "(die alte ist gesichert), importiert die Assets neu und startet das Spiel wieder. " + UpdateRules.WorldsText(_prepared?.WorldFormat ?? _release?.WorldFormat);
                color = UiTheme.Positive;
                break;
            case Phase.Error:
                // Short messages fit the state line; long ones go below a short headline.
                string message = _message ?? "Unbekannter Fehler";
                if (_unreachable) state = message; // 0.49: no connection is not an error of the game
                else if (message.Length <= 60) state = "Fehler: " + message;
                else
                {
                    state = "Fehler: Das Update ist fehlgeschlagen.";
                    detail = message + (string.IsNullOrEmpty(detail) ? "" : "\n" + detail);
                }
                color = _unreachable ? UiTheme.Warning : UiTheme.Danger.Lightened(0.3f);
                if (newer) warning = _blocker;
                break;
            default:
                state = "";
                break;
        }
        _state.Text = state;
        _state.AddThemeColorOverride("font_color", color);
        _detail.Text = detail ?? "";
        _detail.Visible = !string.IsNullOrEmpty(detail) || _phase is Phase.Opening or Phase.Downloading or Phase.Installing;
        _warning.Text = warning ?? "";
        _warning.Visible = !string.IsNullOrEmpty(warning);
        _bar.Visible = _phase is Phase.Opening or Phase.Downloading or Phase.Installing;
        if (_bar.Visible) ShowProgress();

        bool notes = _release != null && !string.IsNullOrWhiteSpace(_release.Notes) && _phase is not (Phase.Checking or Phase.NoReleases or Phase.Error or Phase.Confirm);
        _notesTitle.Visible = notes;
        _notes.Visible = notes;
        if (notes)
        {
            _notesTitle.Text = $"Versionshinweise – {(string.IsNullOrWhiteSpace(_release.Title) ? _release.Tag : _release.Title)}";
            string bbcode = NotesToBbcode(_release.Notes);
            if (_notes.Text != bbcode)
            {
                _notes.Text = bbcode;
                _notes.ScrollToLine(0);
            }
        }

        bool busy = IsBusy;
        bool asking = _phase == Phase.Confirm;
        _recheck.Visible = !busy && !asking;
        _recheck.Disabled = _phase == Phase.Checking;
        _abort.Visible = _phase == Phase.Downloading;
        _help.Visible = _phase == Phase.Error || _phase == Phase.Available && _blocker != null;
        _close.Disabled = busy;
        _close.Text = asking ? "Bei dieser Version bleiben" : "Schließen";
        _install.Text = asking ? "Trotzdem aktualisieren" : "Jetzt aktualisieren";
        _install.Visible = newer && _phase is (Phase.Available or Phase.Confirm or Phase.Error);
        _install.Disabled = _blocker != null || _release?.AssetName == null;
    }

    void ShowProgress()
    {
        var (done, total, step) = _previewProgress ?? (_updater?.ProgressDone ?? 0, _updater?.ProgressTotal ?? 0, _updater?.ProgressStep ?? "");
        double fraction = total > 0 ? Math.Clamp((double)done / total, 0, 1) : 0;
        _bar.Value = fraction;
        if (_phase == Phase.Downloading)
        {
            _state.Text = total > 0 ? $"Lade herunter … {fraction * 100:0} %" : "Lade herunter …";
            string size = total > 0 ? $"{Updater.UiSize(done)} von {Updater.UiSize(total)}" : Updater.UiSize(done);
            _detail.Text = $"{size}{RateText(done, total)} · {_release?.AssetName}";
        }
        else if (_phase == Phase.Opening) _detail.Text = "Das Spiel schließt sich gleich, im Update-Fenster geht es weiter.";
        else if (_phase == Phase.Installing)
        {
            _state.Text = $"Installiere Version {_release?.Version} …";
            _detail.Text = string.IsNullOrEmpty(step) ? "Bitte warten." : total > 0 ? $"{step} ({done} von {total})" : step;
        }
    }

    /// <summary>0.35: " · 4,2 MB/s · noch 12 s" from the bytes of the last frames (smoothed), "" at the start.</summary>
    string RateText(long done, long total)
    {
        if (_previewProgress != null) return "";
        if (done < _rateDone || _rateTime <= 0)
        {
            _rateTime = _time;
            _rateDone = done;
            _rateBytesPerSec = 0;
            return "";
        }
        double dt = _time - _rateTime;
        if (dt >= 0.25)
        {
            double now = (done - _rateDone) / dt;
            _rateBytesPerSec = _rateBytesPerSec <= 0 ? now : _rateBytesPerSec * 0.7 + now * 0.3;
            _rateTime = _time;
            _rateDone = done;
        }
        if (_rateBytesPerSec < 1024) return "";
        var de = global::Gnomeworks.Game.GermanFormat.Culture;
        string rate = " · " + (_rateBytesPerSec / (1024 * 1024)).ToString("0.0", de) + " MB/s";
        if (total > done) rate += $" · noch {Math.Ceiling((total - done) / _rateBytesPerSec):0} s";
        return rate;
    }

    string CheckingText() => "Suche nach Updates" + new string('.', 1 + (int)(_time * 2.5) % 3);

    static string ReleaseLine(ReleaseInfo r)
    {
        var parts = new List<string>();
        if (r.PublishedAt is { } date) parts.Add($"Veröffentlicht am {date.ToLocalTime():dd.MM.yyyy}");
        if (r.AssetName != null) parts.Add(r.AssetSize > 0 ? $"Paket {r.AssetName} ({Updater.UiSize(r.AssetSize)})" : $"Paket {r.AssetName}");
        parts.Add(r.Source switch
        {
            ReleaseSource.LocalZip => "lokales Testpaket",
            _ => "über github.com",
        });
        return string.Join(" · ", parts);
    }

    // ---------------------------------------------------------------- release notes (Markdown → BBCode)

    static readonly Regex MdLink = new(@"\[([^\]]+)\]\(([^)\s]+)\)", RegexOptions.Compiled);
    static readonly Regex MdBold = new(@"(\*\*|__)(.+?)\1", RegexOptions.Compiled);
    static readonly Regex MdHeading = new(@"^(#{1,6})\s+(.*?)\s*#*$", RegexOptions.Compiled);
    static readonly Regex MdBullet = new(@"^(\s*)[-*+]\s+(.*)$", RegexOptions.Compiled);

    /// <summary>Small Markdown subset for release notes: headings, bullets, bold, links (as text).</summary>
    internal static string NotesToBbcode(string markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "";
        string text = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (text.Length > MaxNotesChars) text = text.Substring(0, MaxNotesChars).TrimEnd() + " …";
        // Consecutive bullets form one [ul] block (wrapped lines stay indented); deeper bullets open
        // nested [ul] blocks inside it, which is how RichTextLabel draws sub-items with their own bullet.
        var sb = new StringBuilder();
        int open = 0;
        bool blank = false;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.TrimEnd();
            if (line.Trim().Length == 0)
            {
                blank = sb.Length > 0;
                continue;
            }
            var bullet = MdBullet.Match(line);
            if (bullet.Success)
            {
                int level = 1 + Math.Min(3, bullet.Groups[1].Value.Replace("\t", "  ").Length / 2);
                if (open > 0 && !blank)
                {
                    for (; open > level; open--) sb.Append("[/ul]");
                    sb.Append('\n');
                }
                else
                {
                    for (; open > 0; open--) sb.Append("[/ul]");
                    if (sb.Length > 0) sb.Append(blank ? "\n\n" : "\n");
                }
                for (; open < level; open++) sb.Append("[ul]");
                sb.Append(Inline(bullet.Groups[2].Value));
                blank = false;
                continue;
            }
            for (; open > 0; open--) sb.Append("[/ul]");
            if (sb.Length > 0) sb.Append(blank ? "\n\n" : "\n");
            blank = false;
            var heading = MdHeading.Match(line.Trim());
            if (heading.Success)
            {
                int size = heading.Groups[1].Length <= 2 ? 19 : 17;
                sb.Append($"[font_size={size}][b]").Append(Inline(heading.Groups[2].Value)).Append("[/b][/font_size]");
            }
            else sb.Append(Inline(line.Trim()));
        }
        for (; open > 0; open--) sb.Append("[/ul]");
        return sb.ToString();
    }

    static string Inline(string s)
    {
        s = MdLink.Replace(s, "$1");
        s = s.Replace("[", "\u0001").Replace("]", "\u0002").Replace("\u0001", "[lb]").Replace("\u0002", "[rb]");
        s = MdBold.Replace(s, "[b]$2[/b]");
        return s.Replace("`", "");
    }

    // ---------------------------------------------------------------- test harness hooks
}
