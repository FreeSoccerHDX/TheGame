using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.47 AI villages (package D; rules, numbers and texts in src/Game/AiVillage47.cs).
//
// Takeover: every AiVillageRules.TakeoverInterval world seconds every clan whose rest is over (ClanRestOf == Expired) and
// that has no AI yet becomes an AI village (PlayerTeam.Ai; notice to everybody, TeamsEvent).
//
// Thinking: each village decides every profile.ThinkSeconds (× FarFactor when no player is within FarRadius of its
// centre: far villages are cheap, the elapsed time is kept in AiVillage.Pending so supply stays exact). One decision walks
// the goals in order and stops at the first one that acts or has to wait for goods:
//   alarm (enemies near: soldiers, else a tower) → houses (no room) → workers → economy → next age (techs, their buildings,
//   the age buildings, the advance) → military (Kaserne, towers, soldiers).
// Every act is an ordinary command through the authority's pipeline (HandleAs) under the village's actor
// (AiVillageRules.ActorNet / ActorKey), which steps next to the building it uses like a hero would; whether a command was
// accepted is read from the world afterwards (a new building, a longer queue). Placing searches rings around the town centre
// with PlacementProblem and keeps a free margin for paths; spots the authority refused are skipped for a while.
// Catch-up supply ("Mitziehen") only while the village is behind its target age, plus a basic supply of food, wood, stone (AiVillageRules).
public sealed partial class GameAuthority
{
    /// <summary>World option "KI-Dörfer" (WorldConfig.AiVillages): difficulty of new AI villages.</summary>
    public int AiDifficulty { get; set; } = AiVillageRules.DefaultDifficulty;
    /// <summary>0.47.1: sets the difficulty of new and existing AI villages (server.json, web administration).</summary>
    public void SetAiDifficulty(int difficulty)
    {
        AiDifficulty = AiVillageRules.Clamp(difficulty);
        if (Teams == null) return;
        bool changed = false;
        foreach (var team in Teams.Teams)
        {
            if (team.Ai == null || team.Ai.Difficulty == AiDifficulty) continue;
            team.Ai.Difficulty = AiDifficulty;
            changed = true;
        }
        if (changed) PublishTeams($"AI villages: difficulty {AiVillageRules.Name(AiDifficulty)}");
    }

    /// <summary>Abandoned clans become AI villages (off: they rest for ever, as in 0.46).</summary>
    public bool AiVillagesEnabled { get; set; } = true;
    /// <summary>An AI village did something: team, what ("takeover", "build", "research", "train", "troops", "supply", "alarm"), detail.</summary>
    public event Action<int, string, string> AiVillageChanged;

    readonly Dictionary<int, Player> _aiActors = new();
    readonly Dictionary<int, Dictionary<(int, int), double>> _aiBadSpots = new();
    double _aiTakeoverClock;

    // ---------------------------------------------------------------- interface (package E, UI, tests)

    /// <summary>The AI state of a team, or null for a clan of players.</summary>
    public AiVillage AiVillageOf(int team) => Teams?.Get(team)?.Ai;

    /// <summary>Teams run by the AI.</summary>
    public IEnumerable<int> AiVillageTeams => Teams?.Teams.Where(t => t.Ai != null).Select(t => t.Id) ?? Enumerable.Empty<int>();

    /// <summary>Stock of an AI village (any village key or item).</summary>
    public int AiStock47(int team, string item) => VillageCount(team, item);

    /// <summary>Relation of an AI village to another team (-100 … 100); sent to everybody.</summary>
    public void SetAiRelation47(int team, int other, int value)
    {
        if (AiVillageOf(team) is not { } v || team == other) return;
        v.Relations ??= new Dictionary<int, int>();
        v.Relations[other] = Math.Clamp(value, -100, 100);
        _aiRelRest47.Remove((team, other)); // package E: a set value has no fractions left
        PublishTeams(null);
    }

