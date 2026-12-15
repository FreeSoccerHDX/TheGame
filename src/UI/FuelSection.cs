using System.Collections.Generic;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.39: the part of the Schmelze's, the Köhlerei's and (0.40) the Dampfmaschine's window with the fuel order (up/down,
/// on/off per fuel; not the Köhlerei) and "Mindestbestand Holz". Sends BuildingSettingsCommand and shows the mirrored building, so every client
/// sees the same; the server refuses players without rights.
/// </summary>
public partial class FuelSection : PanelContainer, IBuildingWindowSection
{
    const string ReserveTip = "So viel Holz bleibt immer im Dorflager liegen, zum Beispiel zum Bauen.\nTräger und Arbeiter holen für dieses Gebäude nur Holz, das darüber liegt.";
    /// <summary>0.42: the same for the Sägewerk.</summary>
    const string SawReserveTip = "Bei so wenig Holz im Dorflager sägt das Sägewerk keine Bretter mehr.\nDas Holz bleibt zum Bauen liegen.";

    readonly VBoxContainer _fuelBox;
    readonly List<(Label Text, Button Up, Button Down, Button Toggle)> _rows = new();
    readonly Label _reserve, _title;
    readonly Button _less, _more;
    List<string> _order = new();
    WorldSession _session;
    long _buildingId;

    public static void Register() => BuildingWindowSections.Register(() => new FuelSection());

    /// <summary>The section shown last (tests).</summary>
    public static FuelSection Last { get; private set; }
    public long BuildingId => _buildingId;
    /// <summary>The fuels from top to bottom as shown (tests).</summary>
    public IReadOnlyList<string> ShownOrder => _order;
    public bool FuelsShown => Visible && _fuelBox.Visible;
    public string ReserveText => _reserve.Text;
    /// <summary>Buttons of a fuel (tests).</summary>
    public (Button Up, Button Down, Button Toggle) ButtonsOf(string fuel) =>
        _order.IndexOf(fuel) is var i and >= 0 ? (_rows[i].Up, _rows[i].Down, _rows[i].Toggle) : default;
    public Button LessButton => _less;
    public Button MoreButton => _more;

    public FuelSection()
    {
        Name = "Fuel";
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        var col = CraftingStyle.Quiet(UiTheme.VBox(4));
        AddChild(col);
        _fuelBox = CraftingStyle.Quiet(UiTheme.VBox(3));
        col.AddChild(_fuelBox);
        var title = _title = CraftingStyle.Text("Brennstoff (von oben nach unten)", 13, UiTheme.AccentHover, bold: true);
        title.MouseFilter = MouseFilterEnum.Pass;
        _fuelBox.AddChild(title);
        for (int i = 0; i < SmeltRules.Fuels.Count; i++)
        {
            int at = i;
            var row = CraftingStyle.Quiet(UiTheme.HBox(4));
            _fuelBox.AddChild(row);
            var up = CraftingStyle.SmallButton("▲", 30, 26, 12);
            up.Name = $"Up{i}";
            up.TooltipText = "Früher verfeuern";
            up.Pressed += () => Move(at, -1);
            row.AddChild(up);
            var down = CraftingStyle.SmallButton("▼", 30, 26, 12);
            down.Name = $"Down{i}";
            down.TooltipText = "Später verfeuern";
            down.Pressed += () => Move(at, 1);
            row.AddChild(down);
            var text = CraftingStyle.Text("", 14, UiTheme.Text);
            text.MouseFilter = MouseFilterEnum.Pass;
            text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            text.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(text);
            var toggle = CraftingStyle.SmallButton("An", 52, 26, 13);
            toggle.Name = $"Toggle{i}";
            toggle.Pressed += () =>
            {
                if (at < _order.Count) Send(new BuildingSettingsCommand(_buildingId, Toggle: _order[at], Off: BuildingToggleRules.Enabled(Current, _order[at])));
            };
            row.AddChild(toggle);
            _rows.Add((text, up, down, toggle));
        }
        var reserveRow = CraftingStyle.Quiet(UiTheme.HBox(4));
        col.AddChild(reserveRow);
        _reserve = CraftingStyle.Text("", 14, UiTheme.Text);
        _reserve.MouseFilter = MouseFilterEnum.Pass;
        _reserve.TooltipText = ReserveTip;
        _reserve.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _reserve.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        reserveRow.AddChild(_reserve);
        _less = CraftingStyle.SmallButton("−", 30, 26, 15);
        _less.Name = "ReserveLess";
        _more = CraftingStyle.SmallButton("+", 30, 26, 15);
        _more.Name = "ReserveMore";
        _less.TooltipText = _more.TooltipText = ReserveTip;
        _less.Pressed += () => SetReserve(-SmeltRules.ReserveStep);
        _more.Pressed += () => SetReserve(SmeltRules.ReserveStep);
        reserveRow.AddChild(_less);
        reserveRow.AddChild(_more);
    }

