using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.50: the AI villages are a class of their own (VillageAi); this is the only place where they and the rest of the rules meet.
public sealed partial class GameAuthority
{
    VillageAi _villageAi;
    public VillageAi VillageAi => _villageAi ??= new VillageAi(new VillageAiHost(this));

    readonly Dictionary<int, Player> _aiActors = new();

    /// <summary>The AI state of a team, or null for a clan of players.</summary>
    public AiVillage AiVillageOf(int team) => Teams?.Get(team)?.Ai;

    /// <summary>Team of an AI actor net id (TeamOfNet), or null.</summary>
    int? AiTeamOfNet(long netId) => AiVillageRules.TeamOfActorNet(netId) is int t && Teams?.Get(t)?.Ai != null ? t : null;

    /// <summary>Fights with an AI village need war but not the PvP switch (the village is no player).</summary>
    bool PvpWith47(int a, int b) => PvpEnabled || AiVillageOf(a) != null || AiVillageOf(b) != null;

    Player AiActor(int team)
    {
        if (_aiActors.TryGetValue(team, out var p)) return p;
        p = new Player { Inventory = new Inventory(Balancing.Current.InventorySlots), Vitals = new PlayerVitals(), Crafting = new CraftQueue() };
        _aiActors[team] = p;
        _buildOwnerIds[AiVillageRules.ActorNet(team)] = AiVillageRules.ActorKey(team); // owner of its buildings, leader rights (TeamRules.CanControl)
        return p;
    }

    /// <summary>HurtUnit hook: who hit, for the relations of the AI villages.</summary>
    void AiHurt47(Unit u, long byUnit, int byNet)
    {
        if (!VillageAi.Watching || u == null) return;
        int by = byNet != 0 && _players.ContainsKey(byNet) ? TeamOf(byNet) : Units.Get(byUnit) is { } a && !CombatRules.IsHostile(a) ? a.Team : 0;
        if (by > 0) VillageAi.Hurt(u, by);
    }

    sealed class VillageAiHost : IVillageAiHost
    {
        readonly GameAuthority _a;
        public VillageAiHost(GameAuthority a) => _a = a;

        public TeamStore Teams => _a.Teams;
        public BuildingStore Buildings => _a.Buildings;
        public UnitStore Units => _a.Units;
        public double Now => _a.Changes.Now;
        public TechTeamData TechOf(int team) => _a.Tech?.Of(team);

        public IEnumerable<int> OnlineTeams
        {
            get
            {
                foreach (int id in _a._players.Keys) yield return _a.TeamOf(id);
            }
        }

        public bool PlayerNear(double x, double z, double radius) // heroes only: the camera (NearAnyPlayer) does not count here
        {
            foreach (var p in _a._players.Values)
                if ((p.X - x) * (p.X - x) + (p.Z - z) * (p.Z - z) <= radius * radius) return true;
            return false;
        }

        public (double X, double Z)? PlayerAt(int netId) => _a._players.TryGetValue(netId, out var p) ? (p.X, p.Z) : null;
        public int TeamOf(int netId) => _a.TeamOf(netId);

        public bool MayManage(int netId, string refusedFor) =>
            refusedFor != null ? _a.ClanManages(netId, refusedFor) : _a.CanControl(netId, _a.TeamOf(netId), ClanRight.Manage);

        public void Notice(int netId, string text)
        {
            if (netId == 0) _a.Sink?.Broadcast(new NoticeEvent(text, false));
            else _a.Sink?.Send(netId, new NoticeEvent(text, false));
        }

        public void ClanNotice(int team, string text, bool warning, string topic) => _a.ClanNotice(team, text, warning, topic);
        public void Refuse(int netId, string text, string log) => _a.DiplomacyRefuse(netId, text, log);
        public void PublishTeams(string log) => _a.PublishTeams(log);
        public void AttackAnnounced() => _a.SyncRaidStates49();

        public void Order(int team, double x, double z, GameCommand command)
        {
            var actor = _a.AiActor(team);
            actor.X = x;
            actor.Z = z;
            _a.HandleAs(AiVillageRules.ActorNet(team), actor, command);
        }

        public bool Unlocked(int team, BuildingDef def) => _a.BuildingLocked(team, def) == null;
        public bool CanPlace(BuildingDef def, int x, int z) => PlacementProblem(def, x, z, 0, _a.GroundAt, _a.Nodes, _a.Changes, _a.Buildings) == null;
        public int Soldiers(int team) => _a.SoldierCount(team);
        public int Population(int team) => _a.WorkerCount(team);
        public int PopulationCap(int team) => _a.PopulationCap(team);