    /// <summary>Package E: sends <paramref name="command"/> as the AI village <paramref name="team"/> (same pipeline as a player); false = no AI village.</summary>
    public bool AiCommand47(int team, GameCommand command, double x, double z)
    {
        if (command == null || AiVillageOf(team) == null) return false;
        var actor = AiActor(team);
        actor.X = x;
        actor.Z = z;
        HandleAs(AiVillageRules.ActorNet(team), actor, command);
        return true;
    }

    /// <summary>Team of an AI actor net id (TeamOfNet), or null.</summary>
    int? AiTeamOfNet(long netId) => AiVillageRules.TeamOfActorNet(netId) is int t && Teams?.Get(t)?.Ai != null ? t : null;

    Player AiActor(int team)
    {
        if (_aiActors.TryGetValue(team, out var p)) return p;
        p = new Player { Inventory = new Inventory(Balancing.Current.InventorySlots), Vitals = new PlayerVitals(), Crafting = new CraftQueue() };
        _aiActors[team] = p;
        _buildOwnerIds[AiVillageRules.ActorNet(team)] = AiVillageRules.ActorKey(team); // owner of its buildings, leader rights (TeamRules.CanControl)
        return p;
    }

    // ---------------------------------------------------------------- tick

    void TickAiVillages47(double dt)
    {
        if (!AiVillagesEnabled || Teams == null || Teams.Teams.Count == 0) return;
        TickAiRelations47(dt); // package E (GameAuthority.AiRelations47.cs)
        _aiTakeoverClock += dt;
        if (_aiTakeoverClock >= AiVillageRules.TakeoverInterval)
        {
            _aiTakeoverClock = 0;
            foreach (var team in Teams.Teams.ToList())
                if (team.Ai == null && ClanRestOf(team) == ClanRest.Expired) AiTakeover(team);
        }
        foreach (var team in Teams.Teams.ToList())
        {
            var v = team.Ai;
            if (v == null) continue;
            v.Pending += dt;
            var centre = AiCentre(team.Id);
            bool far = centre == null || !AiPlayerNear(centre, AiVillageRules.FarRadius);
            double every = AiVillageRules.Profile(v.Difficulty).ThinkSeconds * (far ? AiVillageRules.FarFactor : 1);
            if (v.Pending < every) continue;
            double span = v.Pending;
            v.Pending = 0;
            AiThink(team, v, centre, span);
        }
    }

    void AiTakeover(PlayerTeam team)
    {
        team.Ai = new AiVillage
        {
            Since = Changes.Now,
            Difficulty = AiVillageRules.Clamp(AiDifficulty),
            Pending = team.Id % 7 * 1.5, // staggered: two villages do not think in the same tick
        };
        team.Invites.Clear();
        team.Requests.Clear();
        AiRefreshStats(team, team.Ai, AiCentre(team.Id));
        string text = string.Format(AiVillageRules.TextTakeover, Teams.NameOf(team.Id));
        Sink?.Broadcast(new NoticeEvent(text, false));
        PublishTeams($"team {team.Id} '{team.Name}' taken over by the AI ({AiVillageRules.Name(team.Ai.Difficulty)})");
        AiVillageChanged?.Invoke(team.Id, "takeover", AiVillageRules.Name(team.Ai.Difficulty));
    }

    /// <summary>Runs one decision of every AI village now (tests, debug op "debug-ai-think").</summary>
    public void AiThinkNow47(int team = 0)
    {
        foreach (var t in Teams?.Teams.ToList() ?? new List<PlayerTeam>())
        {
            if (t.Ai == null || (team != 0 && t.Id != team)) continue;
            double span = t.Ai.Pending;
            t.Ai.Pending = 0;
            AiThink(t, t.Ai, AiCentre(t.Id), span);
        }
    }

    Building AiCentre(int team) =>
        Buildings?.All.Where(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team && b.Construction == null).OrderBy(b => b.Id).FirstOrDefault();

    bool AiPlayerNear(Building centre, double radius)
    {
        var (cx, cz) = AiCentreXZ(centre);
        foreach (var p in _players.Values)
            if ((p.X - cx) * (p.X - cx) + (p.Z - cz) * (p.Z - cz) <= radius * radius) return true;
        return false;
    }

