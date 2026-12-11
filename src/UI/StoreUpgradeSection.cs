using System.Linq;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox.UI;

/// <summary>
/// 0.36 (agent G): "Ausbau" of one store in the "Lager" page of the VillageWindow (town centre, Lager): its
/// "Lagerplatz" level (+30 % each; research unlocks the levels) and, for a Lager, its "Lade-/Entladezeit" level
/// (seconds per item a worker needs to hand in or take out; the town centre gets faster with each age). Starting one
/// reserves the materials in the stock (UpgradeBuildingCommand with Kind); carriers bring them, then workers build.
/// </summary>
public partial class StoreUpgradeSection : PanelContainer
{
    readonly Label _title, _detail;
    readonly ProgressBar _bar;
    readonly Button _capacity, _speed, _cancel;
    WorldSession _session;
    long _buildingId;
    double _update;

    public StoreUpgradeSection()
    {
        Name = "StoreUpgrade";
        Visible = false;
        MouseFilter = MouseFilterEnum.Pass;
        AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        var col = CraftingStyle.Quiet(UiTheme.VBox(5));
        AddChild(col);
        _title = CraftingStyle.Text("Ausbau dieses Lagers", 14, UiTheme.Text, bold: true);
        col.AddChild(_title);
        _detail = CraftingStyle.Text("", 12, UiTheme.TextDim);
        _detail.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _detail.CustomMinimumSize = new Vector2(250, 0);
        _detail.MouseFilter = MouseFilterEnum.Pass;
        col.AddChild(_detail);
        _bar = UiTheme.WorkBar(250, 8);
        _bar.Visible = false;
        col.AddChild(_bar);
        var row = CraftingStyle.Quiet(UiTheme.HBox(6));
        col.AddChild(row);
        _capacity = CraftingStyle.SmallButton("Lagerplatz", 0, 30, 13);
        _capacity.Name = "StoreCapacity";
        _capacity.Pressed += () => Start(StoreRules.KindCapacity);
        row.AddChild(_capacity);
        _speed = CraftingStyle.SmallButton("Schneller laden", 0, 30, 13);
        _speed.Name = "StoreSpeed";
        _speed.Pressed += () => Start(StoreRules.KindSpeed);
        row.AddChild(_speed);
        _cancel = CraftingStyle.SmallButton("Abbrechen", 0, 30, 13);
        _cancel.Pressed += () => Send(new UpgradeBuildingCommand(_buildingId, Cancel: true));
        row.AddChild(_cancel);
    }

    public string DetailText => _detail.Text;
    public Button CapacityButton => _capacity;
    public Button SpeedButton => _speed;
    /// <summary>Presses "Lagerplatz" (tests); false while it is disabled or hidden.</summary>
    public bool PressCapacity()
    {
        if (!Visible || !_capacity.Visible || _capacity.Disabled) return false;
        _capacity.EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }

    void Start(string kind)
    {
        Send(new UpgradeBuildingCommand(_buildingId, Kind: kind));
        UpgradeSection.RaiseRequested(_buildingId); // the hero works on it like on any upgrade
    }

