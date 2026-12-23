using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.UI;

// 0.49 package "Steuerung und Optionen": monitor, mouse in the window, background, UI size with what it does now, render
// resolution, edge smoothing, colours for red-green weakness, the read-only group "Feste Tasten", and one button per page
// that sets it back to the defaults after a question.
public partial class OptionsMenu
{
    Button[] _language;
    Button[] _monitor, _mouseHold, _renderScale, _smoothing;
    Control _monitorRow;
    VBoxContainer _monitorHome;
    Button _defaults;
    readonly List<(Control Row, string Text)> _fixedRows = new();
    Control _fixedCaption, _fixedSpacer;

    internal Button[] LanguageButtons => _language;
    internal Button[] MouseHoldButtons => _mouseHold;
    internal Button[] RenderScaleButtons => _renderScale;
    internal Button[] SmoothingButtons => _smoothing;
    internal Button DefaultsButton => _defaults;
    internal ConfirmPanel Question => ConfirmPanel.Find(this);
    /// <summary>What the row of the UI size says now (tests).</summary>
    internal string UiScaleDetail => DetailOf(_uiScale[0]).Text;
    /// <summary>Fixed keys shown under the search (tests).</summary>
    internal List<string> FixedShown => _fixedRows.Where(r => r.Row.Visible).Select(r => r.Text).ToList();
    /// <summary>The note in the footer (tests).</summary>
    internal string NoteText => _note.Text;
    /// <summary>Starts the capture of a binding (tests).</summary>
    internal void Capture(string action, int slot) => BeginCapture(action, slot);

    /// <summary>The hint line of a row made by AddChoice.</summary>
    static Label DetailOf(Button b) => (Label)b.GetParent().GetParent().GetChild(0).GetChild(1);

    // ---------------------------------------------------------------- rows

    /// <summary>"Sprache / Language": works at once, everywhere.</summary>
    void AddLanguage49(VBoxContainer box) =>
        _language = AddChoice(box, "Sprache / Language", "Gilt sofort für das ganze Spiel. Auf Servern sieht jeder seine eigene Sprache.",
            LangService.Languages.Select(l => l.Name).ToArray(), index =>
            {
                GameSettings.Current.Language = LangService.Languages[index].Code;
                LangService.Switch(GameSettings.Current.Language);
                Commit();
            });

    void AddWindow49(VBoxContainer box)
    {
        _monitorHome = UiTheme.VBox(8); // the monitors are read again whenever the options open
        box.AddChild(_monitorHome);
        _mouseHold = AddChoice(box, "Maus im Fenster halten",
            "Der Mauszeiger läuft beim Spielen nicht auf einen zweiten Bildschirm. In Menüs und bei Alt+Tab ist er immer frei.",
            MouseHoldRules.Names, mode =>
            {
                GameSettings.Current.MouseHold = mode;
                Commit();
            });
        AddToggle(box, "backgroundpause", "Im Hintergrund anhalten", "Ist ein anderes Programm aktiv, steht die Welt still. Nur wenn du allein spielst.", (s, on) => s.BackgroundPause = on);
        AddToggle(box, "backgroundmute", "Im Hintergrund stumm", "Ist ein anderes Programm aktiv, sind Musik und Geräusche aus.", (s, on) => s.BackgroundMute = on);
        AddToggle(box, "backgroundslow", "Im Hintergrund weniger Bilder", $"Ist ein anderes Programm aktiv, zeichnet das Spiel höchstens {BackgroundRules.Fps} Bilder pro Sekunde. Das spart Strom.", (s, on) => s.BackgroundSlow = on);
    }

    void AddUiScale49(VBoxContainer box)
    {
        var shown = AddChoice(box, "UI-Größe", " ", UiFactorRules.Shown.Select(i => UiFactorRules.ChoiceNames[i]).ToArray(), index =>
        {
            GameSettings.Current.UiScale = UiFactorRules.Shown[index];
            Commit();
            SyncUiScale49();
        });
        _uiScale = new Button[UiFactorRules.ChoiceNames.Length]; // by setting; 100 % is Auto
        for (int i = 0; i < shown.Length; i++) _uiScale[UiFactorRules.Shown[i]] = shown[i];
        _uiScale[2] = _uiScale[0];
    }