    static (double X, double Z) AiCentreXZ(Building b)
    {
        var f = b.GetFootprint(BuildingDatabase.Get(b.Def));
        return (f.CenterX, f.CenterZ);
    }

    // ---------------------------------------------------------------- thinking

    enum AiStep { Skip, Acted, Waiting }

    void AiThink(PlayerTeam team, AiVillage v, Building centre, double span)
    {
        string before = AiVillageRules.Summary(v) + AiVillageRules.Details(v);
        AiRefreshStats(team, v, centre);
        var profile = AiVillageRules.Profile(v.Difficulty);
        bool behind = v.Age < v.TargetAge;
        if (behind) v.Credit = Math.Min(AiVillageRules.MaxCredit, v.Credit + profile.SupplyRate * span);
        AiBasicSupply(team.Id, v, profile.SupplyRate * 0.5 * span);
        if (centre == null) v.Goal = "Ohne Dorfzentrum";
        else
        {
            int acts = 0;
            for (int i = 0; i < 2; i++)
            {
                var step = AiDecide(team.Id, v, centre, behind);
                if (step != AiStep.Acted) break;
                acts++;
            }
            if (acts > 0) AiRefreshStats(team, v, centre);
        }
        AiRelationsThink47(team, v, centre, span); // package E: neighbours, trade, war, help
        if (AiVillageRules.Summary(v) + AiVillageRules.Details(v) != before) PublishTeams(null);
    }

    void AiRefreshStats(PlayerTeam team, AiVillage v, Building centre)
    {
        int id = team.Id;
        v.Age = TechRules.AgeIndex(Tech?.Of(id));
        v.TargetAge = AiVillageRules.TargetAge(AiLeaderAge(), v.Age, v.Difficulty);
        v.Troops = SoldierCount(id);
        v.Workers = WorkerCount(id) - v.Troops; // soldiers are part of the population count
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
        bool alarm = centre != null && AiEnemyNear(id, centre);
        if (alarm && !v.Alarm) AiVillageChanged?.Invoke(id, "alarm", "");
        v.Alarm = alarm;
    }

    /// <summary>Highest age of a clan of players (connected players' teams and clans with members).</summary>
    int AiLeaderAge()
    {
        int best = -1;
        foreach (var id in _players.Keys) best = Math.Max(best, TechRules.AgeIndex(Tech?.Of(TeamOf(id))));
        foreach (var t in Teams.Teams)
            if (t.Ai == null && t.Members.Count > 0) best = Math.Max(best, TechRules.AgeIndex(Tech?.Of(t.Id)));
        return Math.Max(0, best);
    }

    bool AiEnemyNear(int team, Building centre)
    {
        var (cx, cz) = AiCentreXZ(centre);
        double r2 = AiVillageRules.AlarmRadius * AiVillageRules.AlarmRadius;
        foreach (var u in Units?.All ?? Enumerable.Empty<Unit>())
        {
            if (u.Team == team || (u.X - cx) * (u.X - cx) + (u.Z - cz) * (u.Z - cz) > r2) continue;
            if (CombatRules.IsHostile(u) || (u.Team > 0 && StanceOf(team, u.Team) == DiplomacyStance.War)) return true;
        }
        return false;
    }

    void AiBasicSupply(int team, AiVillage v, double amount)
    {
        if (Village == null) return;
        var keys = new List<string>();
        foreach (var (key, floor) in AiVillageRules.BasicSupply)
        {
            int n = (int)Math.Min(Math.Floor(amount), floor - VillageCount(team, key));
            if (n <= 0) continue;
            Village.Add(team, key, n);
            v.Supplied += n;
            keys.Add(key);
        }
        if (keys.Count > 0) SyncVillage(team, keys.ToArray());
    }

