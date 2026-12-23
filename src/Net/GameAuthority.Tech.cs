using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Research and ages (0.12, roadmap stage 37): the team's research state (TechStore, saved as
// entities/tech.json, in the snapshot, TechEvent with the whole team state), ResearchCommand /
// CancelResearchCommand (costs from the village stockpile, refunds on cancel), the research queues of
// the buildings (one running research per building and beside it the advance into an age, TickTech), age gating of buildings and recipes and the
// modifier pipeline other rules query: Modifier(team, "worker.carry") and friends (keys: TechRules).
public sealed partial class GameAuthority
{
    /// <summary>Research state of all teams (the session's store on a host; set by the owner of the world).</summary>
    public TechStore Tech { get; set; } = new();

    /// <summary>
    /// Which building types the age and tech requirements apply to. Null = none (rule tests that predate
    /// 0.12). The game sets <c>_ => true</c>; the automated tours and multiplayer tests only gate the
    /// "Dorf" buildings (test helper, like ConstructionSites), so their older checks can still place
    /// workbenches, furnaces and power buildings in the first age. Recipe locks apply whenever it is set.
    /// </summary>
    public Func<BuildingDef, bool> TechGating { get; set; }

    /// <summary>0.31: a research command named the wrong building type: (net id, tech or age id, German reason). Logged by the game.</summary>
    public event Action<int, string, string> ResearchRefused;

    /// <summary>A team finished a tech or reached an age: (team, tech or age id).</summary>
    public event Action<int, string> ResearchFinished;

    /// <summary>Progress of running jobs goes out at most this often (seconds); finished/started jobs at once.</summary>
    public const double TechSyncInterval = 0.5;

    double _techSyncTimer;
    readonly HashSet<int> _techProgressed = new();

    // ---------------------------------------------------------------- modifier pipeline (query API)

    /// <summary>Sum of a modifier key for a team (researched techs and reached ages; 0 = no bonus).</summary>
    public double Modifier(int team, string key) => (Tech?.Modifier(team, key) ?? 0) + EventModifier(team, key) /* 0.17: + event buffs (GameAuthority.WorldEvents.cs) */ + WonderModifier(team, key); // 0.46: + the finished wonder

    /// <summary>Multiplier of a percent modifier key: 1 + Modifier / 100 (at least 0.1).</summary>
    public double ModifierFactor(int team, string key) => TechRules.Factor(Modifier(team, key));

    /// <summary>Items one worker of the team carries: UnitRules.CarryCapacity + "worker.carry".</summary>
    public int WorkerCarryCapacity(int team) => Math.Max(1, UnitRules.CarryCapacity + (int)Math.Round(Modifier(team, TechRules.KeyCarry)));

    /// <summary>Gather speed multiplier of the team's workers on a node kind ("worker.gatherSpeed" + ".tree"/".rock").</summary>
    public double GatherFactor(int team, ResourceKind kind) =>
        TechRules.Factor(Modifier(team, TechRules.KeyGather) + Modifier(team, kind == ResourceKind.Tree ? KeyGatherTree : KeyGatherRock));

    // 0.47: the two keys once (asked for every gathering worker in every step)
    static readonly string KeyGatherTree = TechRules.KeyGather + ".tree", KeyGatherRock = TechRules.KeyGather + ".rock";

    /// <summary>Why the team may not place this building yet ("Benötigt: Zeitalter Dorf"), or null.</summary>
    public string BuildingLocked(int team, BuildingDef def) =>
        def == null || TechGating?.Invoke(def) != true ? null : TechRules.BuildingLock(def, Tech?.Of(team));

    /// <summary>Why the team may not craft this recipe yet ("Benötigt: Forschung …"), or null.</summary>
    public string RecipeLocked(int team, string recipeId) => TechGating == null ? null : TechRules.RecipeLock(recipeId, Tech?.Of(team));

    /// <summary>Takes all of <paramref name="cost"/> from the team's stockpile, or nothing (false) if anything is missing.</summary>
    public bool VillageTrySpend(int team, IReadOnlyCollection<BuildCost> cost)
    {
        if (Village == null) return cost == null || cost.Count == 0;
        foreach (var c in cost ?? Array.Empty<BuildCost>())
            if (Village.Count(team, c.Item) < c.Amount) return false;
        foreach (var c in cost ?? Array.Empty<BuildCost>()) Village.Take(team, c.Item, c.Amount);
        if (cost?.Count > 0) SyncVillage(team, cost.Select(c => c.Item).ToArray());
        return true;
    }

