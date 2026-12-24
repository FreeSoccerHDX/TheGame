using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// Options (from the pause menu and the main menu): Audio (Gesamt, Musik, Umgebung, Effekte, Oberfläche), Grafik &amp;
/// Leistung (Vollbild, VSync, Schatten, Sichtweite, Baumkronen ausblenden, FPS anzeigen), Spiel
/// (Autosave, Spielername, Port für „Für Mitspieler öffnen“) and Tastenbelegung (rebind, reset). Works on GameSettings.Current: every change
/// is applied at once, the file is saved when the menu closes.
/// </summary>
/// <remarks>
/// Key capture: a click on a binding starts it, the next key or mouse button (not the wheel)
/// becomes the binding, Esc cancels. A binding used by another action is moved here (with a
/// note). Right click on a binding removes it. The panel stops mouse input (wheel included)
/// only where it is drawn; the dim background lets input through.
/// 0.49: digits are fixed keys and cannot be captured; every page has its own button back to the defaults (OptionsMenu.Controls49.cs).
/// </remarks>
public partial class OptionsMenu : Control
{
    public bool IsOpen => Visible;
    public event Action Closed;

    public const int SectionAudio = 0, SectionGraphics = 1, SectionGame = 2, SectionKeys = 3;
    static readonly string[] SectionTitles = { "Audio", "Grafik & Leistung", "Spiel", "Maus & Tasten" }; // 0.34: mouse sensitivity and sprint mode on the key page

    const string DefaultNote = "Änderungen wirken sofort und werden beim Schließen gespeichert.";
    const string CaptureText = "Taste drücken …";
    const float PanelWidth = 860;
    const float SlotWidth = 172, ResetWidth = 96;

    static readonly StyleBoxFlat RowStyle = UiTheme.Box(UiTheme.RowBg, 6, new Color(1, 1, 1, 0.04f), 1, 16, 8);
    static readonly StyleBoxFlat RowHoverStyle = UiTheme.Box(UiTheme.RowBgHover, 6, new Color(UiTheme.AccentHover, 0.35f), 1, 16, 8);
    static readonly StyleBoxFlat BindRowStyle = UiTheme.Box(UiTheme.RowBg, 6, new Color(1, 1, 1, 0.04f), 1, 14, 5);
    static readonly StyleBoxFlat CaptureStyle = UiTheme.Box(UiTheme.Accent.Darkened(0.1f), 6, UiTheme.AccentHover, 2);

    sealed class BindingRow
    {
        public string Action;
        public Button[] Slots;
        public Button Reset;
        public Control Row;
    }

    /// <summary>A group heading of the key list with its rows (hidden when none of them matches the search).</summary>
    sealed class BindingGroup
    {
        public Control Caption;
        public Control Spacer;
        public readonly List<BindingRow> Rows = new();
    }

    readonly PanelContainer _content;
    readonly Button[] _tabs = new Button[SectionTitles.Length];
    readonly Control[] _pages = new Control[SectionTitles.Length];
    readonly Label _note;
    readonly Button _back;

    readonly HSlider[] _volume = new HSlider[Volumes.Length];
    readonly Label[] _volumeText = new Label[Volumes.Length];
    readonly Dictionary<string, CheckButton> _toggles = new();
    readonly List<PanelContainer> _hoverRows = new();
    Button[] _detail;
    Button[] _sprintMode; // 0.34: Halten / Umschalten
    HSlider _mouseSens; // 0.34
    Label _mouseSensText;
    Button[] _uiScale;
    Button[] _vsync;
    CheckButton _fpsLimitCheck;
    SpinBox _fpsLimitValue;
    Control _fpsLimitControls;
    Label _fpsLimitDetail;
    Button[] _autosave;
    Button[] _backups, _backupsKept; // 0.19
    LineEdit _playerName;
    SpinBox _hostPort;
    static readonly int[] FpsPresets = { 30, 60, 120, 144, 165, 240 };
    readonly Dictionary<string, BindingRow> _bindings = new();
    readonly List<BindingGroup> _bindingGroups = new();
    LineEdit _keySearch;
    Label _keySearchInfo;

    int _section;
    (string Action, int Slot)? _capture;
    MouseButton _swallowMouse;
    Key _swallowKey;
    double _noteTime;

    public OptionsMenu()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        // Dim background: only visual, input passes through.
        var dim = new ColorRect { Color = UiTheme.Dim, MouseFilter = MouseFilterEnum.Ignore };
        dim.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(center);