    AiStep AiDecide(int team, AiVillage v, Building centre, bool behind)
    {
        int age = v.Age;
        var t = Tech?.Of(team);
        // 1. alarm: soldiers first, else a tower
        if (v.Alarm)
        {
            var s = AiTrainTroops(team, v, behind);
            if (s == AiStep.Skip) s = AiBuildBest(team, v, centre, AiVillageRules.TowerTypes, behind, ring: 18);
            if (s != AiStep.Skip) return s;
        }
        // 2. houses when the population is full
        int room = PopulationCap(team) - WorkerCount(team) - VillageRules.Queued(Buildings.All, team);
        if (room <= 1 && !AiSiteOf(team, AiVillageRules.Houses))
        {
            var s = AiBuildBest(team, v, centre, AiVillageRules.Houses, behind, ring: 8);
            if (s != AiStep.Skip) return s;
        }
        // 3. workers
        if (room > 0 && WorkerCount(team) - SoldierCount(team) < AiVillageRules.WantedWorkers(age, v.Difficulty) && (centre.Training?.Queued ?? 0) == 0)
        {
            var s = AiTrainWorker(team, v, centre, behind);
            if (s != AiStep.Skip) return s;
        }
        // 4. economy
        foreach (var (def, count, from) in AiVillageRules.Economy)
        {
            if (age < from || AiCount(team, def, sites: true) >= count) continue;
            var s = AiBuild(team, v, centre, def, behind, ring: 10);
            if (s != AiStep.Skip) return s;
        }
        // 5. the next age
        if (age < v.TargetAge && age + 1 < TechDatabase.Ages.Count)
        {
            var s = AiNextAge(team, v, centre, TechDatabase.Ages[age + 1], t);
            if (s != AiStep.Skip) return s;
        }
        // 6. military
        if (age >= 1)
        {
            if (AiCount(team, MilitaryRules.Barracks, sites: true) == 0)
            {
                var s = AiBuild(team, v, centre, MilitaryRules.Barracks, behind, ring: 14);
                if (s != AiStep.Skip) return s;
            }
            if (AiCount(team, AiVillageRules.TowerTypes, sites: true) < AiVillageRules.WantedTowers(age, v.Difficulty))
            {
                var s = AiBuildBest(team, v, centre, AiVillageRules.TowerTypes, behind, ring: 22);
                if (s != AiStep.Skip) return s;
            }
            if (v.Troops + AiTroopsQueued(team) < AiVillageRules.WantedTroops(age, v.Difficulty))
            {
                var s = AiTrainTroops(team, v, behind);
                if (s != AiStep.Skip) return s;
            }
        }
        v.Goal = age < v.TargetAge ? "Steigt auf" : "Wächst mit";
        return AiStep.Skip;
    }

    AiStep AiNextAge(int team, AiVillage v, Building centre, AgeDef next, TechTeamData t)
    {
        if (t?.Queue?.Any(j => TechRules.IsAge(j.Id)) == true)
        {
            v.Goal = $"Steigt auf: {next.Name}";
            return AiStep.Skip;
        }
        // techs the age needs (their requirements first)
        foreach (var id in AiTechOrder(next.Requires, t))
        {
            if (t?.Queue?.Any(j => j.Id == id) == true)
            {
                v.Goal = $"Forscht: {TechRules.NameOf(id)}";
                return AiStep.Skip; // runs; wait for it
            }
            var s = AiResearch(team, v, centre, id, t);
            if (s != AiStep.Skip) return s;
        }
        foreach (var b in next.BuildingsAny.Any(x => AiCount(team, x, sites: false) > 0) ? next.Buildings : next.Buildings.Concat(next.BuildingsAny.Take(1))) // 0.49: one of "buildingsAny" is enough
        {
            if (AiCount(team, b, sites: true) > 0)
            {
                if (AiCount(team, b, sites: false) == 0) { v.Goal = $"Baut {BuildingDatabase.Get(b)?.Name ?? b}"; return AiStep.Skip; }
                continue;
            }
            var s = AiBuild(team, v, centre, b, behind: true, ring: 12);
            if (s != AiStep.Skip) return s;
        }
        return AiResearch(team, v, centre, next.Id, t);
    }

