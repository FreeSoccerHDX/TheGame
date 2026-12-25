using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// The AI villages (0.47; a class of their own since 0.50). Rules, numbers and texts: src/Game/AiVillage47.cs; what they think of others:
// VillageAi.Relations.cs. What they need from the game goes through IVillageAiHost and nothing else; the game asks them for: Tick,
// PlayerOp, Hurt, BuildingHit, AtWar, CentreOf, SetDifficulty and the debug entries (GameAuthority.VillageAiHost50.cs).
//
// Takeover: every AiVillageRules.TakeoverInterval world seconds every clan whose rest is over (ClanRestOf == Expired) and
// that has no AI yet becomes an AI village (PlayerTeam.Ai; notice to everybody, TeamsEvent).
//
// Thinking: each village decides every profile.ThinkSeconds (× FarFactor when no player is within FarRadius of its
// centre: far villages are cheap, the elapsed time is kept in AiVillage.Pending so supply stays exact). One decision walks
// the goals in order and stops at the first one that acts or has to wait for goods:
//   alarm (enemies near: soldiers, else a tower) → houses (no room) → workers → economy → next age (techs, their buildings,
//   the age buildings, the advance) → military (Kaserne, towers, soldiers).
// Every act is an ordinary command through the authority's pipeline (IVillageAiHost.Order) under the village's actor
// (AiVillageRules.ActorNet / ActorKey), which steps next to the building it uses like a hero would; whether a command was
// accepted is read from the world afterwards (a new building, a longer queue). Placing searches rings around the town centre
// with CanPlace and keeps a free margin for paths; spots the authority refused are skipped for a while.
// Catch-up supply ("Mitziehen") only while the village is behind its target age, plus a basic supply of food, wood, stone (AiVillageRules).
public sealed partial class VillageAi
{
    /// <summary>World option "KI-Dörfer" (WorldConfig.AiVillages): difficulty of new AI villages.</summary>
    public int Difficulty { get; set; } = AiVillageRules.DefaultDifficulty;
    /// <summary>0.47.1: sets the difficulty of new and existing AI villages (server.json, web administration).</summary>
    public void SetDifficulty(int difficulty)
    {
        Difficulty = AiVillageRules.Clamp(difficulty);
        if (Teams == null) return;
        bool changed = false;
        foreach (var team in Teams.Teams)
        {
            if (team.Ai == null || team.Ai.Difficulty == Difficulty) continue;
            team.Ai.Difficulty = Difficulty;
            changed = true;
        }
        if (changed) _host.PublishTeams($"AI villages: difficulty {AiVillageRules.Name(Difficulty)}");
    }

    /// <summary>Abandoned clans become AI villages (off: they rest for ever, as in 0.46).</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>An AI village did something: team, what ("takeover", "build", "research", "train", "troops", "supply", "alarm"), detail.</summary>
    public event Action<int, string, string> Changed;

    readonly Dictionary<int, Dictionary<(int, int), double>> _badSpots = new();
    double _takeoverClock;

    readonly IVillageAiHost _host;

    internal VillageAi(IVillageAiHost host) => _host = host;

    // ---------------------------------------------------------------- interface

    /// <summary>The AI state of a team, or null for a clan of players.</summary>
    AiVillage Of(int team) => Teams?.Get(team)?.Ai;

    TeamStore Teams => _host.Teams;
    BuildingStore Buildings => _host.Buildings;
    UnitStore Units => _host.Units;

    /// <summary>Relation of an AI village to another team (-100 … 100); sent to everybody.</summary>
    public void SetRelation(int team, int other, int value)
    {
        if (Of(team) is not { } v || team == other) return;
        v.Relations ??= new Dictionary<int, int>();
        v.Relations[other] = Math.Clamp(value, -100, 100);
        _relationRest.Remove((team, other)); // package E: a set value has no fractions left
        _host.PublishTeams(null);
    }

    // ---------------------------------------------------------------- tick