    void SyncUiScale49()
    {
        int choice = GameSettings.Current.UiScale;
        foreach (int i in UiFactorRules.Shown) _uiScale[i].SetPressedNoSignal(i == choice);
        var size = GetWindow()?.Size ?? new Vector2I((int)UiScale.ReferenceWidth, (int)UiScale.ReferenceHeight);
        DetailOf(_uiScale[0]).Text = "Größe von Menüs, Fenstern und Anzeigen. Auto passt sie an das Fenster an, die Prozente gelten im Vergleich dazu."
            + (UiFactorRules.Capped(size.X, size.Y, choice) ? "\nGrößer geht es in diesem Fenster nicht: sonst passen nicht mehr alle Anzeigen hinein." : "");
    }

    void AddPicture49(VBoxContainer box)
    {
        _renderScale = AddChoice(box, "Renderauflösung", "Auflösung der 3D-Welt im Vergleich zum Fenster. Weniger entlastet die Grafikkarte stark, vor allem auf 4K. Menüs und Schrift bleiben scharf.",
            GameSettings.RenderScaleChoices.Select(p => $"{p} %").ToArray(), index =>
            {
                GameSettings.Current.RenderScale = GameSettings.RenderScaleChoices[index];
                Commit();
            });
        _smoothing = AddChoice(box, "Kantenglättung", "Glättet Treppenstufen an schrägen Kanten. Mehr kostet Leistung.",
            GraphicsQuality.SmoothingNames, index =>
            {
                GameSettings.Current.Smoothing = index;
                Commit();
            });
    }

    void Sync49(GameSettings s)
    {
        Select(_language, Array.FindIndex(LangService.Languages, l => l.Code == L.Code));
        SyncMonitors49(s);
        Select(_mouseHold, s.MouseHold);
        _toggles["backgroundpause"].SetPressedNoSignal(s.BackgroundPause);
        _toggles["backgroundmute"].SetPressedNoSignal(s.BackgroundMute);
        _toggles["backgroundslow"].SetPressedNoSignal(s.BackgroundSlow);
        _toggles["colorhelp"].SetPressedNoSignal(s.ColorHelp);
        SyncUiScale49();
        Select(_renderScale, Array.IndexOf(GameSettings.RenderScaleChoices, s.RenderScale));
        Select(_smoothing, s.Smoothing);
    }

    /// <summary>"Bildschirm": one button per monitor; no row with a single one.</summary>
    void SyncMonitors49(GameSettings s)
    {
        var monitors = WindowKeeper.Monitors();
        if (_monitor?.Length != monitors.Count)
        {
            _monitorRow?.QueueFree();
            _monitorRow = null;
            _monitor = null;
            if (monitors.Count > 1)
            {
                _monitor = AddChoice(_monitorHome, "Bildschirm", "Auf diesem Bildschirm läuft das Spiel.",
                    monitors.Select((_, i) => $"{i + 1}").ToArray(), index =>
                    {
                        WindowKeeper.MoveTo(index);
                        GameSettings.Current.Save();
                    });
                _monitorRow = (Control)_monitor[0].GetParent().GetParent().GetParent();
            }
        }
        if (_monitor == null) return;
        for (int i = 0; i < _monitor.Length; i++)
        {
            var size = DisplayServer.ScreenGetSize(i);
            _monitor[i].Text = $"{i + 1}: {size.X} × {size.Y}";
        }
        Select(_monitor, s.Monitor >= 0 ? s.Monitor : DisplayServer.WindowGetCurrentScreen());
    }

    // ---------------------------------------------------------------- fixed keys

    void AddFixedKeys49(VBoxContainer list)
    {
        _fixedSpacer = UiTheme.Spacer(4);
        list.AddChild(_fixedSpacer);
        _fixedCaption = Caption("Feste Tasten (nicht änderbar)");
        list.AddChild(_fixedCaption);
        foreach (var (keys, text) in FixedKeys.List)
        {
            var row = Row(BindRowStyle);
            var h = UiTheme.HBox(10);
            row.AddChild(h);
            var what = UiTheme.Label(text, 17, UiTheme.TextDim);
            what.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            what.VerticalAlignment = VerticalAlignment.Center;
            what.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            h.AddChild(what);
            var key = UiTheme.Label(keys, 16, UiTheme.Text);
            key.CustomMinimumSize = new Vector2(SlotWidth + 60, 30);
            key.HorizontalAlignment = HorizontalAlignment.Right;
            key.VerticalAlignment = VerticalAlignment.Center;
            h.AddChild(key);
            list.AddChild(row);
            _fixedRows.Add((row, $"{keys}: {text}"));
        }
    }

