using System;
using System.Linq;
using Godot;

namespace Gnomeworks.UI;

/// <param name="Needs">Hunger and thirst on (0.11 world setting; the dialog's default is off).</param>
/// <param name="Enemies">0.14 world option "Gegner" as an EnemyModes key ("off", "peaceful", "normal", "strong").</param>
/// <param name="Mods">0.18: the mods of the new world (null = the default profile).</param>
/// <param name="Events">0.18 world option "Ereignisse" as an EventIntensities key ("off", "rare", "normal", "often").</param>
/// <param name="SeasonDays">0.19 world option "Jahreszeiten": game days per season.</param>
/// <param name="WorkerStart">World option "Arbeiter": the workers' level at the start (0..2, IntelligenceRules).</param>
/// <param name="LandBridges">World option "Landbrücken" of the types with several continents.</param>
/// <param name="MapType">World option "Kartentyp" as a MapTypes key.</param>
/// <param name="GameSpeed">0.44 world option "Spieltempo" (pause, 1×–3× alone).</param>
/// <param name="NightRest">0.44 world option "Feierabend" (workers sleep at night).</param>
/// <param name="OreDeposits">0.46 world option "Vorkommen" (how much ore the ground holds, DepositRules).</param>
/// <param name="PopulationLimit">0.45 world option "Bevölkerung" (most residents of a colony).</param>
/// <param name="AiVillages">0.47 world option "KI-Dörfer": how well and fast AI villages follow (AiVillageRules: 0 Leicht, 1 Mittel, 2 Schwer).</param>
/// <param name="WonderLegacy">0.49 world option "Erbe der Weltenuhr": a big start stock (open once a wonder was finished).</param>
public sealed record NewWorldRequest(string Name, string SeedText, int Width, int Height, bool Needs = false, string Enemies = "normal", Gnomeworks.Game.ModSelection Mods = null,
    string Events = "normal", int SeasonDays = Gnomeworks.Game.SeasonRules.DefaultSeasonDays, int WorkerStart = Gnomeworks.Game.IntelligenceRules.StartLevel,
    string MapType = "continent", bool LandBridges = true, bool GameSpeed = true, bool NightRest = true,
    int PopulationLimit = Gnomeworks.Game.PopulationRules.DefaultWorldLimit, int OreDeposits = Gnomeworks.Game.DepositRules.DefaultOption,
    int AiVillages = Gnomeworks.Game.AiVillageRules.DefaultDifficulty, bool WonderLegacy = false);

/// <summary>
/// Create-world form. 0.49: name, size and difficulty (map type and preview on the right); everything else – seed, exact size,
/// the single world options and mods – is behind "Erweitert" (NewWorldDialog49.cs).
/// </summary>
public partial class NewWorldDialog : Control
{
    public event Action<NewWorldRequest> CreateRequested;
    public event Action BackRequested;
    /// <summary>0.18: button "Mods wählen …" (Main opens the mod manager for the new world).</summary>
    public event Action ModsRequested;
    /// <summary>0.18: the mods chosen for the new world (null = the default profile).</summary>
    public Gnomeworks.Game.ModSelection Mods { get; private set; }

    // Sizes from concept chapter 3 (cells, 1 cell = 1 m).
    static readonly (string Label, int W, int H)[] Presets =
    {
        ("Klein – 10 × 10 km", 10000, 10000),
        ("Mittel – 25 × 25 km", 25000, 25000),
        ("Groß – 50 × 50 km", 50000, 50000),
        ("Riesig – 100 × 100 km", 100000, 100000),
        ("Eigene Größe", 0, 0),
    };
    const int DefaultPreset = 1;

    readonly LineEdit _name;
    readonly LineEdit _seed;
    readonly OptionButton _size;
    readonly SpinBox _width;
    readonly SpinBox _height;
    readonly Label _error;
    readonly Label _info;
    readonly CheckBox _needs;
    readonly OptionButton _enemies; // 0.14
    readonly OptionButton _seasons; // 0.19
    static readonly (int Days, string Label)[] SeasonLengths = { (2, "Kurz – 2 Tage je Jahreszeit"), (3, "Normal – 3 Tage je Jahreszeit"), (6, "Lang – 6 Tage je Jahreszeit") };
    readonly Label _mods; // 0.18
    readonly OptionButton _events; // 0.18
    readonly VBoxContainer _box;
    readonly BoundedScroll _settings; // 0.45: the rows on the left
    readonly MapTypeBox _map; // 0.40: map type with a live preview
    /// <summary>0.40: the seed used when the field stays empty, so the preview shows the world that will be created.</summary>
    string _emptySeed = RandomSeed();
    readonly OptionButton _workerStart; // start level of worker intelligence, item = level
    readonly Label _workerText;