    internal void Tick(double dt)
    {
        if (!Enabled || Teams == null || Teams.Teams.Count == 0) return;
        TickRelations(dt); // package E (VillageAi.Relations.cs)
        _takeoverClock += dt;
        if (_takeoverClock >= AiVillageRules.TakeoverInterval)
        {
            _takeoverClock = 0;
            foreach (var team in Teams.Teams.ToList())
                if (team.Ai == null && ClanRules.RestOf(team, _host.Now) == ClanRest.Expired) Takeover(team);
        }
        foreach (var team in Teams.Teams.ToList())
        {
            var v = team.Ai;
            if (v == null) continue;
            v.Pending += dt;
            var centre = CentreOf(team.Id);
            bool far = centre == null || !PlayerNear(centre, AiVillageRules.FarRadius);
            double every = AiVillageRules.Profile(v.Difficulty).ThinkSeconds * (far ? AiVillageRules.FarFactor : 1);
            if (v.Pending < every) continue;
            double span = v.Pending;
            v.Pending = 0;
            Think(team, v, centre, span);
        }
    }

    /// <summary>Debug: the abandoned clans are looked at in the next tick.</summary>
    internal void TakeoverSoon() => _takeoverClock = AiVillageRules.TakeoverInterval;

    /// <summary>Debug: the village is gone.</summary>
    internal void Forget(int team) => _badSpots.Remove(team);

    internal void Takeover(PlayerTeam team)
    {
        team.Ai = new AiVillage
        {
            Since = _host.Now,
            Difficulty = AiVillageRules.Clamp(Difficulty),
            Pending = team.Id % 7 * 1.5, // staggered: two villages do not think in the same tick
        };
        team.Invites.Clear();
        team.Requests.Clear();
        RefreshStats(team, team.Ai, CentreOf(team.Id));
        string text = string.Format(AiVillageRules.TextTakeover, Teams.NameOf(team.Id));
        _host.Notice(0, text);
        _host.PublishTeams($"team {team.Id} '{team.Name}' taken over by the AI ({AiVillageRules.Name(team.Ai.Difficulty)})");
        Changed?.Invoke(team.Id, "takeover", AiVillageRules.Name(team.Ai.Difficulty));
    }

    /// <summary>Runs one decision of every AI village now (tests, debug op "debug-ai-think").</summary>
    public void ThinkNow(int team = 0)
    {
        foreach (var t in Teams?.Teams.ToList() ?? new List<PlayerTeam>())
        {
            if (t.Ai == null || (team != 0 && t.Id != team)) continue;
            double span = t.Ai.Pending;
            t.Ai.Pending = 0;
            Think(t, t.Ai, CentreOf(t.Id), span);
        }
    }

    /// <summary>The finished town centre of a team.</summary>
    internal Building CentreOf(int team) =>
        Buildings?.All.Where(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team && b.Construction == null).OrderBy(b => b.Id).FirstOrDefault();

    bool PlayerNear(Building centre, double radius)
    {
        var (cx, cz) = CentreXZ(centre);
        return _host.PlayerNear(cx, cz, radius);
    }

    internal static (double X, double Z) CentreXZ(Building b)
    {
        var f = b.GetFootprint(BuildingDatabase.Get(b.Def));
        return (f.CenterX, f.CenterZ);
    }

    // ---------------------------------------------------------------- thinking

    enum Step { Skip, Acted, Waiting }

    void Think(PlayerTeam team, AiVillage v, Building centre, double span)
    {
        string before = AiVillageRules.Summary(v) + AiVillageRules.Details(v);
        RefreshStats(team, v, centre);
        var profile = AiVillageRules.Profile(v.Difficulty);
        bool behind = v.Age < v.TargetAge;
        if (behind) v.Credit = Math.Min(AiVillageRules.MaxCredit, v.Credit + profile.SupplyRate * span);
        BasicSupply(team.Id, v, profile.SupplyRate * 0.5 * span);
        if (centre == null) v.Goal = "Ohne Dorfzentrum";
        else
        {
            int acts = 0;
            for (int i = 0; i < 2; i++)
            {
                var step = Decide(team.Id, v, centre, behind);
                if (step != Step.Acted) break;
                acts++;
            }
            if (acts > 0) RefreshStats(team, v, centre);
        }
        RelationsThink(team, v, centre, span); // package E: neighbours, trade, war, help
        if (AiVillageRules.Summary(v) + AiVillageRules.Details(v) != before) _host.PublishTeams(null);
    }

