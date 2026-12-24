using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.36 combat playtest: tour step "combat36" and the multiplayer step "projectiles" (src/Game/Combat36.cs,
// GameAuthority.Projectiles.cs, GameAuthority.Respawn.cs).
public partial class Main
{
    /// <summary>
    /// Tour step "combat36" on open level ground away from the village: (1) the hero's spear thrusts and hits from its
    /// reach, a Speerträger thrusts too, the tooltip shows "Angriffsreichweite"; (2) the hero's arrow hurts a wolf only when
    /// it arrives, and misses a wolf that jumped away; (3) a wall between an archer and a wolf: no shot, without the wall the
    /// archer shoots; (4) a defeated hero stands up away from bandits at the town centre, with the protection shown;
    /// (5) a bandit ram inside a wall gets out. Prints "[auto] combat36: … ok=…"; restores everything it changes.
    /// </summary>
    async Task TourCombat36(string dir)
    {
        var p = _world?.Player;
        if (p == null || _authority == null)
        {
            GD.Print("[auto] combat36: setup ok=False (no player or authority)");
            return;
        }
        const int me = NetConst.HostNetId, team = VillageRules.DefaultTeam;
        var mode0 = _authority.EnemyMode;
        var inv = _session.Inventory;
        string weapon0 = inv.Gear(GearRules.Weapon).Item;
        var placed = new List<long>();
        var spawned = new List<long>();
        var rig = _world.Rig;
        var v = _authority.VitalsOf(me);
        var bag = MakeBagRoom49(inv, 4); // 0.49: a full bag takes no arrows, and the bow does not shoot
        void Heal() => v?.Set(Math.Max(v.Food, 80), Math.Max(v.Water, 80), 100);
        try
        {
            _authority.ClearEnemies();
            await WaitFor(() => !_authority.HeroIsDown(me), GameAuthority.HeroDownSeconds + 10);
            Heal();
            var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team && b.Construction == null);
            var tf = tc?.GetFootprint() ?? new Footprint((int)p.WorldX, (int)p.WorldZ, 1, 1);
            var palDef = BuildingDatabase.Get(DefenseRules.Palisade);
            var open = OpenGround(palDef, tf.CenterX + 45, tf.CenterZ + 45, 12, 180, noUnits: true);
            double ox = open?.X ?? p.WorldX + 30, oz = open?.Z ?? p.WorldZ;
            _world.TeleportPlayer(ox - 6, oz);
            rig.RotateTo(0f);
            rig.ZoomTo(10f, 40f);
            rig.SnapToTarget();
            await Wait(0.6);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            _authority.EnemyMode = EnemyMode.Peaceful; // the wolves stand still (and flee when hit)

            // (1) Spear: the hero thrusts from 2.5 m, a Speerträger thrusts, the tooltip names the reach.
            _authority.EnemyMode = EnemyMode.Peaceful;
            _authority.Handle(me, new DebugGearCommand(GearRules.Weapon, GearRules.Spear));
            await WaitFor(() => inv.Gear(GearRules.Weapon).Item == GearRules.Spear, 3);
            // A target that stands still and never comes close by itself: a bandit ram (not raiding) 3.4 m away – within the
            // spear's reach (2.5 m + bodies), beyond a sword's.
            long wolf = _authority.SpawnEnemy(WarbandRules.BanditRam, p.WorldX + 3.4, p.WorldZ, p.WorldX + 3.4, p.WorldZ);
            spawned.Add(wolf);
            int hits0 = p.HitsSent;
            double hitDist = -1;
            bool thrusting = false;
            double hx0 = p.WorldX, hz0 = p.WorldZ;
            var track = new System.Text.StringBuilder(); // hero, ram, distance (for a failed run)
            p.StartAttack(wolf);
            await WaitFor(() =>
            {
                Heal();
                if (_session.Units.Get(wolf) is { } tu && track.Length < 900) track.Append(Inv($" h{Dist(hx0, hz0, p.WorldX, p.WorldZ):0.00} r{tu.X - hx0:0.00},{tu.Z - hz0:0.00} d{Dist(p.WorldX, p.WorldZ, tu.X, tu.Z):0.00};"));
                if (p.HeroModel?.Thrusts == true) thrusting = true;
                if (p.HitsSent > hits0 && hitDist < 0 && _session.Units.Get(wolf) is { } wu) hitDist = Dist(p.WorldX, p.WorldZ, wu.X, wu.Z);
                return hitDist >= 0;
            }, 12);
            await Wait(0.25);
            await Shot(dir, "combat36_spear_hero");
            p.StopAttack();
            float reach = CombatRules.HeroWeapon(inv).Reach;
            bool heroOk = thrusting && hitDist > 2.7 && Math.Abs(reach - ItemDatabase.Get(GearRules.Spear).Reach) < 1e-3;
            GD.Print(Inv($"[auto] combat36: hero spear reach {reach:0.0} m, thrust {thrusting}, first hit from {hitDist:0.00} m ok={heroOk}"));
            if (!heroOk) GD.Print($"[auto] combat36 track:{track}");

            if (_authority.Units.Get(wolf) != null) _authority.RemoveUnit(wolf);
            var sp = _authority.SpawnSoldier(team, MilitaryRules.Spearman, ox + 2, oz + 3);
            spawned.Add(sp.Id);
            long wolf2 = _authority.SpawnEnemy(CombatRules.Wolf, ox + 4.2, oz + 3, ox + 4.2, oz + 3);
            spawned.Add(wolf2);
            _authority.EnemyMode = EnemyMode.Normal;
            _authority.Handle(me, new UnitOrderCommand(new List<long> { sp.Id }, UnitOrder.Attack, ox + 4.2, oz + 3, null, wolf2));
            bool soldierThrust = await WaitFor(() =>
            {
                Heal();
                var m = _world.Units?.ModelOf(sp.Id);
                return m != null && m.Thrusts && m.Striking && m.WorkPhase > 0.45f && m.WorkPhase < 0.7f;
            }, 12);
            await Shot(dir, "combat36_spear_soldier");
            string stats = MilitaryRules.StatsText(MilitaryRules.Get(MilitaryRules.Spearman));
            var tip = new ItemTooltip { Name = "Combat36Tip", Position = new Vector2(420, 160) };
            _hud.AddChild(tip);
            tip.SetItem(new ItemStack(GearRules.Spear, 1));
            await Frames(3);
            bool tipText = LabelsOf(tip).Any(t => t.Contains("Angriffsreichweite 2,5 m"));
            await Shot(dir, "combat36_spear_tooltip");
            tip.QueueFree();
            GD.Print(Inv($"[auto] combat36: Speerträger thrust {soldierThrust}, stats '{stats}', tooltip reach {tipText} ok={soldierThrust && tipText && stats.Contains("Angriffsreichweite")}"));
            _authority.EnemyMode = EnemyMode.Peaceful;
            foreach (long id in spawned) if (_authority.Units.Get(id) != null) _authority.RemoveUnit(id);
            spawned.Clear();

            // (2) The hero's arrow hurts on arrival; a wolf that jumps away is missed.
            _authority.Handle(me, new DebugGearCommand(GearRules.Weapon, GearRules.Bow));
            _authority.Handle(me, new DebugHeroItemsCommand(GearRules.Arrows, 10));
            await WaitFor(() => inv.Gear(GearRules.Weapon).Item == GearRules.Bow && inv.Count(GearRules.Arrows) > 0, 3);
            _world.TeleportPlayer(ox - 6, oz);
            await Wait(0.3);
            long w3 = _authority.SpawnEnemy(CombatRules.Wolf, p.WorldX + 12, p.WorldZ, p.WorldX + 12, p.WorldZ);
            spawned.Add(w3);
            // 0.37: the flight in simulation ticks (GameEvent.Tick of the arrow and of the damage), ±1 tick.
            long arrowAt = -1, hitAt = -1;
            double arrowDist = 0;
            void OnArrow(GameEvent e)
            {
                if (e is TroopArrowEvent { Unit: 0 } a && a.Target == w3 && arrowAt < 0) (arrowAt, arrowDist) = (a.Tick, Dist(a.FromX, a.FromZ, a.ToX, a.ToZ));
                else if (e is CombatHitEvent h && h.Target == w3 && arrowAt >= 0 && hitAt < 0) hitAt = h.Tick;
            }
            // 0.37: the hero must not still be fighting (the spear test's attack walked him onto the new wolf: a 0 m shot)
            p.StopAttack();
            // ... and his last spear blow must lie one bow cycle back (the authority ignores faster hits silently: no arrow)
            await Wait(CombatRules.MinHitInterval * CombatRules.HeroWeapon(inv).Seconds + 0.2);
            _authority.UpdatePosition(me, p.WorldX, p.WorldZ, false); // the shot starts where the hero stands now
            _session.Actions.EventReceived += OnArrow;
            string shotAt = _authority.Units.Get(w3) is { } w3u ? Inv($"hero ({p.WorldX:0.0}, {p.WorldZ:0.0}) wolf ({w3u.X:0.0}, {w3u.Z:0.0})") : "no wolf";
            _session.Actions.Send(new HitEnemyCommand(w3));
            await WaitFor(() => hitAt >= 0, 3);
            _session.Actions.EventReceived -= OnArrow;
            double flight = ProjectileRules.FlightSeconds(arrowDist);
            bool timed = arrowAt >= 0 && hitAt >= 0 && TicksMatch(hitAt - arrowAt, flight);
            await Wait(1.5);
            int missed = _authority.ProjectilesMissed;
            if (_authority.Units.Get(w3) is { } wolf3)
            {
                (wolf3.X, wolf3.Z) = (p.WorldX + 12, p.WorldZ);
                _session.Actions.Send(new HitEnemyCommand(w3));
                await Frames(1);
                wolf3.X += 4;
                wolf3.Z += 3;
            }
            await WaitFor(() => _authority.ProjectilesMissed > missed, 2);
            bool dodged = _authority.ProjectilesMissed > missed;
            GD.Print(Inv($"[auto] combat36: hero arrow {arrowDist:0.0} m, damage after {hitAt - arrowAt} ticks (flight {flight:0.00} s = {Math.Ceiling(flight / GameAuthority.TickSeconds - 1e-6):0} ticks), moved wolf missed {dodged}, shot from {shotAt} ok={timed && dodged}"));
            foreach (long id in spawned) if (_authority.Units.Get(id) != null) _authority.RemoveUnit(id);
            spawned.Clear();

            // (3) A wall between an archer and a wolf: no shot; the hero's bow neither. Without the wall: shot.
            int wz = (int)Math.Floor(oz) + 4;
            for (int x = (int)Math.Floor(ox) - 11; x <= (int)Math.Floor(ox) + 11; x++)
                placed.Add(TourWall(x, wz, team));
            var archer = _authority.SpawnSoldier(team, MilitaryRules.Archer, ox, oz - 2);
            spawned.Add(archer.Id);
            long w4 = _authority.SpawnEnemy(CombatRules.Wolf, ox + 1, oz + 9, ox + 1, oz + 9);
            spawned.Add(w4);
            _world.TeleportPlayer(ox - 3, oz - 3);
            rig.SnapToTarget();
            int archerArrows = 0;
            void OnArcher(GameEvent e)
            {
                if (e is TroopArrowEvent a && a.Unit == archer.Id) archerArrows++;
            }
            _session.Actions.EventReceived += OnArcher;
            // The wolf roams around its home; in the long tour it wandered out of the archer's range (16 m) and the hero's
            // bow before the shots. Keep it on its spot behind the wall.
            void PinWolf()
            {
                if (_authority.Units.Get(w4) is { } wu) (wu.X, wu.Z) = (ox + 1, oz + 9);
                (archer.X, archer.Z) = (ox, oz - 2); // the archer stays on its side of the wall too (r36b: it walked to -12 m)
            }
            for (int i = 0; i < 5; i++)
            {
                PinWolf();
                await Wait(0.5); // the wall cache refreshes within 2 s
            }
            PinWolf();
            int blocked0 = _authority.ShotsBlocked, arrows0 = inv.Count(GearRules.Arrows);
            archerArrows = 0;
            _session.Actions.Send(new HitEnemyCommand(w4));
            for (int i = 0; i < 6; i++)
            {
                PinWolf();
                await Wait(0.5);
            }
            bool heroBlocked = _authority.ShotsBlocked > blocked0 && inv.Count(GearRules.Arrows) == arrows0;
            var w4u = _authority.Units.Get(w4);
            string diag = w4u == null ? "wolf gone" : Inv($"wolf at ({w4u.X - ox:0.0}, {w4u.Z - oz:0.0}) dmg {w4u.Damage:0}, archer at ({archer.X - ox:0.0}, {archer.Z - oz:0.0}), line blocked {_authority.ShotBlocked(archer.X, archer.Z, w4u.X, w4u.Z)}, walls {placed.Count(id => _session.Buildings.Get(id) != null)}, arrows {archerArrows}, blocked shots {_authority.ShotsBlocked - blocked0}");
            // 0.44: only the archer's own arrows count (r44d: the wolf took 6 damage with 0 archer arrows: another unit of the
            // long tour, e.g. a soldier of an earlier step, reached it; a blocked archer shot sends no arrow event).
            bool archerHeld = archerArrows == 0;
            await Shot(dir, "combat36_wall_blocks");
            RemoveTourWalls(placed);
            placed.Clear();
            bool shootsFree = await WaitFor(() =>
            {
                PinWolf();
                return archerArrows > 0;
            }, 8);
            _session.Actions.EventReceived -= OnArcher;
            GD.Print("[auto] combat36: wall test " + diag);
            GD.Print(Inv($"[auto] combat36: wall between – archer held {archerHeld}, hero bow blocked {heroBlocked}; wall gone – archer shoots {shootsFree} ok={archerHeld && heroBlocked && shootsFree}"));
            foreach (long id in spawned) if (_authority.Units.Get(id) != null) _authority.RemoveUnit(id);
            spawned.Clear();

            // (4) Respawn: bandits stand at the old spot south of the town centre; the hero stands up away from them, shielded.
            if (tc != null)
            {
                _world.TeleportPlayer(tf.CenterX, tf.Z1 + 2);
                rig.SnapToTarget();
                await Wait(0.4);
                for (int i = 0; i < 4; i++)
                    spawned.Add(_authority.SpawnEnemy(CombatRules.Bandit, tf.CenterX - 3 + i * 2, tf.Z1 + 3, tf.CenterX - 3 + i * 2, tf.Z1 + 3));
                int resp0 = p.Respawns;
                (double X, double Z, bool Safe) spot = (0, 0, false);
                void OnSpot(int n, double x, double z, bool safe)
                {
                    if (n == me) spot = (x, z, safe);
                }
                _authority.HeroRespawnedSafe += OnSpot;
                _authority.DebugHurtHero(me, 10000);
                bool stood = await WaitFor(() => p.Respawns > resp0, GameAuthority.HeroDownSeconds + 8);
                _authority.HeroRespawnedSafe -= OnSpot;
                await Frames(3);
                double nearest = spawned.Select(id => _authority.Units.Get(id)).Where(u => u != null).Select(u => Dist(u.X, u.Z, p.WorldX, p.WorldZ)).DefaultIfEmpty(999).Min();
                bool shield = SpawnShield.Of(p) != null;
                bool prot = _authority.HeroProtected(me);
                float hp = v?.Health ?? 0;
                _authority.DebugHurtHero(me, 10);
                bool warded = (v?.Health ?? 0) >= hp;
                rig.SnapToTarget();
                await Wait(0.4);
                await Shot(dir, "combat36_respawn_shield");
                GD.Print(Inv($"[auto] combat36: respawn stood {stood} at {nearest:0.0} m from the bandits (safe {spot.Safe}), {tf.DistanceTo(p.WorldX, p.WorldZ):0.0} m from the town centre, shield {shield}, protected {prot}, hit warded {warded} ok={stood && nearest > RespawnRules.SafeRadius && spot.Safe && shield && prot && warded}"));
                foreach (long id in spawned) if (_authority.Units.Get(id) != null) _authority.RemoveUnit(id);
                spawned.Clear();
                await WaitFor(() => !_authority.HeroProtected(me), RespawnRules.ProtectSeconds + 1);
                Heal();
            }
            else GD.Print("[auto] combat36: respawn – no town centre ok=False");

            // (5) A bandit ram inside a wall gets out to the outside face.
            _authority.EnemyMode = EnemyMode.Normal;
            int rz = (int)Math.Floor(oz) + 4;
            for (int x = (int)Math.Floor(ox) - 4; x <= (int)Math.Floor(ox) + 4; x++)
                placed.Add(TourWall(x, rz, team));
            _world.TeleportPlayer(ox - 6, oz - 4);
            rig.SnapToTarget();
            await Wait(0.3);
            int unstuck0 = _authority.RamsUnstuck;
            // 0.49: its home is the own town centre: a raider without a raid behind it goes for the town centre nearest to its home,
            // and the one of a clan nobody plays (left by an earlier step 150 m away) makes it pause and walk home instead.
            long ramId = _authority.SpawnEnemy(WarbandRules.BanditRam, Math.Floor(ox) + 0.5, rz + 0.5, tc == null ? ox : tf.CenterX, tc == null ? oz + 40 : tf.Z1 + 3);
            spawned.Add(ramId);
            if (_authority.Units.Get(ramId) is { } ram)
            {
                ram.Source = (long)Math.Floor(_session.Changes.Now);
                ram.Want = WarbandRules.Want;
            }
            bool out_ = await WaitFor(() => _authority.RamsUnstuck > unstuck0, 4);
            var r = _authority.Units.Get(ramId);
            bool outside = r != null && placed.Select(id => _session.Buildings.Get(id)).Where(b => b != null).All(b => !RamRules.Stuck(b.GetFootprint(), r.X, r.Z, 0.8));
            await Wait(0.6);
            await Shot(dir, "combat36_ram_out");
            GD.Print(Inv($"[auto] combat36: ram in the wall pushed out {out_} to ({r?.X:0.0}, {r?.Z:0.0}), outside every wall {outside} ok={out_ && outside}"));
            if (!out_)
            {
                var near = _session.Buildings.All.Where(b => b.Def == VillageRules.TownCenter).OrderBy(b => r == null ? 0 : b.GetFootprint().DistanceTo(r.AnchorX, r.AnchorZ)).FirstOrDefault();
                GD.Print(Inv($"[auto] combat36: ram order {r?.Order} {r?.Activity}, home ({r?.AnchorX:0}, {r?.AnchorZ:0}), town centre nearest to it #{near?.Id} of clan {near?.Team} (played {near != null && _authority.ClanOnline(VillageRules.TeamOf(near))}), mode {_authority.EnemyMode}"));
            }
        }
        catch (Exception e)
        {
            GD.Print($"[auto] combat36: failed {e.Message} ok=False");
        }
        finally
        {
            foreach (long id in spawned) if (_authority.Units.Get(id) != null) _authority.RemoveUnit(id);
            RemoveTourWalls(placed);
            _authority.EnemyMode = mode0;
            _authority.Handle(me, new DebugGearCommand(GearRules.Weapon, weapon0));
            GiveBack49(inv, bag);
            Heal();
        }
        GD.Print("[auto] combat36: done");
    }

    /// <summary>A finished palisade cell for the tour (in the store and shown).</summary>
    long TourWall(int x, int z, int team)
    {
        var b = _session.Buildings.Add(new Building { Def = DefenseRules.Palisade, X = x, Z = z, Team = team });
        _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
        return b.Id;
    }

    /// <summary>
    /// Takes the tour's palisade cells away the way <see cref="TourWall"/> put them (no hero command: the line is wider
    /// than the hero's build reach and a RemoveBuildingCommand out of reach is refused, so walls stayed for later steps).
    /// </summary>
    void RemoveTourWalls(IEnumerable<long> ids)
    {
        foreach (long id in ids)
            if (_session.Buildings.Remove(id))
                _authority.Sink?.Broadcast(new BuildingRemovedEvent(id, 0));
    }

    static IEnumerable<string> LabelsOf(Node n)
    {
        if (n is Label l) yield return l.Text;
        if (n is RichTextLabel rl) yield return rl.Text;
        foreach (var c in n.GetChildren())
            foreach (var t in LabelsOf(c)) yield return t;
    }

    /// <summary>
    /// MP step "projectiles" (role a): the client's hero shoots a wolf with the bow on the server – the damage reaches the
    /// client only when the arrow arrived (one flight after the arrow event). Prints "[mp] combat36: … ok=…".
    /// </summary>
    async Task MpCombat36()
    {
        var p = _world.Player;
        var store = _session.Units;
        var inv = _session.Inventory;
        string weapon0 = inv.Gear(GearRules.Weapon).Item;
        // 0.37: the flight in the server's simulation ticks (GameEvent.Tick of the arrow and of the damage), ±1 tick:
        // no frame or wall time, so a loaded machine changes nothing.
        long arrowAt = -1, hitAt = -1;
        double arrowDist = 0;
        long wolfId = 0;
        void OnEvent(GameEvent e)
        {
            if (e is TroopArrowEvent { Unit: 0 } a && arrowAt < 0) (arrowAt, arrowDist) = (a.Tick, Dist(a.FromX, a.FromZ, a.ToX, a.ToZ));
            else if (e is CombatHitEvent h && h.Target == wolfId && wolfId != 0 && hitAt < 0) hitAt = h.Tick;
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            _session.Actions.Send(new DebugGearCommand(GearRules.Weapon, GearRules.Bow));
            _session.Actions.Send(new DebugHeroItemsCommand(GearRules.Arrows, 10));
            await WaitFor(() => !InGame || inv.Gear(GearRules.Weapon).Item == GearRules.Bow && inv.Count(GearRules.Arrows) > 0, 5);
            if (!InGame) return;
            double x0 = p.WorldX, z0 = p.WorldZ;
            var known = store.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, x0 + 9, z0, 1));
            Unit wolf = null;
            await WaitFor(() => !InGame || (wolf = store.All.FirstOrDefault(u => !known.Contains(u.Id) && u.Kind == CombatRules.Wolf)) != null, 8);
            if (!InGame) return;
            if (wolf == null)
            {
                GD.Print("[mp] combat36: wolf spawned ok=False");
                return;
            }
            wolfId = wolf.Id;
            _session.Actions.Send(new HitEnemyCommand(wolfId));
            await WaitFor(() => !InGame || hitAt >= 0, 4);
            if (!InGame) return;
            double flight = ProjectileRules.FlightSeconds(arrowDist);
            long gap = arrowAt >= 0 && hitAt >= 0 ? hitAt - arrowAt : -1;
            bool timed = gap >= 0 && TicksMatch(gap, flight);
            GD.Print(Inv($"[mp] combat36: arrow {arrowDist:0.0} m, flight {flight:0.00} s = {Math.Ceiling(flight / GameAuthority.TickSeconds - 1e-6):0} ticks, damage after {gap} ticks (server ticks {arrowAt} -> {hitAt}) ok={timed}"));
        }
        catch (Exception e)
        {
            GD.Print($"[mp] combat36: failed {e.Message} ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, p.WorldX, p.WorldZ, 0));
            _session.Actions.Send(new DebugGearCommand(GearRules.Weapon, weapon0));
        }
    }
}
