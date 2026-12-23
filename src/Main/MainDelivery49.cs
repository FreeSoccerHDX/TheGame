using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.49 delivery: "Über das Spiel" and "Fehler melden", the quiet look for a new version at the start (at most once a day,
// installs nothing) and tidying up after an update.
public partial class Main
{
    CreditsDialog49 _credits;
    BugReportDialog49 _bugReport;

    void SetupDelivery49(Control root)
    {
        _credits = new CreditsDialog49();
        _bugReport = new BugReportDialog49();
        foreach (Control c in new Control[] { _credits, _bugReport })
        {
            root.AddChild(c);
            root.MoveChild(c, _loading.GetIndex()); // below the loading screen
        }
        _menu.CreditsRequested += () =>
        {
            _menu.Visible = false;
            _credits.Open();
        };
        _credits.Closed += ShowMenuPanel;
        _pause.ReportRequested += () =>
        {
            _pause.Visible = false;
            _bugReport.Open(CrashLog.ProblemText(FillCrashInfo, ReportWorld49()));
        };
        _bugReport.Closed += () =>
        {
            if (_state == State.Paused) _pause.Open();
        };
        _update.Checked += FoundUpdate49;
        ShowKnownUpdate49();
        if (DisplayServer.GetName() == "headless" || DebugAccess49.Scripted || _args.Has("self-check") || _args.Has("update-auto")) return;
        _ = AfterStart49();
    }

    /// <summary>Seed, map and time played of the running world: enough to look at the same place again.</summary>
    string ReportWorld49() => _save?.Config is not { } c ? "" : $"{WorldDetail(c)}, {_save.Meta.PlayTimeSeconds / 3600:0} Stunden gespielt";

    /// <summary>A few seconds after the menu appeared: the game runs, so a finished update can be tidied up; then the quiet check.</summary>
    async Task AfterStart49()
    {
        await ToSignal(GetTree().CreateTimer(4), SceneTreeTimer.SignalName.Timeout);
        bool exported = OS.HasFeature("template");
        string dir = _args.Get("update-dir") is { Length: > 0 } own ? own : Updater.DefaultUpdateDir(), old = Updater.OldUpdateDir();
        string install = exported ? Path.GetDirectoryName(OS.GetExecutablePath()) : ProjectSettings.GlobalizePath("res://"), version = SaveSystem.GameVersion();
        await Task.Run(() => Updater.AfterUpdate(dir, old, install, version, exported, m => GD.Print("[update] " + m)));
        if (GameSettings.Current.CheckUpdates && UpdateRules.CheckDue(GameSettings.Current.LastUpdateCheckUtc, DateTime.UtcNow)) await QuietUpdateCheck49(Updater.FromEngine(_args));
    }

    /// <summary>Asks for the newest version without any dialog. No answer (offline): the next start asks again.</summary>
    async Task QuietUpdateCheck49(Updater updater)
    {
        updater.SkipGitHubCli = true;
        updater.LogSink = m => GD.Print("[update] " + m);
        CheckResult result;
        try
        {
            result = await updater.CheckAsync(CancellationToken.None);
        }
        catch (Exception e)
        {
            GD.PushWarning($"[update] quiet check: {e.Message}");
            return;
        }
        if (result.Status is CheckStatus.UpToDate or CheckStatus.UpdateAvailable) FoundUpdate49(result.Status == CheckStatus.UpdateAvailable ? result.Release.Version : null);
    }

    /// <summary>A check (quiet or in the update dialog) got an answer: <paramref name="version"/> = newer version or null.</summary>
    void FoundUpdate49(string version)
    {
        var s = GameSettings.Current;
        s.LastUpdateCheckUtc = DateTime.UtcNow;
        s.FoundUpdate = version;
        s.Save();
        ShowKnownUpdate49();
    }

    /// <summary>The menu button, also on a day without a check.</summary>
    void ShowKnownUpdate49()
    {
        string v = GameSettings.Current.FoundUpdate;
        _menu.ShowFoundUpdate(Updater.ParseVersion(v) != null && Updater.CompareVersions(v, SaveSystem.GameVersion()) > 0 ? v : null);
    }
}
