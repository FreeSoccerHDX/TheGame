using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.46 the part of the building window for the wonder (rules: Wonder46.cs): its sections with their state, the material of
/// the next one against the stockpile or what is still on the way, the time left with the builders at work, and the
/// buttons "Abschnitt beginnen", "Abbrechen" and, once it is finished, "Statistik ansehen" (WonderWindow).
/// </summary>
public partial class WonderSection : PanelContainer, IBuildingWindowSection
{
    readonly Label _title, _detail;
    readonly GridContainer _sections, _costs;
    readonly ProgressBar _bar;
    readonly Button _start, _cancel, _record;
    WorldSession _session;
    long _buildingId;

    public static void Register() => BuildingWindowSections.Register(() => new WonderSection());

    /// <summary>"Statistik ansehen" was pressed for a wonder (Main opens the window).</summary>
    public static event System.Action<long> RecordRequested;

    /// <summary>The section shown last (tests).</summary>
    public static WonderSection Last { get; private set; }
    public string TitleText => _title.Text;
    public string DetailText => _detail.Text;
    public string SectionsText => UiTables.PlainOf(_sections);
    public string CostsText => UiTables.PlainOf(_costs);
    public Button StartButton => _start;
    public Button RecordButton => _record;

    public WonderSection()
    {
        Name = "Wonder";
        Visible = false;
        MouseFilter = MouseFilterEnum.Pass;
        AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        var col = UiTheme.VBox(6);
        col.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(col);
        _title = CraftingStyle.Text("", 17, UiTheme.Text, bold: true);
        col.AddChild(_title);
        _sections = UiTables.Table(null, 14);
        _sections.Name = "Sections";
        col.AddChild(_sections);
        _detail = CraftingStyle.Text("", 13, UiTheme.TextDim);
        _detail.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _detail.CustomMinimumSize = new Vector2(300, 0);
        col.AddChild(_detail);
        _costs = UiTables.Table(null, 13);
        _costs.Name = "Costs";
        col.AddChild(_costs);
        _bar = UiTheme.WorkBar(300, 10);
        _bar.Visible = false;
        col.AddChild(_bar);
        var row = CraftingStyle.Quiet(UiTheme.HBox(8));
        col.AddChild(row);
        _start = CraftingStyle.SmallButton("", 0, 32, 15);
        _start.Pressed += () =>
        {
            _session?.Actions?.Send(new UpgradeBuildingCommand(_buildingId));
            UpgradeSection.RaiseRequested(_buildingId); // the hero helps
        };
        row.AddChild(_start);
        _cancel = CraftingStyle.SmallButton("Abbrechen", 0, 32, 14);
        _cancel.TooltipText = "Der Abschnitt wird nicht weitergebaut.\nDas ganze Material kommt ins Dorflager zurück.";
        _cancel.Pressed += () => _session?.Actions?.Send(new UpgradeBuildingCommand(_buildingId, Cancel: true));
        row.AddChild(_cancel);
        _record = CraftingStyle.SmallButton("Statistik ansehen", 0, 32, 15);
        _record.Pressed += () => RecordRequested?.Invoke(_buildingId);
        row.AddChild(_record);
    }

    /// <summary>The state of every section as table rows.</summary>
    public static List<TableRow> SectionRows(Building b, BuildingDef def)
    {
        int done = WonderRules.Done(b);
        return def.Wonder.Sections.Select((s, i) => new TableRow($"{i + 1}. {s.Name}",
            i < done ? "fertig"
            : i == done && b.Upgrade != null ? UpgradeSupplyRules.AnyMissing(b) ? "Material kommt" : $"im Bau, {(int)(UpgradeRules.Progress(b, def) * 100)} %"
            : "steht noch aus", i < done ? RowTone.Good : RowTone.Neutral)).ToList();
    }

