using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.16 caves (roadmap stages 40–41).
//
// The caves (CaveWorld, from the world seed: entrances in the hills, instance regions far out in the ocean
// corners) are known to everybody; the authority keeps only their state (CaveStore: visited, cleared, killed
// monsters, chest; saved in entities/caves.json, sent with the snapshot and CaveStateEvent).
//
// - CaveCommand Enter at an entrance teleports the hero to the exit inside (CaveTravelEvent; NetServer accepts the
//   jump through PlayerRespawned), Leave at the exit back out, OpenChest moves the chest into the inventory.
// - A cave runs only while a player is inside: it wakes when the first one enters (its living monsters are spawned
//   as enemy units from the layout's spawn points, minus the killed ones) and sleeps SleepSeconds after the last
//   one left (the monsters are removed; damage heals, the dead stay dead). Monsters of caves fight in every world
//   option except "Aus" (there the cave is empty and its chest waits).
// - Walls are obstacles for units (ObstacleAt) and heights for everything else (WorldGenerator.Height).
// - The boss (CaveData.Boss): a normal enemy unit with much health, plus telegraphed special attacks (BossSlamEvent:
//   warning area, then damage to every hero inside; 0.40: ground slam and club sweep). When it dies the cave is cleared: the chest fills
//   (CaveRules.BossLoot; the rune hook is a TODO for the merge) and the entrance shows "geräumt" until
//   RespawnSeconds later the monsters move in again.
// - Workers never enter caves: orders into a cave are refused.
public sealed partial class GameAuthority
{
    /// <summary>The world's caves (WorldGenerator.Caves; set by the owner of the world). Null = no caves.</summary>
    public CaveWorld Caves { get; set; }
    /// <summary>State of the caves (the session's store; saved).</summary>
    public CaveStore CaveStates { get; set; } = new();
    /// <summary>A player went into a cave (true) or out of it: net id, cave (tests, logs).</summary>
    public event Action<int, int, bool> CaveTravelled;
    /// <summary>A cave woke (true, monsters spawned) or fell asleep: cave, monsters (logs).</summary>
    public event Action<int, bool, int> CaveWoke;
    /// <summary>The boss of a cave fell: cave, chest content (logs, tests).</summary>
    public event Action<int, List<ItemStack>> CaveCleared;

    sealed class CaveRun
    {
        public bool Active;
        public double Empty;
        public readonly Dictionary<long, int> Units = new();
        public long Boss;
        public double SlamTimer;
        public bool SlamPending;
        public double SlamLeft, Recover;
        public BossSlamEvent Cast; // 0.40: the special attack being wound up
        public bool SweepNext;
    }

    readonly Dictionary<int, CaveRun> _caveRuns = new();
    readonly Dictionary<long, int> _caveOfUnit = new();
    double _caveScan;
    bool _caveHooked, _caveCleaned;

    /// <summary>True inside any cave instance region.</summary>
    public bool InCaveSpace(double x, double z) => Caves?.InCave(x, z) == true;

    /// <summary>The cave a player is in, or -1.</summary>
    public int CaveOf(int netId) => _players.TryGetValue(netId, out var p) && Caves?.SiteAt(p.X, p.Z) is { } s ? s.Id : -1;

    /// <summary>True while the monsters of a cave are awake (tests).</summary>
    public bool CaveActive(int cave) => _caveRuns.TryGetValue(cave, out var r) && r.Active;

    /// <summary>Living monster units of an awake cave (tests).</summary>
    public IEnumerable<Unit> CaveUnits(int cave) =>
        _caveRuns.TryGetValue(cave, out var r) ? r.Units.Keys.Select(id => Units.Get(id)).Where(u => u != null).ToList() : Enumerable.Empty<Unit>();

    /// <summary>The boss unit of an awake cave, or null.</summary>
    public Unit CaveBoss(int cave) => _caveRuns.TryGetValue(cave, out var r) && r.Boss != 0 ? Units.Get(r.Boss) : null;

    /// <summary>Sends a changed cave state to every client and tells the local views (host, single player: the
    /// authority's store is the session's, changed in place).</summary>
    void PublishCave(CaveState s)
    {
        Sink?.Broadcast(new CaveStateEvent(s.Clone()));
        CaveStates.Raise(s.Id);
    }

    CaveRun RunOf(int cave)
    {
        if (!_caveRuns.TryGetValue(cave, out var r)) _caveRuns[cave] = r = new CaveRun();
        return r;
    }