        // Stops clicks and the mouse wheel (no camera zoom while scrolling over the panel).
        var panel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(PanelWidth, 0),
            MouseFilter = MouseFilterEnum.Stop,
            MouseForcePassScrollEvents = false,
        };
        panel.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, new Color(1, 1, 1, 0.07f), 1, 0, 0), 18, 0.4f));
        center.AddChild(panel);
        var margin = UiTheme.Margin(32, 28, 32, 28);
        panel.AddChild(margin);
        var box = UiTheme.VBox(14);
        margin.AddChild(box);

        box.AddChild(UiTheme.Label("Optionen", 30, UiTheme.Text, bold: true));

        var tabs = UiTheme.HBox(8);
        box.AddChild(tabs);
        var group = new ButtonGroup();
        for (int i = 0; i < SectionTitles.Length; i++)
        {
            int index = i;
            var tab = UiTheme.Button(SectionTitles[i], 0, 44, 18);
            tab.ToggleMode = true;
            tab.ButtonGroup = group;
            tab.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            tab.Pressed += () => ShowSection(index);
            tabs.AddChild(tab);
            _tabs[i] = tab;
        }

        _content = new PanelContainer { CustomMinimumSize = new Vector2(0, 540) };
        _content.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.03f, 0.065f, 0.09f, 0.55f), 8, new Color(1, 1, 1, 0.05f), 1, 18, 16));
        box.AddChild(_content);

        _pages[SectionAudio] = BuildAudio();
        _pages[SectionGraphics] = BuildGraphics();
        _pages[SectionGame] = BuildGame();
        _pages[SectionKeys] = BuildKeys();
        foreach (var page in _pages) _content.AddChild(page);

        var footer = UiTheme.HBox(16);
        box.AddChild(footer);
        _note = UiTheme.Label(DefaultNote, 15, UiTheme.TextDim);
        _note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _note.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _note.VerticalAlignment = VerticalAlignment.Center;
        footer.AddChild(_note);
        _defaults = UiTheme.Button("Seite zurücksetzen", 190, 44, 16); // 0.49
        _defaults.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _defaults.Pressed += AskDefaults49;
        footer.AddChild(_defaults);
        _back = UiTheme.Button("Zurück", 150);
        _back.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _back.Pressed += Close;
        footer.AddChild(_back);

        ShowSection(SectionAudio);
    }

    // ---------------------------------------------------------------- public API

    public void Open()
    {
        Sync();
        ShowSection(_section);
        ShowNote(DefaultNote, UiTheme.TextDim, 0);
        FitHeight();
        Visible = true;
        _tabs[_section].GrabFocus();
    }

    /// <summary>Esc: cancels a running key capture or closes the menu. True if Esc was used.</summary>
    public bool HandleCancel()
    {
        if (!Visible) return false;
        if (Question is { IsOpen: true } q) q.Cancel(); // 0.49
        else if (_capture != null) CancelCapture();
        else Close();
        return true;
    }

    /// <summary>Saves the settings and closes ("Zurück").</summary>
    public void Close()
    {
        if (!Visible) return;
        CancelCapture(quiet: true);
        GameSettings.Current.Save();
        Visible = false;
        Closed?.Invoke();
    }

    public int Section => _section;

    public void ShowSection(int index)
    {
        CancelCapture(quiet: true);
        _section = Math.Clamp(index, 0, _pages.Length - 1);
        for (int i = 0; i < _pages.Length; i++)
        {
            _pages[i].Visible = i == _section;
            _tabs[i].SetPressedNoSignal(i == _section);
        }
    }

    // Controls for the automated tests (clicked through the viewport).
    internal Button TabButton(int section) => _tabs[section];
    internal HSlider VolumeSlider(int index) => _volume[index];
    internal CheckButton Toggle(string key) => _toggles[key];
    internal Button UiScaleButton(int choice) => _uiScale[choice];

    // ---------------------------------------------------------------- sections

    static readonly (string Label, Func<GameSettings, float> Get, Action<GameSettings, float> Set)[] Volumes =
    {
        ("Gesamtlautstärke", s => s.MasterVolume, (s, v) => s.MasterVolume = v),
        ("Musik", s => s.MusicVolume, (s, v) => s.MusicVolume = v),
        ("Umgebung", s => s.AmbienceVolume, (s, v) => s.AmbienceVolume = v),
        ("Effekte", s => s.SfxVolume, (s, v) => s.SfxVolume = v),
        ("Oberfläche", s => s.UiVolume, (s, v) => s.UiVolume = v), // 0.19: clicks on the bus "UI"
    };

    Control BuildAudio()
    {
        var page = Page(out var box);
        box.AddChild(Caption("Lautstärke"));
        for (int i = 0; i < Volumes.Length; i++)
        {
            int index = i;
            var row = Row(RowStyle);
            var h = UiTheme.HBox(18);
            row.AddChild(h);
            var label = UiTheme.Label(Volumes[i].Label, 18, UiTheme.Text);
            label.CustomMinimumSize = new Vector2(210, 0);
            label.VerticalAlignment = VerticalAlignment.Center;
            h.AddChild(label);
            var slider = new HSlider
            {
                MinValue = 0, MaxValue = 100, Step = 1,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
                FocusMode = FocusModeEnum.All,
            };
            slider.ValueChanged += v => OnVolume(index, (float)v);
            h.AddChild(slider);
            var value = UiTheme.Label("", 17, UiTheme.Text);
            value.CustomMinimumSize = new Vector2(64, 0);
            value.HorizontalAlignment = HorizontalAlignment.Right;
            value.VerticalAlignment = VerticalAlignment.Center;
            h.AddChild(value);
            _volume[i] = slider;
            _volumeText[i] = value;
            box.AddChild(row);
        }
        box.AddChild(Hint("Musik, Umgebung, Effekte und Oberfläche werden zusätzlich mit der Gesamtlautstärke verrechnet. Die ruhige Musik kommt in einzelnen Stücken mit Pausen dazwischen."));
        return page;
    }

    Control BuildGraphics()
    {
        var page = Page(out var box);
        box.AddChild(Caption("Fenster")); // 0.49: groups
        AddToggle(box, "fullscreen", "Vollbild", KeyText.Resolve("Randloses Vollbild. Auch mit {key:toggle_fullscreen} oder Alt+Eingabe."), (s, on) => s.Fullscreen = on);
        AddWindow49(box); // OptionsMenu.Controls49.cs
        _vsync = AddChoice(box, "VSync",
            "Aus: höchste Bildrate, eventuell Bildreißen · An: an den Monitor gekoppelt · Adaptiv: gekoppelt, zu späte Bilder kommen sofort · Mailbox: wenig Verzögerung ohne Reißen (wenn die Grafikkarte es kann).",
            GameSettings.VSyncNames, mode =>
            {
                GameSettings.Current.VSyncMode = mode;
                Commit();
            });
        AddFpsLimit(box);
        box.AddChild(Caption("Bild"));
        AddUiScale49(box);
        AddDisplayDriver(box); // 0.42, Linux only (OptionsMenu.Display42.cs)
        AddPreset47(box); // 0.47 graphics preset (OptionsMenu.Graphics47.cs)
        AddPicture49(box);
        AddToggle(box, "shadows", "Schatten", "Schattenwurf der Sonne. Aus spart Leistung.", (s, on) => s.Shadows = on);
        _detail = AddChoice(box, "Sichtweite Bäume & Felsen", "Höher = mehr Bäume in der Ferne, kostet Leistung.",
            TerrainStreamer.DetailRangeNames, level =>
            {
                GameSettings.Current.DetailRange = level;
                Commit();
            });
        AddToggle(box, "canopy", "Baumkronen um den Helden ausblenden", "Kronen über dem Helden werden durchsichtig, wenn die Kamera nah ist.", (s, on) => s.CanopyFade = on);
        AddToggle(box, "fps", "FPS anzeigen", "Kleine Bildraten-Anzeige oben rechts.", (s, on) => s.ShowFps = on);
        AddToggle(box, "weather", "Wettereffekte", "Wolken, Nebel, Regen und Regengeräusch. Aus = immer klarer Himmel (nur Optik).", (s, on) => s.WeatherEffects = on);
        AddToggle(box, "reducedeffects", "Weniger Effekte", "Treffer färben den Bildschirmrand nur schwach, der Held zuckt nicht zusammen.", (s, on) => s.ReducedEffects = on); // 0.49
        AddToggle(box, "colorhelp", "Farben für Rot-Grün-Schwäche", "Karte und Baulinien in Blau und Orange statt in Grün und Rot.", (s, on) => s.ColorHelp = on);
        return page;
    }

    Control BuildGame()
    {
        var page = Page(out var box);
        AddLanguage49(box);
        var labels = GameSettings.AutosaveChoices.Select(m => m == 0 ? "Aus" : $"{m} Min.").ToArray();
        _autosave = AddChoice(box, "Automatisch speichern", "Speichert die Welt im Hintergrund in diesem Abstand. Über das Pausenmenü und beim Beenden wird immer gespeichert.",
            labels, index =>
            {
                GameSettings.Current.AutosaveMinutes = GameSettings.AutosaveChoices[index];
                Commit();
            });
        // 0.19: world backups (zip files in the world's backups folder; "Sicherungen" in the world list).
        _backups = AddChoice(box, "Sicherungen der Welt", "Legt in diesem Abstand eine vollständige Sicherung an (auch beim Verlassen der Welt). Wiederherstellen: Hauptmenü → Einzelspieler → Welt → Sicherungen.",
            GameSettings.BackupChoices.Select(m => m == 0 ? "Aus" : $"{m} Min.").ToArray(), index =>
            {
                GameSettings.Current.BackupMinutes = GameSettings.BackupChoices[index];
                Commit();
            });
        _backupsKept = AddChoice(box, "Sicherungen behalten", "So viele automatische Sicherungen bleiben pro Welt erhalten; ältere werden gelöscht.",
            GameSettings.BackupsKeptChoices.Select(n => $"{n}").ToArray(), index =>
            {
                GameSettings.Current.BackupsKept = GameSettings.BackupsKeptChoices[index];
                Commit();
            });

        // 0.33: minimap and map waypoints (Minimap.cs, MainMinimap.cs).
        box.AddChild(UiTheme.Spacer(4));
        box.AddChild(Caption("Karte"));
        AddToggle(box, "minimap", "Minikarte anzeigen", Game.KeyText.Resolve("Kleine Karte oben rechts unter dem Kompass: Gelände, dein Held, Mitspieler in der Nähe,\neigene Gebäude, Gegner und Wegpunkte. Klick darauf öffnet die große Karte.\nTaste {key:toggle_minimap} (Tastenbelegung) blendet sie jederzeit ein und aus.\nIn Höhlen zeigt sie als Höhlenkarte nur, was du schon erkundet hast, und den Ausgang."), (s, on) => s.ShowMinimap = on);
        AddToggle(box, "minimapnorth", "Minikarte nach Norden ausrichten", "An: Norden ist auf der Minikarte immer oben.\nAus: die Minikarte dreht sich mit der Kamera – oben ist, wohin du schaust.", (s, on) => s.MinimapNorthUp = on);
        AddToggle(box, "mapwaypoints", "Wegpunkte auf Karte und Kompass", Game.KeyText.Resolve("Zeigt deine und geteilte Wegpunkte auf Karte, Minikarte, Kompass und als Namen in der Welt.\nDasselbe wie der Schalter „Wegpunkte“ in der Karte ({key:toggle_map}); die Einstellung bleibt gespeichert."), (s, on) => s.ShowMapWaypoints = on);

        box.AddChild(UiTheme.Spacer(4));
        box.AddChild(Caption("Steuerung"));
        AddToggle(box, "waypoints", "Laufweg-Punkte anzeigen", "Beim Laufen per Klick zeigen kleine Punkte den gefundenen Weg um Bäume, Felsen und Gebäude.", (s, on) => s.ShowWaypoints = on);
        AddToggle(box, "heroautobuild", "Held baut von selbst", "Steht dein Held ein paar Sekunden ohne Aufgabe da, baut er an Baustellen\nin seiner Nähe (bis 8 m) von selbst weiter.\nJede eigene Eingabe (Laufen, Klick) bricht das ab.", (s, on) => s.HeroAutoBuild = on); // 0.36
        AddToggle(box, "herofightsback", "Held wehrt sich von selbst", "Wird dein Held getroffen, während er ohne Aufgabe dasteht, greift er den Gegner an.\nNach einem Sieg nimmt er den nächsten Gegner in der Nähe.\nJede eigene Eingabe (Laufen, Klick) geht vor.", (s, on) => s.HeroFightsBack = on); // 0.49
        AddToggle(box, "boxsoldiers", "Auswahlrahmen bevorzugt Soldaten", "Liegen Soldaten und Arbeiter im Rahmen, werden nur die Soldaten ausgewählt.\nMit gedrückter Strg-Taste wählt der Rahmen immer alle.", (s, on) => s.BoxPrefersSoldiers = on); // 0.49
        AddOnboard44(box); // 0.44 task list, tips, key bar (OptionsMenu.Onboard44.cs)

        box.AddChild(UiTheme.Spacer(4));
        box.AddChild(Caption("Mehrspieler"));
        _playerName = new LineEdit
        {
            PlaceholderText = GameSettings.DefaultPlayerName,
            MaxLength = GameSettings.MaxPlayerNameLength,
            CustomMinimumSize = new Vector2(280, 40),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        _playerName.AddThemeFontSizeOverride("font_size", 17);
        // Stored while typing; an empty field keeps the last name and shows it again on leaving.
        _playerName.TextChanged += text =>
        {
            string clean = GameSettings.CleanPlayerName(text);
            if (clean.Length > 0) GameSettings.Current.PlayerName = clean;
        };
        _playerName.TextSubmitted += _ => ShowStoredName();
        _playerName.FocusExited += ShowStoredName;
        AddField(box, "Spielername", $"So sehen dich die anderen Spieler (1–{GameSettings.MaxPlayerNameLength} Zeichen). Gilt ab dem nächsten Beitreten oder Öffnen.", _playerName);

        _hostPort = new SpinBox
        {
            MinValue = GameSettings.MinHostPort,
            MaxValue = GameSettings.MaxHostPort,
            Step = 1,
            Rounded = true,
            CustomMinimumSize = new Vector2(150, 40),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        _hostPort.GetLineEdit().AddThemeFontSizeOverride("font_size", 17);
        _hostPort.ValueChanged += value => GameSettings.Current.HostPort = (int)value;
        AddField(box, "Port für „Für Mitspieler öffnen“",
            $"Standard {Net.NetConst.DefaultPort}. Weicht er ab, hängen Mitspieler ihn an die Adresse an (z. B. 192.168.0.12:{Net.NetConst.DefaultPort + 1}). " +
            $"Erlaubt: {GameSettings.MinHostPort}–{GameSettings.MaxHostPort}.", _hostPort);
        AddDelivery49(box); // 0.49 (OptionsMenu.Delivery49.cs)
        return page;
    }

    /// <summary>A row with title and hint on the left and an input field on the right.</summary>
    static void AddField(VBoxContainer box, string title, string detail, Control field)
    {
        var row = Row(RowStyle);
        var h = UiTheme.HBox(16);
        row.AddChild(h);
        h.AddChild(TitleBlock(title, detail));
        h.AddChild(field);
        box.AddChild(row);
    }

    void ShowStoredName()
    {
        string stored = GameSettings.Current.PlayerName;
        if (_playerName.Text != stored) _playerName.Text = stored;
    }

    Control BuildKeys()
    {
        var page = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        page.AddThemeConstantOverride("separation", 10);

        var top = UiTheme.HBox(16);
        top.AddChild(Hint("Klicke auf eine Belegung und drücke die neue Taste oder Maustaste. Esc bricht ab, Rechtsklick entfernt eine Belegung. Gespielt wird mit Maus und Tastatur; feste Tasten stehen am Ende der Liste."));
        page.AddChild(top);
        page.AddChild(BuildMouseRow()); // 0.34

        // Search: a key ("V", "Shift", "Linksklick") lists the actions on it; any other text
        // filters by action or group name ("Inventar", "Kamera").
        var search = UiTheme.HBox(14);
        _keySearch = new LineEdit
        {
            PlaceholderText = "Suchen: Taste (z. B. E) oder Aktion (z. B. Inventar)",
            ClearButtonEnabled = true,
            CustomMinimumSize = new Vector2(420, 38),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _keySearch.AddThemeFontSizeOverride("font_size", 16);
        _keySearch.TextChanged += _ => ApplyKeySearch();
        search.AddChild(_keySearch);
        _keySearchInfo = UiTheme.Label("", 15, UiTheme.TextDim);
        _keySearchInfo.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _keySearchInfo.CustomMinimumSize = new Vector2(300, 0);
        search.AddChild(_keySearchInfo);
        page.AddChild(search);

        // Column heads, inset like the rows (row padding + scroll bar).
        var headMargin = UiTheme.Margin(14, 0, 14 + 10, 0);
        var head = UiTheme.HBox(10);
        headMargin.AddChild(head);
        var action = HeadLabel("Aktion");
        action.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(action);
        head.AddChild(HeadLabel("Belegung", SlotWidth, centred: true));
        head.AddChild(HeadLabel("Alternative", SlotWidth, centred: true));
        head.AddChild(HeadLabel("", ResetWidth));
        page.AddChild(headMargin);

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.ShowAlways,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            FollowFocus = true,
        };
        page.AddChild(scroll);
        var list = UiTheme.VBox(5);
        list.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(list);

        string groupName = null;
        BindingGroup group = null;
        foreach (var a in InputSetup.Actions)
        {
            if (a.Group != groupName)
            {
                group = new BindingGroup();
                if (groupName != null)
                {
                    group.Spacer = UiTheme.Spacer(4);
                    list.AddChild(group.Spacer);
                }
                groupName = a.Group;
                group.Caption = Caption(a.Group);
                list.AddChild(group.Caption);
                _bindingGroups.Add(group);
            }
            list.AddChild(BuildBindingRow(a));
            group.Rows.Add(_bindings[a.Name]);
        }
        AddFixedKeys49(list); // 0.49
        return page;
    }

    /// <summary>
    /// 0.34: "Mausempfindlichkeit" (camera turning with the middle mouse button and looking around in first person;
    /// 100 % = the default, 80 % of the speed before 0.34) and "Sprinten" (hold the key, or press once to switch).
    /// </summary>
    PanelContainer BuildMouseRow()
    {
        var row = Row(RowStyle);
        var h = UiTheme.HBox(14);
        row.AddChild(h);
        var sensLabel = UiTheme.Label("Mausempfindlichkeit", 17, UiTheme.Text);
        sensLabel.VerticalAlignment = VerticalAlignment.Center;
        sensLabel.TooltipText = "Wie schnell die Maus die Kamera dreht (mittlere Maustaste halten)\nund wie schnell du dich in der Ich-Perspektive umsiehst.\n100 % ist der Standard.";
        sensLabel.MouseFilter = MouseFilterEnum.Stop;
        h.AddChild(sensLabel);
        _mouseSens = new HSlider
        {
            Name = "MouseSensitivity",
            MinValue = GameSettings.MinMouseSensitivity * 100, MaxValue = GameSettings.MaxMouseSensitivity * 100, Step = 5,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            CustomMinimumSize = new Vector2(160, 0),
            FocusMode = FocusModeEnum.All,
            TooltipText = sensLabel.TooltipText,
        };
        _mouseSens.ValueChanged += v =>
        {
            GameSettings.Current.MouseSensitivity = (float)v / 100f;
            _mouseSensText.Text = Percent(GameSettings.Current.MouseSensitivity);
            Commit();
        };
        h.AddChild(_mouseSens);
        _mouseSensText = UiTheme.Label("", 17, UiTheme.Text);
        _mouseSensText.CustomMinimumSize = new Vector2(64, 0);
        _mouseSensText.HorizontalAlignment = HorizontalAlignment.Right;
        _mouseSensText.VerticalAlignment = VerticalAlignment.Center;
        h.AddChild(_mouseSensText);
        h.AddChild(UiTheme.Spacer(10));
        var sprintLabel = UiTheme.Label("Rennen", 17, UiTheme.Text);
        sprintLabel.VerticalAlignment = VerticalAlignment.Center;
        sprintLabel.TooltipText = "Halten: Der Held rennt, solange die Taste gedrückt ist.\nUmschalten: einmal drücken – der Held rennt, wann immer es geht\n(auch nach zu wenig Nahrung oder Wasser wieder von selbst); nochmal drücken schaltet aus.";
        sprintLabel.MouseFilter = MouseFilterEnum.Stop;
        h.AddChild(sprintLabel);
        var group = new ButtonGroup();
        _sprintMode = new Button[2];
        string[] labels = { "Halten", "Umschalten" };
        for (int i = 0; i < labels.Length; i++)
        {
            bool toggle = i == 1;
            var b = UiTheme.Button(labels[i], 130, 38, 16);
            b.Name = toggle ? "SprintToggle" : "SprintHold";
            b.ToggleMode = true;
            b.ButtonGroup = group;
            b.TooltipText = sprintLabel.TooltipText;
            b.Pressed += () =>
            {
                GameSettings.Current.SprintToggle = toggle;
                Commit();
            };
            h.AddChild(b);
            _sprintMode[i] = b;
        }
        return row;
    }

    /// <summary>0.34: the mouse row's controls (tests).</summary>
    internal HSlider MouseSensitivitySlider => _mouseSens;
    internal Button SprintModeButton(bool toggle) => _sprintMode?[toggle ? 1 : 0];

    PanelContainer BuildBindingRow(InputActionInfo a)
    {
        var row = Row(BindRowStyle);
        var h = UiTheme.HBox(10);
        row.AddChild(h);
        var label = UiTheme.Label(a.Label, 17, UiTheme.Text);
        label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart; // 0.49: a long name (English) takes a second line instead of being cut
        h.AddChild(label);

        var entry = new BindingRow { Action = a.Name, Slots = new Button[InputSetup.SlotsPerAction], Row = row };
        for (int slot = 0; slot < entry.Slots.Length; slot++)
        {
            int s = slot;
            var b = UiTheme.Button("", SlotWidth, 36, 16);
            b.ClipText = true;
            b.SizeFlagsVertical = SizeFlags.ShrinkCenter; // as high as in the other rows beside a name on two lines
            b.Pressed += () => BeginCapture(a.Name, s);
            b.GuiInput += e =>
            {
                if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right } && _capture == null)
                {
                    ClearSlot(a.Name, s);
                    b.AcceptEvent();
                }
            };
            h.AddChild(b);
            entry.Slots[slot] = b;
        }
        entry.Reset = UiTheme.Button("Standard", ResetWidth, 36, 15);
        entry.Reset.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        entry.Reset.Pressed += () => ResetRow(a.Name);
        h.AddChild(entry.Reset);
        _bindings[a.Name] = entry;
        return row;
    }

    // ---------------------------------------------------------------- building blocks

    static ScrollContainer Page(out VBoxContainer box)
    {
        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            FollowFocus = true,
        };
        box = UiTheme.VBox(8);
        box.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(box);
        return scroll;
    }

    static PanelContainer Row(StyleBoxFlat style)
    {
        var row = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        row.AddThemeStyleboxOverride("panel", style);
        return row;
    }

    static Label Caption(string text)
    {
        var l = UiTheme.Label(text, 15, UiTheme.AccentHover, bold: true);
        l.CustomMinimumSize = new Vector2(0, 24);
        l.VerticalAlignment = VerticalAlignment.Bottom;
        return l;
    }

    static Label Hint(string text)
    {
        var l = UiTheme.Label(text, 15, UiTheme.TextDim);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        return l;
    }

    static Label HeadLabel(string text, float width = 0, bool centred = false)
    {
        var l = UiTheme.Label(text, 14, UiTheme.TextDim, bold: true);
        l.CustomMinimumSize = new Vector2(width, 0);
        if (centred) l.HorizontalAlignment = HorizontalAlignment.Center;
        return l;
    }

    static VBoxContainer TitleBlock(string title, string detail)
    {
        var v = UiTheme.VBox(2);
        v.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        v.MouseFilter = MouseFilterEnum.Ignore;
        v.AddChild(UiTheme.Label(title, 18, UiTheme.Text));
        var d = UiTheme.Label(detail, 14, UiTheme.TextDim);
        d.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        v.AddChild(d);
        return v;
    }

    /// <summary>A whole-row switch: click anywhere on the row toggles it.</summary>
    void AddToggle(VBoxContainer box, string key, string title, string detail, Action<GameSettings, bool> set)
    {
        var row = Row(RowStyle);
        row.MouseFilter = MouseFilterEnum.Stop;
        row.MouseDefaultCursorShape = CursorShape.PointingHand;
        var h = UiTheme.HBox(16);
        h.MouseFilter = MouseFilterEnum.Ignore;
        row.AddChild(h);
        h.AddChild(TitleBlock(title, detail));
        var check = new CheckButton { SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseDefaultCursorShape = CursorShape.PointingHand };
        check.Toggled += on =>
        {
            set(GameSettings.Current, on);
            Commit();
        };
        h.AddChild(check);
        row.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
            {
                check.ButtonPressed = !check.ButtonPressed;
                check.GrabFocus();
                row.AcceptEvent();
            }
        };
        box.AddChild(row);
        _toggles[key] = check;
        _hoverRows.Add(row);
    }

    /// <summary>
    /// Frame rate cap: a switch (off = unlimited) and a free number field (any whole number in
    /// range, typed or with the arrows) plus quick choices. Changing the number turns the cap on.
    /// </summary>
    void AddFpsLimit(VBoxContainer box)
    {
        var row = Row(RowStyle);
        var v = UiTheme.VBox(10);
        row.AddChild(v);

        var top = UiTheme.HBox(16);
        v.AddChild(top);
        var title = TitleBlock("Bildrate begrenzen", "");
        _fpsLimitDetail = (Label)title.GetChild(1);
        top.AddChild(title);
        _fpsLimitCheck = new CheckButton { SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseDefaultCursorShape = CursorShape.PointingHand };
        _fpsLimitCheck.Toggled += on =>
        {
            GameSettings.Current.LimitFps = on;
            UpdateFpsLimitLook();
            Commit();
        };
        top.AddChild(_fpsLimitCheck);

        var h = UiTheme.HBox(8);
        _fpsLimitControls = h;
        v.AddChild(h);
        _fpsLimitValue = new SpinBox
        {
            MinValue = GameSettings.MinFpsLimit,
            MaxValue = GameSettings.MaxFpsLimit,
            Step = 1,
            Rounded = true,
            Suffix = "FPS",
            CustomMinimumSize = new Vector2(150, 40),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        _fpsLimitValue.GetLineEdit().AddThemeFontSizeOverride("font_size", 17);
        _fpsLimitValue.ValueChanged += value =>
        {
            var s = GameSettings.Current;
            s.FpsLimit = (int)value;
            s.LimitFps = true;
            _fpsLimitCheck.SetPressedNoSignal(true);
            UpdateFpsLimitLook();
            Commit();
        };
        h.AddChild(_fpsLimitValue);
        foreach (int preset in FpsPresets)
        {
            int fps = preset;
            var b = UiTheme.Button(fps.ToString(), 0, 40, 17);
            b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            b.Pressed += () =>
            {
                if ((int)_fpsLimitValue.Value == fps && GameSettings.Current.LimitFps) return;
                if ((int)_fpsLimitValue.Value == fps)
                {
                    _fpsLimitCheck.ButtonPressed = true; // same number: just switch the cap on
                    return;
                }
                _fpsLimitValue.Value = fps;
            };
            h.AddChild(b);
        }
        box.AddChild(row);
    }

    void UpdateFpsLimitLook()
    {
        var s = GameSettings.Current;
        _fpsLimitControls.Modulate = s.LimitFps ? Colors.White : new Color(1f, 1f, 1f, 0.55f);
        float hz = DisplayServer.ScreenGetRefreshRate();
        string monitor = hz > 0 ? $" (dieser Monitor: {Mathf.RoundToInt(hz)} Hz)" : "";
        string now = s.LimitFps ? $"Begrenzt auf {s.FpsLimit} FPS." : "Aus = unbegrenzt.";
        _fpsLimitDetail.Text = $"{now} Frei wählbar von {GameSettings.MinFpsLimit} bis {GameSettings.MaxFpsLimit} FPS – Zahl eintippen oder Schnellwahl. " +
            $"Mit VSync begrenzt zusätzlich der Monitor{monitor}.";
    }

    /// <summary>A row with title, hint and segmented choice buttons; returns the buttons.</summary>
    static Button[] AddChoice(VBoxContainer box, string title, string detail, string[] labels, Action<int> pick)
    {
        var row = Row(RowStyle);
        var v = UiTheme.VBox(10);
        row.AddChild(v);
        v.AddChild(TitleBlock(title, detail));
        var h = UiTheme.HBox(8);
        v.AddChild(h);
        var group = new ButtonGroup();
        var buttons = new Button[labels.Length];
        for (int i = 0; i < labels.Length; i++)
        {
            int index = i;
            var b = UiTheme.Button(labels[i], 0, 40, 17);
            b.ToggleMode = true;
            b.ButtonGroup = group;
            b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            b.Pressed += () => pick(index);
            h.AddChild(b);
            buttons[i] = b;
        }
        box.AddChild(row);
        return buttons;
    }

    // ---------------------------------------------------------------- settings ↔ controls

    void Sync()
    {
        var s = GameSettings.Current;
        for (int i = 0; i < Volumes.Length; i++)
        {
            float v = Volumes[i].Get(s);
            _volume[i].SetValueNoSignal(Mathf.Round(v * 100f));
            _volumeText[i].Text = Percent(v);
        }
        _toggles["fullscreen"].SetPressedNoSignal(s.Fullscreen);
        Select(_vsync, s.VSyncMode);
        _fpsLimitCheck.SetPressedNoSignal(s.LimitFps);
        _fpsLimitValue.SetValueNoSignal(s.FpsLimit);
        UpdateFpsLimitLook();
        _toggles["shadows"].SetPressedNoSignal(s.Shadows);
        _toggles["canopy"].SetPressedNoSignal(s.CanopyFade);
        _toggles["fps"].SetPressedNoSignal(s.ShowFps);
        _toggles["weather"].SetPressedNoSignal(s.WeatherEffects);
        _toggles["waypoints"].SetPressedNoSignal(s.ShowWaypoints);
        _toggles["heroautobuild"].SetPressedNoSignal(s.HeroAutoBuild); // 0.36
        _toggles["herofightsback"].SetPressedNoSignal(s.HeroFightsBack); // 0.49
        _toggles["reducedeffects"].SetPressedNoSignal(s.ReducedEffects);
        _toggles["boxsoldiers"].SetPressedNoSignal(s.BoxPrefersSoldiers); // 0.49
        SyncOnboard44(s); // 0.44 (OptionsMenu.Onboard44.cs)
        SyncDelivery49(s);
        _toggles["minimap"].SetPressedNoSignal(s.ShowMinimap); // 0.33
        _toggles["minimapnorth"].SetPressedNoSignal(s.MinimapNorthUp);
        _toggles["mapwaypoints"].SetPressedNoSignal(s.ShowMapWaypoints);
        Select(_detail, s.DetailRange);
        SyncPreset47(s); // 0.47
        Sync49(s); // 0.49
        SyncDisplayDriver(); // 0.42
        Select(_autosave, Array.IndexOf(GameSettings.AutosaveChoices, s.AutosaveMinutes));
        Select(_backups, Array.IndexOf(GameSettings.BackupChoices, s.BackupMinutes)); // 0.19
        Select(_backupsKept, Array.IndexOf(GameSettings.BackupsKeptChoices, s.BackupsKept));
        _playerName.Text = s.PlayerName;
        _hostPort.SetValueNoSignal(s.HostPort);
        _mouseSens.SetValueNoSignal(Mathf.Round(s.MouseSensitivity * 100f)); // 0.34
        _mouseSensText.Text = Percent(s.MouseSensitivity);
        Select(_sprintMode, s.SprintToggle ? 1 : 0);
        RefreshBindings();
    }

    static void Select(Button[] buttons, int index)
    {
        for (int i = 0; i < buttons.Length; i++) buttons[i].SetPressedNoSignal(i == index);
    }

    static string Percent(float v) => $"{Mathf.RoundToInt(v * 100f)} %";

    void OnVolume(int index, float value)
    {
        float v = value / 100f;
        Volumes[index].Set(GameSettings.Current, v);
        _volumeText[index].Text = Percent(v);
        Commit();
    }

    static void Commit() => GameSettings.Current.Apply();

    // ---------------------------------------------------------------- key bindings

    /// <summary>
    /// Filters the key list by the search text: a key name shows the actions bound to it (and
    /// says if the key is free); other text matches action and group names. Empty = all rows.
    /// </summary>
    void ApplyKeySearch()
    {
        if (_keySearch == null) return;
        string q = _keySearch.Text.Trim();
        var s = GameSettings.Current;
        string code = q.Length > 0 ? InputSetup.CodeFromName(q) : null;
        var onKey = code == null ? new List<BindingRow>() : _bindings.Values.Where(r => s.BindingsFor(r.Action).Contains(code)).ToList();

        bool TextMatch(BindingRow r)
        {
            var info = InputSetup.Find(r.Action);
            string label = info?.Label ?? r.Action, group = info?.Group ?? "";
            if (q.Length > 1) return Contains(label, q) || Contains(group, q);
            // One letter: only word starts, so "E" does not list every action with an e.
            return WordStart(L.T(label), q) || WordStart(L.T(group), q);
        }

        int shown = 0;
        foreach (var g in _bindingGroups)
        {
            bool any = false;
            foreach (var r in g.Rows)
            {
                bool visible = q.Length == 0 || (onKey.Count > 0 ? onKey.Contains(r) : TextMatch(r));
                r.Row.Visible = visible;
                any |= visible;
                if (visible) shown++;
            }
            g.Caption.Visible = any;
            if (g.Spacer != null) g.Spacer.Visible = any;
        }
        shown += SearchFixed49(q, code); // 0.49

        if (q.Length == 0) _keySearchInfo.Text = "";
        else if (code != null)
        {
            string key = InputSetup.Describe(code);
            if (FixedKeys.UseOf(code) != null) _keySearchInfo.Text = $"Taste {key} ist fest vergeben.";
            else _keySearchInfo.Text = onKey.Count == 0
                ? $"Taste {key} ist frei." + (shown > 0 ? " Passende Aktionen:" : "")
                : $"Taste {key}: " + string.Join(", ", onKey.Select(r => InputSetup.LabelOf(r.Action)));
        }
        else _keySearchInfo.Text = shown == 0 ? "Nichts gefunden." : $"{shown} Treffer";
        _keySearchInfo.AddThemeColorOverride("font_color", code != null && onKey.Count == 0 && FixedKeys.UseOf(code) == null ? UiTheme.Positive : UiTheme.TextDim);
    }

    /// <summary>Test hook: types into the key search; returns the info text and the labels of the visible rows.</summary>
    internal (string Info, List<string> Visible) SearchKeys(string text)
    {
        _keySearch.Text = text;
        ApplyKeySearch();
        var visible = _bindings.Values.Where(r => r.Row.Visible).Select(r => InputSetup.LabelOf(r.Action)).ToList();
        return (_keySearchInfo.Text, visible);
    }

    /// <summary>Test hook: the row of an action in the key list, its name and its key buttons.</summary>
    internal (Control Row, Label Name, Button[] Keys) KeyRow(string action) =>
        _bindings.TryGetValue(action, out var r) ? (r.Row, r.Row.GetChild(0).GetChild<Label>(0), r.Slots) : default;

    static bool Contains(string text, string q) => L.T(text).Contains(q, StringComparison.CurrentCultureIgnoreCase);

    static bool WordStart(string text, string q) =>
        text.Split(new[] { ' ', '/', '-', '(' }, StringSplitOptions.RemoveEmptyEntries)
            .Any(w => w.StartsWith(q, StringComparison.CurrentCultureIgnoreCase));

    void RefreshBindings()
    {
        var s = GameSettings.Current;
        foreach (var row in _bindings.Values)
        {
            var codes = s.BindingsFor(row.Action);
            for (int slot = 0; slot < row.Slots.Length; slot++)
            {
                var b = row.Slots[slot];
                bool capturing = _capture is { } c && c.Action == row.Action && c.Slot == slot;
                foreach (var state in new[] { "normal", "hover", "pressed", "focus" }) b.RemoveThemeStyleboxOverride(state);
                b.RemoveThemeColorOverride("font_color");
                b.TooltipText = "";
                if (capturing)
                {
                    b.Text = CaptureText;
                    foreach (var state in new[] { "normal", "hover", "pressed" }) b.AddThemeStyleboxOverride(state, CaptureStyle);
                    b.AddThemeColorOverride("font_color", Colors.White);
                }
                else if (slot < codes.Count)
                {
                    b.Text = InputSetup.Describe(codes[slot]);
                    if (AlsoOn49(s, codes[slot], row.Action) is { Length: > 0 } also) // 0.49
                    {
                        b.AddThemeColorOverride("font_color", UiTheme.Warning);
                        b.TooltipText = $"Doppelt belegt: auch für {also}.";
                    }
                }
                else
                {
                    b.Text = slot == 0 && codes.Count == 0 ? "nicht belegt" : "—";
                    b.AddThemeColorOverride("font_color", slot == 0 && codes.Count == 0 ? UiTheme.Warning : UiTheme.TextDim.Darkened(0.2f));
                }
            }
            bool changed = !s.IsDefaultBinding(row.Action);
            row.Reset.Disabled = !changed;
            row.Reset.Modulate = changed ? Colors.White : new Color(1, 1, 1, 0);
            row.Reset.FocusMode = changed ? FocusModeEnum.All : FocusModeEnum.None;
            row.Reset.MouseFilter = changed ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
        }
        ApplyKeySearch();
    }

    void BeginCapture(string action, int slot)
    {
        _capture = (action, slot);
        RefreshBindings();
        ShowNote($"Neue Taste oder Maustaste für „{InputSetup.LabelOf(action)}“ drücken – Esc bricht ab.", UiTheme.Text, 0);
    }

    void CancelCapture(bool quiet = false)
    {
        if (_capture == null) return;
        _capture = null;
        RefreshBindings();
        if (!quiet) ShowNote("Belegung nicht geändert.", UiTheme.TextDim, 3);
    }

    /// <summary>Key capture runs before the GUI, so the pressed key or button reaches no other control.</summary>
    public override void _Input(InputEvent e)
    {
        if (!Visible) return;
        // A focused text field (name, key search, number fields) would swallow Esc: close here.
        if (_capture == null && e.IsActionPressed("ui_cancel") && GetViewport().GuiGetFocusOwner() is LineEdit field && IsAncestorOf(field))
        {
            GetViewport().SetInputAsHandled();
            Close();
            return;
        }
        if (_capture == null)
        {
            // Swallow the release of the key or button that was just captured.
            if (_swallowMouse != MouseButton.None && e is InputEventMouseButton { Pressed: false } up && up.ButtonIndex == _swallowMouse)
            {
                _swallowMouse = MouseButton.None;
                GetViewport().SetInputAsHandled();
            }
            else if (_swallowKey != Key.None && e is InputEventKey { Pressed: false } keyUp && (keyUp.PhysicalKeycode == _swallowKey || keyUp.Keycode == _swallowKey))
            {
                _swallowKey = Key.None;
                GetViewport().SetInputAsHandled();
            }
            return;
        }

        switch (e)
        {
            case InputEventKey k:
            {
                GetViewport().SetInputAsHandled();
                if (!k.Pressed || k.Echo) return;
                if (k.Keycode == Key.Escape || k.PhysicalKeycode == Key.Escape)
                {
                    _swallowKey = Key.Escape;
                    CancelCapture();
                    return;
                }
                string code = InputSetup.CodeOf(k);
                if (code == null) return;
                _swallowKey = k.PhysicalKeycode != Key.None ? k.PhysicalKeycode : k.Keycode;
                Assign(code);
                return;
            }
            case InputEventMouseButton mb when mb.ButtonIndex is not (MouseButton.WheelUp or MouseButton.WheelDown or MouseButton.WheelLeft or MouseButton.WheelRight):
            {
                GetViewport().SetInputAsHandled();
                if (!mb.Pressed) return;
                string code = InputSetup.CodeOf(mb);
                if (code == null) return;
                _swallowMouse = mb.ButtonIndex;
                Assign(code);
                return;
            }
        }
    }

    /// <summary>Puts the captured code into the capture slot; takes it away from any other action.</summary>
    void Assign(string code)
    {
        if (RefuseFixed49(code)) return; // 0.49
        var (action, slot) = _capture!.Value;
        _capture = null;
        var s = GameSettings.Current;
        string name = InputSetup.Describe(code);
        var mine = s.BindingsFor(action);
        var slots = new string[InputSetup.SlotsPerAction];
        for (int i = 0; i < slots.Length && i < mine.Count; i++) slots[i] = mine[i];
        if (slots[slot] == code)
        {
            RefreshBindings();
            ShowNote($"„{name}“ ist bereits so belegt.", UiTheme.TextDim, 3);
            return;
        }

        var notes = new List<string>();
        TakeFromOthers(code, action, notes);
        for (int i = 0; i < slots.Length; i++)
        {
            if (i != slot && slots[i] == code) slots[i] = null;
        }
        slots[slot] = code;
        s.SetBindings(action, slots.Where(c => c != null));
        s.Apply();
        RefreshBindings();
        if (notes.Count > 0) ShowNote(string.Join(" ", notes), UiTheme.Warning, 7);
        else ShowNote($"„{InputSetup.LabelOf(action)}“ liegt jetzt auf „{name}“.", UiTheme.TextDim, 4);
    }

    /// <summary>Removes a binding from every action except <paramref name="keep"/>, with a note for each.</summary>
    static void TakeFromOthers(string code, string keep, List<string> notes)
    {
        var s = GameSettings.Current;
        string name = InputSetup.Describe(code);
        foreach (var other in InputSetup.Actions)
        {
            if (other.Name == keep) continue;
            var list = s.BindingsFor(other.Name);
            if (!list.Remove(code)) continue;
            s.SetBindings(other.Name, list);
            notes.Add(list.Count == 0
                ? $"„{name}“ wurde von „{other.Label}“ hierher verschoben – „{other.Label}“ ist jetzt nicht belegt."
                : $"„{name}“ wurde von „{other.Label}“ hierher verschoben.");
        }
    }

    void ClearSlot(string action, int slot)
    {
        var s = GameSettings.Current;
        var list = s.BindingsFor(action);
        if (slot >= list.Count) return;
        string name = InputSetup.Describe(list[slot]);
        list.RemoveAt(slot);
        s.SetBindings(action, list);
        s.Apply();
        RefreshBindings();
        if (list.Count == 0) ShowNote($"„{name}“ entfernt – „{InputSetup.LabelOf(action)}“ ist jetzt nicht belegt.", UiTheme.Warning, 6);
        else ShowNote($"„{name}“ entfernt.", UiTheme.TextDim, 3);
    }

    void ResetRow(string action)
    {
        CancelCapture(quiet: true);
        var s = GameSettings.Current;
        var notes = new List<string>();
        foreach (var code in InputSetup.DefaultBindings(action)) TakeFromOthers(code, action, notes);
        s.ResetBindings(action);
        s.Apply();
        RefreshBindings();
        if (notes.Count > 0) ShowNote(string.Join(" ", notes), UiTheme.Warning, 7);
        else ShowNote($"„{InputSetup.LabelOf(action)}“ ist wieder auf Standard.", UiTheme.TextDim, 3);
    }

    // ---------------------------------------------------------------- note, hover, size

    void ShowNote(string text, Color color, double seconds)
    {
        _note.Text = text;
        _note.AddThemeColorOverride("font_color", color);
        _noteTime = seconds;
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        _toggles["fullscreen"].SetPressedNoSignal(GameSettings.Current.Fullscreen); // 0.49: may change by its key meanwhile
        if (_noteTime > 0)
        {
            _noteTime -= delta;
            if (_noteTime <= 0 && _capture == null) ShowNote(DefaultNote, UiTheme.TextDim, 0);
        }
        var mouse = GetGlobalMousePosition();
        foreach (var row in _hoverRows)
        {
            bool hover = row.IsVisibleInTree() && row.GetGlobalRect().HasPoint(mouse);
            row.AddThemeStyleboxOverride("panel", hover ? RowHoverStyle : RowStyle);
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized) FitHeight();
        else if (what == NotificationVisibilityChanged && !Visible) CancelCapture(quiet: true);
        else if (what == NotificationWMCloseRequest && Visible) GameSettings.Current.Save();
    }

    /// <summary>Content height follows the window (full height at 900 px, scrolling pages below).</summary>
    void FitHeight()
    {
        if (_content == null) return;
        float h = Mathf.Clamp(Size.Y - 360f, 240f, 540f);
        _content.CustomMinimumSize = new Vector2(0, h);
    }
}