    public void ShowFor(Building b, BuildingDef def, WorldSession session)
    {
        _session = session;
        Visible = b != null && WonderRules.Is(def) && b.Construction == null;
        _buildingId = Visible ? b.Id : 0;
        if (!Visible) return;
        Last = this;
        int done = WonderRules.Done(b), count = WonderRules.Count(def), team = VillageRules.TeamOf(b);
        bool own = team == VillageRules.LocalTeam, running = b.Upgrade != null, complete = WonderRules.Complete(b);
        _title.Text = complete ? "Wunder vollendet" : $"Wunder – {done} von {count} Abschnitten fertig";
        UiTables.Fill(_sections, SectionRows(b, def));
        _cancel.Visible = own && running;
        _record.Visible = b.Wonder?.Record != null;
        _start.Visible = own && !running && !complete;
        _bar.Visible = running;
        UiTables.Fill(_costs, null);
        _detail.Visible = true;
        TooltipText = "";
        string broken = DefenseRules.Wrecked(b) ? DefenseRules.TextWrecked + ". " : "";
        if (complete)
        {
            _detail.Text = broken + $"Bonus für den Clan: {WonderRules.BonusText(def)}.";
            return;
        }
        if (running)
        {
            _bar.Value = UpgradeRules.Progress(b, def);
            if (UpgradeSupplyRules.AnyMissing(b))
            {
                _detail.Text = broken.Trim();
                _detail.Visible = _detail.Text != "";
                TooltipText = "Das Material liegt im Lager bereit. Träger bringen es zur Baustelle, du kannst helfen.";
                UiTables.Fill(_costs, new[] { new TableRow("Fehlt an der Baustelle", "") }.Concat(b.UpgradeMissing.Where(kv => kv.Value > 0)
                    .Select(kv => new TableRow(VillageRules.NameOf(kv.Key), kv.Value.ToString("N0", GermanFormat.Culture)))));
                return;
            }
            TooltipText = "Arbeiter kommen über „Bauen“, oder du baust selbst.";
            int builders = Builders(b);
            double? left = WonderRules.SecondsLeft(b, def, builders, session?.Tech?.Modifier(team, TechRules.KeyBuild) ?? 0);
            _detail.Text = broken + (left is { } s ? $"{(builders == 1 ? "1 Arbeiter baut" : $"{builders} Arbeiter bauen")}: {WonderRules.TimeText(s)}" : "Niemand baut gerade")
                + ((b.Wonder?.RaidCalled ?? 0) <= done ? "\n" + WonderRules.TextRaidHint : ""); // 0.49
            return;
        }
        var cost = WonderRules.Cost(def, done + 1);
        var village = session?.Village;
        var purse = PaySource.Of(village, team, session?.Inventory, b);
        string missing = village == null ? "" : PayRules.Missing(cost, purse) ?? "";
        _detail.Text = broken.Trim(); // 0.54: what is missing stands red in the table
        _detail.Visible = _detail.Text != "";
        UiTables.Fill(_costs, new[] { new TableRow("Material", "") }.Concat(TableRules.CostRows(cost, village == null ? null : purse.Have)));
        _start.Text = $"„{WonderRules.NameOf(def, done + 1)}“ beginnen";
        _start.Disabled = missing.Length > 0 || broken.Length > 0;
        _start.TooltipText = $"Arbeitszeit: {WonderRules.Seconds(def, done + 1) / 60:0} Arbeiterminuten. Je mehr Arbeiter bauen, desto schneller geht es.\n{WonderRules.TextRaidHint}";
    }

    /// <summary>Workers of the clan building at it now.</summary>
    int Builders(Building b)
    {
        var f = b.GetFootprint();
        return _session?.Units?.All.Count(u => u.Order == UnitOrder.Build && u.Target == b.Id && f.DistanceTo(u.X, u.Z) <= UnitRules.BuildingReach + 1) ?? 0;
    }
}

/// <summary>
/// 0.46 the closing window of a finished wonder: what the clan's village was on that day. Opens by itself after the
/// celebration begins and from the wonder's window; the game goes on behind it (only the panel itself takes the mouse).
/// </summary>
public partial class WonderWindow : Control, INeedsMouse
{
    readonly PanelContainer _panel;
    readonly Label _title, _text;
    readonly GridContainer _rows;

    public bool IsOpen => Visible;
    public string TitleText => _title.Text;
    public string RowsText => UiTables.PlainOf(_rows);
    public Rect2 PanelRect => IsOpen ? _panel.GetGlobalRect() : new Rect2();

    public static WonderWindow Find(Control hud) => hud?.GetNodeOrNull<WonderWindow>("WonderRecord");

    public static WonderWindow Ensure(Control hud)
    {
        var w = Find(hud);
        if (w == null) hud.AddChild(w = new WonderWindow { Name = "WonderRecord", Visible = false });
        return w;
    }

    public WonderWindow()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, new Color(0.82f, 0.64f, 0.28f, 0.7f), 2, 0, 0), 18, 0.45f));
        _panel.AnchorLeft = _panel.AnchorRight = 0.5f;
        _panel.AnchorTop = _panel.AnchorBottom = 0.5f;
        _panel.GrowHorizontal = _panel.GrowVertical = GrowDirection.Both;
        AddChild(_panel);
        var margin = CraftingStyle.Quiet(UiTheme.Margin(26, 20, 26, 20));
        _panel.AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(12));
        margin.AddChild(col);
        _title = CraftingStyle.Text("", 26, UiTheme.Text, bold: true);
        _title.HorizontalAlignment = HorizontalAlignment.Center;
        col.AddChild(_title);
        _text = CraftingStyle.Text("", 15, UiTheme.TextDim);
        _text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _text.CustomMinimumSize = new Vector2(400, 0);
        _text.HorizontalAlignment = HorizontalAlignment.Center;
        col.AddChild(_text);
        _rows = UiTables.Table(null, 17, 240);
        _rows.Name = "Rows";
        _rows.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        col.AddChild(_rows);
        var on = UiTheme.Button("Weiterspielen", 190, 40, 17);
        on.FocusMode = FocusModeEnum.None;
        on.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        on.Pressed += Close;
        col.AddChild(on);
    }

    public void Open(Building b)
    {
        var def = BuildingDatabase.Get(b?.Def);
        if (b?.Wonder?.Record is not { } r || def == null) return;
        _title.Text = WonderRules.TextComplete(def);
        _text.Text = $"Dein Clan hat das große Ziel erreicht. Dauerhafter Bonus: {WonderRules.BonusText(def)}.\n{WonderRules.TextUnlocked}"; // 0.49
        UiTables.Fill(_rows, WonderRules.Rows(r));
        MoveToFront();
        Visible = true;
    }

    public void Close() => Visible = false;
}
