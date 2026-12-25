using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.14 defence (roadmap stage 34; rules and numbers in src/Game/Defense.cs).
//
// Walls: PlaceWallCommand places a dragged line of palisade segments (1×1 buildings, one per cell, each paid
// and - in the game - a construction site of its own; cells that are blocked are skipped). A gate (3×1) is
// placed over wall segments and replaces them (their cost goes back to the stockpile). Walls and closed gates
// block the path search of enemies (HostileNav); gates are open for worker units (UnitNav.Passable) and heroes
// (ObstacleField, PlayerNavigation).
//
// Hit points: Building.Damage (hit points lost; synced with the building upserts only when it changes, batched
// by MarkBuildingDirty). At 0 a building falls (GameAuthority.Ruins.cs: walls, gates and towers vanish, the others leave
// a ruin); only the town centre (stockpile, training, the hero's respawn point) and platforms stop at
// DefenseRules.MinHealthOther, out of order until they are repaired. Damaged finished buildings get a
// repair job under "Bauen" (workers: BuildStep; the hero: HeroBuildCommand) that costs RepairShare of the
// building's cost for a full repair, paid from the stockpile in whole items as it adds up.
//
// Towers: one worker slot (job category "Bauen"); the employed worker goes inside (UnitActivity.Inside; the
// tower shows an archer, Building.Garrison) and the tower shoots the nearest enemy within range every
// DefenseDef.Seconds (ArrowEvent to the players near it). Towers far from every player (> UnitLod.ActiveRadius)
// are resolved roughly: once a second the damage of that second at once, no arrow events. "Alarm" also sends
// workers into free tower slots; "Entwarnung" lets them go back to work.
// 0.34: only Bogenschützen (soldiers) garrison towers – workers have no bow (GameAuthority.TroopControl.cs); the alarm
// sends idle archers near the towers up.
//
// Raids: raiding bandits (GameAuthority.Combat.cs) check whether the raided town centre is walled in
// (Enclosure flood fill, cached until the buildings change). If they stand outside a closed ring they break the
// nearest wall, gate or tower; heroes and workers behind walls are not noticed by enemies outside (wolves never
// attack buildings - they simply cannot get in). Without walls, bandits that reached the village beat on its
// nearest buildings when nobody is there to fight.
public sealed partial class GameAuthority
{
    /// <summary>A building took damage: building, damage dealt, destroyed (tests, logs).</summary>
    public event Action<Building, float, bool> BuildingHit;
    /// <summary>0.51: a unit, a building or a hero of this team was hit, wherever it stands (the hit events reach only players near it).</summary>
    public event Action<int> TeamHit;
    /// <summary>A tower shot: tower, target (tests, logs).</summary>
    public event Action<Building, Unit> ArrowShot;
    /// <summary>A building got repaired: building, hit points given back (tests, logs).</summary>
    public event Action<Building, float> BuildingRepaired;

    sealed class SiegeState
    {
        public long Target;
        public double NextPick;
        public HashSet<long> Skip;
        /// <summary>0.36: when the skipped buildings are tried again (a ram must not give up a wall for good).</summary>
        public double SkipUntil;
    }

    sealed class TowerState
    {
        public double Cooldown;
    }

    readonly Dictionary<long, SiegeState> _siege = new();
    readonly Dictionary<long, TowerState> _towerStates = new();
    readonly Dictionary<(long, string), double> _repairOwed = new();
    readonly Dictionary<string, double> _defenseNotice = new();
    readonly HashSet<long> _alarmGuards = new();
    readonly List<Building> _towers = new();
    readonly List<Unit> _hostileScratch = new();
    readonly Dictionary<long, Enclosure> _enclosures = new();
    double _defenseClock, _towerTimer, _towerListTime = double.NegativeInfinity, _enclosureTime = double.NegativeInfinity;
    long _enclosureStamp = long.MinValue;
    int _towerListCount = -1;
    NavWorld _hostileNav;
    Func<double, double, float> _hostileNavGround;

    const double TowerStep = 0.25, FarTowerStep = 1.0;

    // ---------------------------------------------------------------- commands