    void VillageRefund(int team, IReadOnlyCollection<BuildCost> cost)
    {
        if (Village == null || cost == null || cost.Count == 0) return;
        foreach (var c in cost) StockAdd(team, c.Item, c.Amount); // 0.15: never above the capacity
        SyncVillage(team, cost.Select(c => c.Item).ToArray());
    }

    // ---------------------------------------------------------------- commands

    /// <summary>ResearchCommand / CancelResearchCommand / DebugGrantCommand; false = not a research command.</summary>
    bool HandleTech(int netId, GameCommand command)
    {
        switch (command)
        {
            case ResearchCommand c:
                Research(netId, c);
                return true;
            case CancelResearchCommand c:
                CancelResearch(netId, c.Id);
                return true;
            case DebugHeroItemsCommand h: // 0.15 tests (GameAuthority.Research.cs)
                if (AllowDebugCommands) DebugHeroItems(netId, h);
                return true;
            case DebugGrantCommand d:
                if (AllowDebugCommands && Village != null && d.Count > 0 && d.Count <= 100000 && !string.IsNullOrEmpty(d.Item)
                    && (d.Item == VillageRules.Food || d.Item == VillageRules.Water || ItemDatabase.Get(d.Item) != null))
                {
                    Village.Add(TeamOf(netId), d.Item, d.Count);
                    SyncVillage(TeamOf(netId), d.Item);
                }
                else if (AllowDebugCommands && Village != null && d.Count < 0 && d.Count >= -100000 && ItemDatabase.Get(d.Item ?? "") != null)
                {
                    // 0.18 tests: a negative count takes up to that many of a real item out of the stockpile
                    if (Village.Take(TeamOf(netId), d.Item, -d.Count) > 0) SyncVillage(TeamOf(netId), d.Item);
                }
                return true;
            default:
                return false;
        }
    }

    void Research(int netId, ResearchCommand c)
    {
        if (Tech == null || string.IsNullOrEmpty(c.Id)) return;
        int team = TeamOf(netId);
        var t = Tech.Team(team);
        var tech = TechDatabase.Get(c.Id);
        var age = tech == null ? TechDatabase.GetAge(c.Id) : null;
        // 0.31: a tech is researched only in its own building type (school techs in the school, Kaserne techs in the
        // Kaserne, ages and general techs in the town centre). A command naming another building is refused.
        if ((tech != null || age != null) && c.BuildingId != 0 && TechRules.WrongBuildingProblem(c.Id, Buildings?.Get(c.BuildingId)?.Def) is { } wrong)
        {
            Sink?.Send(netId, new NoticeEvent(wrong, true));
            ResearchRefused?.Invoke(netId, c.Id, wrong);
            return;
        }
        string problem = tech != null ? TechRules.TechProblem(tech, t)
            : age != null ? TechRules.AgeProblem(age, t, Buildings?.All, team) : "Unbekannte Forschung";
        if (problem != null)
        {
            Sink?.Send(netId, new NoticeEvent(problem, true));
            return;
        }
        var b = ResearchBuilding(team, TechRules.BuildingOf(c.Id), c.BuildingId, t, age != null, out problem);
        if (b == null)
        {
            Sink?.Send(netId, new NoticeEvent(problem, true));
            return;
        }
        var cost = TechRules.CostOf(c.Id);
        if (!ResearchTrySpend(netId, team, cost)) // 0.15: stockpile first, then the hero's inventory (GameAuthority.Research.cs)
        {
            _players.TryGetValue(netId, out var payer);
            Sink?.Send(netId, new NoticeEvent(TechRules.MissingCost(cost, item => Village?.Count(team, item) ?? 0, item => PayRules.PackCount(payer?.Inventory, item))
                ?? "Dem Dorf fehlen Rohstoffe", true));
            return;
        }
        t.Queue.Add(new ResearchJob { Id = c.Id, BuildingId = b.Id });
        Tech.Raise(team);
        BroadcastTech(team);
    }

    /// <summary>
    /// The building a new job goes to: the given one (finished or not, of the team and the right type) or
    /// the finished one of that type with the shortest queue; null and the reason if none fits.
    /// </summary>
    Building ResearchBuilding(int team, string defId, long wanted, TechTeamData t, bool age, out string problem)
    {
        problem = null;
        var candidates = (Buildings?.All ?? Enumerable.Empty<Building>())
            .Where(b => b.Def == defId && VillageRules.TeamOf(b) == team && (wanted == 0 ? b.Construction == null : b.Id == wanted)).ToList();
        if (candidates.Count == 0)
        {
            problem = $"Benötigt: {BuildingDatabase.Get(defId)?.Name ?? defId}";
            return null;
        }
        var best = candidates.OrderBy(b => TechRules.LaneLength(t, b.Id, age)).ThenBy(b => b.Id).First();
        if (TechRules.LaneLength(t, best.Id, age) >= TechRules.MaxQueuePerBuilding)
        {
            problem = TechRules.TextQueueFull;
            return null;
        }
        return best;
    }

