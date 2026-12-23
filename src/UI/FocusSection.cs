using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.40: "Fokus" in the window of a mine with ore under it: every level doubles the ore share of what is mined (FocusRules,
/// at most 90 %; the amount stays the same, so there is less stone). Shows the share now and after the next level before it
/// is bought, the cost and the button (UpgradeBuildingCommand with Kind "focus"), while it is built the bar and "Abbrechen".
/// </summary>
public partial class FocusSection : PanelContainer, IBuildingWindowSection
{
    const string Tip = "Die Bergleute suchen gezielt nach der Ader.\nJede Stufe verdoppelt den Anteil des Erzes, höchstens 90 %.\nDie Fördermenge bleibt gleich – es kommt entsprechend weniger Stein heraus.";

    readonly Label _title, _share, _detail;
    readonly GridContainer _costs;
    readonly ProgressBar _bar;
    readonly Button _start, _cancel;
    WorldSession _session;
    long _buildingId;

    public static void Register() => BuildingWindowSections.Register(() => new FocusSection());

    /// <summary>The section shown last (tests).</summary>
    public static FocusSection Last { get; private set; }
    public long BuildingId => _buildingId;
    public string ShareText => _share.Text;
    public string DetailText => _detail.Text;
    public Button StartButton => _start;

    public FocusSection()
    {
        Name = "Focus";
        Visible = false;
        MouseFilter = MouseFilterEnum.Pass;
        TooltipText = Tip;
        AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        var col = CraftingStyle.Quiet(UiTheme.VBox(5));
        AddChild(col);
        _title = CraftingStyle.Text("", 15, UiTheme.Text, bold: true);
        col.AddChild(_title);
        _share = CraftingStyle.Text("", 15, UiTheme.AccentHover, bold: true);
        col.AddChild(_share);
        _detail = CraftingStyle.Text("", 13, UiTheme.TextDim);
        _detail.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _detail.CustomMinimumSize = new Vector2(230, 0);
        col.AddChild(_detail);
        _costs = UiTables.Table(null, 13);
        col.AddChild(_costs);
        _bar = UiTheme.WorkBar(230, 10);
        col.AddChild(_bar);
        var row = CraftingStyle.Quiet(UiTheme.HBox(8));
        col.AddChild(row);
        _start = CraftingStyle.SmallButton("", 0, 32, 14);
        _start.Name = "FocusStart";
        _start.Pressed += () =>
        {
            Send(new UpgradeBuildingCommand(_buildingId, Kind: FocusRules.Kind));
            UpgradeSection.RaiseRequested(_buildingId); // the hero works on it like on any upgrade
        };
        row.AddChild(_start);
        _cancel = CraftingStyle.SmallButton("Abbrechen", 0, 32, 14);
        _cancel.Name = "FocusCancel";
        _cancel.Pressed += () => Send(new UpgradeBuildingCommand(_buildingId, Cancel: true));
        row.AddChild(_cancel);
        _ = new SectionFold(col, "focus"); // 0.49
    }

    public void ShowFor(Building b, BuildingDef def, WorldSession session)
    {
        _session = session;
        var vein = def?.Mine == null || b == null ? (VeinKind.None, 0) : MineRules.BaseVein(def.Mine, session?.Changes?.Seed ?? 0, b, def);
        Visible = b != null && b.Construction == null && UpgradeLines.Has(def, FocusRules.Kind) && FocusRules.Problem(b, vein) != FocusRules.TextNoOre;
        _buildingId = Visible ? b.Id : 0;
        if (!Visible) return;
        Last = this;
        int level = FocusRules.Level(b);
        _title.Text = $"Fokus – Stufe {level} / {FocusRules.MaxLevel}";
        _share.Text = FocusRules.EffectText(b, vein);
        bool running = b.Upgrade != null && b.UpgradeKind == FocusRules.Kind;
        _bar.Visible = _cancel.Visible = running;
        UiTables.Fill(_costs, null);
        string problem = b.Upgrade != null ? null : FocusRules.Problem(b, vein);
        _start.Visible = b.Upgrade == null && problem == null;
        if (running)
        {
            _bar.Value = UpgradeRules.Progress(b, def);
            string missing = UpgradeSupplyRules.MissingText(b);
            _detail.Text = b.UpgradeQueue != 0 ? "Wartet auf freie Arbeiter"
                : missing.Length > 0 ? $"{UpgradeSupplyRules.TextMissing}: {missing} (reserviert, Träger bringen es)"
                : $"Wird gebaut: {(int)(_bar.Value * 100)} %";
            return;
        }
        if (!_start.Visible)
        {
            _detail.Text = problem ?? $"Erst wird „{UpgradeLines.StepText(b)}“ fertig gebaut.";
            return;
        }
        var cost = FocusRules.Cost(level + 1);
        var purse = PaySource.Of(session?.Village, VillageRules.TeamOf(b), session?.Inventory, b);
        string lack = session?.Village == null ? "" : PayRules.Missing(cost, purse) ?? "";
        _detail.Text = "Doppelt so viel Erz, dafür weniger Stein."; // 0.49: what is missing stands red in the table
        UiTables.Fill(_costs, new[] { new TableRow("Kosten (Dorflager, dann Inventar)", "") }.Concat(TableRules.CostRows(cost, session?.Village == null ? null : purse.Have)));
        _start.Text = $"Fokus auf Stufe {level + 1}";
        _start.Disabled = lack.Length > 0;
        _start.TooltipText = $"{Tip}\n{FocusRules.Seconds(level + 1):0} s Arbeit („Bauen“); die Mine arbeitet weiter." + (lack.Length > 0 ? "\n" + lack : "");
    }

    void Send(GameCommand command)
    {
        if (_session?.Actions == null || _buildingId == 0) return;
        _session.Actions.Send(command);
        AudioManager.Play(Sfx.UiClick);
    }
}