    public void Show(Building b, WorldSession session)
    {
        _session = session;
        var def = BuildingDatabase.Get(b?.Def);
        Visible = b != null && b.Construction == null && StoreRules.IsStore(def);
        _buildingId = Visible ? b.Id : 0;
        if (!Visible) return;
        int team = VillageRules.TeamOf(b);
        int maxLevel = StoreRules.MaxLevelFor(session?.Tech?.Modifier(team, StoreRules.KeyLevels) ?? 0);
        bool tc = StoreRules.IsTownCentre(def);
        int age = TechRules.AgeIndex(session?.Tech?.Of(team));
        double secs = StoreRules.SecondsPerItem(b, def, age);
        int cap = StoreRules.CapacityLevel(b), spd = StoreRules.SpeedLevel(b);
        _title.Text = $"Ausbau – Lagerplatz {cap} / {StoreRules.MaxCapacityLevel}" + (tc ? "" : $" · Laden {spd} / {StoreRules.MaxSpeedLevel}");
        string line = $"Platz: +{StoreRules.PercentPerLevel * cap} % · Ein-/Auslagern: {secs:0.##} s je Stück"
            + (tc ? " (schneller mit jedem Zeitalter)" : "");
        _bar.Visible = _cancel.Visible = b.Upgrade != null;
        if (b.Upgrade != null)
        {
            string kind = b.UpgradeKind;
            string what = kind != null ? $"{StoreRules.KindName(kind)} → Stufe {StoreRules.LevelOf(b, kind) + 1}" : "Ausbau";
            float total = kind != null ? StoreRules.Seconds(kind, StoreRules.LevelOf(b, kind) + 1) : 1f;
            _bar.Value = System.Math.Clamp(b.Upgrade.Value / System.Math.Max(0.1f, total), 0, 1);
            string missing = UpgradeSupplyRules.MissingText(b);
            _detail.Text = line + $"\nWird ausgebaut: {what}"
                + (missing.Length > 0 ? $"\n{UpgradeSupplyRules.TextMissing}: {missing} (reserviert, Träger bringen es)" : $" – {(int)(_bar.Value * 100)} %");
            _detail.TooltipText = UpgradeSupplyRules.Tooltip;
            _capacity.Visible = _speed.Visible = false;
            return;
        }
        _detail.TooltipText = "";
        _detail.Text = line;
        Setup(_capacity, b, def, StoreRules.KindCapacity, maxLevel, $"Lagerplatz +{StoreRules.PercentPerLevel} %");
        _speed.Visible = !tc;
        if (!tc) Setup(_speed, b, def, StoreRules.KindSpeed, maxLevel, "Schneller laden");
    }

    void Setup(Button button, Building b, BuildingDef def, string kind, int maxLevel, string label)
    {
        button.Visible = true;
        int team = VillageRules.TeamOf(b);
        string problem = StoreRules.Problem(b, def, kind, maxLevel);
        int to = StoreRules.LevelOf(b, kind) + 1;
        var cost = StoreRules.Cost(kind, to, def);
        var village = _session?.Village;
        string missing = village == null ? "" : string.Join(", ", cost.Where(c => village.Count(team, c.Item) < c.Amount)
            .Select(c => $"{c.Amount - village.Count(team, c.Item)} {VillageRules.NameOf(c.Item)}"));
        button.Text = problem == UpgradeRules.TextMaxLevel ? $"{StoreRules.KindName(kind)}: max." : label;
        button.Disabled = problem != null || missing.Length > 0;
        string effect = kind == StoreRules.KindSpeed
            ? $"Stufe {to}: Arbeiter laden {StoreRules.SecondsPerItem(new Building { Def = b.Def, SpeedLevel = to }, def, 0):0.##} s je Stück statt {StoreRules.SecondsPerItem(b, def, 0):0.##} s."
            : $"Stufe {to}: dieses Lager fasst +{StoreRules.PercentPerLevel * to} % seiner Grundmenge.\nForschung schaltet die Stufen frei (jetzt bis Stufe {maxLevel}).";
        button.TooltipText = $"{StoreRules.KindName(kind)} ausbauen\n{effect}\nKosten aus dem Dorflager (werden reserviert): {UpgradeRules.CostText(cost)}"
            + $"\n{StoreRules.Seconds(kind, to):0} s Arbeit („Bauen“)."
            + (problem != null ? $"\n{problem}" : missing.Length > 0 ? $"\nEs fehlen: {missing}" : "");
    }

    public override void _Process(double delta)
    {
        if (!Visible || _session == null) return;
        _update -= delta;
        if (_update > 0) return;
        _update = 0.3;
        Show(_session.Buildings?.Get(_buildingId), _session);
    }

    void Send(GameCommand command)
    {
        if (_session?.Actions == null || _buildingId == 0) return;
        _session.Actions.Send(command);
        AudioManager.Play(Sfx.UiClick);
    }
}