    /// <summary>The search also looks through the fixed keys; returns how many it shows.</summary>
    int SearchFixed49(string q, string code)
    {
        bool digit = FixedKeys.UseOf(code) != null;
        int shown = 0;
        foreach (var (row, text) in _fixedRows)
        {
            string keys = text[..text.IndexOf(':')];
            row.Visible = q.Length == 0 || (digit ? keys.Contains(code[^1]) || (code[^1] != '0' && keys.Contains("1–9")) : q.Length > 1 && Contains(text, q));
            if (row.Visible) shown++;
        }
        _fixedCaption.Visible = _fixedSpacer.Visible = shown > 0;
        return shown;
    }

    /// <summary>A key the player pressed for an action belongs to the game: says so and leaves everything as it was.</summary>
    bool RefuseFixed49(string code)
    {
        if (FixedKeys.UseOf(code) is not { } use) return false;
        _capture = null;
        RefreshBindings();
        ShowNote($"„{InputSetup.Describe(code)}“ ist fest vergeben ({use}). Nimm eine andere Taste.", UiTheme.Warning, 7);
        return true;
    }

    /// <summary>Labels of the other actions on a key: two at once can only come from an older settings file.</summary>
    static string AlsoOn49(GameSettings s, string code, string action) =>
        string.Join(", ", InputSetup.Actions.Where(a => a.Name != action && s.BindingsFor(a.Name).Contains(code)).Select(a => $"„{a.Label}“"));

    // ---------------------------------------------------------------- defaults

    static readonly string[] DefaultsTexts =
    {
        "Alle Lautstärken gehen auf den Standard zurück.",
        "Alle Einstellungen dieser Seite gehen auf den Standard zurück, auch Vollbild und UI-Größe.",
        "Alle Einstellungen dieser Seite gehen auf den Standard zurück. Spielername und Port bleiben.",
        "Deine ganze Tastenbelegung, die Mausempfindlichkeit und die Art zu rennen gehen auf den Standard zurück.",
    };

    void AskDefaults49()
    {
        int section = _section;
        CancelCapture(quiet: true);
        ConfirmPanel.AskIn(this, "Auf Standard zurücksetzen?", DefaultsTexts[section] + "\nDas lässt sich nicht rückgängig machen.", "Zurücksetzen", () =>
        {
            ResetSection49(GameSettings.Current, section);
            Commit();
            Sync();
            ShowNote($"Die Seite „{SectionTitles[section]}“ ist wieder auf Standard.", UiTheme.TextDim, 4);
        });
    }

    /// <summary>Everything a page shows back to the values of a new player.</summary>
    static void ResetSection49(GameSettings s, int section)
    {
        var d = new GameSettings();
        switch (section)
        {
            case SectionAudio:
                foreach (var v in Volumes) v.Set(s, v.Get(d));
                break;
            case SectionGraphics:
                s.Fullscreen = !WindowKeeper.Scripted && d.Fullscreen;
                s.VSyncMode = d.VSyncMode;
                s.LimitFps = d.LimitFps;
                s.FpsLimit = d.FpsLimit;
                s.MouseHold = d.MouseHold;
                s.BackgroundPause = d.BackgroundPause;
                s.BackgroundMute = d.BackgroundMute;
                s.BackgroundSlow = d.BackgroundSlow;
                s.UiScale = d.UiScale;
                s.RenderScale = d.RenderScale;
                s.ChoosePreset(d.GraphicsPreset);
                s.CanopyFade = d.CanopyFade;
                s.ShowFps = d.ShowFps;
                s.WeatherEffects = d.WeatherEffects;
                s.ReducedEffects = d.ReducedEffects;
                s.ColorHelp = d.ColorHelp;
                break;
            case SectionGame:
                s.AutosaveMinutes = d.AutosaveMinutes;
                s.BackupMinutes = d.BackupMinutes;
                s.BackupsKept = d.BackupsKept;
                s.ShowMinimap = d.ShowMinimap;
                s.MinimapNorthUp = d.MinimapNorthUp;
                s.ShowMapWaypoints = d.ShowMapWaypoints;
                s.ShowWaypoints = d.ShowWaypoints;
                s.HeroAutoBuild = d.HeroAutoBuild;
                s.HeroFightsBack = d.HeroFightsBack;
                s.BoxPrefersSoldiers = d.BoxPrefersSoldiers;
                s.Onboard.Tasks = d.Onboard.Tasks;
                s.Onboard.Tips = d.Onboard.Tips;
                s.Onboard.KeyBar = d.Onboard.KeyBar;
                s.CheckUpdates = d.CheckUpdates;
                s.DebugWindow = d.DebugWindow;
                break;
            case SectionKeys:
                s.ResetBindings();
                s.MouseSensitivity = d.MouseSensitivity;
                s.SprintToggle = d.SprintToggle;
                break;
        }
    }
}
