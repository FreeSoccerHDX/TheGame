using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.15 building upgrades: the "Ausbau" part of a building window. Shows "Ausbau – Stufe 1 / 3", what the next
/// level brings (a table: "Arbeiter 1 → 2"), its raw materials from the village stockpile and the button
/// "Ausbauen" (UpgradeBuildingCommand); while an upgrade runs a progress bar and "Abbrechen" (refund). Hidden for
/// buildings that cannot be upgraded. Hosted by the StorageWindow (workplaces with a storage) and by the small
/// <see cref="UpgradeWindow"/> (mine, well: no storage). Reads everything from the session (same for everybody).
/// </summary>
public partial class UpgradeSection : PanelContainer
{
    readonly Label _title;
    readonly Label _detail;
    readonly GridContainer _effects, _costs; // 0.36: what the next level brings and costs, as tables
    string _detailPlain = "";
    readonly ProgressBar _bar;
    readonly Button _upgrade;
    readonly Button _cancel;
    WorldSession _session;
    long _buildingId;
    double _update;

    public UpgradeSection()
    {
        Name = "Upgrade";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        var col = UiTheme.VBox(6);
        col.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(col);
        _title = CraftingStyle.Text("", 17, UiTheme.Text, bold: true);
        col.AddChild(_title);
        _detail = CraftingStyle.Text("", 13, UiTheme.TextDim);
        _detail.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _detail.CustomMinimumSize = new Vector2(230, 0);
        col.AddChild(_detail);
        _effects = UiTables.Table(null, 13);
        _effects.Name = "Effects";
        col.AddChild(_effects);
        _costs = UiTables.Table(null, 13);
        _costs.Name = "Costs";
        col.AddChild(_costs);
        _bar = UiTheme.WorkBar(230, 10);
        _bar.Visible = false;
        col.AddChild(_bar);
        var row = CraftingStyle.Quiet(UiTheme.HBox(8));
        col.AddChild(row);
        _upgrade = CraftingStyle.SmallButton("Ausbauen", 0, 32, 15);
        _upgrade.Pressed += () =>
        {
            Send(new UpgradeBuildingCommand(_buildingId));
            UpgradeRequested?.Invoke(_buildingId); // 0.34: the hero starts working on it (Main, MainConstruction.cs)
        };
        row.AddChild(_upgrade);
        _cancel = CraftingStyle.SmallButton("Abbrechen", 0, 32, 14);
        _cancel.Pressed += () => Send(new UpgradeBuildingCommand(_buildingId, Cancel: true));
        row.AddChild(_cancel);
        _fold = new SectionFold(col, "upgrade"); // 0.49
    }

    readonly SectionFold _fold;
    /// <summary>0.49: the details fold away; at the highest level only the heading is left (tests).</summary>
    public SectionFold Fold => _fold;

    /// <summary>0.34: "Ausbauen" was pressed for a building (any window): Main lets the hero work on the upgrade.</summary>
    public static event System.Action<long> UpgradeRequested;

    /// <summary>0.36: other windows (store upgrades) start an upgrade the hero should work on.</summary>
    public static void RaiseRequested(long buildingId) => UpgradeRequested?.Invoke(buildingId);

    /// <summary>Text of the title line (tests).</summary>
    public string TitleText => _title.Text;
    /// <summary>Text of the detail lines (tests).</summary>
    public string DetailText => _detailPlain;
    /// <summary>The table of what the next level brings, as lines (tests).</summary>
    public string EffectsText => UiTables.PlainOf(_effects);
    /// <summary>The "Ausbauen" button (tests).</summary>
    public Button UpgradeButton => _upgrade;