    /// <summary>The missing techs of <paramref name="wanted"/> with their missing requirements, requirements first.</summary>
    static List<string> AiTechOrder(IEnumerable<string> wanted, TechTeamData t)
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

    AiStep AiResearch(int team, AiVillage v, Building centre, string id, TechTeamData t)
    {
        var tech = TechDatabase.Get(id);
        var age = tech == null ? TechDatabase.GetAge(id) : null;
        string problem = tech != null ? TechRules.TechProblem(tech, t) : age != null ? TechRules.AgeProblem(age, t, Buildings.All, team) : "?";
        string name = TechRules.NameOf(id);
        if (problem != null) return AiStep.Skip;
        string where = TechRules.BuildingOf(id);
        var building = Buildings.All.Where(b => b.Def == where && VillageRules.TeamOf(b) == team).OrderBy(b => b.Construction == null ? 0 : 1).ThenBy(b => b.Id).FirstOrDefault();
        if (building == null) return AiBuild(team, v, centre, where, behind: true, ring: 12);
        if (building.Construction != null)
        {
            v.Goal = $"Baut {BuildingDatabase.Get(where)?.Name ?? where}";
            return AiStep.Waiting;
        }
        var cost = TechRules.CostOf(id);
        if (!AiAfford(team, v, cost, behind: true, $"Forschung {name}")) return AiStep.Waiting;
        int before = Tech.Of(team)?.Queue?.Count ?? 0;
        AiSend(team, building, new ResearchCommand(id, building.Id));
        if ((Tech.Of(team)?.Queue?.Count ?? 0) <= before) return AiStep.Skip;
        v.Goal = age != null ? $"Steigt auf: {age.Name}" : $"Forscht: {name}";
        AiActed(team, v, "research", id);
        return AiStep.Acted;
    }

    AiStep AiTrainWorker(int team, AiVillage v, Building centre, bool behind)
    {
        var def = BuildingDatabase.Get(centre.Def);
        if (!AiAfford(team, v, def?.TrainCost, behind, "Arbeiter")) return AiStep.Waiting;
        int before = centre.Training?.Queued ?? 0;
        AiSend(team, centre, new TrainUnitCommand(centre.Id, 1));
        if ((centre.Training?.Queued ?? 0) <= before) return AiStep.Skip;
        v.Goal = "Bildet Arbeiter aus";
        AiActed(team, v, "train", "worker");
        return AiStep.Acted;
    }

    AiStep AiTrainTroops(int team, AiVillage v, bool behind)
    {
        var t = Tech?.Of(team);
        foreach (var kind in TroopDatabase.All.Reverse())
        {
            if (kind.Id == MilitaryRules.Ram || kind.Id.Contains("catapult", StringComparison.Ordinal)) continue; // no siege engines for defence
            if (kind.Tech != null && t?.Has(kind.Tech) != true) continue;
            var b = Buildings.All.Where(x => x.Def == kind.Building && VillageRules.TeamOf(x) == team && x.Construction == null).OrderBy(x => x.Troops?.Queue?.Count ?? 0).FirstOrDefault();
            if (b == null) continue;
            if ((b.Troops?.Queue?.Count ?? 0) >= 2) { v.Goal = "Bildet Soldaten aus"; return AiStep.Skip; }
            if (!AiAfford(team, v, kind.Cost, behind, kind.Name)) return AiStep.Waiting;
            int before = b.Troops?.Queue?.Count ?? 0;
            AiSend(team, b, new TrainTroopsCommand(b.Id, kind.Id, 1));
            if ((b.Troops?.Queue?.Count ?? 0) <= before) continue;
            v.Goal = $"Bildet {kind.Name} aus";
            AiActed(team, v, "troops", kind.Id);
            return AiStep.Acted;
        }
        return AiStep.Skip;
    }

    int AiTroopsQueued(int team) =>
        Buildings.All.Where(b => VillageRules.TeamOf(b) == team && b.Troops?.Queue != null).Sum(b => b.Troops.Queue.Count);

