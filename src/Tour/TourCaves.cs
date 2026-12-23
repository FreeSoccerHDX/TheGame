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

// 0.16 caves and bosses (roadmap stages 40–41): the single-player tour step "caves" and the multiplayer step.
public partial class Main
{
    /// <summary>
    /// Tour step "caves": the hero stands at the nearest cave entrance (debug teleport; the cave is reset first),
    /// the mouth, its prompt and the map layer; the prompt's button takes him inside (dark, torches, monsters
    /// awake); he fights a monster, the rest are killed (debug); at the boss the slam is telegraphed, the boss bar
    /// shows, the boss falls (debug: low health first); the chest opens into the inventory; the exit takes him out
    /// and the entrance reads "geräumt". Prints "[auto] caves: … ok=…".
    /// </summary>
    async Task TourCaves(string dir)
    {
        var p = _world?.Player;
        var caves = _world?.Generator?.Caves;
        var hud = _hud != null ? CaveHud.Ensure(_hud) : null;
        if (p == null || caves == null || _authority == null || _caveView == null || hud == null || _session?.Caves == null)
        {
            GD.Print("[auto] caves: setup ok=False (no player, caves, authority, cave view or HUD)");
            return;
        }
        var me = NetConst.HostNetId;
        var mode0 = _authority.EnemyMode;
        _authority.EnemyMode = EnemyMode.Normal;
        var rig = _world.Rig;
        var inv = _session.Inventory;
        var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
        double homeX = p.WorldX, homeZ = p.WorldZ;
        if (tc != null)
        {
            var tf = tc.GetFootprint();
            (homeX, homeZ) = (tf.CenterX, tf.Z1 + 5);
        }
        void Heal()
        {
            var v = _authority.VitalsOf(me);
            if (v != null) v.Set(Math.Max(v.Food, 80), Math.Max(v.Water, 80), 100);
        }
        CaveSite site = null;
        try
        {
            site = caves.Open.OrderBy(s => Dist(s.EntranceX, s.EntranceZ, homeX, homeZ)).FirstOrDefault();
            if (site == null)
            {
                GD.Print("[auto] caves: entrance ok=False (no cave with an entrance in this world)");
                return;
            }
            int id = site.Id;

            // 1) The entrance: mouth, prompt, map layer.
            _session.Actions.Send(new DebugCaveCommand(id, "reset"));
            _session.Actions.Send(new DebugCaveCommand(id, "teleport"));
            var (ox, oz) = site.OutsidePos;
            bool atMouth = await WaitFor(() => Dist(p.WorldX, p.WorldZ, ox, oz) < 1.5, 5);
            rig.RotateTo(site.EntranceFacing + Mathf.Pi);
            rig.ZoomTo(14f, 40f);
            rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            bool prompt = await WaitFor(() => hud.PromptShown == CaveRules.TextEnter, 5);
            await Shot(dir, "caves_entrance");
            double rise = 0;
            for (int a = 0; a < 16; a++)
            {
                double ang = a * Math.PI / 8;
                rise = Math.Max(rise, _world.Generator.Height(site.EntranceX + Math.Sin(ang) * 8, site.EntranceZ + Math.Cos(ang) * 8) - _world.Generator.Height(site.EntranceX, site.EntranceZ));
            }
            GD.Print(Inv($"[auto] caves: {caves.Open.Count()} entrances, #{id} '{site.Name}' at ({site.EntranceX:0}, {site.EntranceZ:0}) {Dist(site.EntranceX, site.EntranceZ, homeX, homeZ):0} m from home, rise {rise:0.0} m, hero at mouth {atMouth}, prompt '{hud.PromptShown}', map layer {MapLayers.Get("caves")?.Label ?? "-"} ok={atMouth && prompt && rise >= 3 && MapLayers.Get("caves") != null}"));

            // The map with the cave layer, centred on the entrance.
            var map = MapWindow.Find(_hud);
            if (map != null)
            {
                PressKey(Key.M);
                await Frames(3);
                map.SetLayer("caves", true);
                map.View.ZoomTo(3f);
                map.View.CenterOn(site.EntranceX, site.EntranceZ);
                await WaitUntil(() => map.Terrain != null && !map.Terrain.Busy, 20);
                await Shot(dir, "caves_map");
                bool mapOpen = map.IsOpen;
                PressKey(Key.M);
                await Frames(3);
                GD.Print($"[auto] caves: map open {mapOpen}, layer 'Höhlen' {MapLayers.Get("caves") != null}, closed {!map.IsOpen} ok={mapOpen && !map.IsOpen}");
            }

            // 2) Inside: the prompt's button, dark, torches, monsters awake.
            int sent0 = _caveView.CommandsSent;
            hud.Press();
            bool inside = await WaitFor(() => site.Contains(p.WorldX, p.WorldZ), 5);
            var (ex, ez) = site.ExitPos;
            rig.ZoomTo(16f, 50f);
            rig.SnapToTarget();
            await Wait(0.6);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            bool awake = await WaitFor(() => _authority.CaveActive(id) && _authority.CaveUnits(id).Any(), 5);
            int monsters = _authority.CaveUnits(id).Count();
            float dim = _dayNight?.CaveDim ?? -1f;
            bool visited = _session.Caves.Get(id)?.Visited == true;
            bool exitPrompt = await WaitFor(() => hud.PromptShown == CaveRules.TextLeave, 3);
            await Shot(dir, "caves_inside");
            float floor = _world.Generator.Height(p.WorldX, p.WorldZ);
            GD.Print(Inv($"[auto] caves: entered {inside} (commands {_caveView.CommandsSent - sent0}), hero cave {_caveView.HeroCave}, floor {floor:0.0} m, dim {dim:0.0}, torches {_caveView.TorchesShown}, awake {awake} with {monsters} monsters (layout {site.Layout.Spawns.Count}), visited {visited}, exit prompt {exitPrompt} ok={inside && _caveView.HeroCave == id && Math.Abs(floor - site.Floor) < 0.2 && dim > 0.9f && _caveView.TorchesShown > 0 && awake && monsters == site.Layout.Spawns.Count && visited && exitPrompt}"));

            // 3) A monster: the hero fights it with a club.
            TourEquipClub(); // 0.34: weapon slot (TourWeapons.cs)
            var boss = _authority.CaveBoss(id);
            var foe = _authority.CaveUnits(id).Where(u => u.Id != boss?.Id).OrderBy(u => Dist(u.X, u.Z, ex, ez)).FirstOrDefault();
            if (foe != null)
            {
                var (fx, fz) = (foe.X, foe.Z);
                // A floor cell next to the monster.
                foreach (var (dx, dz) in new[] { (2.0, 0.0), (-2.0, 0.0), (0.0, 2.0), (0.0, -2.0), (1.5, 1.5), (-1.5, -1.5) })
                    if (site.FloorAt(fx + dx, fz + dz))
                    {
                        _world.TeleportPlayer(fx + dx, fz + dz);
                        break;
                    }
                rig.SnapToTarget();
                await Wait(0.3);
                Heal();
                int hits0 = p.HitsSent;
                bool started = p.StartAttack(foe.Id);
                bool died = await WaitFor(() =>
                {
                    Heal();
                    return _session.Units.Get(foe.Id) == null;
                }, 30);
                await Shot(dir, "caves_fight");
                var killed = _session.Caves.Get(id)?.Killed;
                GD.Print($"[auto] caves: hero fights {foe.Kind} #{foe.Id}: started {started}, hits {p.HitsSent - hits0}, died {died}, killed indices {killed?.Count ?? 0} ok={started && died && killed?.Count >= 1}");
                p.StopAttack();
            }
            else GD.Print("[auto] caves: hero fights ok=False (no monster but the boss)");

            // 4) The boss: the rest are killed (debug), slam telegraph, boss bar, boss falls.
            _session.Actions.Send(new DebugCaveCommand(id, "kill"));
            await Wait(0.5);
            boss = _authority.CaveBoss(id);
            int left = _authority.CaveUnits(id).Count();
            if (boss == null)
            {
                GD.Print("[auto] caves: boss ok=False (no boss)");
                return;
            }
            foreach (var (dx, dz) in new[] { (0.0, -3.0), (3.0, 0.0), (-3.0, 0.0), (0.0, 3.0), (2.0, -2.0), (-2.0, -2.0) })
                if (site.FloorAt(boss.X + dx, boss.Z + dz))
                {
                    _world.TeleportPlayer(boss.X + dx, boss.Z + dz);
                    break;
                }
            rig.SnapToTarget();
            Heal();
            bool bar = await WaitFor(() => hud.BossShown > 0.99f, 5);
            bool slam = await WaitFor(() =>
            {
                Heal();
                return _caveView.SlamCount > 0;
            }, 12);
            await Wait(0.4);
            await Shot(dir, "caves_boss_slam");
            GD.Print(Inv($"[auto] caves: boss {boss.Kind} #{boss.Id} health {CombatRules.Health(boss):0}/{CombatRules.MaxHealth(boss):0}, others left {left - 1}, boss bar {hud.BossShown:0.00}, slam telegraph {slam} ok={bar && slam && left == 1 && CombatRules.MaxHealth(boss) >= 200}"));
            _session.Actions.Send(new DebugCaveCommand(id, "boss-low"));
            await Wait(0.3);
            p.StartAttack(boss.Id);
            bool barLow = await WaitFor(() => hud.BossShown is > 0 and < 0.2f, 5);
            await Shot(dir, "caves_boss_bar");
            int bag0 = inv.Count("item.iron_ore") + inv.Count("item.gold_nugget");
            bool bossDead = await WaitFor(() =>
            {
                Heal();
                if (!p.IsAttacking && _session.Units.Get(boss.Id) != null) p.StartAttack(boss.Id);
                return _session.Units.Get(boss.Id) == null;
            }, 40);
            p.StopAttack();
            bool cleared = await WaitFor(() => _session.Caves.Get(id)?.Cleared == true, 3);
            await WaitFor(() => hud.BossShown < 0, 3);
            var chest = _session.Caves.Get(id)?.Chest ?? new List<ItemStack>();
            GD.Print($"[auto] caves: boss low bar {barLow}, boss fell {bossDead}, cleared {cleared}, bar hidden {hud.BossShown < 0}, chest {string.Join(", ", chest.Select(c => $"{c.Item}×{c.Count}"))} ok={barLow && bossDead && cleared && hud.BossShown < 0 && chest.Count > 0}");

            // 5) The chest.
            var (cx, cz) = site.ChestPos;
            foreach (var (dx, dz) in new[] { (0.0, -1.8), (1.8, 0.0), (-1.8, 0.0), (0.0, 1.8) })
                if (site.FloorAt(cx + dx, cz + dz))
                {
                    _world.TeleportPlayer(cx + dx, cz + dz);
                    break;
                }
            rig.SnapToTarget();
            bool chestPrompt = await WaitFor(() => hud.PromptShown == CaveRules.TextChest, 3);
            await Shot(dir, "caves_chest");
            int items = chest.Sum(c => c.Count);
            hud.Press();
            bool looted = await WaitFor(() => _session.Caves.Get(id)?.Chest.Count == 0, 5);
            await Wait(0.3);
            int bag1 = inv.Count("item.iron_ore") + inv.Count("item.gold_nugget");
            GD.Print($"[auto] caves: chest prompt {chestPrompt}, opened {looted}, {items} items, ore+gold {bag0} -> {bag1} ok={chestPrompt && looted && bag1 > bag0}");

            // 6) Out through the exit: back at the entrance, which reads "geräumt".
            _world.TeleportPlayer(ex + 0.5, ez + 0.5);
            rig.SnapToTarget();
            bool leavePrompt = await WaitFor(() => hud.PromptShown == CaveRules.TextLeave, 3);
            hud.Press();
            bool outside = await WaitFor(() => !caves.InCave(p.WorldX, p.WorldZ) && Dist(p.WorldX, p.WorldZ, ox, oz) < 2, 5);
            rig.RotateTo(site.EntranceFacing + Mathf.Pi);
            rig.SnapToTarget();
            await Wait(0.6);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            bool asleep = await WaitFor(() => !_authority.CaveActive(id), CaveDatabase.Data.SleepSeconds + 4);
            string label = CaveRules.Label(caves.Get(id), _session.Caves.Get(id));
            await Shot(dir, "caves_cleared");
            GD.Print($"[auto] caves: leave prompt {leavePrompt}, outside {outside}, dim {_dayNight?.CaveDim ?? -1f:0.0}, cave asleep {asleep}, label '{label}' ok={leavePrompt && outside && (_dayNight?.CaveDim ?? 0f) < 0.1f && asleep && label.Contains("geräumt")}");

            // 7) Respawn: long after clearing the monsters move in again.
            _session.Actions.Send(new DebugCaveCommand(id, "respawn-due"));
            bool back = await WaitFor(() => _session.Caves.Get(id) is { Cleared: false } s && s.Killed.Count == 0, 5);
            GD.Print($"[auto] caves: respawn due, monsters back {back}, label '{CaveRules.Label(caves.Get(id), _session.Caves.Get(id))}' ok={back}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] caves: failed {e.Message} ok=False");
        }
        finally
        {
            p.StopAttack();
            if (site != null && caves.InCave(p.WorldX, p.WorldZ)) _session.Actions.Send(new DebugCaveCommand(site.Id, "teleport"));
            await Wait(0.3);
            _world.TeleportPlayer(homeX, homeZ);
            rig.SnapToTarget();
            _authority.EnemyMode = mode0;
            Heal();
        }
        GD.Print("[auto] caves: done");
    }
    /// <summary>
    /// Multiplayer step "caves" (roles a and walk): the nearest cave is reset and the hero stands at its entrance
    /// (debug teleport through the authority), enters (CaveCommand: the authority moves him and wakes the cave), the
    /// monsters arrive as enemy units; all but the boss are killed (debug), the hero walks to the boss, sees the
    /// slam telegraph, fights it (low health first, debug) until it falls; the chest opens into his inventory and he
    /// leaves through the exit. Prints "[mp] cave: …" lines; observers log "[mp] cave= / cave~" lines (MpWatchCaves).
    /// </summary>
    async Task MpCaves()
    {
        var p = _world.Player;
        var caves = _world.Generator?.Caves;
        if (caves == null || _session.Caves == null || _caveView == null)
        {
            GD.Print("[mp] cave: entrance ok=False (no caves)");
            return;
        }
        var site = caves.Open.OrderBy(s => Dist(s.EntranceX, s.EntranceZ, p.WorldX, p.WorldZ)).FirstOrDefault();
        if (site == null)
        {
            GD.Print("[mp] cave: entrance ok=False (no cave with an entrance)");
            return;
        }
        int id = site.Id;
        string bossKind = CaveThemes.BossKind(null, site.Theme);
        IEnumerable<Unit> Monsters() => _session.Units.All.Where(u => CombatRules.IsHostile(u) && site.Contains(u.X, u.Z));
        _session.Actions.Send(new DebugCaveCommand(id, "reset"));
        await Wait(0.3);
        _session.Actions.Send(new DebugCaveCommand(id, "teleport"));
        var (ox, oz) = site.OutsidePos;
        bool atMouth = await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, ox, oz) < 2, 8);
        if (!InGame) return;
        await Wait(1.0);
        GD.Print(Inv($"[mp] cave: at entrance #{id} '{site.Name}' ({site.EntranceX:0}, {site.EntranceZ:0}) ok={atMouth}"));
        if (!atMouth) return;

        // Enter: the authority moves the hero inside and wakes the cave.
        _session.Actions.Send(new CaveCommand(id, CaveAction.Enter));
        bool inside = await WaitFor(() => !InGame || site.Contains(p.WorldX, p.WorldZ), 8);
        int want = site.Layout.Spawns.Count;
        bool monsters = await WaitFor(() => !InGame || Monsters().Count() >= want, 8);
        if (!InGame) return;
        await Wait(1.0);
        int corr0 = _client?.Corrections ?? 0;
        bool visited = _session.Caves.Get(id)?.Visited == true;
        GD.Print($"[mp] cave: entered #{id} inside={inside} monsters={Monsters().Count()}/{want} visited={visited} dim={_dayNight?.CaveDim ?? -1f:0.0} ok={inside && monsters && visited}");
        if (!inside) return;
        // 0.34: always first person inside (own figure hidden locally only); the cave map comes from the authority.
        bool mapGot = await WaitFor(() => !InGame || CaveMapRules.Count(_caveView.ExploredOf(id)) > 0, 5);
        if (!InGame) return;
        int cellsIn = CaveMapRules.Count(_caveView.ExploredOf(id));
        bool fp = _caveFirstPerson?.Active == true && _world.Rig.FirstPerson;
        bool ownHidden = p.GetNodeOrNull<Node3D>("Model")?.Visible == false;
        var cmap = CaveMinimap.Find(_hud);
        GD.Print($"[mp] cave: view #{id} firstperson={fp} ownfigure hidden={ownHidden} cavemap cells={cellsIn} events={_caveView.MapEvents} minimap={cmap?.Shown == true} ok={fp && ownHidden && mapGot && cellsIn > 0}");

        // The boss: the others are killed (debug), the hero walks there, slam telegraph, the boss falls.
        _session.Actions.Send(new DebugCaveCommand(id, "kill"));
        await WaitFor(() => !InGame || Monsters().Count() <= 1, 8);
        var boss = Monsters().FirstOrDefault(u => u.Kind == bossKind);
        if (!InGame) return;
        if (boss == null)
        {
            GD.Print("[mp] cave: boss ok=False (no boss arrived)");
            return;
        }
        int slams0 = _caveView.SlamsSeen;
        bool near = await WalkCave(site, boss.X, boss.Z, 4, 45, () => _session.Units.Get(boss.Id) is not { } b || Dist(p.WorldX, p.WorldZ, b.X, b.Z) < 5);
        p.StartAttack(boss.Id);
        bool slam = await WaitFor(() => !InGame || _caveView.SlamsSeen > slams0, 10);
        if (!InGame) return;
        _session.Actions.Send(new DebugCaveCommand(id, "boss-low"));
        float max = CombatRules.MaxHealth(boss);
        bool dead = await WaitFor(() =>
        {
            if (!InGame) return true;
            if (_session.Units.Get(boss.Id) == null) return true;
            if (!p.IsAttacking) p.StartAttack(boss.Id);
            return false;
        }, 40);
        p.StopAttack();
        bool cleared = await WaitFor(() => !InGame || _session.Caves.Get(id)?.Cleared == true, 5);
        if (!InGame) return;
        var chest = _session.Caves.Get(id)?.Chest ?? new List<ItemStack>();
        GD.Print(Inv($"[mp] cave: boss #{boss.Id} {boss.Kind} max={max:0} near={near} slam={slam} fell={dead && _session.Units.Get(boss.Id) == null} cleared={cleared} chest={string.Join(",", chest.Select(c => $"{c.Item}x{c.Count}"))} health={_session.Vitals?.Health ?? 0:0} ok={near && slam && dead && cleared && chest.Count > 0 && max >= 200}"));
        if (!cleared) return;

        // The chest: walk there, open it into the inventory.
        var (cx, cz) = site.ChestPos;
        int ore0 = _session.Inventory.Count("item.iron_ore") + _session.Inventory.Count("item.gold_nugget");
        bool atChest = await WalkCave(site, cx, cz, CaveDatabase.Data.UseReach - 0.5, 40);
        await Wait(0.5);
        _session.Actions.Send(new CaveCommand(id, CaveAction.OpenChest));
        bool looted = await WaitFor(() => !InGame || (_session.Caves.Get(id)?.Chest.Count == 0
            && _session.Inventory.Count("item.iron_ore") + _session.Inventory.Count("item.gold_nugget") > ore0), 8);
        if (!InGame) return;
        int ore1 = _session.Inventory.Count("item.iron_ore") + _session.Inventory.Count("item.gold_nugget");
        GD.Print($"[mp] cave: chest at={atChest} opened={looted} ore+gold {ore0}->{ore1} ok={atChest && looted}");

        // Out through the exit.
        var (ex, ez) = site.ExitPos;
        bool atExit = await WalkCave(site, ex, ez, CaveDatabase.Data.UseReach - 0.5, 60);
        await Wait(0.5);
        _session.Actions.Send(new CaveCommand(id, CaveAction.Leave));
        bool outside = await WaitFor(() => !InGame || (!caves.InCave(p.WorldX, p.WorldZ) && Dist(p.WorldX, p.WorldZ, ox, oz) < 2.5), 8);
        if (!InGame) return;
        await Wait(1.5);
        int corr = (_client?.Corrections ?? 0) - corr0;
        int cellsOut = CaveMapRules.Count(_caveView.ExploredOf(id));
        GD.Print($"[mp] cave: explored #{id} cells {cellsIn}->{cellsOut} firstperson after leaving={_caveFirstPerson?.Active == true} ok={cellsOut > cellsIn && _caveFirstPerson?.Active != true && !_world.Rig.FirstPerson}");
        string label = CaveRules.Label(caves.Get(id), _session.Caves.Get(id));
        GD.Print(Inv($"[mp] cave: left #{id} exit={atExit} outside={outside} at ({p.WorldX:0}, {p.WorldZ:0}) label='{label}' corrections={corr} level={p.Level} ok={atExit && outside && label.Contains("geräumt") && corr == 0 && p.Level == 0}"));
    }

    /// <summary>
    /// Walks the hero inside a cave to (x, z) along the layout's floor cells (waypoints every few cells, each a short
    /// WalkTo), until within <paramref name="reach"/> or <paramref name="until"/> holds. False on timeout.
    /// </summary>
    async Task<bool> WalkCave(CaveSite site, double x, double z, double reach, double timeout, Func<bool> until = null)
    {
        var p = _world.Player;
        var lay = site.Layout;
        double end = SimMsec() / 1000.0 + timeout;
        bool Done() => !InGame || Dist(p.WorldX, p.WorldZ, x, z) <= reach || (until?.Invoke() ?? false);
        var (tx, tz) = site.CellOf(x, z);
        var dist = lay.Distances(tx + 0.5, tz + 0.5);
        int stuck = 0;
        while (!Done() && SimMsec() / 1000.0 < end)
        {
            // From the hero's cell, follow falling distances for up to 5 cells. 0.35: after a hop without progress
            // (the figure stopped where the straight line clips the foot of a wall corner: the ground rises steeper
            // than the 40° limit there) it first goes back to the middle of its cell and then hops one cell at a
            // time (cell middle to cell middle along the corridor, like a player steering around the corner).
            var (cx, cz) = site.CellOf(p.WorldX, p.WorldZ);
            (double X, double Z) goal = (x, z);
            if (stuck > 0 && lay.IsFloor(cx, cz))
            {
                var mid = site.World(cx + 0.5, cz + 0.5);
                if (Dist(p.WorldX, p.WorldZ, mid.X, mid.Z) > 0.3)
                {
                    p.WalkTo(mid.X, mid.Z);
                    await WaitFor(() => Done() || !p.HasTarget || Dist(p.WorldX, p.WorldZ, mid.X, mid.Z) < 0.3, 4);
                    if (Done()) break;
                }
            }
            if (lay.IsFloor(cx, cz) && dist[cz * lay.Width + cx] > (stuck > 0 ? 0 : 3))
            {
                for (int i = 0; i < (stuck > 0 ? 1 : 5); i++)
                {
                    int d = dist[cz * lay.Width + cx];
                    (int, int) next = (cx, cz);
                    foreach (var (nx, nz) in new[] { (cx + 1, cz), (cx - 1, cz), (cx, cz + 1), (cx, cz - 1) })
                        if (lay.IsFloor(nx, nz) && dist[nz * lay.Width + nx] >= 0 && dist[nz * lay.Width + nx] < d)
                        {
                            next = (nx, nz);
                            break;
                        }
                    if (next == (cx, cz)) break;
                    (cx, cz) = next;
                }
                goal = site.World(cx + 0.5, cz + 0.5);
            }
            double bx = p.WorldX, bz = p.WorldZ;
            p.WalkTo(goal.X, goal.Z);
            await WaitFor(() => Done() || !p.HasTarget || Dist(p.WorldX, p.WorldZ, goal.X, goal.Z) < 1.0, 4);
            if (!Done() && Dist(p.WorldX, p.WorldZ, bx, bz) < 0.05 && ++stuck <= 3)
                GD.Print(Inv($"[mp] cave-walk: no progress at ({p.WorldX:0.00}, {p.WorldZ:0.00}) cell ({cx}, {cz}) goal ({goal.X:0.0}, {goal.Z:0.0}) target={p.HasTarget} path={p.LastPathStatus} attacking={p.IsAttacking} input={p.InputEnabled} downed={p.Downed} work='{p.WorkLabel}' floor={lay.IsFloor(site.CellOf(p.WorldX, p.WorldZ).X, site.CellOf(p.WorldX, p.WorldZ).Z)} {CaveWalkProbe(p, goal.X, goal.Z)}"));
        }
        if (InGame && p.HasTarget) p.ClearTarget();
        return InGame && Done();
    }

    /// <summary>Diagnostics of a stuck cave walk: ground ahead, obstacle clearance and push-back of a step toward the goal.</summary>
    static string CaveWalkProbe(PlayerCharacter p, double gx, double gz)
    {
        double len = Math.Max(1e-6, Math.Sqrt((gx - p.WorldX) * (gx - p.WorldX) + (gz - p.WorldZ) * (gz - p.WorldZ)));
        double dx = (gx - p.WorldX) / len, dz = (gz - p.WorldZ) / len;
        float g0 = p.GroundAt(p.WorldX, p.WorldZ), g1 = p.GroundAt(p.WorldX + dx * 0.5, p.WorldZ + dz * 0.5);
        var obs = typeof(PlayerCharacter).GetField("_obstacles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(p) as ObstacleField;
        if (obs == null) return Inv($"ground {g0:0.00}->{g1:0.00}");
        double sx = p.WorldX + dx * 0.1, sz = p.WorldZ + dz * 0.1;
        var (rx, rz) = obs.Resolve(sx, sz, PlayerCharacter.Radius);
        return Inv($"ground {g0:0.00}->{g1:0.00} clearance={obs.Clearance(p.WorldX, p.WorldZ):0.00} natural={obs.NaturalBlocks(sx, sz, PlayerCharacter.Radius)} step->({rx:0.00}, {rz:0.00})");
    }

    /// <summary>Every multiplayer role: the cave states with the snapshot ("[mp] cave= …") and changes ("[mp] cave~ …").</summary>
    void MpWatchCaves()
    {
        var store = _session?.Caves;
        if (store == null) return;
        string Text(CaveState s) => $"#{s.Id} visited={s.Visited} cleared={s.Cleared} killed={s.Killed.Count} chest={s.Chest.Count} looted={s.Looted}";
        foreach (var s in store.All.OrderBy(s => s.Id)) GD.Print($"[mp] cave= {Text(s)}");
        // 0.34: cave maps reach only the player who explores (an observer must never print one for someone else's cave).
        var lastCells = new Dictionary<int, int>();
        if (_session.Actions != null)
            _session.Actions.EventReceived += e =>
            {
                if (e is not CaveMapEvent m || _world?.Generator?.Caves?.Get(m.Cave) is not { } site) return;
                int n = CaveMapRules.Count(CaveMapRules.Decode(m.Cells, site.Layout));
                if (lastCells.TryGetValue(m.Cave, out int old) && old == n) return;
                lastCells[m.Cave] = n;
                GD.Print($"[mp] cavemap~ #{m.Cave} cells={n}");
            };
        var last = new Dictionary<int, string>();
        store.Changed += s =>
        {
            if (s == null) return;
            string t = Text(s);
            if (last.TryGetValue(s.Id, out var old) && old == t) return;
            last[s.Id] = t;
            GD.Print($"[mp] cave~ {t}");
        };
    }
}