    Building Current => _session?.Buildings?.Get(_buildingId);

    public void ShowFor(Building b, BuildingDef def, WorldSession session)
    {
        _session = session;
        Visible = b != null && b.Construction == null && SmeltRules.KeepsWood(def?.Id); // 0.42: also the Sägewerk
        if (!Visible)
        {
            _buildingId = 0;
            return;
        }
        Last = this;
        _buildingId = b.Id;
        int team = VillageRules.TeamOf(b);
        int Stock(string item) => session?.Village?.Count(team, item) ?? 0;
        _fuelBox.Visible = SmeltRules.HasFuelOrder(def.Id);
        _title.TooltipText = $"Die {def.Name} verfeuert den obersten erlaubten Brennstoff, den es gibt.\nIst er aufgebraucht, nimmt sie den nächsten.";
        _order = SmeltRules.OrderOf(b);
        for (int i = 0; i < _rows.Count && i < _order.Count; i++)
        {
            string item = _order[i];
            var (text, up, down, toggle) = _rows[i];
            bool on = BuildingToggleRules.Enabled(b, item);
            text.Text = $"{i + 1}. {ItemDatabase.NameOf(item)} ({SmeltRules.BurnSeconds(b, item):0.#} s) · Lager {Stock(item)}";
            text.TooltipText = toggle.TooltipText = SmeltRules.FuelTooltip(b, item);
            text.Modulate = on ? Colors.White : new Color(1, 1, 1, 0.5f);
            up.Disabled = i == 0;
            down.Disabled = i == _order.Count - 1;
            toggle.Text = on ? "An" : "Aus";
            toggle.Modulate = on ? Colors.White : new Color(1, 1, 1, 0.6f);
        }
        _reserve.TooltipText = _less.TooltipText = _more.TooltipText = def.Id == SawmillRules.Sawmill ? SawReserveTip : ReserveTip;
        int reserve = SmeltRules.ReserveOf(b);
        _reserve.Text = $"Mindestbestand Holz: {reserve} (Lager {Stock(SmeltRules.Wood)})";
        _less.Disabled = reserve <= 0;
        _more.Disabled = reserve >= SmeltRules.MaxReserve;
    }

    void Move(int at, int steps)
    {
        if (at < _order.Count) Send(new BuildingSettingsCommand(_buildingId, Fuel: _order[at], FuelMove: steps));
    }

    void SetReserve(int change)
    {
        if (Current is { } b) Send(new BuildingSettingsCommand(_buildingId, WoodReserve: Mathf.Clamp(SmeltRules.ReserveOf(b) + change, 0, SmeltRules.MaxReserve)));
    }

    void Send(GameCommand command)
    {
        if (_session?.Actions == null || _buildingId == 0) return;
        _session.Actions.Send(command);
        AudioManager.Play(Sfx.UiClick);
    }
}
