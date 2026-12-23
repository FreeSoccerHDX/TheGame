using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// "Transport" in the window of a workplace: whether its output is full or its material used up, who carries for it, and the
/// button "Träger schicken" (TransportCommand, GameAuthority.Transport.cs). Rules and texts: TransportRules.
/// </summary>
public partial class TransportSection : PanelContainer, IBuildingWindowSection
{
    readonly Label _state, _advice;
    readonly Button _send;
    WorldSession _session;
    long _buildingId;

    public static void Register() => BuildingWindowSections.Register(() => new TransportSection());

    /// <summary>The section shown last (tests).</summary>
    public static TransportSection Last { get; private set; }
    public long BuildingId => _buildingId;
    public string StateText => _state.Text;
    public string AdviceText => _advice.Visible ? _advice.Text : "";
    public Button SendButton => _send;
    /// <summary>0.49: the workplace part above says the same already: only the advice and the button here.</summary>
    public bool StateAbove { get; set; }

    public TransportSection()
    {
        Name = "Transport";
        Visible = false;
        MouseFilter = MouseFilterEnum.Pass;
        AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        var col = CraftingStyle.Quiet(UiTheme.VBox(5));
        AddChild(col);
        _state = CraftingStyle.Text("", 14, UiTheme.Text, bold: true);
        _state.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _state.CustomMinimumSize = new Vector2(230, 0);
        col.AddChild(_state);
        _advice = CraftingStyle.Text("", 13, UiTheme.TextDim);
        _advice.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _advice.CustomMinimumSize = new Vector2(230, 0);
        col.AddChild(_advice);
        _send = CraftingStyle.SmallButton("Träger schicken", 150, 30, 14);
        _send.Name = "SendPorter";
        _send.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _send.TooltipText = "Der nächste freie Arbeiter bringt die Ware ins Lager und fehlendes Material her.\nOder: Arbeiter auswählen und das voll besetzte Gebäude mit Rechtsklick anklicken.";
        _send.Pressed += () =>
        {
            _session?.Actions?.Send(new TransportCommand(TransportCommand.Send, _buildingId));
            AudioManager.Play(Sfx.UiClick);
        };
        col.AddChild(_send);
    }

    const double RefreshSeconds = 0.25;
    double _timer;

    /// <summary>Carriers come and go without a change of the building.</summary>
    public override void _Process(double delta)
    {
        if (_buildingId == 0 || GetParent() is not Control parent || !parent.IsVisibleInTree() || (_timer -= delta) > 0) return;
        _timer = RefreshSeconds;
        if (_session?.Buildings?.Get(_buildingId) is { } b) ShowFor(b, BuildingDatabase.Get(b.Def), _session);
    }

    public void ShowFor(Building building, BuildingDef def, WorldSession session)
    {
        _session = session;
        int team = VillageRules.LocalTeam;
        Visible = building != null && building.Construction == null && TransportRules.Applies(def) && VillageRules.TeamOf(building) == team && session?.Village != null;
        if (!Visible)
        {
            _buildingId = 0;
            return;
        }
        _buildingId = building.Id;
        Last = this;
        var rules = session.Village.RulesOf(team);
        int level = rules?.Level ?? IntelligenceRules.StartLevel, carrying = 0, workers = 0, porters = 0;
        foreach (var u in session.Units?.All ?? Enumerable.Empty<Unit>())
        {
            if (u.Team != team || u.Kind != UnitRules.Worker) continue;
            if (IntelligenceRules.UsesBoard(IntelligenceRules.Effective(level, u.Mind))) workers++;
            if (u.Porter != 0) porters++;
            if (u.Order == UnitOrder.Carry && (u.PorterAt == building.Id || u.Source == building.Id || u.Target == building.Id)) carrying++;
        }
        var need = TransportRules.StateOf(building, def, i => session.Village.Count(team, i), out _);
        bool bad = need != TransportNeed.None && carrying == 0;
        _state.Text = (need == TransportNeed.None ? "Transport in Ordnung" : TransportRules.TextOf(need)) + (carrying > 0 ? $" · {(carrying == 1 ? "1 Träger" : $"{carrying} Träger")} unterwegs" : "");
        _state.AddThemeColorOverride("font_color", bad ? UiTheme.Warning : UiTheme.Text);
        int quota = TransportRules.Quota(workers, JobRules.Priority(session.Village.JobsOf(team), JobCategory.Transport), rules?.Porters);
        _advice.Text = bad ? TransportRules.Advice(level, porters, quota, TransportRules.StoreDistance(session.Buildings.All, building)) : "";
        _advice.Visible = _advice.Text.Length > 0;
        _send.Disabled = session.Actions == null;
        _state.Visible = !StateAbove;
        Visible = need != TransportNeed.None || carrying > 0; // 0.49: nothing to say or do while everything runs
    }
}