    void RefreshStats(PlayerTeam team, AiVillage v, Building centre)
    {
        int id = team.Id;
        v.Age = TechRules.AgeIndex(_host.TechOf(id));
        v.TargetAge = AiVillageRules.TargetAge(LeaderAge(), v.Age, v.Difficulty);
        v.Troops = _host.Soldiers(id);
        v.Workers = _host.Population(id) - v.Troops; // soldiers are part of the population count
        int towers = 0, finished = 0;
        foreach (var b in Buildings?.All ?? Enumerable.Empty<Building>())
        {
            if (VillageRules.TeamOf(b) != id || b.Construction != null) continue;
            finished++;
            if (DefenseRules.IsTower(b.Def)) towers++;
        }
        v.Towers = towers;
        v.Buildings = finished;
        v.Strength = AiVillageRules.Strength(v.Troops, v.Towers, v.Workers, v.Age);
        bool alarm = centre != null && EnemyNear(id, centre);
        if (alarm && !v.Alarm) Changed?.Invoke(id, "alarm", "");
        v.Alarm = alarm;
    }

    /// <summary>Highest age of a clan of players (connected players' teams and clans with members).</summary>
    int LeaderAge()
    {
        int best = -1;
        foreach (int id in _host.OnlineTeams) best = Math.Max(best, TechRules.AgeIndex(_host.TechOf(id)));
        foreach (var t in Teams.Teams)
            if (t.Ai == null && t.Members.Count > 0) best = Math.Max(best, TechRules.AgeIndex(_host.TechOf(t.Id)));
        return Math.Max(0, best);
    }

    bool EnemyNear(int team, Building centre)
    {
        var (cx, cz) = CentreXZ(centre);
        double r2 = AiVillageRules.AlarmRadius * AiVillageRules.AlarmRadius;
        foreach (var u in Units?.All ?? Enumerable.Empty<Unit>())
        {
            if (u.Team == team || (u.X - cx) * (u.X - cx) + (u.Z - cz) * (u.Z - cz) > r2) continue;
            if (CombatRules.IsHostile(u) || (u.Team > 0 && StanceOf(team, u.Team) == DiplomacyStance.War)) return true;
        }
        return false;
    }

    void BasicSupply(int team, AiVillage v, double amount)
    {
        var goods = new List<(string Item, int N)>();
        foreach (var (key, floor) in AiVillageRules.BasicSupply)
        {
            int n = (int)Math.Min(Math.Floor(amount), floor - _host.Stock(team, key));
            if (n > 0) goods.Add((key, n));
        }
        if (goods.Count > 0 && _host.Supply(team, goods)) v.Supplied += goods.Sum(g => g.N);
    }

    Step Decide(int team, AiVillage v, Building centre, bool behind)
    {
        int age = v.Age;
        var t = _host.TechOf(team);
        // 1. alarm: soldiers first, else a tower
        if (v.Alarm)
        {
            var s = TrainTroops(team, v, behind);
            if (s == Step.Skip) s = BuildBest(team, v, centre, AiVillageRules.TowerTypes, behind, ring: 18);
            if (s != Step.Skip) return s;
        }
        // 2. houses when the population is full
        int room = _host.PopulationCap(team) - _host.Population(team) - VillageRules.Queued(Buildings.All, team);
        if (room <= 1 && !SiteOf(team, AiVillageRules.Houses))
        {
            var s = BuildBest(team, v, centre, AiVillageRules.Houses, behind, ring: 8);
            if (s != Step.Skip) return s;
        }
        // 3. workers
        if (room > 0 && _host.Population(team) - _host.Soldiers(team) < AiVillageRules.WantedWorkers(age, v.Difficulty) && (centre.Training?.Queued ?? 0) == 0)
        {
            var s = TrainWorker(team, v, centre, behind);
            if (s != Step.Skip) return s;
        }
        // 4. economy
        foreach (var (def, count, from) in AiVillageRules.Economy)
        {
            if (age < from || CountOf(team, def, sites: true) >= count) continue;
            var s = Build(team, v, centre, def, behind, ring: 10);
            if (s != Step.Skip) return s;
        }
        // 5. the next age
        if (age < v.TargetAge && age + 1 < TechDatabase.Ages.Count)
        {
            var s = NextAge(team, v, centre, TechDatabase.Ages[age + 1], t);
            if (s != Step.Skip) return s;
        }
        // 6. military
        if (age >= 1)
        {
            if (CountOf(team, MilitaryRules.Barracks, sites: true) == 0)
            {
                var s = Build(team, v, centre, MilitaryRules.Barracks, behind, ring: 14);
                if (s != Step.Skip) return s;
            }
            if (CountOf(team, AiVillageRules.TowerTypes, sites: true) < AiVillageRules.WantedTowers(age, v.Difficulty))
            {
                var s = BuildBest(team, v, centre, AiVillageRules.TowerTypes, behind, ring: 22);
                if (s != Step.Skip) return s;
            }
            if (v.Troops + TroopsQueued(team) < AiVillageRules.WantedTroops(age, v.Difficulty))
            {
                var s = TrainTroops(team, v, behind);
                if (s != Step.Skip) return s;
            }
        }
        v.Goal = age < v.TargetAge ? "Steigt auf" : "Wächst mit";
        return Step.Skip;
    }