    /// <summary>The best unlocked type of <paramref name="defs"/> (best first).</summary>
    AiStep AiBuildBest(int team, AiVillage v, Building centre, string[] defs, bool behind, int ring)
    {
        foreach (var id in defs)
        {
            var def = BuildingDatabase.Get(id);
            if (def == null || BuildingLocked(team, def) != null) continue;
            return AiBuild(team, v, centre, id, behind, ring);
        }
        return AiStep.Skip;
    }

    AiStep AiBuild(int team, AiVillage v, Building centre, string defId, bool behind, int ring)
    {
        var def = BuildingDatabase.Get(defId);
        if (def == null || BuildingLocked(team, def) != null) return AiStep.Skip;
        string name = def.Name ?? defId;
        if (!AiAfford(team, v, def.Cost, behind, name)) return AiStep.Waiting;
        int before = AiCount(team, defId, sites: true);
        var bad = _aiBadSpots.TryGetValue(team, out var b0) ? b0 : _aiBadSpots[team] = new Dictionary<(int, int), double>();
        foreach (var key in bad.Where(kv => kv.Value < Changes.Now).Select(kv => kv.Key).ToList()) bad.Remove(key);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (AiSpot(team, def, centre, ring, bad) is not { } spot)
            {
                v.Goal = $"Kein Platz für {name}";
                return AiStep.Skip;
            }
            var f = Footprint.Of(def, spot.X, spot.Z, 0);
            var actor = AiActor(team);
            actor.X = f.CenterX;
            actor.Z = f.CenterZ + f.D * 0.5 + 1;
            HandleAs(AiVillageRules.ActorNet(team), actor, new PlaceBuildingCommand(def.Id, spot.X, spot.Z, 0));
            if (AiCount(team, defId, sites: true) > before)
            {
                v.Goal = $"Baut {name}";
                AiActed(team, v, "build", defId);
                return AiStep.Acted;
            }
            bad[(spot.X, spot.Z)] = Changes.Now + 600; // refused here (settlement, cave, deep water …): not again for a while
        }
        return AiStep.Skip;
    }

    /// <summary>A free spot on rings around the centre (from <paramref name="ring"/> m), with 2 m around it for paths.</summary>
    (int X, int Z)? AiSpot(int team, BuildingDef def, Building centre, int ring, Dictionary<(int, int), double> bad)
    {
        var (cx, cz) = AiCentreXZ(centre);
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
                if (PlacementProblem(def, x, z, 0, GroundAt, Nodes, Changes, Buildings) == null) return (x, z);
            }
        }
        return null;
    }

    bool AiSiteOf(int team, string[] defs) =>
        Buildings.All.Any(b => VillageRules.TeamOf(b) == team && b.Construction != null && defs.Contains(b.Def));

    int AiCount(int team, string def, bool sites) =>
        Buildings.All.Count(b => b.Def == def && VillageRules.TeamOf(b) == team && (sites || b.Construction == null));

    int AiCount(int team, string[] defs, bool sites) => defs.Sum(d => AiCount(team, d, sites));

    /// <summary>
    /// The stockpile holds <paramref name="cost"/>? If not and the village is behind (catch-up), the missing goods are paid from
    /// its credit; the goal then waits for the rest.
    /// </summary>
    bool AiAfford(int team, AiVillage v, IEnumerable<BuildCost> cost, bool behind, string what)
    {
        var missing = new List<(string Item, int N)>();
        foreach (var c in cost ?? Enumerable.Empty<BuildCost>())
        {
            int have = VillageCount(team, c.Item);
            if (have < c.Amount) missing.Add((c.Item, c.Amount - have));
        }
        if (missing.Count == 0) return true;
        int total = missing.Sum(m => m.N);
        if (behind && v.Age < v.TargetAge && v.Credit >= total && Village != null)
        {
            // all at once: a part would be eaten or spent elsewhere before the rest comes
            foreach (var (item, n) in missing) Village.Add(team, item, n);
            v.Credit -= total;
            v.Supplied += total;
            SyncVillage(team, missing.Select(m => m.Item).ToArray());
            AiVillageChanged?.Invoke(team, "supply", string.Join(",", missing.Select(m => $"{m.Item}x{m.N}")));
            return true;
        }
        var first = missing[0];
        v.Goal = $"{what}: wartet auf {VillageRules.NameOf(first.Item)}";
        return false;
    }

    void AiSend(int team, Building at, GameCommand command)
    {
        var actor = AiActor(team);
        var f = at.GetFootprint(BuildingDatabase.Get(at.Def));
        actor.X = f.CenterX;
        actor.Z = f.CenterZ + f.D * 0.5 + 1; // in front of the building, in reach
        HandleAs(AiVillageRules.ActorNet(team), actor, command);
    }

    void AiActed(int team, AiVillage v, string what, string detail)
    {
        v.Actions++;
        AiVillageChanged?.Invoke(team, what, detail);
    }

    // ---------------------------------------------------------------- debug (scripted runs)

    /// <summary>Tour step "ai47": a clan "abandoned long ago" with a town centre near (x, z) and the start stock; the next takeover check makes it an AI village. Null = no room.</summary>
    public PlayerTeam DebugAbandonedClan47(string name, double x, double z)
    {
        if (Teams == null) return null;
        var team = new PlayerTeam { Id = Teams.NextId(), Name = name, AbandonedSince = Changes.Now - ClanRules.RestSeconds - 1, FormerMembers = new List<string> { "tour" } };
        Teams.Data.Teams.Add(team);
        if (EnsureTownCenter(team.Id, x, z) == null)
        {
            Teams.Data.Teams.Remove(team);
            return null;
        }
        SeedStartStock(team.Id);
        Village.Add(team.Id, "item.wood", 300);
        Village.Add(team.Id, "item.stone", 120);
        SyncVillage(team.Id, "item.wood", "item.stone");
        _aiTakeoverClock = AiVillageRules.TakeoverInterval; // checked in the next tick
        PublishTeams($"debug: abandoned clan {team.Id} '{name}'");
        return team;
    }

    /// <summary>Tour step "ai47" cleans up: the village's buildings, units and the clan go.</summary>
    public void DebugRemoveAiVillage47(int team)
    {
        if (Teams?.Get(team) is not { } t || team == VillageRules.DefaultTeam) return;
        foreach (var b in Buildings.All.Where(b => VillageRules.TeamOf(b) == team).ToList())
        {
            Buildings.Remove(b.Id);
            Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
        }
        foreach (var u in Units.All.Where(u => u.Team == team).Select(u => u.Id).ToList()) RemoveUnit(u);
        Teams.Data.Teams.Remove(t);
        _aiActors.Remove(team);
        _aiBadSpots.Remove(team);
        _buildOwnerIds.Remove(AiVillageRules.ActorNet(team));
        PublishTeams($"debug: AI village {team} removed");
    }

    /// <summary>DiplomacyCommand "debug-ai-expire" (Team: the rest of that clan is over now) / "debug-ai-think" (Team, 0 = all).</summary>
    bool AiDebug47(int netId, DiplomacyCommand d)
    {
        if (AiRelationDebug47(netId, d) || AiRelationOp47(netId, d)) return true; // package E (GameAuthority.AiRelations47.cs)
        if (d.Op != "debug-ai-expire" && d.Op != "debug-ai-think" && d.Op != "debug-ai-difficulty") return false;
        if (!AllowDebugCommands) return true;
        switch (d.Op)
        {
            case "debug-ai-expire":
                if (Teams?.Get(d.Team) is { AbandonedSince: double } t && t.Ai == null)
                {
                    t.AbandonedSince = Changes.Now - ClanRules.RestSeconds - 1;
                    AiTakeover(t);
                }
                break;
            case "debug-ai-think":
                AiThinkNow47(d.Team);
                break;
            case "debug-ai-difficulty":
                AiDifficulty = AiVillageRules.Clamp(d.Player);
                if (AiVillageOf(d.Team) is { } v) { v.Difficulty = AiDifficulty; PublishTeams(null); }
                break;
        }
        return true;
    }
}