    public NewWorldDialog()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        var box = _box = UiTheme.CenteredPanel(this, 980);

        box.AddChild(UiTheme.Label("Neue Welt", 30, UiTheme.Text, bold: true));

        var basic = FormGrid();
        var grid = _advancedGrid = FormGrid();
        var columns = UiTheme.HBox(28); // 0.40: settings left, map type and preview right
        // 0.45: only the settings scroll (when the window is lower than the dialog); the map type stays in view.
        _settings = UiDialogs.Scroll(FormColumn49(basic), 1f);
        columns.AddChild(_settings);
        _map = new MapTypeBox { Name = "MapTypeBox" };
        _map.Changed += UpdateInfo;
        columns.AddChild(_map);
        _settings.Beside = _map;
        box.AddChild(columns);

        _name = new LineEdit { PlaceholderText = "Name der Welt", MaxLength = 40, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _name.TextSubmitted += _ => Submit();
        AddRow(basic, "Name", _name);

        var seedRow = UiTheme.HBox(8);
        seedRow.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _seed = new LineEdit { PlaceholderText = "leer = zufällig", MaxLength = 32, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _seed.TextChanged += _ => UpdatePreview();
        seedRow.AddChild(_seed);
        var dice = UiTheme.Button("Zufall", 110, 40, 16);
        dice.Pressed += () =>
        {
            _seed.Text = RandomSeed();
            UpdatePreview();
        };
        seedRow.AddChild(dice);
        AddRow(grid, "Seed", seedRow);

        _size = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _size.AddThemeFontSizeOverride("font_size", 17);
        foreach (var p in Presets) _size.AddItem(p.Label);
        _size.ItemSelected += i =>
        {
            ApplyPreset((int)i);
            if (Presets[i].W == 0) Advanced = true; // the fields for the own size are there
        };
        AddRow(basic, "Größe", _size);
        AddRow(basic, "Schwierigkeit", DifficultyRow49());

        _width = SizeSpin();
        _height = SizeSpin();
        var dims = UiTheme.HBox(10);
        dims.AddChild(_width);
        dims.AddChild(UiTheme.Label("×", 18, UiTheme.TextDim));
        dims.AddChild(_height);
        AddRow(grid, "Breite × Höhe", dims);
        _width.ValueChanged += _ => UpdateInfo();
        _height.ValueChanged += _ => UpdateInfo();

        // 0.11: hunger and thirst are a setting of the world (off = the figure never needs food or water).
        _needs = new CheckBox { Name = "Needs", Text = "Hunger und Durst", ButtonPressed = false, FocusMode = FocusModeEnum.None };
        _needs.AddThemeFontSizeOverride("font_size", 17);
        _needs.TooltipText = "An: Die Figur muss essen und trinken. Aus: Sättigung und Wasser bleiben voll.";
        _needs.Toggled += _ => RefreshDifficulty49();
        AddRow(grid, "Bedürfnisse", _needs);
        AddRow(grid, "Spiel", GameRow44()); // 0.44: Spieltempo, Feierabend (NewWorldDialog44.cs)
        AddRow(grid, "Bevölkerung", PopulationRow45()); // 0.45 (NewWorldDialog45.cs)
        AddRow(grid, "Vorkommen", DepositRow46()); // 0.46 (NewWorldDialog46.cs)
        AddRow(grid, "KI-Dörfer", AiVillageRow47()); // 0.47 (NewWorldDialog47.cs)
        _ai47.ItemSelected += _ => RefreshDifficulty49();
        AddRow(grid, "Startlager", LegacyRow49()); // 0.49 (NewWorldDialogLegacy49.cs)

        // 0.14: enemies (wolves, bandit camps); default Normal.
        _enemies = new OptionButton { Name = "Enemies", SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
        _enemies.AddThemeFontSizeOverride("font_size", 17);
        foreach (var m in Gnomeworks.Game.EnemyModes.All) _enemies.AddItem(Gnomeworks.Game.EnemyModes.Label(m));
        _enemies.Select((int)Gnomeworks.Game.EnemyMode.Normal);
        _enemies.TooltipText = "Aus: keine Gegner · Friedlich: nur scheue Wölfe · Normal: Wolfsrudel und ein Banditenlager · Stark: mehr und stärkere Gegner";
        _enemies.ItemSelected += _ => RefreshDifficulty49();
        AddRow(grid, "Gegner", _enemies);

        // 0.19: length of the seasons (spring, summer, autumn, winter); default 3 world days each.
        _seasons = new OptionButton { Name = "Seasons", SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
        _seasons.AddThemeFontSizeOverride("font_size", 17);
        foreach (var (_, label) in SeasonLengths) _seasons.AddItem(label);
        _seasons.Select(1);
        _seasons.TooltipText = "Wie viele Spieltage Frühling, Sommer, Herbst und Winter dauern. Im Winter wachsen keine Felder.";
        AddRow(grid, "Jahreszeiten", _seasons);

        // 0.18: the mods of the world (mod manager).
        var modsRow = UiTheme.HBox(10);
        modsRow.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _mods = UiTheme.Label("", 16, UiTheme.Text);
        _mods.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        CraftingStyle.Ellipsis(_mods);
        _mods.VerticalAlignment = VerticalAlignment.Center;
        modsRow.AddChild(_mods);
        var chooseMods = UiTheme.Button("Mods wählen …", 170, 40, 16);
        chooseMods.Name = "ChooseMods";
        chooseMods.FocusMode = FocusModeEnum.None;
        chooseMods.Pressed += () => ModsRequested?.Invoke();
        modsRow.AddChild(chooseMods);
        AddRow(grid, "Mods", modsRow);
        // 0.18: how often random world events happen; default Normal.
        _events = new OptionButton { Name = "Events", SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
        _events.AddThemeFontSizeOverride("font_size", 17);
        foreach (var k in Gnomeworks.Game.EventIntensities.All) _events.AddItem(Gnomeworks.Game.EventIntensities.Label(k));
        _events.Select(Array.IndexOf(Gnomeworks.Game.EventIntensities.All, Gnomeworks.Game.EventIntensities.Normal));
        _events.TooltipText = "Wie oft zufällige Ereignisse geschehen · Aus: keine zufälligen Ereignisse (Folgen schon begonnener Ereignisketten laufen weiter)";
        AddRow(grid, "Ereignisse", _events);
        _workerStart = new OptionButton { Name = "WorkerStart", SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
        _workerStart.AddThemeFontSizeOverride("font_size", 17);
        for (int l = 0; l <= Gnomeworks.Game.IntelligenceRules.MaxStart; l++) _workerStart.AddItem(Gnomeworks.Game.IntelligenceRules.LevelText(l) + (l == Gnomeworks.Game.IntelligenceRules.StartLevel ? " (Standard)" : ""));
        _workerStart.TooltipText = string.Join("\n", Enumerable.Range(0, Gnomeworks.Game.IntelligenceRules.MaxStart + 1)
            .Select(l => $"{Gnomeworks.Game.IntelligenceRules.LevelText(l)}: {Gnomeworks.Game.IntelligenceRules.Description(l)}")) + "\nHöhere Stufen erforscht das Dorf im Dorfzentrum.";
        _workerText = UiTheme.Label("", 13, UiTheme.TextDim);
        _workerText.Name = "WorkerText";
        _workerText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _workerStart.ItemSelected += SelectWorkerStart;
        AddRow(grid, "Arbeiter", _workerStart);
        AddRow(grid, "", _workerText);
        SelectWorkerStart(Gnomeworks.Game.IntelligenceRules.StartLevel);
        RefreshDifficulty49();

        var buttons = UiTheme.HBox(12);
        buttons.Alignment = BoxContainer.AlignmentMode.End;
        // 0.40: the size of the world with the note and, in their place, an error stand left of the buttons: the dialog keeps its height (720 px screens).
        var notes = UiTheme.VBox(0);
        notes.Alignment = BoxContainer.AlignmentMode.Center;
        _info = UiTheme.Label("", 14, UiTheme.TextDim);
        notes.AddChild(_info);
        notes.AddChild(UiTheme.Label("Karte und Größe lassen sich später nicht mehr ändern.", 14, UiTheme.TextDim));
        _error = UiTheme.Label("", 15, UiTheme.Danger);
        _error.Visible = false;
        _error.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _error.VerticalAlignment = VerticalAlignment.Center;
        foreach (var c in new Control[] { notes, _error })
        {
            c.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            buttons.AddChild(c);
        }
        _error.VisibilityChanged += () => notes.Visible = !_error.Visible;
        var back = UiTheme.Button("Zurück", 150);
        back.Pressed += () => BackRequested?.Invoke();
        buttons.AddChild(back);
        var create = UiTheme.Button("Welt erstellen", 220);
        create.Pressed += Submit;
        buttons.AddChild(create);
        box.AddChild(buttons);
    }

    /// <summary>
    /// A focused text field swallows Esc (ui_cancel) before Main sees it; while the focus is in
    /// one of this dialog's fields (or the size spin boxes), Esc goes back here.
    /// </summary>
    public override void _Input(InputEvent e)
    {
        if (!Visible || !e.IsActionPressed("ui_cancel")) return;
        if (GetViewport().GuiGetFocusOwner() is LineEdit field && IsAncestorOf(field))
        {
            GetViewport().SetInputAsHandled();
            BackRequested?.Invoke();
        }
    }

    public override void _Notification(int what)
    {
        if (what != NotificationVisibilityChanged || _map == null || _workerStart == null) return;
        if (IsVisibleInTree()) UpdatePreview();
        else _map.Stop(); // 0.40: no drawing for a closed dialog
    }

    static void AddRow(GridContainer grid, string label, Control field)
    {
        var l = UiTheme.Label(label, 17, UiTheme.TextDim);
        l.CustomMinimumSize = new Vector2(140, 42);
        l.VerticalAlignment = VerticalAlignment.Center;
        l.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin; // beside the first line of a taller field
        grid.AddChild(l);
        grid.AddChild(field);
    }

    static SpinBox SizeSpin()
    {
        var s = new SpinBox
        {
            MinValue = 2048,
            MaxValue = 100000,
            Step = 1,
            Rounded = true,
            Suffix = "m",
            CustomMinimumSize = new Vector2(170, 0),
        };
        return s;
    }

    public void Open(string suggestedName)
    {
        _name.Text = suggestedName;
        _seed.Text = "";
        _emptySeed = RandomSeed(); // 0.40
        _map.Select(Gnomeworks.Game.MapType.Continent);
        _map.LandBridges = true;
        _size.Select(DefaultPreset);
        ApplyPreset(DefaultPreset);
        ResetGameRow44(); // 0.44
        ResetPopulationRow45(); // 0.45
        ResetLegacyRow49(); // 0.49
        OreDeposits46 = Gnomeworks.Game.DepositRules.DefaultOption; // 0.46
        _seasons.Select(1);
        SetMods(null);
        _events.Select(Array.IndexOf(Gnomeworks.Game.EventIntensities.All, Gnomeworks.Game.EventIntensities.Normal)); // 0.18
        ChooseDifficulty49(Gnomeworks.Game.WorldDifficulty.Default);
        Advanced = false;
        _error.Visible = false;
        _settings.ScrollVertical = 0; // 0.45: opens at the top
        Visible = true;
        _name.GrabFocus();
        _name.SelectAll();
    }

    void SelectWorkerStart(long level)
    {
        _workerStart.Select((int)level);
        _workerText.Text = Gnomeworks.Game.IntelligenceRules.Description((int)level);
        if (_difficulty != null) RefreshDifficulty49();
    }

    /// <summary>Used by the automated test run (<paramref name="needs"/>: hunger and thirst, on for the tour's vitals checks).</summary>
    public void Fill(string name, string seed, int preset, bool needs = true, Gnomeworks.Game.MapType map = Gnomeworks.Game.MapType.Continent, bool landBridges = true)
    {
        _map.Select(map);
        _map.LandBridges = landBridges;
        _needs.ButtonPressed = needs;
        _name.Text = name;
        _seed.Text = seed;
        _size.Select(preset);
        ApplyPreset(preset);
    }

    public void Submit()
    {
        string name = _name.Text.Trim();
        if (name.Length == 0)
        {
            _error.Text = "Bitte einen Namen eingeben.";
            _error.Visible = true;
            _name.GrabFocus();
            return;
        }
        string seed = _seed.Text.Trim();
        if (seed.Length == 0) seed = _emptySeed; // 0.40: the world of the preview
        int min = Gnomeworks.Game.MapTypes.MinSize(_map.Selected); // 0.40
        if (_width.Value < min || _height.Value < min)
        {
            _error.Text = $"„{Gnomeworks.Game.MapTypes.Label(_map.Selected)}“ braucht mindestens {UiTheme.Number(min)} × {UiTheme.Number(min)} m.";
            _error.Visible = true;
            return;
        }
        CreateRequested?.Invoke(new NewWorldRequest(name, seed, (int)_width.Value, (int)_height.Value, _needs.ButtonPressed,
            Gnomeworks.Game.EnemyModes.Key(Gnomeworks.Game.EnemyModes.All[Math.Max(0, _enemies.Selected)]), Mods?.Clone(),
            _events.Selected >= 0 && _events.Selected < Gnomeworks.Game.EventIntensities.All.Length
                ? Gnomeworks.Game.EventIntensities.All[_events.Selected] : Gnomeworks.Game.EventIntensities.Normal, // 0.18
            SeasonLengths[Math.Clamp(_seasons.Selected, 0, SeasonLengths.Length - 1)].Days, // 0.19
            Math.Max(0, _workerStart.Selected),
            Gnomeworks.Game.MapTypes.Key(_map.Selected), _map.LandBridges, _speed44.ButtonPressed, _nightRest44.ButtonPressed,
            PopulationLimit45, OreDeposits46, AiVillages47, WonderLegacy49));
    }

    void ApplyPreset(int index)
    {
        var p = Presets[index];
        bool custom = p.W == 0;
        _width.Editable = custom;
        _height.Editable = custom;
        if (!custom)
        {
            _width.SetValueNoSignal(p.W);
            _height.SetValueNoSignal(p.H);
        }
        UpdateInfo();
    }

    void UpdateInfo()
    {
        _error.Visible = false;
        double w = _width.Value, h = _height.Value;
        _info.Text = $"{UiTheme.Number(w / 1000.0 * h / 1000.0)} km² Land und Meer, am Rand liegt Ozean.";
        UpdatePreview();
    }

    /// <summary>0.40: the preview follows seed, size and map type.</summary>
    void UpdatePreview()
    {
        string seed = _seed.Text.Trim();
        _map.Show(Gnomeworks.Core.SaveSystem.SeedFromText(seed.Length == 0 ? _emptySeed : seed), (int)_width.Value, (int)_height.Value);
    }

    internal Rect2 PanelRect => _box.GetParent().GetParent<Control>().GetGlobalRect();
    internal string ErrorText => _error.Visible ? _error.Text : "";
    internal void SetSize(int width, int depth)
    {
        _width.Value = width;
        _height.Value = depth;
    }

    /// <summary>0.40 (tests): the map type column.</summary>
    internal MapTypeBox MapBox => _map;
    /// <summary>0.45 (tests): the scrolling rows on the left, and the last one.</summary>
    internal BoundedScroll Settings => _settings;
    internal Control LastRow => Advanced ? _workerText : _advancedToggle;

    /// <summary>0.18: the mods for the new world (null = default profile); updates the summary line.</summary>
    public void SetMods(Gnomeworks.Game.ModSelection selection)
    {
        Mods = selection;
        var r = Gnomeworks.Core.ModLoader.Preview(selection ?? Gnomeworks.Core.ModLoader.Profile);
        int errors = r.Entries.Count(e => e.Status == Gnomeworks.Game.ModStatus.Error && e.Enabled);
        string list = r.Active.Count == 0 ? "keine" : string.Join(", ", r.Active.Select(m => $"{m.Manifest.Name} {m.Manifest.Version}"));
        _mods.Text = $"{(selection == null ? "Standard" : "Eigene Auswahl")} · {r.Active.Count} aktiv{(errors > 0 ? $" · {errors} mit Fehlern" : "")}";
        _mods.TooltipText = $"Aktiv: {list}\nLadereihenfolge: {r.OrderText}";
    }

    /// <summary>The mods line and its tooltip (tests).</summary>
    public string ModsText => _mods.Text + " | " + _mods.TooltipText;

    static string RandomSeed() => ((int)(GD.Randi() & 0x7FFFFFFF)).ToString();
}