    void HookCaves()
    {
        if (_caveHooked) return;
        _caveHooked = true;
        UnitKilled += OnCaveUnitKilled;
    }

    // ---------------------------------------------------------------- commands

    bool HandleCaves(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case CaveCommand c:
                HookCaves();
                CaveAct(netId, p, c);
                return true;
            case CaveRaidCommand r: // 0.53
                HookCaves();
                return HandleCaveRaid(netId, p, r);
            case DebugCaveCommand d:
                HookCaves();
                if (AllowDebugCommands) DebugCave(netId, p, d);
                return true;
            case UnitOrderCommand o when Caves != null && (InCaveSpace(o.X, o.Z) || (o.Target != 0 && Units.Get(o.Target) is { } t && InCaveSpace(t.X, t.Z))):
                Sink?.Send(netId, new NoticeEvent(CaveRules.TextNoWorkers, true)); // workers never enter caves
                return true;
            case PlaceBuildingCommand b when Caves != null && BuildingDatabase.Get(b.Def) is { } def && b.Level == 0
                                             && Footprint.Of(def, b.X, b.Z, b.Rotation) is var f && Caves.BlocksMouth(f.X0, f.Z0, f.X1, f.Z1):
                Sink?.Send(netId, new NoticeEvent(CaveRules.TextMouthBlocked, true)); // 0.31: the way into a cave stays free
                return true;
            default:
                return false;
        }
    }

    void CaveAct(int netId, Player p, CaveCommand c)
    {
        var site = Caves?.Get(c.Cave);
        if (site == null || !site.HasEntrance || HeroIsDown(netId) || p.Vitals.Health <= 0) return;
        double reach = CaveDatabase.Data.UseReach + ReachSlack + PlayerRadius;
        switch (c.Action)
        {
            case CaveAction.Enter:
            {
                if (site.Contains(p.X, p.Z)) return;
                if (!CaveRaidRules.HeroEnters) // 0.53
                {
                    Sink?.Send(netId, new NoticeEvent(CaveRaidRules.TextHeroStays, true));
                    return;
                }
                if (p.Swimming)
                {
                    Sink?.Send(netId, new NoticeEvent(TextInWater, true));
                    return;
                }
                if (Distance(p, site.EntranceX, site.EntranceZ) > reach)
                {
                    Sink?.Send(netId, new NoticeEvent(TextTooFar, true));
                    return;
                }
                int inside = _players.Values.Count(o => o != p && site.Contains(o.X, o.Z));
                var (x, z) = site.InsidePos(inside);
                var s = CaveStates.Of(site.Id);
                FindCave(TeamOf(netId), site.Id); // 0.49
                if (!s.Visited)
                {
                    s.Visited = true;
                    PublishCave(s);
                }
                TravelHero(netId, p, site, x, z, true);
                WakeCave(site); // at once: the monsters are there when the hero arrives
                break;
            }
            case CaveAction.Leave:
            {
                if (!site.Contains(p.X, p.Z)) return;
                var (ex, ez) = site.ExitPos;
                if (Distance(p, ex, ez) > reach)
                {
                    Sink?.Send(netId, new NoticeEvent(TextTooFar, true));
                    return;
                }
                var (ox, oz) = site.OutsidePos;
                (ox, oz) = FreeSpot(ox, oz);
                TravelHero(netId, p, site, ox, oz, false);
                break;
            }
            case CaveAction.OpenChest:
                OpenChest(netId, p, site, reach);
                break;
        }
    }

    void TravelHero(int netId, Player p, CaveSite site, double x, double z, bool inside)
    {
        p.X = x;
        p.Z = z;
        p.Swimming = false;
        foreach (var cs in _combat.Values)
            if (cs.TargetNet == netId) cs.TargetNet = 0;
        Sink?.Send(netId, new CaveTravelEvent(site.Id, inside, x, z));
        PlayerRespawned?.Invoke(netId, x, z); // NetServer: the jump is no implausible move
        CaveTravelled?.Invoke(netId, site.Id, inside);
    }

    void OpenChest(int netId, Player p, CaveSite site, double reach)
    {
        if (!site.Contains(p.X, p.Z)) return;
        var (cx, cz) = site.ChestPos;
        if (Distance(p, cx, cz) > reach)
        {
            Sink?.Send(netId, new NoticeEvent(TextTooFar, true));
            return;
        }
        var s = CaveStates.Of(site.Id);
        if (!s.Cleared)
        {
            Sink?.Send(netId, new NoticeEvent(CaveRules.TextChestLocked, true));
            return;
        }
        if (s.Chest.Count == 0)
        {
            Sink?.Send(netId, new NoticeEvent(CaveRules.TextChestEmpty, false));
            return;
        }
        var items = s.Chest.ToList();
        s.Chest.Clear();
        s.Looted = true;
        TakeChest(netId, p, items, cx, cz);
        PublishCave(s);
    }

    /// <summary>The content of a chest at (cx, cz) goes to the hero, the rest onto the ground beside it.</summary>
    void TakeChest(int netId, Player p, List<ItemStack> items, double cx, double cz)
    {
        var gained = new List<ItemStack>();
        var overflow = new List<ItemStack>();
        foreach (var stack in items)
        {
            int rest = p.Inventory.Add(stack.Item, stack.Count);
            if (stack.Count - rest > 0) gained.Add(new ItemStack(stack.Item, stack.Count - rest));
            if (rest > 0) overflow.Add(new ItemStack(stack.Item, rest));
        }
        if (gained.Count > 0)
        {
            SyncInventory(netId, p);
            foreach (var g in gained) Sink?.Send(netId, new ItemsGainedEvent(g.Item, g.Count, null));
            PublishGained(netId, gained, "cave");
        }
        if (overflow.Count > 0)
        {
            var pile = Piles.Drop(cx, cz + 1.2, overflow);
            if (pile != null) Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
            Sink?.Send(netId, new NoticeEvent(TextInventoryFullDropped, true));
        }
    }

    void DebugCave(int netId, Player p, DebugCaveCommand d)
    {
        var site = Caves?.Get(d.Cave);
        if (site == null) return;
        var run = RunOf(site.Id);
        var s = CaveStates.Of(site.Id);
        switch (d.Op)
        {
            case "kill":
                foreach (var (id, _) in run.Units.ToList())
                {
                    if (id == run.Boss) continue;
                    if (Units.Get(id) is { } u) KillUnit(u, 0, netId);
                }
                break;
            case "boss-low":
                if (CaveBoss(site.Id) is { } b) { b.Damage = CombatRules.MaxHealth(b) * 0.95f; Mark(b); }
                break;
            case "reset":
                SleepCave(site);
                CaveRules.Repopulate(s);
                s.Visited = false;
                PublishCave(s);
                break;
            case "slam": // 0.40: the boss starts this special attack next, at once
            case "sweep":
                if (run.SlamPending) break;
                run.SweepNext = d.Op == "sweep";
                run.SlamTimer = run.Recover = 0;
                break;
            case "respawn-due":
                if (s.Cleared) s.ClearedAt = Changes.Now - CaveDatabase.Data.RespawnSeconds - 1;
                break;
            case "teleport":
                if (site.HasEntrance)
                {
                    var (ox, oz) = site.OutsidePos;
                    TravelHero(netId, p, site, ox, oz, false);
                }
                break;
            case { } op when op.StartsWith("home:") && op.Split(':') is { Length: 3 } at // 0.40 tests: "home:x:z", back from a far cave
                             && double.TryParse(at[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double hx)
                             && double.TryParse(at[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double hz):
                TravelHero(netId, p, site, hx, hz, false);
                break;
        }
    }

    // ---------------------------------------------------------------- instances

    void TickCaves(double dt)
    {
        if (Caves == null) return;
        HookCaves();
        if (!_caveCleaned)
        {
            // Monsters saved with the units of an earlier session: the caves spawn their own when they wake.
            _caveCleaned = true;
            foreach (var u in Units.All.Where(u => CombatRules.IsHostile(u) && InCaveSpace(u.X, u.Z) && !_caveOfUnit.ContainsKey(u.Id)).ToList())
            {
                _combat.Remove(u.Id);
                _hurt.Remove(u.Id);
                RemoveUnit(u.Id);
            }
        }
        _caveScan -= dt;
        if (_caveScan <= 0)
        {
            double step = 0.5 - _caveScan;
            _caveScan = 0.5;
            ScanCaves(step);
        }
        foreach (var (id, run) in _caveRuns)
            if (run.Active && run.Boss != 0) BossStep(Caves.Get(id), run, dt);
        TickCaveRaids(dt); // 0.53 squads of soldiers (GameAuthority.CaveRaids53.cs)
        TickCaveMaps(dt); // 0.34 cave minimap (GameAuthority.CaveMaps.cs)
        TickCaveGates(dt); // 0.42 standing in a mouth or the exit goes through (GameAuthority.CaveGate.cs)
    }

    void ScanCaves(double step)
    {
        var data = CaveDatabase.Data;
        foreach (var site in Caves.Sites)
        {
            if (!site.HasEntrance) continue;
            bool occupied = _players.Values.Any(p => site.Contains(p.X, p.Z));
            _caveRuns.TryGetValue(site.Id, out var run);
            if (occupied)
            {
                if (run != null) run.Empty = 0;
                if (run == null || !run.Active) WakeCave(site);
            }
            else if (run is { Active: true })
            {
                run.Empty += step;
                if (run.Empty >= data.SleepSeconds) SleepCave(site);
            }
            if (!occupied && CaveStates.Get(site.Id) is { } s && CaveRules.RespawnDue(s, Changes.Now, data))
            {
                CaveRules.Repopulate(s);
                PublishCave(s);
            }
        }
    }

    void WakeCave(CaveSite site)
    {
        var run = RunOf(site.Id);
        if (run.Active) return;
        run.Active = true;
        run.Empty = 0;
        var s = CaveStates.Of(site.Id);
        if (EnemyMode == EnemyMode.Off)
        {
            if (!s.Cleared) ClearCave(site, s); // "Aus": no monsters, the treasure waits
            CaveWoke?.Invoke(site.Id, true, 0);
            return;
        }
        var boss = CaveDatabase.Data.Boss ?? new CaveBossDef();
        float health = CaveRules.LevelDef(null, site.Level).Health; // 0.45: stronger and more the farther from the start
        foreach (var sp in site.Monsters)
        {
            if (s.Killed.Contains(sp.Index) || (sp.Boss && s.Cleared)) continue;
            var (x, z) = site.World(sp.X, sp.Z);
            long id = SpawnEnemy(sp.Kind, x, z, x, z, health);
            if (id == 0) continue;
            run.Units[id] = sp.Index;
            _caveOfUnit[id] = site.Id;
            if (sp.Boss)
            {
                run.Boss = id;
                run.SlamTimer = boss.SlamEvery;
                run.SlamPending = run.SweepNext = false;
                run.Recover = 0;
            }
        }
        CaveWoke?.Invoke(site.Id, true, run.Units.Count);
    }

    void SleepCave(CaveSite site)
    {
        if (!_caveRuns.TryGetValue(site.Id, out var run)) return;
        foreach (long id in run.Units.Keys.ToList())
        {
            _combat.Remove(id);
            _hurt.Remove(id);
            _unitsDirty.Remove(id);
            _caveOfUnit.Remove(id);
            RemoveUnit(id);
        }
        int n = run.Units.Count;
        run.Units.Clear();
        run.Active = false;
        run.Boss = 0;
        run.SlamPending = false;
        CaveWoke?.Invoke(site.Id, false, n);
    }

    void OnCaveUnitKilled(Unit u, long byUnit, int byNet)
    {
        if (u == null || !_caveOfUnit.Remove(u.Id, out int cave)) return;
        var site = Caves?.Get(cave);
        if (site == null || !_caveRuns.TryGetValue(cave, out var run)) return;
        if (!run.Units.Remove(u.Id, out int index)) return;
        var s = CaveStates.Of(cave);
        if (!s.Killed.Contains(index)) s.Killed.Add(index);
        if (u.Id == run.Boss)
        {
            run.Boss = 0;
            run.SlamPending = false;
            BossXp49(u, site, byNet); // 0.49
            ClearCave(site, s);
            return;
        }
        PublishCave(s);
    }

    void ClearCave(CaveSite site, CaveState s)
    {
        s.Cleared = true;
        s.ClearedAt = Changes.Now;
        s.Looted = false;
        s.Chest = CaveRules.BossLoot(CaveDatabase.Data, unchecked(Changes.Seed * 131 + site.Id * 7 + (int)Math.Floor(Changes.Now)), site.Level, s.Rumour, site.Theme);
        s.Rumour = false; // 0.49
        PublishCave(s);
        foreach (var (netId, p) in _players)
            if (site.Contains(p.X, p.Z)) Sink?.Send(netId, new NoticeEvent(CaveRules.TextBossDown, false));
        CaveCleared?.Invoke(site.Id, s.Chest);
    }

    /// <summary>
    /// The boss's special attacks: when a hero is close, a warning area for some time, then damage to every hero inside
    /// it. 0.40: the ground slam (circle) and the club sweep (sector in front of him) take turns; he stands still and
    /// keeps his direction meanwhile, so the area stays where it was drawn, and exactly the drawn area hurts.
    /// </summary>
    void BossStep(CaveSite site, CaveRun run, double dt)
    {
        if (site == null) return;
        var u = Units.Get(run.Boss);
        if (u == null) return;
        var boss = CaveDatabase.Data.Boss ?? new CaveBossDef();
        if (run.Recover > 0) run.Recover -= dt;
        if (run.SlamPending)
        {
            run.SlamLeft -= dt;
            if (run.SlamLeft > 1e-6) return;
            run.SlamPending = false;
            run.SlamTimer = boss.SlamEvery;
            run.Recover = BossAttackRules.Recover;
            var c = run.Cast;
            float dmg = (BossAttackRules.KindOf(c.Kind) == BossAttack.Sweep ? boss.SweepDamage : boss.SlamDamage) * EnemyDatabase.Mode(EnemyMode).Damage * CaveDamageFactor(u);
            int hits = 0;
            foreach (var (netId, p) in _players.ToList())
            {
                if (!site.Contains(p.X, p.Z) || HeroIsDown(netId) || p.Vitals.Health <= 0) continue;
                if (!BossAttackRules.InArea(c.X, c.Z, c.Facing, c.Radius, c.Arc, p.X, p.Z)) continue;
                HurtHero(netId, p, dmg, u);
                hits++;
            }
            BossAttackLanded?.Invoke(c, hits);
            return;
        }
        if (run.SlamTimer > 0) run.SlamTimer -= dt;
        if (run.SlamTimer > 0) return;
        if (CombatOf(u).StrikeLeft >= 0) return; // an ordinary blow under way lands first
        Player target = null;
        double best = boss.SlamRange;
        foreach (var (netId, p) in _players)
        {
            if (!site.Contains(p.X, p.Z) || HeroIsDown(netId) || p.Vitals.Health <= 0) continue;
            double d = Dist(p.X, p.Z, u.X, u.Z);
            if (d > best) continue;
            (target, best) = (p, d);
        }
        if (target == null) return;
        bool sweep = run.SweepNext && boss.SweepRadius > 0 && best <= boss.SweepRadius;
        run.SweepNext = !sweep;
        { Face(u, target.X - u.X, target.Z - u.Z); Mark(u); }
        run.Cast = sweep
            ? new BossSlamEvent(u.Id, u.X, u.Z, boss.SweepRadius, Math.Max(0.3f, boss.SweepDelay), (int)BossAttack.Sweep, u.Facing, Math.Clamp(boss.SweepArc, 10f, 360f))
            : new BossSlamEvent(u.Id, u.X, u.Z, boss.SlamRadius, boss.SlamDelay, (int)BossAttack.Slam, u.Facing);
        run.SlamPending = true;
        run.SlamLeft = run.Cast.Seconds;
        foreach (var (netId, p) in _players)
            if (site.Contains(p.X, p.Z)) Sink?.Send(netId, run.Cast);
    }

    /// <summary>0.45: how much harder a monster of a cave hits by the cave's level (1 for everybody else).</summary>
    float CaveDamageFactor(Unit u) => _caveOfUnit.Count > 0 && _caveOfUnit.TryGetValue(u.Id, out int cave) && Caves?.Get(cave) is { } site
        ? CaveRules.LevelDef(null, site.Level).Damage : 1f;

    /// <summary>0.40: a special attack of a boss came down: the attack and how many heroes it hit (tests).</summary>
    public event Action<BossSlamEvent, int> BossAttackLanded;

    /// <summary>0.40: the boss winds up a special attack or recovers from it: he neither walks, turns nor strikes (EnemyStep).</summary>
    bool BossBusy(Unit u) => _caveOfUnit.Count > 0 && _caveOfUnit.TryGetValue(u.Id, out int cave) && _caveRuns.TryGetValue(cave, out var run)
                             && run.Boss == u.Id && (run.SlamPending || run.Recover > 0);
}
