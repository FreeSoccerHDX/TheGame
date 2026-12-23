using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

// 0.49: the short form of "Neue Welt" – the difficulty (Game/WorldDifficulty49.cs), "Andere Karte" and the part "Erweitert"
// with everything a first world does not need to know.
public partial class NewWorldDialog
{
    OptionButton _difficulty;
    Label _difficultyText;
    GridContainer _advancedGrid;
    Button _advancedToggle;

    static GridContainer FormGrid()
    {
        var grid = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 18);
        grid.AddThemeConstantOverride("v_separation", 8);
        return grid;
    }

    /// <summary>The scrolling column: the short form, the button "Erweitert" and the folded part below it.</summary>
    Control FormColumn49(GridContainer basic)
    {
        var column = UiTheme.VBox(12);
        column.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        column.AddChild(basic);
        var row = UiTheme.HBox(10);
        var other = UiTheme.Button("Andere Karte", 170, 40, 16);
        other.Name = "OtherMap";
        other.TooltipText = "Würfelt eine neue Karte. Rechts siehst du, wie die Welt wird.";
        other.Pressed += () =>
        {
            _seed.Text = "";
            _emptySeed = RandomSeed();
            UpdatePreview();
        };
        _advancedToggle = UiTheme.Button("", 170, 40, 16);
        _advancedToggle.Name = "Advanced";
        _advancedToggle.TooltipText = "Seed, genaue Größe, Gegner, Arbeiter, Jahreszeiten, Mods und mehr";
        _advancedToggle.Pressed += () => Advanced = !Advanced;
        row.AddChild(other);
        row.AddChild(_advancedToggle);
        column.AddChild(row);
        column.AddChild(_advancedGrid);
        Advanced = false;
        return column;
    }

    /// <summary>The part "Erweitert" is open.</summary>
    internal bool Advanced
    {
        get => _advancedGrid.Visible;
        set
        {
            _advancedGrid.Visible = value;
            _advancedToggle.Text = value ? "Weniger ▴" : "Erweitert ▾";
        }
    }

    Control DifficultyRow49()
    {
        var box = UiTheme.VBox(4);
        box.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _difficulty = new OptionButton { Name = "Difficulty", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _difficulty.AddThemeFontSizeOverride("font_size", 17);
        for (int i = 0; i < WorldDifficulty.All.Count; i++) _difficulty.AddItem(WorldDifficulty.LabelOf(i));
        _difficulty.ItemSelected += i => ChooseDifficulty49((int)i);
        box.AddChild(_difficulty);
        _difficultyText = UiTheme.Label("", 14, UiTheme.TextDim);
        _difficultyText.Name = "DifficultyText";
        _difficultyText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _difficultyText.VerticalAlignment = VerticalAlignment.Top;
        _difficultyText.CustomMinimumSize = new Vector2(0, 60); // three lines: the form keeps its size
        box.AddChild(_difficultyText);
        return box;
    }

    /// <summary>Sets the fields of a difficulty (the list, tests).</summary>
    internal void ChooseDifficulty49(int index)
    {
        if (index < 0 || index >= WorldDifficulty.All.Count) return;
        var d = WorldDifficulty.All[index];
        _enemies.Select(System.Array.IndexOf(EnemyModes.All, d.Enemies));
        AiVillages47 = d.AiVillages;
        _needs.ButtonPressed = d.Needs;
        SelectWorkerStart(d.WorkerStart);
        RefreshDifficulty49();
    }

    /// <summary>The list shows the difficulty the fields add up to; own values get their own entry.</summary>
    void RefreshDifficulty49()
    {
        if (_enemies == null || _workerStart == null) return; // still building the form
        int index = WorldDifficulty.Of(EnemyModes.All[Mathf.Max(0, _enemies.Selected)], AiVillages47, Mathf.Max(0, _workerStart.Selected), _needs.ButtonPressed);
        bool own = index == WorldDifficulty.Own;
        if (own && _difficulty.ItemCount == WorldDifficulty.All.Count) _difficulty.AddItem(WorldDifficulty.OwnLabel);
        else if (!own && _difficulty.ItemCount > WorldDifficulty.All.Count) _difficulty.RemoveItem(WorldDifficulty.Own);
        _difficulty.Select(index);
        _difficultyText.Text = WorldDifficulty.TextOf(index);
    }

    /// <summary>What the list says (tests).</summary>
    internal string DifficultyText49 => _difficulty.GetItemText(_difficulty.Selected);
}
