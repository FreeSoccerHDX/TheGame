using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks;

// Worker intelligence and carriers in the game flow: logs of the authority (InitIntelligence, called by
// InitVillage on every authority). The rules themselves are saved with the village (entities/village.json).
public partial class Main
{
    /// <summary>Authority side: "[intel] team=1 level=3 …" whenever a team's level, rules or active rules change; tool swaps.</summary>
    void InitIntelligence(GameAuthority authority)
    {
        authority.WorkerRulesChanged += (team, d) => GD.Print($"[intel] {RulesText(team, d)}");
        authority.UnitToolSwapped += (u, old, fresh) => GD.Print($"[intel] unit #{u.Id} swapped worn {old} for {fresh}");
        authority.WorkerMindChanged += (u, mind) => GD.Print($"[intel] unit #{u.Id} mind={mind} ({IntelligenceRules.MindText(mind)}) level={authority.WorkerLevel(u)}");
        authority.TransportWarned += (b, need, item) => GD.Print($"[transport] {b.Def} #{b.Id} waits for a carrier: {need} {item}");
        authority.PorterChanged += (u, on) => GD.Print($"[transport] unit #{u.Id} carrier={on}");
        var d0 = authority.WorkerRulesOf(VillageRules.DefaultTeam);
        GD.Print($"[intel] world start level {authority.WorkerStart}");
        GD.Print($"[intel] start {RulesText(VillageRules.DefaultTeam, d0 ?? new WorkerRulesData { Level = authority.IntelligenceOf(VillageRules.DefaultTeam) })}");
    }

    /// <summary>"team=1 level=4 rules=item.wood<50:priority:wood:5 active=0 alarm=False porters=auto" (logs, tools/mp_test.ps1).</summary>
    static string RulesText(int team, WorkerRulesData d)
    {
        var rules = d?.Rules ?? new System.Collections.Generic.List<WorkerRule>();
        string list = rules.Count == 0 ? "-" : string.Join(";", rules.Select(r => $"{r.Subject}{(r.Param == null ? "" : $"({r.Param})")}{(r.Below ? "<" : ">")}{r.Amount}{(r.Percent ? "%" : "")}:{r.Action}:{r.Category ?? r.Building ?? "-"}:{r.Value}"));
        string active = d?.Active is { Count: > 0 } a ? string.Join(",", a) : "-";
        return $"team={team} level={d?.Level ?? IntelligenceRules.StartLevel} rules={list} active={active} alarm={d?.RuleAlarm ?? false} porters={d?.Porters?.ToString() ?? "auto"}";
    }
}