    bool HandleDefense(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case PlaceWallCommand c:
                PlaceWall(netId, p, c);
                return true;
            case DebugDamageBuildingCommand d:
                if (!AllowDebugCommands || !float.IsFinite(d.Amount)) return true;
                var b = Buildings.Get(d.BuildingId);
                if (b == null) return true;
                if (d.Amount > 0) HurtBuilding(b, d.Amount, 0);
                else if (b.Damage > 0)
                {
                    b.Damage = Math.Max(0f, b.Damage + d.Amount);
                    MarkBuildingDirty(b);
                }
                return true;
            case DebugRaidCommand r:
                if (!AllowDebugCommands || !double.IsFinite(r.X) || !double.IsFinite(r.Z)) return true;
                int n = Math.Clamp(r.Count, 1, 10);
                for (int i = 0; i < n; i++)
                {
                    var (ox, oz) = UnitRules.FormationOffset(i, n);
                    var u = Units.Get(SpawnEnemy(CombatRules.Bandit, r.X + ox * 1.6, r.Z + oz * 1.6, r.X, r.Z));
                    if (u != null) MakeRaider(u); // raids at once
                }
                return true;
            default:
                return false;
        }
    }

    /// <summary>A dragged wall line: every free cell of the line becomes a segment (paid one by one; stops when the material runs out).</summary>
    void PlaceWall(int netId, Player p, PlaceWallCommand c)
    {
        _heldStock = new HashSet<string>(); // 0.40: the stock goes out once for the whole line (SyncVillage)
        _heldTeam = TeamOf(netId);
        try
        {
            PlaceLine(netId, p, c);
        }
        finally
        {
            ReleaseStock();
        }
    }

    void PlaceLine(int netId, Player p, PlaceWallCommand c)
    {
        var def = BuildingDatabase.Resolve(c.Def); // 0.40: a retired type (building.wall_walk) gives its replacement
        if (!WayRules.IsLine(def)) // 0.37: paths are drawn as lines too (src/Game/Ways.cs)
        {
            BuildRejected(netId, SiteRules.TextInvalid);
            return;
        }
        int team = TeamOf(netId);
        string locked = BuildingLocked(team, def);
        if (locked != null)
        {
            BuildRejected(netId, locked);
            return;
        }
        var positions = FiguresFor(netId, def); // 0.49: the own hero steps aside
        var ground = GroundAt == null ? null : GridGround; // 0.40: heights on the half-metre grid from memory, the preview asked for them already
        int rotation = Math.Abs(c.X1 - c.X0) >= Math.Abs(c.Z1 - c.Z0) ? 0 : 1;
        int placed = 0, replaced = 0;
        var line = new List<Building>(); // 0.36: the whole line goes out in one event (BuildingsPlacedEvent)
        bool clears = SiteFor(def);
        string missing = null;
        int cleared = 0, done = -1;
        var blocked = new LineProblems(); // 0.49: why cells stay empty, told at the end
        var paid = new List<PayPart>(); // of the whole line
        // 0.38: a path line may be wider and fills its diagonal steps (PathLines.Cells); walls stay one cell.
        var cells = WayRules.IsStrip(def) ? PathLines.Cells(c.X0, c.Z0, c.X1, c.Z1, c.Width) : DefenseRules.LineCells(c.X0, c.Z0, c.X1, c.Z1);
        if (PierRules.IsPier(def)) // 0.40: connected to the shore, built outward (GameAuthority.Piers.cs)
        {
            var drawn = cells;
            cells = PierLine(def, cells, rotation, positions);
            foreach (var (cx, cz) in drawn) // 0.49: the pieces that do not join, with their reason
                if (!cells.Contains((cx, cz)) && !LinePieceThere(Buildings, def, Footprint.Of(def, cx, cz, rotation), team))
                    blocked.Add(PlacementProblem(def, cx, cz, rotation, ground, Nodes, Changes, Buildings, positions) ?? PierRules.TextNoShore);
        }
        foreach (var (cx, cz) in cells)
        {
            done++;
            var f = Footprint.Of(def, cx, cz, rotation);
            if (LinePieceThere(Buildings, def, f, team)) continue; // 0.49: a line drawn on from its end
            var info = new SpotInfo(clears);
            string problem = !SiteInReach(netId, p, f) ? BuildRules.TextTooFar
                : PlacementProblem(def, cx, cz, rotation, ground, Nodes, Changes, Buildings, positions, 0, info)
                    ?? (ReplacesForeign(def, f, team) ? DefenseRules.TextForeign : null) ?? LandProblem(netId, f.CenterX, f.CenterZ) ?? ClearingProblem(team, info.Nodes);
            if (problem != null)
            {
                blocked.Add(problem);
                continue;
            }
            if (!BuildRules.CanAfford(def, p.Inventory, Village?.Of(team)))
            {
                missing = PayRules.ShortText(def.Cost, BuildRules.Purse(p.Inventory, Village?.Of(team)), cells.Count - done); // for the rest of the line
                break;
            }
            var part = PayBuildCost(team, def, p.Inventory);
            PayRules.Merge(paid, part);
            replaced += ReplaceWalls(def, f, team); // 0.31: a stone wall line over a palisade replaces it in place
            var building = new Building
            {
                Def = def.Id, X = cx, Z = cz, Rotation = rotation, Level = 0,
                Owner = _buildOwnerIds.TryGetValue(netId, out var pid) ? pid : $"net:{netId}",
                Team = team,
                Construction = SiteFor(def) ? 0f : null,
            };
            NotePaid(building, part);
            ClearForSite(building, info.Nodes); // 0.49 (GameAuthority.SiteClear49.cs)
            cleared += info.Nodes.Count;
            Buildings.Add(building);
            line.Add(building);
            Events?.Publish(new BuildingPlaced(netId, building.Id, building.Def));
            placed++;
        }
        ReleaseStock(); // before the line: clients look at the stock when it arrives
        if (line.Count > 0)
        {
            // 0.36: one event for the whole line (one packet, one sound on the placing client), then the sites call workers.
            Sink?.Broadcast(new BuildingsPlacedEvent(line.Select(b => b.Clone()).ToList(), netId));
            foreach (var b in line) TurnTowersAt(b);
            ClearingStarts(netId, team, cleared);
            OnSitesPlaced(line);
        }
        if (placed > 0) SyncInventory(netId, p);
        TellPaid(netId, paid);
        if (DefenseRules.LineNotice(def, placed, blocked, missing) is { } notice) BuildRejected(netId, notice); // 0.49: nothing stays empty without a word
        WallPlaced?.Invoke(netId, placed);
        if (replaced > 0) WallsReplaced?.Invoke(netId, replaced);
    }

    /// <summary>0.49: the same line piece stands there already (own, finished or a site): nothing to do and no obstacle.</summary>
    public static bool LinePieceThere(BuildingStore buildings, BuildingDef def, Footprint f, int team) =>
        buildings.Near(f.CenterX, f.CenterZ, 1).Any(b => b.Def == def.Id && b.Level == 0 && VillageRules.TeamOf(b) == team && b.GetFootprint(def).Overlaps(f));

    /// <summary>0.31: lower walls replaced by a placed wall line (player, segments; tests, logs).</summary>
    public event Action<int, int> WallsReplaced;

    /// <summary>A wall line was placed: player, segments (tests, logs).</summary>
    public event Action<int, int> WallPlaced;

    /// <summary>0.31: the spot holds a defence building of another team that this one would replace (not allowed).</summary>
    bool ReplacesForeign(BuildingDef def, Footprint f, int team) => ReplacesForeign(Buildings, def, f, team);

    /// <summary>The same for the build preview (its mirrored buildings).</summary>
    public static bool ReplacesForeign(BuildingStore buildings, BuildingDef def, Footprint f, int team) =>
        def?.Defense != null && buildings.Near(f.CenterX, f.CenterZ, f.W + f.D).Any(b => b.Level == 0 && VillageRules.TeamOf(b) != team && DefenseRules.Replaces(def, BuildingDatabase.Get(b.Def)) && b.GetFootprint().Overlaps(f));

    /// <summary>
    /// A gate (0.31: or a tower, or a wall of a higher tier) goes over defence buildings it replaces
    /// (DefenseRules.Replaces): they are removed, their cost goes back to the team's stockpile. Returns how many.
    /// </summary>
    int ReplaceWalls(BuildingDef def, Footprint f, int team)
    {
        if (def?.Defense == null) return 0;
        var gone = Buildings.Near(f.CenterX, f.CenterZ, f.W + f.D).Where(b => b.Level == 0 && VillageRules.TeamOf(b) == team && DefenseRules.Replaces(def, BuildingDatabase.Get(b.Def)) && b.GetFootprint().Overlaps(f)).ToList();
        var keys = new List<string>();
        foreach (var b in gone)
        {
            Buildings.Remove(b.Id);
            Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
            Events?.Publish(new BuildingRemoved(0, b.Id, b.Def));
            RefundCost(b, team, BuildPriceRules.Refund(b, BuildingDatabase.Get(b.Def)), 1, keys); // 0.39: what was paid; 0.40: what has no room lies beside it
        }
        if (keys.Count > 0) SyncVillage(team, keys.ToArray());
        return gone.Count;
    }

    // ---------------------------------------------------------------- hit points

    /// <summary>Damage to a building by an enemy (or a test): it falls at 0 (GameAuthority.Ruins.cs), only the town centre and platforms stop at MinHealthOther. True = destroyed.</summary>
    public bool HurtBuilding(Building b, float amount, long byUnit)
    {
        if (b == null || !(amount > 0) || Buildings.Get(b.Id) != b) return false;
        var def = BuildingDatabase.Get(b.Def);
        amount = WallDamage(b, def, amount); // 0.15: "wall.health" (GameAuthority.Research.cs)
        float max = DefenseRules.MaxHealth(b); // 0.31: upgraded towers hold more
        float cap = Math.Max(0f, max - DefenseRules.MinHealth(def));
        WonderRules.BeforeHit(b, max); // 0.46
        float before = b.Damage;
        b.Damage = Math.Min(cap, b.Damage + amount);
        float dealt = b.Damage - before;
        bool destroyed = RuinRules.Falls(def) && b.Damage >= max - 1e-3f;
        if (dealt <= 0 && !destroyed) return false;
        var f = b.GetFootprint(def);
        TeamHit?.Invoke(VillageRules.TeamOf(b)); // 0.51
        SendNear(new BuildingHitEvent(b.Id, byUnit, dealt, destroyed, f.CenterX, f.CenterZ), f.CenterX, f.CenterZ);
        if (byUnit != 0) DefenseNotice($"hit:{VillageRules.TeamOf(b)}", DefenseRules.TextWallHit, VillageRules.TeamOf(b), WarningRules.KindAttack, b);
        if (destroyed) DestroyBuilding(b, def);
        else
        {
            MarkBuildingDirty(b);
            if (WonderRules.Is(def) && b.Damage >= cap - 1e-3f) WonderBeaten(b, def); // 0.46: loses a section (GameAuthority.Wonder46.cs)
            if (def?.Id == VillageRules.TownCenter && DefenseRules.Wrecked(b)) DefenseNotice($"towncentre:{VillageRules.TeamOf(b)}", RuinRules.TextTownCentre, VillageRules.TeamOf(b), WarningRules.KindTownCentre, b);
        }
        BuildingHit?.Invoke(b, dealt, destroyed);
        return destroyed;
    }

    /// <summary>A notice to the clan, at most every DefenseRules.NoticeInterval seconds per key (0.43: no longer to everybody).</summary>
    void DefenseNotice(string key, string text, int team, string topic = null, Building at = null)
    {
        if (_defenseNotice.TryGetValue(key, out double last) && _defenseClock - last < DefenseRules.NoticeInterval && _defenseClock >= last) return;
        _defenseNotice[key] = _defenseClock;
        ClanNotice(team, text, topic: topic, x: at?.X, z: at?.Z);
    }

    /// <summary>An event to the players within DefenseRules.EventRadius of (x, z).</summary>
    void SendNear(GameEvent e, double x, double z)
    {
        if (Sink == null) return;
        foreach (var (netId, p) in _players)
            if (PlayerSees(netId, p, x, z, DefenseRules.EventRadius)) Sink.Send(netId, e); // 0.37: or near the camera point
    }

    // ---------------------------------------------------------------- repair

    /// <summary>A damaged finished building gets repaired by the job board (not with the test hooks of the old worker tests).</summary>
    bool SiteOrRepair(Building b) => SiteCheck(b) || (ConstructionSiteOverride == null && (DefenseRules.NeedsRepair(b) || UpgradeRunning(b) || DemolishRules.Running(b))); // 0.15: or an upgrade; 0.34: or a tear-down

    /// <summary>Job board: a repair job is open while the building is damaged and the stockpile holds its materials.</summary>
    bool RepairJobOpen(Building b) => ConstructionSiteOverride == null && DefenseRules.NeedsRepair(b) && RepairAffordable(b);

    bool RepairAffordable(Building b)
    {
        if (Village == null) return true;
        int team = VillageRules.TeamOf(b);
        foreach (var c in BuildingDatabase.Get(b.Def)?.Cost ?? new List<BuildCost>())
            if (c != null && c.Amount > 0 && Village.Count(team, c.Item) < 1) return false;
        return true;
    }

    /// <summary>
    /// Repair work on a damaged building: gives back hit points for <paramref name="seconds"/> of work and pays
    /// the material share from the team's stockpile in whole items. 1 = fully repaired, 0 = progress,
    /// -1 = the stockpile lacks material (nothing done; a notice to <paramref name="netId"/> or everybody).
    /// </summary>
    public int RepairWork(Building b, double seconds, int netId = 0)
    {
        if (b == null || b.Construction != null) return -1;
        if (!DefenseRules.NeedsRepair(b)) return 1;
        if (!(seconds > 0) || !double.IsFinite(seconds)) return 0;
        var def = BuildingDatabase.Get(b.Def);
        int team = VillageRules.TeamOf(b);
        float hp = (float)Math.Min(b.Damage, DefenseRules.RepairPerSecond(def) * seconds * ModifierFactor(team, TechRules.KeyBuild));
        var owed = new List<(string Item, double Owed, int Whole)>();
        foreach (var (item, amount) in DefenseRules.RepairCost(def, hp))
        {
            double o = _repairOwed.GetValueOrDefault((b.Id, item)) + amount;
            owed.Add((item, o, (int)Math.Floor(o + 1e-9)));
        }
        if (Village != null)
            foreach (var (item, _, whole) in owed)
                if (whole > 0 && PayFrom(team, PlayerOf(netId)).Have(item) < whole) // 0.39: the hero may use his backpack
                {
                    string text = string.Format(DefenseRules.TextRepairMissing, $"{ItemDatabase.NameOf(item)} ({PayFrom(team, PlayerOf(netId)).Places(item)})");
                    if (netId != 0) Sink?.Send(netId, new NoticeEvent(text, true));
                    else DefenseNotice($"repair:{team}:{item}", text, team);
                    return -1;
                }
        var keys = new List<string>();
        foreach (var (item, o, whole) in owed)
        {
            if (whole > 0 && Village != null)
            {
                int left = whole - Village.Take(team, item, whole);
                if (left < whole) keys.Add(item);
                if (left > 0 && PlayerOf(netId) is { } hero) // 0.39
                {
                    hero.Inventory.Remove(item, left);
                    SyncInventory(netId, hero);
                }
            }
            _repairOwed[(b.Id, item)] = o - whole;
        }
        if (keys.Count > 0) SyncVillage(team, keys.ToArray());
        b.Damage = Math.Max(0f, b.Damage - hp);
        if (b.Damage < 1f) b.Damage = 0f;
        MarkBuildingDirty(b);
        BuildingRepaired?.Invoke(b, hp);
        return b.Damage <= 0f ? 1 : 0;
    }

    /// <summary>One second of a worker's repair (BuildStep): true when done; no material = the worker goes idle.</summary>
    bool RepairStep(Unit u, Building b)
    {
        int r = RepairWork(b, UnitRules.BuildWorkPerSecond);
        if (r < 0) SetIdle(u);
        return r > 0;
    }

    // ---------------------------------------------------------------- towers

    /// <summary>Archers in a tower right now (workers employed there and inside).</summary>
    public int GarrisonOf(long towerId)
    {
        if (!_employed.TryGetValue(towerId, out var set)) return 0;
        int n = 0;
        foreach (long id in set)
        {
            var u = Units.Get(id);
            if (u != null && u.Order == UnitOrder.Work && u.Target == towerId && u.Activity == UnitActivity.Inside) n++;
        }
        return n;
    }

    /// <summary>The WorkplaceTick of a tower: the archer that arrived climbs in.</summary>
    void TowerWork(Unit u, Building b, double dt)
    {
        if (b.Construction != null || u.Activity == UnitActivity.Inside) return;
        var f = b.GetFootprint();
        Face(u, f.CenterX - u.X, f.CenterZ - u.Z);
        { u.Activity = UnitActivity.Inside; Mark(u); }
    }

    /// <summary>An archer inside a tower (called by StepUnits before the mines): true = stays inside, nothing else this step.</summary>
    bool TowerInsideStep(Unit u)
    {
        if (u.Order != UnitOrder.Work) return false;
        var t = Buildings.Get(u.Target);
        if (t == null || t.Construction != null || !DefenseRules.IsTower(BuildingDatabase.Get(t.Def))) return false;
        JobOf(u).AtWork = true; // also after loading a world with archers inside
        return true;
    }

    void TickDefense(double dt)
    {
        _defenseClock += dt;
        if (Buildings == null || Units == null) return;
        HookRuins();
        _towerTimer += dt;
        if (_towerTimer < TowerStep) return;
        double step = _towerTimer;
        _towerTimer = 0;
        if (_siege.Count > 0 && (long)(_defenseClock / TowerStep) % 40 == 0)
            foreach (long id in _siege.Keys.Where(id => Units.Get(id) == null).ToList()) _siege.Remove(id);
        RefreshTowers();
        if (_towers.Count == 0) return;
        bool hostilesListed = false;
        foreach (var t in _towers)
        {
            if (Buildings.Get(t.Id) != t || t.Construction != null) continue;
            int garrison = GarrisonOf(t.Id);
            if (t.Garrison != garrison)
            {
                t.Garrison = garrison;
                MarkBuildingDirty(t);
            }
            if (!_towerStates.TryGetValue(t.Id, out var st)) _towerStates[t.Id] = st = new TowerState();
            var def = BuildingDatabase.Get(t.Def);
            bool crewless = LateTowerRules.Crewless(def); // 0.46: the Teslaturm (GameAuthority.LateMilitary46.cs)
            if (garrison <= 0 && !crewless || DefenseRules.Wrecked(t)) // 0.36: a tower below 20 % does not shoot
            {
                st.Cooldown = 0;
                continue;
            }
            st.Cooldown -= step;
            if (st.Cooldown > 0) continue;
            if (!hostilesListed)
            {
                hostilesListed = true;
                ListTowerFoes();
            }
            var foes = TowerFoes(VillageRules.TeamOf(t));
            if (crewless)
            {
                TeslaWatch(t, def, foes);
                if (!HasRequiredPower(t))
                {
                    st.Cooldown = 0;
                    continue;
                }
            }
            if (foes.Count == 0)
            {
                st.Cooldown = 0;
                continue;
            }
            var f = t.GetFootprint(def);
            long guard = _employed.TryGetValue(t.Id, out var set) ? set.FirstOrDefault() : 0;
            if (LateTowerRules.IsLate(def))
            {
                if (!LateTowerShot(t, def, st, foes, garrison, guard)) st.Cooldown = 0;
                continue;
            }
            var target = DefenseRules.TowerTarget(f.CenterX, f.CenterZ, TowerRange(t, TowerRules.Range(t, def.Defense)) * SightFactor(t.X, t.Z), foes); // 0.15: "tower.range"; 0.19: fog shortens the sight
            if (target == null)
            {
                st.Cooldown = 0;
                continue;
            }
            double interval = DefenseRules.ShotSeconds(def.Defense, garrison);
            float damage = TowerDamage(t, TowerRules.Damage(t, def.Defense)); // 0.31: tower level; 0.15: "tower.damage" (GameAuthority.Research.cs)
            if (NearAnyPlayer(f.CenterX, f.CenterZ, UnitLod.ActiveRadius))
            {
                st.Cooldown = interval;
                // 0.36: the arrow flies from the top of the tower (over walls) to where the target will be; it hurts when it arrives.
                var (ax, az, flight) = AimAtUnit(f.CenterX, f.CenterZ, target, (def.Height > 0 ? def.Height : 5f) * 0.64 + 0.1);
                SendNear(new ArrowEvent(t.Id, target.Id, Math.Round(ax, 2), Math.Round(az, 2)), f.CenterX, f.CenterZ);
                ArrowShot?.Invoke(t, target);
                float dmg = damage;
                LaunchAtUnit(target, ax, az, flight, hit => HurtUnit(hit, dmg, guard, 0));
                continue;
            }
            // Far from every player: the damage of a second at once, no arrow (coarse simulation).
            st.Cooldown = FarTowerStep;
            damage = (float)(damage * FarTowerStep / interval);
            ArrowShot?.Invoke(t, target);
            if (HurtUnit(target, damage, guard, 0)) TowerFoeGone(target);
        }
    }

    void RefreshTowers()
    {
        if (Buildings.All.Count == _towerListCount && _defenseClock - _towerListTime < 2 && _defenseClock >= _towerListTime) return;
        _towerListCount = Buildings.All.Count;
        _towerListTime = _defenseClock;
        _towers.Clear();
        foreach (var b in Buildings.All)
            if (DefenseRules.IsTower(BuildingDatabase.Get(b.Def))) _towers.Add(b);
    }

    /// <summary>
    /// Alarm on: idle Bogenschützen near the team's towers fill their free places (nearest first); off: they come down
    /// again. 0.34: workers no longer climb towers (they have no bow) – they shelter in the town centre.
    /// </summary>
    void AlarmTowers(int team, bool on)
    {
        if (!on)
        {
            foreach (long id in _alarmGuards)
            {
                var u = Units.Get(id);
                if (u == null || u.Order != UnitOrder.Work || !DefenseRules.IsTower(BuildingDefOf(u.Target))) continue;
                if (MilitaryRules.IsSoldier(u)) TroopIdle(u);
                else SetIdle(u);
            }
            _alarmGuards.Clear();
            return;
        }
        if (!ReferenceEquals(_jobsPrimedFor, Units)) PrimeJobs();
        RefreshTowers();
        foreach (var t in _towers)
        {
            var def = BuildingDatabase.Get(t.Def);
            if (t.Construction != null || VillageRules.TeamOf(t) != team || def == null) continue;
            int free = UpgradeRules.WorkerSlots(t, def) - (_employed.TryGetValue(t.Id, out var set) ? set.Count : 0); // 0.31: upgraded towers hold more
            if (free <= 0) continue;
            var archers = IdleArchersNear(t, def, MilitaryRules.GarrisonCallRange).Take(free).ToList();
            foreach (var u in archers)
            {
                Reset(u, UnitOrder.Work);
                u.Target = t.Id;
                u.Activity = UnitActivity.Idle;
                (u.Patrol, u.PatrolIndex) = (null, 0);
                Employ(u, t.Id);
                _alarmGuards.Add(u.Id);
                _unitsDirty.Add(u.Id);
            }
        }
    }

    // ---------------------------------------------------------------- enemies and walls

    /// <summary>Path-search world of enemies: like the workers' but gates stay closed (no shared path cache).</summary>
    NavWorld HostileNav()
    {
        if (_hostileNav != null && _hostileNav.Buildings == Buildings && _hostileNavGround == GroundAt) return _hostileNav;
        _hostileNavGround = GroundAt;
        return _hostileNav = new NavWorld
        {
            Ground = UnitGround(),
            Natural = ObstacleAt,
            Buildings = Buildings,
            Radius = UnitRules.Radius,
            WaterLevel = WaterLevel,
        };
    }

    /// <summary>Workers walk through gates (UnitNav.Passable).</summary>
    static bool FriendlyPasses(Building b) => DefenseRules.IsGate(BuildingDatabase.Get(b?.Def));

    /// <summary>The walls around a town centre (cached until the buildings change; looked at most twice a second).</summary>
    public Enclosure EnclosureOf(Building townCentre)
    {
        if (townCentre == null) return null;
        RefreshEnclosures(force: true);
        if (!_enclosures.TryGetValue(townCentre.Id, out var e))
            _enclosures[townCentre.Id] = e = Enclosure.Compute(townCentre, Buildings.All);
        return e;
    }

    readonly List<Enclosure> _enclosed = new();

    /// <summary>Recomputes the enclosures of every finished town centre when the buildings changed (looked at most twice a second).</summary>
    void RefreshEnclosures(bool force = false)
    {
        if (!force && _defenseClock - _enclosureTime < 0.5 && _defenseClock >= _enclosureTime && _enclosureStamp != long.MinValue) return;
        _enclosureTime = _defenseClock;
        long stamp = Buildings.All.Count;
        foreach (var b in Buildings.All) stamp = unchecked(stamp * 31 + b.Id * 7 + b.X * 13 + b.Z * 17 + b.Rotation + (b.Construction == null ? 1 : 0));
        if (stamp == _enclosureStamp) return;
        _enclosureStamp = stamp;
        _enclosures.Clear();
        _enclosed.Clear();
        foreach (var b in Buildings.All)
        {
            if (b.Def != VillageRules.TownCenter || b.Construction != null) continue;
            var e = Enclosure.Compute(b, Buildings.All);
            _enclosures[b.Id] = e;
            if (e.Enclosed) _enclosed.Add(e);
        }
    }

    /// <summary>
    /// True if walls lie between the enemy and (x, z): one of them inside a walled-in village, the other outside.
    /// Enemies do not notice heroes and workers behind walls (Acquire in GameAuthority.Combat.cs).
    /// </summary>
    public bool BehindWalls(Unit enemy, double x, double z)
    {
        if (enemy == null || Buildings == null || FlightRules.Flies(enemy)) return false; // 0.46
        RefreshEnclosures();
        foreach (var e in _enclosed)
            if (e.Contains(x, z) != e.Contains(enemy.X, enemy.Z)) return true;
        return false;
    }

    /// <summary>
    /// A raiding bandit without a hero or worker to fight: outside a walled-in village it breaks the nearest wall,
    /// gate or tower; in an open village it beats on the nearest building. True = this step is handled.
    /// </summary>
    bool SiegeStep(Unit u, UnitBrain b, CombatState c, EnemyKindDef kind, double dt)
    {
        if (!CombatRules.IsBanditKind(u.Kind)) return false; // 0.33: warband warriors, archers and rams too
        if (!_siege.TryGetValue(u.Id, out var s)) _siege[u.Id] = s = new SiegeState();
        if (s.Skip is { Count: > 0 } && _defenseClock >= s.SkipUntil) s.Skip.Clear(); // 0.36
        if (kind.Siege && UnstickRam(u, b, s, kind)) return true; // 0.36: a ram inside a wall gets out and rams it
        var target = s.Target != 0 ? Buildings.Get(s.Target) : null;
        if (target == null || _defenseClock >= s.NextPick || _defenseClock < s.NextPick - 10)
        {
            s.NextPick = _defenseClock + 3;
            target = PickSiegeTarget(u, s);
            s.Target = target?.Id ?? 0;
        }
        if (target == null) return false;
        var def = BuildingDatabase.Get(target.Def);
        var f = target.GetFootprint(def);
        double reach = kind.Reach + kind.Radius + 0.3;
        c.Running = true;
        if (f.DistanceTo(u.X, u.Z) <= reach)
        {
            StopWalking(b);
            u.Activity = UnitActivity.Work;
            double hx = Math.Clamp(u.X, f.X0, f.X1), hz = Math.Clamp(u.Z, f.Z0, f.Z1);
            Face(u, hx - u.X, hz - u.Z);
            if (c.Cooldown <= 0 && c.StrikeLeft < 0)
            {
                c.Cooldown = kind.AttackSeconds;
                StartStrike(u, c, kind, 0, 0, target.Id); // 0.32: the blow lands when the swing hits (ResolveStrike, GameAuthority.Combat.cs)
            }
            return true;
        }
        var (sx, sz) = kind.Siege ? RamRules.PushOut(f, u.X, u.Z, kind.Radius) : StandAt(u, f); // 0.36: the ram's body stays outside the wall
        if (Walk(u, b, sx, sz, 0.2, dt) == WalkResult.Failed)
        {
            if (s.Skip is not { Count: > 0 }) s.SkipUntil = _defenseClock + 20;
            (s.Skip ??= new HashSet<long>()).Add(target.Id);
            s.Target = 0;
            s.NextPick = _defenseClock + 1;
        }
        return true;
    }

    readonly List<Building> _ramNear = new();

    /// <summary>0.36: rams pushed out of a wall (tests, logs).</summary>
    public int RamsUnstuck { get; private set; }

    /// <summary>
    /// 0.36 (playtest: "the bandits' ram got stuck in the middle of the wall and did not attack it"): a ram whose body
    /// sits inside a wall, gate or other blocking building is put beside its nearest outside face (away from the town
    /// centre) and takes that building as its target (it rams it from there). True = moved this step.
    /// </summary>
    bool UnstickRam(Unit u, UnitBrain b, SiegeState s, EnemyKindDef kind)
    {
        Buildings.Near(u.X, u.Z, 4 + kind.Radius, _ramNear);
        Building stuck = null;
        Footprint sf = default;
        foreach (var bl in _ramNear)
        {
            if (bl.Level != 0) continue;
            var def = BuildingDatabase.Get(bl.Def);
            if (!DefenseRules.Blocks(def, friendly: false)) continue;
            var f = bl.GetFootprint(def);
            if (!RamRules.Stuck(f, u.X, u.Z, kind.Radius)) continue;
            stuck = bl;
            sf = f;
            break;
        }
        if (stuck == null) return false;
        var tc = RaidCentre(u);
        bool side = tc != null;
        double away = 0, awayZ = 0;
        if (side)
        {
            var tf = tc.GetFootprint();
            (away, awayZ) = (sf.CenterX + (sf.CenterX - tf.CenterX), sf.CenterZ + (sf.CenterZ - tf.CenterZ));
        }
        // Not along a wall line into its next segment: that one would push it on, segment by segment.
        bool InBuilding(double px, double pz)
        {
            Buildings.Near(px, pz, 4 + kind.Radius, _ramNear);
            foreach (var o in _ramNear)
            {
                if (o.Level != 0 || o.Id == stuck.Id) continue;
                var od = BuildingDatabase.Get(o.Def);
                if (DefenseRules.Blocks(od, friendly: false) && RamRules.Stuck(o.GetFootprint(od), px, pz, kind.Radius)) return true;
            }
            return false;
        }
        var (x, z) = RamRules.PushOut(sf, u.X, u.Z, kind.Radius, side, away, awayZ, InBuilding);
        StopWalking(b);
        { (u.X, u.Z) = (x, z); Mark(u); }
        RamsUnstuck++;
        if (DefenseRules.Destructible(BuildingDatabase.Get(stuck.Def)))
        {
            s.Target = stuck.Id;
            s.Skip?.Remove(stuck.Id);
            s.NextPick = _defenseClock + 3;
        }
        MilitaryChanged?.Invoke(FormattableString.Invariant($"ram #{u.Id} was inside #{stuck.Id} {stuck.Def}: out to ({x:0.0}, {z:0.0})"));
        return true;
    }

    Building PickSiegeTarget(Unit u, SiegeState s)
    {
        var tc = RaidCentre(u);
        if (tc == null) return null;
        int team = VillageRules.TeamOf(tc);
        var tf = tc.GetFootprint();
        var e = EnclosureOf(tc);
        bool walled = e.Enclosed && !e.Contains(u.X, u.Z) && !FlightRules.Flies(u); // 0.46: drones fly over it
        if (!walled && tf.DistanceTo(u.X, u.Z) > DefenseRules.RaidBuildingRadius * 0.6) return null; // on its way to the village
        Building best = null, any = null;
        double bestD = double.MaxValue, anyD = double.MaxValue;
        foreach (var b in Buildings.All)
        {
            if (b.Level != 0 || VillageRules.TeamOf(b) != team || (s.Skip != null && s.Skip.Contains(b.Id))) continue;
            var def = BuildingDatabase.Get(b.Def);
            if (!DefenseRules.Blocks(def, friendly: false)) continue;
            var f = b.GetFootprint(def);
            double fromTc = f.DistanceTo(tf.CenterX, tf.CenterZ);
            if (fromTc > (walled ? DefenseRules.EnclosureRadius : DefenseRules.RaidBuildingRadius)) continue;
            double d = f.DistanceTo(u.X, u.Z);
            if (def?.Defense != null && d < bestD) // walls, gates, towers (0.37: not portals, which are destructible too)
            {
                bestD = d;
                best = b;
            }
            if (d < anyD)
            {
                anyD = d;
                any = b;
            }
        }
        // Walled in: the nearest wall, gate or tower (a ring closed by houses: the nearest building of it).
        return walled ? best ?? any : any;
    }

    // ---------------------------------------------------------------- tests and tours

    /// <summary>Tests and tours: removes trees and rocks whose trunk touches one of the cells (a clear line for a wall). Returns how many.</summary>
    public int DebugClearNodes(IEnumerable<(int X, int Z)> cells)
    {
        if (Nodes == null || cells == null) return 0;
        int n = 0;
        var done = new HashSet<ResourceId>();
        foreach (var (x, z) in cells)
        {
            var f = new Footprint(x, z, 1, 1);
            foreach (var (id, facts) in Nodes.Near(x + 0.5, z + 0.5, 2.5))
            {
                if (facts.Def == null || Changes.IsDepleted(id) || !done.Add(id)) continue;
                if (f.DistanceTo(facts.X, facts.Z) >= facts.ReachRadius + BuildRules.Clearance) continue;
                Changes.Harvest(id, facts.MaxUnits, facts.RegenPerHour, facts.MaxUnits + 10);
                ForgetObstacles(facts.X, facts.Z);
                Changes.TryGet(id, out var state);
                Sink?.Broadcast(new NodeChangedEvent(id, state, 0, NodeFx.None, facts.X, facts.Z));
                n++;
            }
        }
        return n;
    }
}