        public int Stock(int team, string item) => _a.VillageCount(team, item);
        public int Free(int team, string item) => _a.FreeOf(team, item, fresh: true);

        public bool Supply(int team, IReadOnlyCollection<(string Item, int N)> goods)
        {
            if (_a.Village == null) return false;
            foreach (var (item, n) in goods) _a.Village.Add(team, item, n);
            _a.SyncVillage(team, goods.Select(g => g.Item).ToArray());
            return true;
        }

        public void Exchange(int from, int to, string item, int count, string backItem, int backCount)
        {
            _a.Village.Take(from, item, count);
            _a.Village.Add(to, item, count);
            if (backItem != null)
            {
                _a.Village.Take(to, backItem, backCount);
                _a.Village.Add(from, backItem, backCount);
            }
            string[] keys = backItem == null ? new[] { item } : new[] { item, backItem };
            _a.SyncVillage(from, keys);
            _a.SyncVillage(to, keys);
        }
    }

    // ---------------------------------------------------------------- commands and debug (scripted runs)

    /// <summary>
    /// DiplomacyCommand to or about an AI village (VillageAi.PlayerOp), and the debug ops: "debug-ai-expire" (Team: the rest of that clan is over now),
    /// "debug-ai-think" (Team, 0 = all), "debug-ai-difficulty" (Team, Player = difficulty), "debug-ai-relation" (Team, Player = value; to the sender's team),
    /// "debug-ai-troops" (Team, Player = soldiers at its centre), "debug-ai-attack" (Team, Player = warning seconds). True = handled.
    /// </summary>
    bool AiDebug47(int netId, DiplomacyCommand d)
    {
        if (d.Op is "ai-trade" or "ai-gift" && Village == null) return true;
        if (VillageAi.PlayerOp(netId, d)) return true;
        if (d.Op is not ("debug-ai-expire" or "debug-ai-think" or "debug-ai-difficulty" or "debug-ai-relation" or "debug-ai-troops" or "debug-ai-attack")) return false;
        if (!AllowDebugCommands) return true;
        var v = AiVillageOf(d.Team);
        switch (d.Op)
        {
            case "debug-ai-expire":
                if (Teams?.Get(d.Team) is { AbandonedSince: double } t && t.Ai == null)
                {
                    t.AbandonedSince = Changes.Now - ClanRules.RestSeconds - 1;
                    VillageAi.Takeover(t);
                }
                break;
            case "debug-ai-think":
                VillageAi.ThinkNow(d.Team);
                break;
            case "debug-ai-difficulty":
                VillageAi.Difficulty = AiVillageRules.Clamp(d.Player);
                if (v != null) { v.Difficulty = VillageAi.Difficulty; PublishTeams(null); }
                break;
            case "debug-ai-relation" when v != null:
                VillageAi.SetRelation(d.Team, TeamOf(netId), d.Player);
                VillageAi.React(d.Team);
                break;
            case "debug-ai-troops" when v != null:
                if (VillageAi.CentreOf(d.Team) is { } c)
                {
                    var (cx, cz) = VillageAi.CentreXZ(c);
                    DebugAiTroops47(d.Team, Math.Clamp(d.Player, 1, 20), cx, cz + 8);
                }
                break;
            case "debug-ai-attack" when v != null:
                if (VillageAi.DebugAttack(d.Team, Math.Clamp(d.Player, 0, 600)) is { } none) DiplomacyChanged?.Invoke($"debug-ai-attack {d.Team}: {none}");
                break;
        }
        return true;
    }

    /// <summary>Tests: <paramref name="n"/> Krieger of the village near (x, z).</summary>
    public void DebugAiTroops47(int team, int n, double x, double z)
    {
        for (int i = 0; i < n; i++)
        {
            var (ox, oz) = UnitRules.FormationOffset(i, n);
            SpawnSoldier(team, MilitaryRules.Warrior, x + ox * 1.3, z + oz * 1.3);
        }
        SyncPopulation(team, force: false);
    }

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
        VillageAi.TakeoverSoon(); // checked in the next tick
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
        VillageAi.Forget(team);
        _buildOwnerIds.Remove(AiVillageRules.ActorNet(team));
        PublishTeams($"debug: AI village {team} removed");
    }
}