    /// <summary>Shows the upgrade state of a building (hidden for buildings that cannot be upgraded).</summary>
    public void Show(Building b, WorldSession session)
    {
        _session = session;
        var def = BuildingDatabase.Get(b?.Def);
        Visible = b != null && UpgradeRules.CanUpgrade(def) && b.Construction == null && !WonderRules.Is(def); // 0.46: WonderSection
        _buildingId = Visible ? b.Id : 0;
        if (!Visible) return;
        int level = UpgradeRules.Level(b);
        bool done = b.Upgrade == null && level >= UpgradeRules.MaxLevelOf(def);
        _title.Text = done ? $"Ausbau – höchste Stufe erreicht ({level} / {UpgradeRules.MaxLevelOf(def)})" : $"Ausbau – Stufe {level} / {UpgradeRules.MaxLevelOf(def)}";
        _title.AddThemeFontSizeOverride("font_size", done ? 13 : 17); // 0.49: one quiet line when there is nothing left to do
        _title.AddThemeColorOverride("font_color", done ? UiTheme.TextDim : UiTheme.Text);
        _title.MouseFilter = done ? MouseFilterEnum.Pass : MouseFilterEnum.Ignore;
        _fold.Slim = done;
        _bar.Visible = b.Upgrade != null;
        UiTables.Fill(_costs, null);
        UiTables.Fill(_effects, TableRules.UpgradeRows(b, def));
        _cancel.Visible = b.Upgrade != null;
        if (b.Upgrade != null && b.UpgradeKind != null) // 0.40: another line (Fokus) is being built: its own part shows it
        {
            _bar.Visible = _cancel.Visible = _upgrade.Visible = false;
            _detail.Text = _detailPlain = $"Erst wird „{UpgradeLines.StepText(b)}“ fertig gebaut.";
            return;
        }
        if (b.Upgrade != null)
        {
            double p = UpgradeRules.Progress(b, def);
            _bar.Value = p; // 0.31: the work bar runs 0..1
            string onWay = UpgradeSupplyRules.MissingText(b); // 0.36: reserved materials on the way
            _detail.Text = onWay.Length > 0
                ? $"Wird auf Stufe {level + 1} ausgebaut – {UpgradeSupplyRules.TextMissing}: {onWay}\nReserviert im Lager; Träger („Transport“) bringen es, oder du bringst es selbst mit."
                : $"Wird auf Stufe {level + 1} ausgebaut: {(int)(p * 100)} %\nArbeiter („Bauen“) oder du selbst bauen daran.";
            _detailPlain = _detail.Text;
            _detail.TooltipText = UpgradeSupplyRules.Tooltip;
            _upgrade.Visible = false;
            return;
        }
        if (level >= UpgradeRules.MaxLevelOf(def))
        {
            _detail.Text = _detailPlain = $"{UpgradeRules.TextMaxLevel}.\n" + (def.WorkerSlots > 0 && !GeneratorRules.UpgradesEfficiency(def) ? $"Arbeiter: {UpgradeRules.WorkerSlots(b, def)}" : GeneratorRules.UpgradesEfficiency(def) ? $"Leistung: {GeneratorRules.Output(b, def):0} kW" : "") // 0.32: generator
                + (ForestryRules.AreaMovable(def.Id) ? $"{(def.WorkerSlots > 0 ? " · " : "")}Arbeitsbereich bis {ForestryRules.MaxAreaRadius(b, def):0} m" : "") // 0.38
                + (def.StorageSlots > 0 ? $" · Lagerplätze: {UpgradeRules.StorageSlots(b, def)}" : "")
                + (HousingRules.HasLevels(def) ? $"Wohnplätze: {HousingRules.Places(b, def)}" : "") // 0.45
                + (PortalRules.IsPortal(def) ? $"Reichweite +{UpgradeRules.Tier(b) * PortalRules.RangePerLevel:0} m durch den Ausbau" : "") // 0.42
                + (DroneRules.IsPort(def) ? $"{DroneRules.Drones(b)} Drohnen · Reichweite {DroneRules.Range(b):0} m" : ""); // 0.46
            _title.TooltipText = _detailPlain;
            _upgrade.Visible = false;
            return;
        }
        var cost = UpgradeRules.Cost(def, level + 1);
        int team = VillageRules.TeamOf(b);
        var village = session?.Village;
        var purse = PaySource.Of(village, team, session?.Inventory, b); // 0.39: the building itself, stockpile, backpack
        string missing = village == null ? "" : PayRules.Missing(cost, purse) ?? "";
        _detail.TooltipText = "";
        _detailPlain = $"Stufe {level + 1} bringt:\nKosten ({PayRules.TextSources}): {UpgradeRules.CostText(cost)}"
            + (missing.Length > 0 ? $"\n{missing}" : "");
        _detail.Text = $"Stufe {level + 1} bringt:"; // 0.49: what is missing stands red in the cost table and, with its places, in the button's tooltip
        var costRows = TableRules.CostRows(cost, village == null ? null : purse.Have);
        UiTables.Fill(_costs, new[] { new TableRow("Kosten (Dorflager, dann Inventar)", "") }.Concat(costRows));
        _upgrade.Visible = true;
        _upgrade.Text = $"Auf Stufe {level + 1} ausbauen";
        string age = HousingRules.AgeProblem(def, level + 1, TechRules.AgeIndex(session?.Tech?.Of(team))); // 0.45
        if (age != null)
        {
            _detail.Text = $"{age}\n{_detail.Text}";
            _detailPlain = $"{age}\n{_detailPlain}";
        }
        _upgrade.Disabled = missing.Length > 0 || age != null;
        _upgrade.TooltipText = (age != null ? UiTables.Colored(age, RowTone.Bad) + "\n" : "") + (missing.Length > 0 ? UiTables.Colored(missing, RowTone.Bad) + "\n" : "") // 0.36: what is missing, in red; 0.39: and where it lies
            + "Material aus dem Lager wird reserviert, Träger bringen es zum Gebäude.\nWas du im Inventar hast, übergibst du sofort.\n" + $"Arbeiter bauen den Ausbau wie eine kleine Baustelle ({UpgradeRules.Seconds(def, level + 1):0} s Arbeit); das Gebäude arbeitet weiter."
            + (UpgradeRules.IronBars(def, level + 1) > 0 ? "\nEisenbarren: Minen an eisenhaltigen Hängen fördern Eisenerz,\nder Ofen schmilzt 2 Eisenerz zu 1 Eisenbarren. Dann ins Dorflager bringen." : ""); // 0.34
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

/// <summary>
/// 0.15: small window with only the <see cref="UpgradeSection"/> for upgradable buildings without a storage window
/// (mine, well): opened by the second click while the hero works there (MainHeroWork.cs). Closes with ×, when the
/// building is gone or the hero walks away. Child "Upgrade" of the HUD, created lazily by <see cref="OpenFor"/>.
/// </summary>
public partial class UpgradeWindow : Control, INeedsMouse
{
    readonly PanelContainer _panel;
    readonly Label _title;
    readonly UpgradeSection _section = new();
    WorldSession _session;
    double _rangeCheck;

    public long BuildingId { get; private set; }
    public bool IsOpen => Visible;
    public UpgradeSection Section => _section;
    /// <summary>0.34 "Gedankenlenkung" (set by Main): the window stays open however far the hero is.</summary>
    public System.Func<bool> NoReachLimit { get; set; }
    public Rect2 PanelRect => IsOpen ? _panel.GetGlobalRect() : new Rect2();

    public static UpgradeWindow OpenFor(Control hud, WorldSession session, long buildingId)
    {
        var w = Find(hud);
        if (w == null)
        {
            w = new UpgradeWindow { Name = "Upgrade", Visible = false };
            hud.AddChild(w);
        }
        w.Open(session, buildingId);
        return w;
    }

    public static UpgradeWindow Find(Control hud) => hud?.GetNodeOrNull<UpgradeWindow>("Upgrade");

    public UpgradeWindow()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, new Color(1, 1, 1, 0.08f), 1, 0, 0), 16, 0.4f));
        _panel.AnchorLeft = _panel.AnchorRight = 0.5f;
        _panel.AnchorTop = _panel.AnchorBottom = 0.5f;
        _panel.GrowHorizontal = _panel.GrowVertical = GrowDirection.Both;
        AddChild(_panel);
        var margin = CraftingStyle.Quiet(UiTheme.Margin(18, 12, 16, 16));
        _panel.AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(10));
        margin.AddChild(col);
        var header = CraftingStyle.Quiet(UiTheme.HBox(8));
        col.AddChild(header);
        _title = CraftingStyle.Text("", 22, UiTheme.Text, bold: true);
        _title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(_title);
        var close = UiTheme.Button("×", 34, 34, 22);
        close.FocusMode = FocusModeEnum.None;
        close.Pressed += Close;
        header.AddChild(close);
        col.AddChild(_section);
    }

    public void Open(WorldSession session, long buildingId)
    {
        _session = session;
        var b = session?.Buildings?.Get(buildingId);
        var def = BuildingDatabase.Get(b?.Def);
        if (b == null || !UpgradeRules.CanUpgrade(def)) return;
        BuildingId = buildingId;
        _title.Text = def.Name;
        _section.Show(b, session);
        Visible = true;
        _rangeCheck = 0.3;
    }

    public void Close()
    {
        Visible = false;
        BuildingId = 0;
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        _rangeCheck -= delta;
        if (_rangeCheck > 0) return;
        _rangeCheck = 0.3;
        var b = _session?.Buildings?.Get(BuildingId);
        if (b == null)
        {
            Close();
            return;
        }
        if (NoReachLimit?.Invoke() == true) return; // 0.34
        if (GetTree().GetFirstNodeInGroup(PlayerCharacter.LocalGroup) is PlayerCharacter p
            && b.GetFootprint().DistanceTo(p.WorldX, p.WorldZ) > GameAuthority.StationRange + 4.0) Close();
    }
}
