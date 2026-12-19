using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.45: "Wohnen" in the window of a house: places and residents, the needs of the larger houses with check marks and
/// what is missing, and the house bonus (HousingRules). Computed here from the session's stockpile and buildings, a few
/// times a second while the window is open.
/// </summary>
public partial class HousingSection : PanelContainer, IBuildingWindowSection
{
    const double RefreshSeconds = 0.5;
    const string Tip = "Wer nachts in diesem Haus schläft, arbeitet am nächsten Tag schneller.\nFehlt ein Bedürfnis, entfällt nur dieser Bonus.";
    static Color Met => UiTheme.Positive;

    readonly Label _places, _bonus;
    readonly VBoxContainer _needs;
    readonly List<Label> _rows = new();
    WorldSession _session;
    long _watched;
    double _timer;

    public static void Register() => BuildingWindowSections.Register(() => new HousingSection());

    /// <summary>The section shown last (tests).</summary>
    public static HousingSection Last { get; private set; }
    public long BuildingId => _watched;
    public string PlacesText => _places.Text;
    public string BonusText => _bonus.Text;
    /// <summary>The needs as lines ("✓ …" / "✗ …"; tests).</summary>
    public string NeedsText => string.Join("\n", _rows.Where(r => r.Visible).Select(r => r.Text));

    public HousingSection()
    {
        Name = "Housing";
        Visible = false;
        MouseFilter = MouseFilterEnum.Pass;
        TooltipText = Tip;
        AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        var col = CraftingStyle.Quiet(UiTheme.VBox(4));
        AddChild(col);
        col.AddChild(CraftingStyle.Text("Wohnen", 13, UiTheme.AccentHover, bold: true));
        _places = CraftingStyle.Text("", 15, UiTheme.Text, bold: true);
        col.AddChild(_places);
        _needs = CraftingStyle.Quiet(UiTheme.VBox(2));
        col.AddChild(_needs);
        _bonus = CraftingStyle.Text("", 14, UiTheme.Text);
        _bonus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _bonus.CustomMinimumSize = new Vector2(230, 0);
        col.AddChild(_bonus);
    }

    public override void _Process(double delta)
    {
        if (_watched == 0 || !IsVisibleInTree()) return;
        _timer -= delta;
        if (_timer > 0) return;
        _timer = RefreshSeconds;
        if (_session?.Buildings?.Get(_watched) is { } b) ShowFor(b, BuildingDatabase.Get(b.Def), _session);
    }

    public void ShowFor(Building b, BuildingDef def, WorldSession session)
    {
        _session = session;
        Visible = b != null && b.Construction == null && SleepRules.IsHouse(def);
        _watched = Visible ? b.Id : 0;
        if (!Visible) return;
        Last = this;
        int places = HousingRules.Places(b, def);
        int living = System.Math.Min(places, HousingRules.Residents(session?.Units?.All, b.Id, session?.Clock?.Day ?? 0));
        _places.Text = $"Bewohner {living} / {places} Plätze";
        var needs = HousingRules.Needs(b, def, session?.Buildings?.All, session?.Village);
        for (int i = _rows.Count; i < needs.Count; i++)
        {
            var row = CraftingStyle.Text("", 14, UiTheme.Text);
            _rows.Add(row);
            _needs.AddChild(row);
        }
        _needs.Visible = needs.Count > 0;
        for (int i = 0; i < _rows.Count; i++)
        {
            _rows[i].Visible = i < needs.Count;
            if (i >= needs.Count) continue;
            _rows[i].Text = (needs[i].Met ? "✓ " : "✗ ") + needs[i].Text;
            _rows[i].AddThemeColorOverride("font_color", needs[i].Met ? Met : UiTheme.Warning);
        }
        string missing = string.Join(", ", needs.Where(n => !n.Met).Select(n => n.Missing));
        _bonus.Text = missing.Length > 0 ? $"Kein Hausbonus – es fehlt: {missing}" : $"Hausbonus: {HousingRules.BonusPercent} Arbeit nach einer Nacht hier";
        _bonus.AddThemeColorOverride("font_color", missing.Length > 0 ? UiTheme.Warning : UiTheme.Text);
    }
}