    void CancelResearch(int netId, string id)
    {
        int team = TeamOf(netId);
        var t = Tech?.Of(team);
        var job = t?.Queue?.FirstOrDefault(j => j.Id == id);
        if (job == null) return;
        t.Queue.Remove(job);
        VillageRefund(team, TechRules.CostOf(id));
        Tech.Raise(team);
        BroadcastTech(team);
    }

    // ---------------------------------------------------------------- tick

    /// <summary>
    /// Advances the first research and the advance of every research building (research.speed applies; construction sites
    /// wait). A job whose building is gone moves to another finished building of the type, else it is
    /// cancelled with a refund. Finished techs and ages go out at once, progress every TechSyncInterval.
    /// </summary>
    void TickTech(double dt)
    {
        if (Tech == null || Buildings == null) return;
        foreach (var t in Tech.Teams.ToList())
        {
            if (t.Queue == null || t.Queue.Count == 0) continue;
            int team = t.Team;
            bool changed = false;
            double speed = ModifierFactor(team, TechRules.KeyResearch);
            var busy = new HashSet<(long Building, bool Age)>(); // 0.49: the advance has its own lane, research goes on beside it
            foreach (var job in t.Queue.ToList())
            {
                var b = Buildings.Get(job.BuildingId);
                string defId = TechRules.BuildingOf(job.Id);
                if (b == null || b.Def != defId || VillageRules.TeamOf(b) != team)
                {
                    var other = Buildings.All.Where(x => x.Def == defId && VillageRules.TeamOf(x) == team && x.Construction == null)
                        .OrderBy(x => TechRules.LaneLength(t, x.Id, TechRules.IsAge(job.Id))).ThenBy(x => x.Id).FirstOrDefault();
                    changed = true;
                    if (other == null)
                    {
                        t.Queue.Remove(job);
                        VillageRefund(team, TechRules.CostOf(job.Id));
                        continue;
                    }
                    job.BuildingId = other.Id;
                    b = other;
                }
                if (!busy.Add((job.BuildingId, TechRules.IsAge(job.Id))) || b.Construction != null || DefenseRules.Wrecked(b)) // 0.36: research pauses below 20 %
                {
                    if (job.Rate != 0) { job.Rate = 0; changed = true; } // 0.36: a waiting job says so at once
                    continue;
                }
                double rate = speed * (TechRules.IsAge(job.Id) ? AgeTimeScale : 1.0); // 0.15: tests shorten the long age advances
                if (Math.Abs(job.Rate - rate) > 1e-9) { job.Rate = rate; changed = true; } // 0.36: the displays move on at this speed
                job.Progress += dt * rate;
                if (job.Progress < TechRules.SecondsOf(job.Id))
                {
                    _techProgressed.Add(team);
                    continue;
                }
                t.Queue.Remove(job);
                if (TechRules.IsAge(job.Id)) t.Age = job.Id;
                else if (!t.Researched.Contains(job.Id)) t.Researched.Add(job.Id);
                changed = true;
                Tech.Raise(team); // modifiers change now (e.g. research.speed for the next job)
                ResearchFinished?.Invoke(team, job.Id);
                GainTeamXp(team, SkillDatabase.Data.Xp.Research); // 0.16: experience for the team's heroes (GameAuthority.HeroSkills.cs)
            }
            if (changed)
            {
                Tech.Raise(team);
                BroadcastTech(team);
                _techProgressed.Remove(team);
            }
        }
        _techSyncTimer += dt;
        if (_techSyncTimer < TechSyncInterval || _techProgressed.Count == 0) return;
        _techSyncTimer = 0;
        foreach (int team in _techProgressed.ToList()) BroadcastTech(team);
        _techProgressed.Clear();
    }

    void BroadcastTech(int team)
    {
        if (Tech == null) return;
        Sink?.Broadcast(new TechEvent(Tech.Team(team).Clone()));
        if (PopulationCapEnabled) SyncPopulation(team, force: false); // 0.45: a new age raises the population limit
    }
}