    Step NextAge(int team, AiVillage v, Building centre, AgeDef next, TechTeamData t)
    {
        if (t?.Queue?.Any(j => TechRules.IsAge(j.Id)) == true)
        {
            v.Goal = $"Steigt auf: {next.Name}";
            return Step.Skip;
        }
        // techs the age needs (their requirements first)
        foreach (var id in TechOrder(next.Requires, t))
        {
            if (t?.Queue?.Any(j => j.Id == id) == true)
            {
                v.Goal = $"Forscht: {TechRules.NameOf(id)}";
                return Step.Skip; // runs; wait for it
            }
            var s = Research(team, v, centre, id, t);
            if (s != Step.Skip) return s;
        }
        foreach (var b in next.BuildingsAny.Any(x => CountOf(team, x, sites: false) > 0) ? next.Buildings : next.Buildings.Concat(next.BuildingsAny.Take(1))) // 0.49: one of "buildingsAny" is enough
        {
            if (CountOf(team, b, sites: true) > 0)
            {
                if (CountOf(team, b, sites: false) == 0) { v.Goal = $"Baut {BuildingDatabase.Get(b)?.Name ?? b}"; return Step.Skip; }
                continue;
            }
            var s = Build(team, v, centre, b, behind: true, ring: 12);
            if (s != Step.Skip) return s;
        }
        return Research(team, v, centre, next.Id, t);
    }

    /// <summary>The missing techs of <paramref name="wanted"/> with their missing requirements, requirements first.</summary>
    static List<string> TechOrder(IEnumerable<string> wanted, TechTeamData t)
    {
        var order = new List<string>();
        var seen = new HashSet<string>();
        void Visit(string id, int depth)
        {
            if (depth > 30 || !seen.Add(id) || t?.Has(id) == true) return;
            var tech = TechDatabase.Get(id);
            if (tech == null) return;
            foreach (var r in tech.Requires ?? new List<string>()) Visit(r, depth + 1);
            order.Add(id);
        }
        foreach (var id in wanted ?? Enumerable.Empty<string>()) Visit(id, 0);
        return order;
    }

    Step Research(int team, AiVillage v, Building centre, string id, TechTeamData t)
    {
        var tech = TechDatabase.Get(id);
        var age = tech == null ? TechDatabase.GetAge(id) : null;
        string problem = tech != null ? TechRules.TechProblem(tech, t) : age != null ? TechRules.AgeProblem(age, t, Buildings.All, team) : "?";
        string name = TechRules.NameOf(id);
        if (problem != null) return Step.Skip;
        string where = TechRules.BuildingOf(id);
        var building = Buildings.All.Where(b => b.Def == where && VillageRules.TeamOf(b) == team).OrderBy(b => b.Construction == null ? 0 : 1).ThenBy(b => b.Id).FirstOrDefault();
        if (building == null) return Build(team, v, centre, where, behind: true, ring: 12);
        if (building.Construction != null)
        {
            v.Goal = $"Baut {BuildingDatabase.Get(where)?.Name ?? where}";
            return Step.Waiting;
        }
        var cost = TechRules.CostOf(id);
        if (!Afford(team, v, cost, behind: true, $"Forschung {name}")) return Step.Waiting;
        int before = _host.TechOf(team)?.Queue?.Count ?? 0;
        Send(team, building, new ResearchCommand(id, building.Id));
        if ((_host.TechOf(team)?.Queue?.Count ?? 0) <= before) return Step.Skip;
        v.Goal = age != null ? $"Steigt auf: {age.Name}" : $"Forscht: {name}";
        Acted(team, v, "research", id);
        return Step.Acted;
    }

