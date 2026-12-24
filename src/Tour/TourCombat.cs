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

// 0.14 enemies and combat: the single-player tour step "combat".
public partial class Main
{
    /// <summary>
    /// Tour step "combat" (after workers, village): a wolf appears next to the hero (debug spawn, mode Normal);
    /// the hover ring and the attack cursor, the hero fights it with a club (hits, health bar, death, loot pile);
    /// a second wolf bites a group of workers, who defend themselves; the alarm sends them to the town centre;
    /// last the hero is defeated by a pack and stands again at the town centre. Prints "[auto] combat: … ok=…".
    /// </summary>
    async Task TourCombat(string dir)
    {
        var p = _world?.Player;
        var units = _world?.Units;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
        if (p == null || units == null || _authority == null || tc == null)
        {
            GD.Print("[auto] combat: setup ok=False (no player, units, authority or town centre)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var me = NetConst.HostNetId;
        var mode0 = _authority.EnemyMode;
        _authority.EnemyMode = EnemyMode.Normal;
        var rig = _world.Rig;
        var workers = new List<long>();
        try
        {
            // An open spot south of the town centre.
            var tf = tc.GetFootprint();
            double sx = tf.CenterX, sz = tf.Z1 + 22;
            foreach (var (dx, dz) in new[] { (0.0, 22.0), (22.0, 0.0), (-22.0, 0.0), (0.0, -22.0), (16.0, 16.0), (-16.0, 16.0), (16.0, -16.0), (-16.0, -16.0), (0.0, 32.0), (32.0, 0.0), (-32.0, 0.0) })
            {
                double x = tf.CenterX + dx, z = tf.CenterZ + dz;
                if (_world.Generator.Height(x, z) > 0.6f && !_world.Resources.Near(x, z, 12).Any(n => !_session.Changes.IsDepleted(n.Id)))
                {
                    (sx, sz) = (x, z);
                    break;
                }
            }
            _world.TeleportPlayer(sx, sz);
            rig.RotateTo(0f);
            rig.ZoomTo(13f, 50f);
            rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);

            // 1) A wolf next to the hero: drawn, hover ring, attack cursor, map layer.
            _authority.Handle(me, new DebugSpawnEnemyCommand(CombatRules.Wolf, p.WorldX + 3.5, p.WorldZ - 2.5, 1));
            var wolf = _session.Units.All.FirstOrDefault(CombatRules.IsHostile);
            bool drawn = await WaitFor(() => units.EnemiesDrawn > 0, 5);
            GD.Print($"[auto] combat: wolf #{wolf?.Id} spawned, drawn {units.EnemiesDrawn} ok={wolf != null && drawn && wolf.Kind == CombatRules.Wolf}");
            if (wolf == null) return;
            string cursor = "-";
            for (int i = 0; i < 20 && units.HoverEnemy == null; i++)
            {
                var w = _session.Units.Get(wolf.Id) ?? wolf;
                float g = Mathf.Max(TileBuilder.SurfaceHeight(_world.Generator, w.X, w.Z), -0.5f);
                p.AimOverride = rig.Camera.UnprojectPosition(new Vector3((float)(w.X - _world.OriginX), g + 0.45f, (float)(w.Z - _world.OriginZ)));
                await Wait(0.1);
            }
            await Frames(3);
            cursor = _cursor?.Active ?? "-";
            await Shot(dir, "combat_wolf_hover");
            GD.Print($"[auto] combat: hover {units.HoverEnemy?.Id.ToString() ?? "-"}, ring {units.EnemyRingVisible}, cursor '{cursor}', map layer {MapLayers.Get(MapLayers.Enemies)?.Label ?? "-"} ok={units.HoverEnemy?.Id == wolf.Id && units.EnemyRingVisible && cursor == "attack" && MapLayers.Get(MapLayers.Enemies) != null}");
            p.AimOverride = null;

            // 2) The hero fights with a club: hits, health bar, death, loot pile.
            var inv = _session.Inventory;
            TourEquipClub(); // 0.34: the club goes into the weapon slot (TourWeapons.cs)
            var weapon = CombatRules.HeroWeapon(inv);
            int hits0 = units.HitsSeen, deaths0 = units.DeathsSeen;
            int piles0 = _session.Piles.All.Count, hides0 = inv.Count("item.hide");
            bool started = p.StartAttack(wolf.Id);
            bool bars = false, hurt = false;
            bool fought = await WaitFor(() =>
            {
                bars |= units.HealthBarsShown > 0;
                hurt |= wolf.Damage > 0;
                return p.HitsSent >= 2 && bars;
            }, 15);
            await Shot(dir, "combat_hero_fight");
            GD.Print($"[auto] combat: hero attacks with {weapon.Item} ({weapon.Damage} per hit): started {started}, hits sent {p.HitsSent}, seen {units.HitsSeen - hits0}, wolf health {CombatRules.Health(wolf):0}/{CombatRules.MaxHealth(wolf):0}, bars {bars} ok={started && fought && weapon.Item == "item.wood_club" && hurt && bars}");
            bool died = await WaitFor(() => _session.Units.Get(wolf.Id) == null, 30);
            await Wait(0.6);
            // The loot pile lands at the hero's feet, he picks it up at once (walking over piles).
            bool loot = _session.Piles.All.Count > piles0 || inv.Count("item.hide") > hides0;
            await Shot(dir, "combat_wolf_dead");
            GD.Print($"[auto] combat: wolf died {died}, death seen {units.DeathsSeen - deaths0}, loot {loot} (hides {hides0} -> {inv.Count("item.hide")}), hero health {_session.Vitals?.Health:0}, attacking {p.IsAttacking} ok={died && units.DeathsSeen > deaths0 && loot && !p.IsAttacking}");

            // 3) 0.36: a worker bitten by a wolf runs to a shelter (no longer fights back; GameAuthority.WorkerSafety.cs).
            for (int i = 0; i < 3; i++) workers.Add(_authority.SpawnWorker(team, p.WorldX - 1.5 + i * 1.3, p.WorldZ - 4));
            await Wait(0.5);
            _authority.Handle(me, new DebugSpawnEnemyCommand(CombatRules.Wolf, p.WorldX + 1, p.WorldZ - 10, 1));
            var wolf2 = _session.Units.All.Where(CombatRules.IsHostile).OrderByDescending(u => u.Id).FirstOrDefault(); // the one just spawned
            // In the full tour 50+ village workers stand around: the wolf bites the nearest one, which need not be one of
            // ours. Count every worker of the team that it bit.
            var bitten = new HashSet<long>();
            var fled = new HashSet<long>();
            bool workerFought = false;
            void NoteWorkers()
            {
                foreach (var u in _session.Units.All)
                {
                    if (u.Team != team || u.Kind != UnitRules.Worker) continue;
                    if (u.Damage > 0) bitten.Add(u.Id);
                    if (u.Order == UnitOrder.Flee) fled.Add(u.Id);
                    if (wolf2 != null && u.Order == UnitOrder.Attack && u.Target == wolf2.Id) workerFought = true;
                }
            }
            bool ran = await WaitFor(() =>
            {
                NoteWorkers();
                return fled.Count > 0;
            }, 20);
            await Wait(1.0);
            NoteWorkers();
            await Shot(dir, "combat_workers_defend");
            GD.Print($"[auto] combat: wolf #{wolf2?.Id} bites workers: {bitten.Count} bitten, {fled.Count} ran to a shelter (#{string.Join(", #", fled.Take(6))}), fought back {workerFought}, worker jobs '{string.Join("', '", workers.Select(id => _session.Units.Get(id) is { } u ? UnitRules.StatusText(u) : "tot"))}' ok={wolf2 != null && ran && !workerFought}");
            _authority.ClearEnemies();

            // 4) Alarm: every worker runs to the town centre; all-clear sends them back.
            _session.Actions.Send(new AlarmCommand(true));
            await Wait(0.3);
            bool alarm = _authority.AlarmActive(team);
            bool sheltered = await WaitFor(() => workers.All(id => _session.Units.Get(id) is not { } u || tf.DistanceTo(u.X, u.Z) <= CombatRules.ShelterRadius), 30);
            _world.TeleportPlayer(tf.CenterX, tf.Z1 + 5);
            rig.SnapToTarget();
            await Wait(0.8);
            await Shot(dir, "combat_alarm");
            _session.Actions.Send(new AlarmCommand(false));
            await Wait(0.3);
            GD.Print($"[auto] combat: alarm {alarm}, workers at the town centre {sheltered}, all-clear {!_authority.AlarmActive(team)} ok={alarm && sheltered && !_authority.AlarmActive(team)}");

            // 5) The hero is defeated by a pack: goods on a pile, stands again at the town centre.
            _world.TeleportPlayer(sx, sz);
            rig.SnapToTarget();
            await Wait(0.5);
            var v = _authority.VitalsOf(me);
            v.Set(v.Food, v.Water, 12);
            inv.Add("item.wood", 3);
            int respawns0 = p.Respawns;
            // 0.36: the hero stands up on the first spot around the town centre with no enemy within 30 m
            // (RespawnRules); the pack near the old spot can push him out to a farther ring.
            bool? safeSpot = null;
            void OnSafe(int net, double rx, double rz, bool safe) { if (net == me) safeSpot = safe; }
            _authority.HeroRespawnedSafe += OnSafe;
            _authority.Handle(me, new DebugSpawnEnemyCommand(CombatRules.Wolf, p.WorldX + 2.5, p.WorldZ + 2, 2));
            bool defeated = await WaitFor(() => p.Respawns > respawns0, 30);
            _authority.HeroRespawnedSafe -= OnSafe;
            await Wait(0.8);
            rig.SnapToTarget();
            await Wait(0.5);
            await Shot(dir, "combat_respawn");
            double dTc = tf.DistanceTo(p.WorldX, p.WorldZ);
            bool spotOk = dTc < 5 || (safeSpot == true && dTc < RespawnRules.Rings[^1] + 3);
            GD.Print($"[auto] combat: hero defeated {defeated}, stands {dTc:0.0} m from the town centre (safe spot {safeSpot?.ToString() ?? "-"}), health {_session.Vitals?.Health:0}, wood {inv.Count("item.wood")} ok={defeated && spotOk && inv.Count("item.wood") == 0}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] combat: failed {e.Message} ok=False");
        }
        finally
        {
            p.AimOverride = null;
            p.StopAttack();
            _authority.ClearEnemies();
            if (_authority.AlarmActive(team)) _authority.Alarm(team, false);
            _authority.EnemyMode = mode0;
            var v = _authority.VitalsOf(me);
            if (v != null) v.Set(v.Food, v.Water, 100);
        }
        GD.Print("[auto] combat: done");
    }

    /// <summary>
    /// Where the step "combat" leaves its bandit: on land 140 m from the town centre (later steps clear
    /// <see cref="GameAuthority.DebugClearRadius"/> m around the village, a player joining there sees
    /// <see cref="UnitLod.InterestRadius"/> m), away from the hero, own units and buildings; else 45 m from the hero.
    /// </summary>
    (double X, double Z) BanditPlace(double awayX, double awayZ)
    {
        var p = _world.Player;
        int team = VillageRules.LocalTeam;
        var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team && b.Construction == null);
        double cx = tc?.X ?? p.WorldX, cz = tc?.Z ?? p.WorldZ, a0 = Math.Atan2(awayZ, awayX);
        for (int k = 0; k < 16; k++)
        {
            double a = a0 + (k % 2 == 0 ? k / 2 : -(k + 1) / 2) * Math.PI / 8, x = cx + Math.Cos(a) * 140, z = cz + Math.Sin(a) * 140;
            if (p.GroundAt(x, z) < 0.5f || Dist(x, z, p.WorldX, p.WorldZ) is < 45 or > 170) continue;
            if (_session.Units.All.Any(u => u.Team == team && Dist(x, z, u.X, u.Z) < 45)) continue;
            if (_session.Buildings.All.Any(b => Dist(x, z, b.X, b.Z) < 30)) continue;
            return (x, z);
        }
        return (p.WorldX + awayX * 45, p.WorldZ + awayZ * 45);
    }

    /// <summary>
    /// Level ground without buildings, trees and rocks (12 x 12 m) for a fight, at least 35 m from the own workers, as near to
    /// (x, z) as possible and rather in the direction away from them; null if there is none within 150 m.
    /// </summary>
    (double X, double Z)? FightGround(double x, double z, double awayX, double awayZ)
    {
        var def = BuildingDatabase.Get("building.chest"); // one cell: the check of ground, slope, buildings and nodes
        var workers = _session.Units.All.Where(u => u.Kind == UnitRules.Worker).Select(u => (u.X, u.Z)).ToList();
        double a0 = Math.Atan2(awayZ, awayX);
        for (double r = 0; r <= 150; r += 6)
        {
            int n = r == 0 ? 1 : Math.Max(8, (int)(2 * Math.PI * r / 8));
            for (int i = 0; i < n; i++)
            {
                double a = a0 + (i % 2 == 0 ? 1 : -1) * ((i + 1) / 2) * 2 * Math.PI / n; // both sides of the direction in turn
                double cx = x + r * Math.Cos(a), cz = z + r * Math.Sin(a);
                if (workers.Any(w => Dist(w.X, w.Z, cx, cz) < 35)) continue;
                bool ok = true;
                for (int dz = -6; dz <= 6 && ok; dz += 2)
                for (int dx = -6; dx <= 6 && ok; dx += 2)
                    ok = _hud.Build.CheckSpot(def, (int)Math.Floor(cx) + dx, (int)Math.Floor(cz) + dz, 0, true, 0, null, out var spot) == null && spot is not { Nodes.Count: > 0 };
                if (ok) return (Math.Floor(cx) + 0.5, Math.Floor(cz) + 0.5);
            }
        }
        return null;
    }

    /// <summary>
    /// Multiplayer step "combat" (roles a and walk): a debug wolf next to the hero, the hero fights it until it
    /// dies (hits through HitEnemyCommand, damage and death decided by the authority), then a bandit is left
    /// 40 m away for players joining later. Prints "[mp] combat: …" lines; observers log "[mp] enemy…" lines.
    /// </summary>
    async Task MpCombat()
    {
        var p = _world.Player;
        var store = _session.Units;
        // Away from the own workers first (35 m): the wolves must not find them (they would bite and kill them).
        var own = store.All.Where(u => u.Kind == UnitRules.Worker && u.Team == VillageRules.DefaultTeam && Dist(u.X, u.Z, p.WorldX, p.WorldZ) < 60).ToList();
        double awayX = 1, awayZ = 0;
        if (own.Count > 0)
        {
            double cx = own.Average(u => u.X), cz = own.Average(u => u.Z);
            double ax = p.WorldX - cx, az = p.WorldZ - cz, al = Math.Sqrt(ax * ax + az * az);
            if (al < 1) (ax, az, al) = (1, 0, 1);
            (awayX, awayZ) = (ax / al, az / al);
        }
        // 0.49 (20261223_002033): on open ground. Behind a fence of an earlier step the wolf found no way to the hero, gave up and
        // healed after each of her 59 blows.
        var ground = FightGround(p.WorldX, p.WorldZ, awayX, awayZ);
        if (ground is { } open)
        {
            p.WalkTo(open.X, open.Z);
            await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, open.X, open.Z) < 1.5, 60);
            if (!InGame) return;
            if (p.HasTarget) p.ClearTarget();
            await Wait(0.5); // the server follows the hero
        }
        double offGround = ground is { } at ? Dist(p.WorldX, p.WorldZ, at.X, at.Z) : double.NaN;
        GD.Print(Inv($"[mp] combat: fight ground found={ground != null}, {offGround:0.0} m beside it at ({p.WorldX:0.0}, {p.WorldZ:0.0})"));
        var known = store.All.Select(u => u.Id).ToHashSet();
        _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, p.WorldX + awayX * 4, p.WorldZ + awayZ * 4, 1));
        Unit wolf = null;
        await WaitFor(() => !InGame || (wolf = store.All.FirstOrDefault(u => !known.Contains(u.Id) && u.Kind == CombatRules.Wolf)) != null, 10);
        if (!InGame) return;
        if (wolf == null)
        {
            GD.Print("[mp] combat: wolf spawned ok=False (none arrived)");
            return;
        }
        long id = wolf.Id;
        float max = CombatRules.MaxHealth(wolf);
        GD.Print(Inv($"[mp] combat: wolf #{id} arrived health={CombatRules.Health(wolf):0}/{max:0} ok=True"));
        var weapon = CombatRules.HeroWeapon(_session.Inventory);
        float lowest = max;
        double wolfAt = -1;
        bool dead = await WaitFor(() =>
        {
            if (!InGame) return true;
            var u = store.Get(id);
            if (u == null) return true;
            lowest = Math.Min(lowest, CombatRules.Health(u));
            wolfAt = Dist(u.X, u.Z, p.WorldX, p.WorldZ);
            if (!p.IsAttacking) p.StartAttack(id); // walking or a lost target ends an attack: start again
            return false;
        }, 60);
        p.StopAttack();
        if (!InGame) return;
        bool gone = store.Get(id) == null;
        GD.Print(Inv($"[mp] combat: hero killed wolf #{id} with {weapon.Item ?? "fists"} hits={p.HitsSent} lowest={lowest:0}/{max:0} hero-health={_session.Vitals.Health:0} wolf last {wolfAt:0.0} m off ok={dead && gone && lowest < max}"));
        // A bandit stays for players joining later (far enough not to notice anybody at the spawn, and not to be taken away by a
        // later step that clears the enemies around the village).
        known = store.All.Select(u => u.Id).ToHashSet();
        var (banditX, banditZ) = BanditPlace(awayX, awayZ);
        _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Bandit, banditX, banditZ, 1));
        Unit bandit = null;
        await WaitFor(() => !InGame || (bandit = store.All.FirstOrDefault(u => !known.Contains(u.Id) && u.Kind == CombatRules.Bandit)) != null, 10);
        if (!InGame) return;
        GD.Print(Inv($"[mp] combat: bandit #{bandit?.Id ?? 0} left at ({bandit?.X ?? 0:0.0}, {bandit?.Z ?? 0:0.0}) ok={bandit != null}"));

        // Defeat: a pack bites the hero down; he stands again next to the town centre and the server accepts
        // the new position (no correction back to the place where he fell). The pack is removed afterwards.
        int r0 = p.Respawns;
        double fx = p.WorldX, fz = p.WorldZ;
        // 0.32 combat timing: every bite starts with a UnitStrikeEvent and its damage arrives one wind-up later.
        // 0.37: measured in the server's simulation ticks (GameEvent.Tick of both events), so a slow frame of this
        // client or of the server changes nothing: the gap is the wind-up in ticks (±1).
        var strikeAt = new Dictionary<long, long>();
        var gaps = new List<long>();
        int strikes = 0;
        int meNet = _session.Actions.LocalNetId;
        void OnStrike(GameEvent e)
        {
            if (e is UnitStrikeEvent st)
            {
                strikes++;
                strikeAt[st.Unit] = st.Tick;
            }
            else if (e is CombatHitEvent h && h.TargetNet == meNet && strikeAt.Remove(h.By, out long t0)) gaps.Add(h.Tick - t0);
        }
        _session.Actions.EventReceived += OnStrike;
        _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, fx + awayX * 2.5, fz + awayZ * 2.5, 6));
        bool fell = await WaitFor(() => !InGame || p.Respawns > r0, 45);
        _session.Actions.EventReceived -= OnStrike;
        {
            float windup = CombatRules.WindupSeconds(EnemyDatabase.Get(CombatRules.Wolf));
            bool timed = gaps.Count > 0 && gaps.All(g => TicksMatch(g, windup));
            GD.Print(Inv($"[mp] combat: strike timing starts={strikes} bites={gaps.Count} wind-up={windup:0.00} s = {Math.Ceiling(windup / GameAuthority.TickSeconds - 1e-6):0} ticks, gaps={(gaps.Count > 0 ? gaps.Min() : 0)}..{(gaps.Count > 0 ? gaps.Max() : 0)} ticks ok={timed}"));
        }
        _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, fx, fz, 0));
        if (!InGame) return;
        double rx = p.WorldX, rz = p.WorldZ;
        await Wait(3.0);
        // 0.47 (r47b): the pack goes on the server's next tick; under load the news took longer than the 3 s.
        await WaitFor(() => !InGame || !store.All.Any(u => u.Kind == CombatRules.Wolf && Dist(u.X, u.Z, fx, fz) < 60), 20);
        if (!InGame) return;
        var tc = _session.Buildings.All.Where(b => b.Def == VillageRules.TownCenter && b.Construction == null)
            .OrderBy(b => b.GetFootprint().DistanceTo(rx, rz)).FirstOrDefault();
        double dTc = tc?.GetFootprint().DistanceTo(p.WorldX, p.WorldZ) ?? double.NaN;
        bool stayed = Dist(p.WorldX, p.WorldZ, rx, rz) < 1.0;
        int left = store.All.Count(u => CombatRules.IsHostile(u) && u.Kind == CombatRules.Wolf && Dist(u.X, u.Z, fx, fz) < 60);
        int alive = own.Count(u => store.Get(u.Id) != null);
        GD.Print(Inv($"[mp] combat: own workers nearby {own.Count}, alive {alive}"));
        GD.Print(Inv($"[mp] combat: hero defeated={fell} fell at ({fx:0.0}, {fz:0.0}) stands at ({p.WorldX:0.0}, {p.WorldZ:0.0}) {dTc:0.0} m from the town centre stayed={stayed} health={_session.Vitals.Health:0} pack-left={left} ok={fell && dTc < RespawnRules.Rings[^1] + 10 && stayed && left == 0}"));
    }

    /// <summary>Observer side: logs enemies (join, arrival, health changes, removal) and hits ("[mp] enemy…", "[mp] hit …").</summary>
    void MpWatchCombat()
    {
        var store = _session.Units;
        var last = new Dictionary<long, int>();
        string Text(Unit u) => Inv($"kind={u.Kind} health={CombatRules.Health(u):0}/{CombatRules.MaxHealth(u):0}");
        foreach (var u in store.All.Where(CombatRules.IsHostile).OrderBy(u => u.Id))
        {
            last[u.Id] = (int)Math.Ceiling(CombatRules.Health(u));
            GD.Print($"[mp] enemy= #{u.Id} {Text(u)}");
        }
        store.Added += u =>
        {
            if (!CombatRules.IsHostile(u)) return;
            last[u.Id] = (int)Math.Ceiling(CombatRules.Health(u));
            GD.Print($"[mp] enemy+ #{u.Id} {Text(u)}");
        };
        store.Changed += u =>
        {
            if (!CombatRules.IsHostile(u)) return;
            int h = (int)Math.Ceiling(CombatRules.Health(u));
            if (last.TryGetValue(u.Id, out int old) && old == h) return;
            last[u.Id] = h;
            GD.Print($"[mp] enemy~ #{u.Id} {Text(u)}");
        };
        store.Removed += u =>
        {
            if (!CombatRules.IsHostile(u)) return;
            last.Remove(u.Id);
            GD.Print($"[mp] enemy- #{u.Id}");
        };
    }
}
