using System;
using System.Linq;
using Godot;

namespace ModularSandbox.UI;

/// <param name="Needs">Hunger and thirst on (0.11 world setting; the dialog's default is off).</param>
/// <param name="Enemies">0.14 world option "Gegner" as an EnemyModes key ("off", "peaceful", "normal", "strong").</param>
/// <param name="Mods">0.18: the mods of the new world (null = the default profile).</param>
public sealed record NewWorldRequest(string Name, string SeedText, int Width, int Height, bool Needs = false, string Enemies = "normal", ModularSandbox.Game.ModSelection Mods = null);

/// <summary>Create-world form: name, seed, size presets or separate width/height (K36).</summary>
public partial class NewWorldDialog : Control
{
    public event Action<NewWorldRequest> CreateRequested;
    public event Action BackRequested;
    /// <summary>0.18: button "Mods wählen …" (Main opens the mod manager for the new world).</summary>
    public event Action ModsRequested;
    /// <summary>0.18: the mods chosen for the new world (null = the default profile).</summary>
    public ModularSandbox.Game.ModSelection Mods { get; private set; }

    // Sizes from concept chapter 3 (cells, 1 cell = 1 m).
    static readonly (string Label, int W, int H)[] Presets =
    {
        ("Klein – 10.000 × 10.000", 10000, 10000),
        ("Mittel – 25.000 × 25.000", 25000, 25000),
        ("Groß – 50.000 × 50.000", 50000, 50000),
        ("Riesig – 100.000 × 100.000", 100000, 100000),
        ("Benutzerdefiniert", 0, 0),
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
    readonly Label _mods; // 0.18

    public NewWorldDialog()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        var box = UiTheme.CenteredPanel(this, 640);

        box.AddChild(UiTheme.Label("Neue Welt", 30, UiTheme.Text, bold: true));
        box.AddChild(UiTheme.Label("Seed und Abmessungen legen die Welt fest und sind danach nicht mehr änderbar.", 15, UiTheme.TextDim));
        box.AddChild(UiTheme.Spacer(4));

        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 18);
        grid.AddThemeConstantOverride("v_separation", 12);
        box.AddChild(grid);

        _name = new LineEdit { PlaceholderText = "Name der Welt", MaxLength = 40, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _name.TextSubmitted += _ => Submit();
        AddRow(grid, "Name", _name);

        var seedRow = UiTheme.HBox(8);
        seedRow.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _seed = new LineEdit { PlaceholderText = "leer = zufällig", MaxLength = 32, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        seedRow.AddChild(_seed);
        var dice = UiTheme.Button("Zufall", 110, 40, 16);
        dice.Pressed += () => _seed.Text = RandomSeed();
        seedRow.AddChild(dice);
        AddRow(grid, "Seed", seedRow);

        _size = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _size.AddThemeFontSizeOverride("font_size", 17);
        foreach (var p in Presets) _size.AddItem(p.Label);
        _size.ItemSelected += i => ApplyPreset((int)i);
        AddRow(grid, "Größe", _size);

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
        AddRow(grid, "Bedürfnisse", _needs);

        // 0.14: enemies (wolves, bandit camps); default Normal.
        _enemies = new OptionButton { Name = "Enemies", SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
        _enemies.AddThemeFontSizeOverride("font_size", 17);
        foreach (var m in ModularSandbox.Game.EnemyModes.All) _enemies.AddItem(ModularSandbox.Game.EnemyModes.Label(m));
        _enemies.Select((int)ModularSandbox.Game.EnemyMode.Normal);
        _enemies.TooltipText = "Aus: keine Gegner · Friedlich: nur scheue Wölfe · Normal: Wolfsrudel und ein Banditenlager · Stark: mehr und stärkere Gegner";
        AddRow(grid, "Gegner", _enemies);

        // 0.18: the mods of the world (mod manager).
        var modsRow = UiTheme.HBox(10);
        modsRow.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _mods = UiTheme.Label("", 16, UiTheme.Text);
        _mods.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _mods.ClipText = true;
        _mods.VerticalAlignment = VerticalAlignment.Center;
        modsRow.AddChild(_mods);
        var chooseMods = UiTheme.Button("Mods wählen …", 170, 40, 16);
        chooseMods.Name = "ChooseMods";
        chooseMods.FocusMode = FocusModeEnum.None;
        chooseMods.Pressed += () => ModsRequested?.Invoke();
        modsRow.AddChild(chooseMods);
        AddRow(grid, "Mods", modsRow);

        _info = UiTheme.Label("", 14, UiTheme.TextDim);
        _info.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(_info);

        _error = UiTheme.Label("", 15, UiTheme.Danger);
        _error.Visible = false;
        box.AddChild(_error);

        box.AddChild(UiTheme.Spacer(6));
        var buttons = UiTheme.HBox(12);
        buttons.Alignment = BoxContainer.AlignmentMode.End;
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

    static void AddRow(GridContainer grid, string label, Control field)
    {
        var l = UiTheme.Label(label, 17, UiTheme.TextDim);
        l.CustomMinimumSize = new Vector2(140, 0);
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
        _size.Select(DefaultPreset);
        ApplyPreset(DefaultPreset);
        _needs.ButtonPressed = false;
        _enemies.Select((int)ModularSandbox.Game.EnemyMode.Normal);
        SetMods(null);
        _error.Visible = false;
        Visible = true;
        _name.GrabFocus();
        _name.SelectAll();
    }

    /// <summary>Used by the automated test run (<paramref name="needs"/>: hunger and thirst, on for the tour's vitals checks).</summary>
    public void Fill(string name, string seed, int preset, bool needs = true)
    {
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
        if (seed.Length == 0) seed = RandomSeed();
        CreateRequested?.Invoke(new NewWorldRequest(name, seed, (int)_width.Value, (int)_height.Value, _needs.ButtonPressed,
            ModularSandbox.Game.EnemyModes.Key(ModularSandbox.Game.EnemyModes.All[Math.Max(0, _enemies.Selected)]), Mods?.Clone()));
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
        double w = _width.Value, h = _height.Value;
        double chunks = Math.Ceiling(w / 32) * Math.Ceiling(h / 32);
        _info.Text = $"{UiTheme.Number(w / 1000.0 * h / 1000.0)} km² · {UiTheme.Number(chunks)} mögliche Chunks (32 × 32) · " +
                     "Koordinaten zentriert um 0 · am Rand liegt Ozean · Chunks entstehen erst beim Erkunden.";
    }

    /// <summary>0.18: the mods for the new world (null = default profile); updates the summary line.</summary>
    public void SetMods(ModularSandbox.Game.ModSelection selection)
    {
        Mods = selection;
        var r = ModularSandbox.Core.ModLoader.Preview(selection ?? ModularSandbox.Core.ModLoader.Profile);
        int errors = r.Entries.Count(e => e.Status == ModularSandbox.Game.ModStatus.Error && e.Enabled);
        string list = r.Active.Count == 0 ? "keine" : string.Join(", ", r.Active.Select(m => $"{m.Manifest.Name} {m.Manifest.Version}"));
        _mods.Text = $"{(selection == null ? "Standard" : "Eigene Auswahl")} · {r.Active.Count} aktiv{(errors > 0 ? $" · {errors} mit Fehlern" : "")}";
        _mods.TooltipText = $"Aktiv: {list}\nLadereihenfolge: {r.OrderText}";
    }

    /// <summary>The mods line and its tooltip (tests).</summary>
    public string ModsText => _mods.Text + " | " + _mods.TooltipText;

    static string RandomSeed() => ((int)(GD.Randi() & 0x7FFFFFFF)).ToString();
}