    Step TrainWorker(int team, AiVillage v, Building centre, bool behind)
    {
        var def = BuildingDatabase.Get(centre.Def);
        if (!Afford(team, v, def?.TrainCost, behind, "Arbeiter")) return Step.Waiting;
        int before = centre.Training?.Queued ?? 0;
        Send(team, centre, new TrainUnitCommand(centre.Id, 1));
        if ((centre.Training?.Queued ?? 0) <= before) return Step.Skip;
        v.Goal = "Bildet Arbeiter aus";
        Acted(team, v, "train", "worker");
        return Step.Acted;
    }

    Step TrainTroops(int team, AiVillage v, bool behind)
    {
        var t = _host.TechOf(team);
        foreach (var kind in TroopDatabase.All.Reverse())
        {
            if (kind.Id == MilitaryRules.Ram || kind.Id.Contains("catapult", StringComparison.Ordinal)) continue; // no siege engines for defence
            if (kind.Tech != null && t?.Has(kind.Tech) != true) continue;
            var b = Buildings.All.Where(x => x.Def == kind.Building && VillageRules.TeamOf(x) == team && x.Construction == null).OrderBy(x => x.Troops?.Queue?.Count ?? 0).FirstOrDefault();
            if (b == null) continue;
            if ((b.Troops?.Queue?.Count ?? 0) >= 2) { v.Goal = "Bildet Soldaten aus"; return Step.Skip; }
            if (!Afford(team, v, kind.Cost, behind, kind.Name)) return Step.Waiting;
            int before = b.Troops?.Queue?.Count ?? 0;
            Send(team, b, new TrainTroopsCommand(b.Id, kind.Id, 1));
            if ((b.Troops?.Queue?.Count ?? 0) <= before) continue;
            v.Goal = $"Bildet {kind.Name} aus";
            Acted(team, v, "troops", kind.Id);
            return Step.Acted;
        }
        return Step.Skip;
    }

    int TroopsQueued(int team) =>
        Buildings.All.Where(b => VillageRules.TeamOf(b) == team && b.Troops?.Queue != null).Sum(b => b.Troops.Queue.Count);

    /// <summary>The best unlocked type of <paramref name="defs"/> (best first).</summary>
    Step BuildBest(int team, AiVillage v, Building centre, string[] defs, bool behind, int ring)
    {
        foreach (var id in defs)
        {
            var def = BuildingDatabase.Get(id);
            if (def == null || !_host.Unlocked(team, def)) continue;
            return Build(team, v, centre, id, behind, ring);
        }
        return Step.Skip;
    }

    Step Build(int team, AiVillage v, Building centre, string defId, bool behind, int ring)
    {
        var def = BuildingDatabase.Get(defId);
        if (def == null || !_host.Unlocked(team, def)) return Step.Skip;
        string name = def.Name ?? defId;
        if (!Afford(team, v, def.Cost, behind, name)) return Step.Waiting;
        int before = CountOf(team, defId, sites: true);
        var bad = _badSpots.TryGetValue(team, out var b0) ? b0 : _badSpots[team] = new Dictionary<(int, int), double>();
        foreach (var key in bad.Where(kv => kv.Value < _host.Now).Select(kv => kv.Key).ToList()) bad.Remove(key);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (FreeSpot(team, def, centre, ring, bad) is not { } spot)
            {
                v.Goal = $"Kein Platz für {name}";
                return Step.Skip;
            }
            var f = Footprint.Of(def, spot.X, spot.Z, 0);
            _host.Order(team, f.CenterX, f.CenterZ + f.D * 0.5 + 1, new PlaceBuildingCommand(def.Id, spot.X, spot.Z, 0));
            if (CountOf(team, defId, sites: true) > before)
            {
                v.Goal = $"Baut {name}";
                Acted(team, v, "build", defId);
                return Step.Acted;
            }
            bad[(spot.X, spot.Z)] = _host.Now + 600; // refused here (settlement, cave, deep water …): not again for a while
        }
        return Step.Skip;
    }

    /// <summary>A free spot on rings around the centre (from <paramref name="ring"/> m), with 2 m around it for paths.</summary>
    (int X, int Z)? FreeSpot(int team, BuildingDef def, Building centre, int ring, Dictionary<(int, int), double> bad)
    {
        var (cx, cz) = CentreXZ(centre);
        int tried = 0;
        for (int r = ring; r <= 90; r += 3)
        {
            int steps = Math.Max(8, r / 2);
            for (int i = 0; i < steps; i++)
            {
                double a = (i + team * 0.37) * Math.PI * 2 / steps;
                int x = (int)Math.Floor(cx + Math.Sin(a) * r - def.SizeX * 0.5);
                int z = (int)Math.Floor(cz - Math.Cos(a) * r - def.SizeZ * 0.5);
                if (bad.ContainsKey((x, z))) continue;
                var f = Footprint.Of(def, x, z, 0);
                var around = new Footprint(f.X0 - 2, f.Z0 - 2, f.W + 4, f.D + 4);
                bool crowded = false;
                foreach (var o in Buildings.Near(f.CenterX, f.CenterZ, Math.Max(f.W, f.D) + 12))
                    if (o.GetFootprint(BuildingDatabase.Get(o.Def)).Overlaps(around)) { crowded = true; break; }
                if (crowded) continue;
                if (++tried > 400) return null; // a decision stays cheap
                if (_host.CanPlace(def, x, z)) return (x, z);
            }
        }
        return null;
    }

    bool SiteOf(int team, string[] defs) =>
        Buildings.All.Any(b => VillageRules.TeamOf(b) == team && b.Construction != null && defs.Contains(b.Def));

    int CountOf(int team, string def, bool sites) =>
        Buildings.All.Count(b => b.Def == def && VillageRules.TeamOf(b) == team && (sites || b.Construction == null));

    int CountOf(int team, string[] defs, bool sites) => defs.Sum(d => CountOf(team, d, sites));

    /// <summary>
    /// The stockpile holds <paramref name="cost"/>? If not and the village is behind (catch-up), the missing goods are paid from
    /// its credit; the goal then waits for the rest.
    /// </summary>
    bool Afford(int team, AiVillage v, IEnumerable<BuildCost> cost, bool behind, string what)
    {
        var missing = new List<(string Item, int N)>();
        foreach (var c in cost ?? Enumerable.Empty<BuildCost>())
        {
            int have = _host.Stock(team, c.Item);
            if (have < c.Amount) missing.Add((c.Item, c.Amount - have));
        }
        if (missing.Count == 0) return true;
        int total = missing.Sum(m => m.N);
        if (behind && v.Age < v.TargetAge && v.Credit >= total && _host.Supply(team, missing))
        {
            // all at once: a part would be eaten or spent elsewhere before the rest comes
            v.Credit -= total;
            v.Supplied += total;
            Changed?.Invoke(team, "supply", string.Join(",", missing.Select(m => $"{m.Item}x{m.N}")));
            return true;
        }
        var first = missing[0];
        v.Goal = $"{what}: wartet auf {VillageRules.NameOf(first.Item)}";
        return false;
    }

    void Send(int team, Building at, GameCommand command)
    {
        var f = at.GetFootprint(BuildingDatabase.Get(at.Def));
        _host.Order(team, f.CenterX, f.CenterZ + f.D * 0.5 + 1, command); // in front of the building, in reach
    }

    void Acted(int team, AiVillage v, string what, string detail)
    {
        v.Actions++;
        Changed?.Invoke(team, what, detail);
    }
}
