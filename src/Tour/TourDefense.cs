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

// 0.14 defence: the single-player tour step "defense" and the multiplayer step (MpDefense).
public partial class Main
{
    /// <summary>
    /// Tour step "defense" (after workers, village, combat): a palisade ring 13 m around the town centre (one side
    /// dragged in the build menu, the others as lines), a gate in the south side (replacing segments), a watchtower
    /// inside (build preview with its range circle); the alarm mans the tower; debug bandits raid from the south: the
    /// tower shoots arrows, the bandits break at the gate (health bar); the workers repair it ("Bauen" on), a debug
    /// hit destroys one segment. Prints "[auto] defense: … ok=…".
    /// </summary>
    async Task TourDefense(string dir)
    {
        var p = _world?.Player;
        var view = _world?.Buildings;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
        if (p == null || view == null || _authority == null || tc == null || _session.Village == null)
        {
            GD.Print("[auto] defense: setup ok=False (no player, view, authority or town centre)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var mode0 = _authority.EnemyMode;
        bool debug0 = _authority.AllowDebugCommands;
        _authority.EnemyMode = EnemyMode.Normal;
        _authority.AllowDebugCommands = true;
        var rig = _world.Rig;
        var menu = _hud.Build;
        var pal = BuildingDatabase.Get(DefenseRules.Palisade);
        var gateDef = BuildingDatabase.Get(DefenseRules.Gate);
        var towerDef = BuildingDatabase.Get(DefenseRules.Watchtower);
        var built0 = _session.Buildings.All.Select(b => b.Id).ToHashSet(); // 0.34: the ring is torn down again at the end
        try
        {
            var tf = tc.GetFootprint();
            int cx = (int)Math.Floor(tf.CenterX), cz = (int)Math.Floor(tf.CenterZ);
            // 0.15: no wall may cover a building's entrance (EntranceRules); in the full tour earlier steps leave stores
            // and houses around the town centre, so the ring takes the first distance whose line crosses no entrance
            // and whose gate cells are free.
            bool RingFits(int r)
            {
                var line = new HashSet<(int, int)>();
                for (int x = cx - r; x <= cx + r; x++) { line.Add((x, cz - r)); line.Add((x, cz + r)); }
                for (int z = cz - r + 1; z < cz + r; z++) { line.Add((cx - r, z)); line.Add((cx + r, z)); }
                foreach (var b in _session.Buildings.All)
                {
                    if (b.Level != 0 || b.Id == tc.Id) continue;
                    var bd = BuildingDatabase.Get(b.Def);
                    if (EntranceRules.CellsOf(b, bd).Any(line.Contains)) return false;
                    var bf = b.GetFootprint(bd);
                    // 0.45: a building that stops nobody (the pasture of the step "animals") leaves a gap where the wall can not stand.
                    if (!DefenseRules.Blocks(bd, false) && LevelRules.Conflicts(pal, 0, bd, 0) && !DefenseRules.Replaces(pal, bd) && line.Any(c => bf.Contains(c.Item1 + 0.5, c.Item2 + 0.5))) return false;
                    for (int gx = cx - 1; gx <= cx + 1; gx++)
                        if (bf.Contains(gx + 0.5, cz - r + 0.5)) return false;
                }
                return true;
            }
            int R = new[] { 13, 14, 12, 15, 16, 17, 18 }.FirstOrDefault(RingFits);
            if (R == 0) R = 13;
            int x0 = cx - R, x1 = cx + R, z0 = cz - R, z1 = cz + R;
            // The ring cells (and the gate's way out) free of trees and rocks.
            var cells = new List<(int, int)>();
            for (int x = x0; x <= x1; x++)
            {
                cells.Add((x, z0));
                cells.Add((x, z1));
            }
            for (int z = z0 + 1; z < z1; z++)
            {
                cells.Add((x0, z));
                cells.Add((x1, z));
            }
            for (int z = z0 - 30; z < z0; z++)
            for (int x = cx - 3; x <= cx + 3; x++)
                cells.Add((x, z));
            int cleared = _authority.DebugClearNodes(cells);
            void TopUp(int wood, int stone = 0)
            {
                int have = _session.Village.Count(team, "item.wood");
                if (have < wood) _authority.VillageDeposit(team, "item.wood", wood - have);
                if (stone > 0 && _session.Village.Count(team, "item.stone") < stone) _authority.VillageDeposit(team, "item.stone", stone);
            }

            _world.TeleportPlayer(tf.CenterX, tf.CenterZ - 6);
            rig.RotateTo(0f);
            rig.ZoomTo(46f, 58f);
            rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            var cam = GetViewport().GetCamera3D();
            Vector2 Screen(double x, double z)
            {
                float g = Mathf.Max(TileBuilder.SurfaceHeight(_world.Generator, x, z), 0f);
                return cam.UnprojectPosition(new Vector3((float)(x - _world.OriginX), g, (float)(z - _world.OriginZ)));
            }

            // In the full tour many workers stand around the town centre; a wolf goes for the nearest target, so
            // the hero-only checks move the hero to a spot without workers first.
            async Task HeroAwayFromWorkers()
            {
                if (OpenGround(BuildingDatabase.Get(VillageRules.Storehouse), p.WorldX, p.WorldZ, 6, 120, noUnits: true) is not { } s) return;
                _world.TeleportPlayer(s.X, s.Z);
                rig.SnapToTarget();
                await Wait(0.8);
                await WaitUntil(() => _world.Terrain.IsSettled, 20);
            }

            // 0) A wolf bites the hero: the health bar over his head appears and fades out a few seconds later.
            var units = _world.Units;
            var vit = _authority.VitalsOf(NetConst.HostNetId);
            int me = _session.Actions.LocalNetId;
            if (units != null && vit != null)
            {
                await HeroAwayFromWorkers();
                float h0 = vit.Health;
                bool hiddenBefore = await WaitFor(() => units.PlayerBarFraction(me) == null, UnitView.PlayerBarSeconds + 2); // the combat step's last bite fades first
                _authority.Handle(NetConst.HostNetId, new DebugSpawnEnemyCommand(CombatRules.Wolf, p.WorldX + 2, p.WorldZ + 1.5, 1));
                bool heroBar = await WaitFor(() => units.PlayerBarFraction(me) is { } f && f < 0.999f && units.PlayerBarsShown > 0, 15);
                _authority.ClearEnemies();
                rig.ZoomTo(12f, 40f);
                rig.SnapToTarget();
                await Wait(0.5);
                float shownF = units.PlayerBarFraction(me) ?? -1f;
                await Shot(dir, "defense_hero_bar");
                bool faded = await WaitFor(() => units.PlayerBarFraction(me) == null && units.PlayerBarsShown == 0, UnitView.PlayerBarSeconds + 4);
                GD.Print($"[auto] defense: hero bar hidden at first {hiddenBefore}, shown after a bite {heroBar} ({shownF:0.00}, health {h0:0} -> {vit.Health:0}), faded out {faded} ok={hiddenBefore && heroBar && faded}");
                vit.Set(vit.Food, vit.Water, PlayerVitals.Max);
                _world.TeleportPlayer(tf.CenterX, tf.CenterZ - 6);
                rig.ZoomTo(46f, 58f);
                rig.SnapToTarget();
                await Wait(0.5);
            }

            // 0b) Deaths: a worker killed by a wolf falls, lies and sinks away (worker death sound); the hero is
            // defeated: he falls, the screen dims with "Du wurdest besiegt", no input, then he stands again at the
            // town centre after GameAuthority.HeroDownSeconds and the picture fades in.
            if (units != null && vit != null)
            {
                long wid = _authority.SpawnWorker(team, p.WorldX + 3, p.WorldZ - 3);
                await Frames(3);
                var wu = _authority.Units.Get(wid);
                int deaths0 = units.WorkerDeathsSeen;
                if (wu != null) wu.Damage = CombatRules.WorkerHealth - 0.5f;
                _authority.Handle(NetConst.HostNetId, new DebugSpawnEnemyCommand(CombatRules.Wolf, p.WorldX + 4.2, p.WorldZ - 3, 1));
                bool fell = await WaitFor(() => units.WorkerDeathsSeen > deaths0, 15);
                _authority.ClearEnemies();
                rig.ZoomTo(10f, 35f);
                rig.SnapToTarget();
                await Wait(1.4);
                bool lying = units.DyingWorkers > 0;
                await Shot(dir, "defense_worker_dead");
                bool sunk = await WaitFor(() => units.DyingWorkers == 0, 8);
                GD.Print($"[auto] defense: worker killed falls {fell}, lies {lying}, sinks away {sunk} ok={fell && lying && sunk}");

                await HeroAwayFromWorkers();
                vit.Set(vit.Food, vit.Water, 4);
                int downs0 = p.DownsSeen, respawns0 = p.Respawns;
                // 0.37: the lying time in simulation ticks, from the HeroDownEvents (down, up) the authority stamped.
                long downTick = -1, upTick = -1;
                void OnDown(GameEvent e)
                {
                    if (e is HeroDownEvent hd && hd.NetId == NetConst.HostNetId)
                        if (hd.Down) { if (downTick < 0) downTick = hd.Tick; }
                        else if (downTick >= 0) upTick = hd.Tick;
                }
                _session.Actions.EventReceived += OnDown;
                _authority.Handle(NetConst.HostNetId, new DebugSpawnEnemyCommand(CombatRules.Wolf, p.WorldX + 2, p.WorldZ + 1.5, 1));
                bool down = await WaitFor(() => p.DownsSeen > downs0, 15);
                _authority.ClearEnemies();
                await Wait(1.6);
                bool blocked = p.Downed && p.DeathTextShown && p.DeathDim > 0.6f;
                await Shot(dir, "defense_hero_down");
                bool up = await WaitFor(() => p.Respawns > respawns0, 10);
                await WaitFor(() => upTick >= 0, 3);
                _session.Actions.EventReceived -= OnDown;
                long layTicks = downTick >= 0 && upTick >= 0 ? upTick - downTick : -1;
                double lay = layTicks * GameAuthority.TickSeconds;
                await Wait(0.3);
                bool fading = p.DeathDim > 0.05f && !p.Downed;
                await Wait(1.0);
                rig.SnapToTarget();
                await Shot(dir, "defense_hero_up");
                double dTc = tf.DistanceTo(p.WorldX, p.WorldZ);
                GD.Print($"[auto] defense: hero defeated {down}, lies with dim screen and text {blocked}, stands again after {layTicks} ticks ({lay:0.00} s, want {TicksOf(GameAuthority.HeroDownSeconds)}) {up}, fades in {fading} -> {p.DeathDim:0.00}, {dTc:0.0} m from the town centre ok={down && blocked && up && TicksMatch(layTicks, GameAuthority.HeroDownSeconds) && fading && p.DeathDim < 0.05f && dTc < 6}");
                vit.Set(vit.Food, vit.Water, PlayerVitals.Max);
                _world.TeleportPlayer(tf.CenterX, tf.CenterZ - 6);
                rig.ZoomTo(46f, 58f);
                rig.SnapToTarget();
                await Wait(0.5);
            }

            // 1) The south side dragged in the build menu: line preview (green segments), release places it.
            TopUp(140);
            menu.Open();
            menu.Select(pal.Id);
            await Frames(2);
            menu.PointerOverride = Screen(x0 + 0.5, z0 + 0.5);
            await Frames(3);
            menu.BeginWallLine(x0, z0);
            menu.PointerOverride = Screen(x1 + 0.5, z0 + 0.5);
            await Frames(4);
            int previewOk = menu.WallPreviewOk, previewAll = menu.WallPreviewCount;
            string dragStatus = menu.StatusText;
            await Shot(dir, "defense_wall_drag");
            int before = _session.Buildings.All.Count(b => b.Def == pal.Id);
            string sent = menu.EndWallLine(x1, z0);
            await Frames(3);
            int south = _session.Buildings.All.Count(b => b.Def == pal.Id) - before;
            menu.PointerOverride = null;
            menu.Close();
            GD.Print($"[auto] defense: dragged line {previewOk}/{previewAll} green ('{dragStatus}'), sent {sent ?? "ok"}, {south} segments placed, {cleared} trees/rocks cleared ok={sent == null && previewAll == x1 - x0 + 1 && south >= previewAll - 4 && south > 0}");

            // 2) The other three sides as lines, the gate over the south side (replaces three segments).
            TopUp(140);
            _session.Actions.Send(new PlaceWallCommand(pal.Id, x0, z1, x1, z1));
            await Frames(2);
            TopUp(140);
            _session.Actions.Send(new PlaceWallCommand(pal.Id, x0, z0 + 1, x0, z1 - 1));
            await Frames(2);
            TopUp(140);
            _session.Actions.Send(new PlaceWallCommand(pal.Id, x1, z0 + 1, x1, z1 - 1));
            await Frames(2);
            _world.TeleportPlayer(cx + 0.5, z0 + 3);
            await Frames(2);
            TopUp(60);
            menu.Open();
            menu.Select(gateDef.Id);
            menu.SetRotation(0); // along the south side: the menu keeps the last turn (e.g. step "mine" turned it to its cliff)
            await Frames(2);
            string gateProblem = menu.PlaceAt(cx - 1, z0);
            await Frames(3);
            menu.Close();
            var gate = _session.Buildings.All.FirstOrDefault(b => b.Def == gateDef.Id && b.X == cx - 1 && b.Z == z0);
            int segments = _session.Buildings.All.Count(b => b.Def == pal.Id);
            bool underGate = _session.Buildings.All.Any(b => b.Def == pal.Id && b.Z == z0 && b.X >= cx - 1 && b.X <= cx + 1);
            var ring = _authority.EnclosureOf(_authority.Buildings.Get(tc.Id));
            if (ring?.Enclosed != true)
            {
                var gaps = new List<string>();
                foreach (var (gx, gz) in cells.Take((2 * R + 1) * 2 + (2 * R - 1) * 2))
                {
                    if (_session.Buildings.All.Any(b => b.Level == 0 && b.GetFootprint().Contains(gx + 0.5, gz + 0.5) && DefenseRules.Blocks(BuildingDatabase.Get(b.Def), false))) continue;
                    gaps.Add($"({gx},{gz}): {menu.CheckPlacement(pal, gx, gz, 0, true, 0) ?? "free"}");
                }
                GD.Print($"[auto] defense: ring gaps {gaps.Count}: {string.Join("; ", gaps.Take(12))}");
            }
            GD.Print($"[auto] defense: ring of {segments} segments (R {R}), gate #{gate?.Id.ToString() ?? "-"} ({gateProblem ?? "placed"}), segments under the gate {underGate}, walled in {ring?.Enclosed} ok={gate != null && !underGate && ring?.Enclosed == true}");
            { // 0.18: wall segments have the lighter contact shadow (no dark stripe where their patches overlap)
                var walls = _session.Buildings.All.Where(b => DefenseRules.IsWall(BuildingDatabase.Get(b.Def)) && view.HasGroundShadow(b.Id)).ToList();
                bool light = walls.Count > 0 && walls.All(b => Mathf.IsEqualApprox(view.GroundShadowWeightOf(b.Id), BuildingView.WallShadowWeight));
                bool gateFull = gate == null || !view.HasGroundShadow(gate.Id) || Mathf.IsEqualApprox(view.GroundShadowWeightOf(gate.Id), 1f);
                GD.Print($"[auto] defense: wall contact shadows {walls.Count} light ({BuildingView.WallShadowWeight}) {light}, gate full {gateFull} ok={light && gateFull}");
            }
            if (gate == null) return;

            // 3) The watchtower inside: build preview with the range circle.
            TopUp(80, 15);
            (int X, int Z)? spot = null;
            foreach (var (dx, dz) in new[] { (4, 5), (-6, 5), (6, 3), (-8, 3), (2, 8), (-4, 8), (8, 8), (-10, 10), (9, 2), (-10, 2) })
            {
                int tx = cx + dx, tz = z0 + dz;
                if (menu.CheckPlacement(towerDef, tx, tz, 0, true, 0) == null)
                {
                    spot = (tx, tz);
                    break;
                }
            }
            if (spot is not { } ts)
            {
                GD.Print("[auto] defense: no spot for the watchtower inside the ring ok=False");
                return;
            }
            // Seen from the north, the spot lies above the hero on screen: the build menu covers the lower half.
            _world.TeleportPlayer(ts.X + 1, ts.Z - 3);
            rig.RotateTo(Mathf.Pi);
            rig.SnapToTarget();
            await Frames(3);
            menu.Open();
            menu.Select(towerDef.Id);
            await Frames(2);
            menu.PointerOverride = Screen(ts.X + 1, ts.Z + 1);
            await Frames(5);
            bool circle = AreaOverlay.Current?.PreviewShown == true;
            await Shot(dir, "defense_tower_preview");
            rig.RotateTo(0f);
            rig.SnapToTarget();
            string towerProblem = menu.PlaceAt(ts.X, ts.Z);
            menu.PointerOverride = null;
            await Frames(3);
            menu.Close();
            var tower = _session.Buildings.All.FirstOrDefault(b => b.Def == towerDef.Id && b.X == ts.X && b.Z == ts.Z);
            GD.Print($"[auto] defense: watchtower #{tower?.Id.ToString() ?? "-"} at ({ts.X}, {ts.Z}) ({towerProblem ?? "placed"}), range circle in the preview {circle} ok={tower != null && circle}");
            if (tower == null) return;
            if (tower.Construction != null) _authority.AddBuildWork(tower.Id, 1000);

            // 4) Alarm: sheltering workers man the tower; the archer shows on the platform.
            var workers = _session.Units.All.Where(u => u.Kind == UnitRules.Worker && u.Team == team).Select(u => u.Id).ToList();
            for (int i = workers.Count; i < 3; i++) workers.Add(_authority.SpawnWorker(team, tf.CenterX - 2 + i, tf.Z0 - 2));
            // Two fresh workers beside the tower: the alarm picks the nearest sheltering worker, and in the full tour the
            // others may be anywhere (outside the ring, in a mine, hurt) – the archer must not depend on them.
            var tfp = tower.GetFootprint();
            for (int i = 0; i < 2; i++) _authority.SpawnSoldier(team, MilitaryRules.Archer, tfp.CenterX - 0.8 + 1.6 * i, tfp.Z0 - 1.2); // 0.34: only Bogenschützen garrison towers (the alarm calls idle archers near it)
            await Frames(2);
            _session.Actions.Send(new AlarmCommand(true));
            bool manned = await WaitFor(() => _authority.GarrisonOf(tower.Id) >= 1 && view.GuardShown(tower.Id), 40);
            if (!manned)
                foreach (var g in _session.Units.All.Where(u => u.Order == UnitOrder.Work && u.Target == tower.Id))
                    GD.Print($"[auto] defense: tower guard #{g.Id} {g.Activity} at ({g.X:0.0}, {g.Z:0.0}), {tfp.DistanceTo(g.X, g.Z):0.0} m from the tower");
            _world.TeleportPlayer(ts.X + 1, ts.Z + 4);
            rig.ZoomTo(30f, 50f);
            rig.SnapToTarget();
            await Wait(0.6);
            await Shot(dir, "defense_tower_manned");
            GD.Print($"[auto] defense: alarm mans the tower: garrison {_authority.GarrisonOf(tower.Id)}, synced {tower.Garrison}, archer shown {view.GuardShown(tower.Id)} ok={manned}");

            // 5) Bandits raid from the south: arrows from the tower, they break at the gate.
            int arrows0 = view.ArrowsSeen, hits0 = view.BuildingHitsSeen;
            var gf = gate.GetFootprint();
            // 12 m in front of the gate: within the tower's reach at once. From 26 m away the raiders sometimes stayed out of
            // reach in the full tour (2 of 6 runs, crowded village; the lines below list them when it happens).
            _session.Actions.Send(new DebugRaidCommand(gf.CenterX, gf.CenterZ - 12, 3));
            _world.TeleportPlayer(gf.CenterX, gf.CenterZ + 5);
            rig.RotateTo(0f);
            rig.ZoomTo(34f, 52f);
            rig.SnapToTarget();
            bool shot = await WaitFor(() => view.ArrowsSeen > arrows0, 30);
            await Wait(0.25);
            await Shot(dir, "defense_arrows");
            int bandits = _session.Units.All.Count(u => u.Kind == CombatRules.Bandit);
            GD.Print($"[auto] defense: tower shoots: arrows {view.ArrowsSeen - arrows0}, bandits left {bandits} ok={shot}");
            if (!shot)
            {
                var tcs = _session.Buildings.All.Where(b => b.Def == VillageRules.TownCenter).Select(b => $"#{b.Id}@({b.GetFootprint().CenterX:0},{b.GetFootprint().CenterZ:0})");
                foreach (var u in _session.Units.All.Where(u => u.Kind == CombatRules.Bandit))
                    GD.Print($"[auto] defense: bandit #{u.Id} {u.Order} {u.Activity} at ({u.X:0.0}, {u.Z:0.0}) home ({u.AnchorX:0}, {u.AnchorZ:0}), {gf.DistanceTo(u.X, u.Z):0.0} m from the gate, tower {tower.GetFootprint().DistanceTo(u.X, u.Z):0.0} m; town centres {string.Join(" ", tcs)} (ring #{tc.Id}), garrison {_authority.GarrisonOf(tower.Id)}");
            }
            bool attacked = await WaitFor(() => gate.Damage > 0 && view.BuildingHitsSeen > hits0 || _session.Units.All.All(u => u.Kind != CombatRules.Bandit), 60);
            bool byBandits = gate.Damage > 0;
            if (!byBandits)
            {
                // The tower was faster: hurt the gate by hand to show the bar and the repair.
                _session.Actions.Send(new DebugDamageBuildingCommand(gate.Id, 220));
                await WaitFor(() => gate.Damage > 0, 3);
            }
            await Wait(0.5);
            string bar = view.HealthBarText(gate.Id);
            await Shot(dir, "defense_gate_attack");
            var inside = _authority.EnclosureOf(_authority.Buildings.Get(tc.Id));
            bool noneInside = inside != null && _session.Units.All.Where(u => u.Kind == CombatRules.Bandit).All(u => !inside.Contains(u.X, u.Z));
            GD.Print($"[auto] defense: bandits attack the gate {byBandits} (hits seen {view.BuildingHitsSeen - hits0}), gate {DefenseRules.Health(gate):0}/{DefenseRules.MaxHealth(gateDef):0}, bar '{bar ?? "-"}', none inside {noneInside}, arrows {view.ArrowsSeen - arrows0} ok={attacked && bar != null && noneInside && view.ArrowsSeen > arrows0}");

            // 6) All-clear; the workers repair the gate (the "Bauen" job), paid from the stockpile.
            _authority.ClearEnemies();
            _session.Actions.Send(new AlarmCommand(false));
            await Frames(2);
            if (gate.Damage < 150) _session.Actions.Send(new DebugDamageBuildingCommand(gate.Id, 150 - gate.Damage));
            await Frames(2);
            // In the full tour workers that sheltered during the alarm still carry wood home: let them deliver first
            // (all jobs off), so only the repair changes the stockpile's wood while it is measured.
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            await WaitFor(() => !_session.Units.All.Any(u => u.Team == team && u.CarryCount > 0 && u.Carry == "item.wood"), 25);
            await Wait(0.5);
            TopUp(80);
            int wood0 = _session.Village.Count(team, "item.wood");
            // Wood still delivered meanwhile (a worker that could not reach a store before, a workplace) is counted out.
            int delivered = 0;
            void OnDeposit(Unit u, string item, int offered, int accepted)
            {
                if (u.Team == team && item == "item.wood") delivered += accepted;
            }
            _authority.UnitDeposited += OnDeposit;
            float damage0 = gate.Damage;
            _authority.SetJobPriorities(team, new Dictionary<string, int>(JobRules.OffPriorities) { ["build"] = 3 });
            bool repairing = await WaitFor(() => gate.Damage < damage0 - 1, 40);
            await Shot(dir, "defense_repair");
            bool repaired = await WaitFor(() => gate.Damage <= 0, 60);
            await Wait(0.3);
            _authority.UnitDeposited -= OnDeposit;
            int used = wood0 + delivered - _session.Village.Count(team, "item.wood");
            GD.Print($"[auto] defense: workers repair the gate: started {repairing}, done {repaired}, wood used {used} ({delivered} delivered meanwhile), bar gone {view.HealthBarText(gate.Id) == null} ok={repairing && repaired && used > 0 && view.HealthBarText(gate.Id) == null}");
            _authority.SetJobPriorities(team, JobRules.OffPriorities);

            // 7) A segment destroyed: removed, the ring is open.
            var seg = _session.Buildings.All.Where(b => b.Def == pal.Id && b.Z == z0).OrderBy(b => Math.Abs(b.X - (cx + 6))).FirstOrDefault();
            if (seg != null)
            {
                int hits1 = view.BuildingHitsSeen;
                _session.Actions.Send(new DebugDamageBuildingCommand(seg.Id, 1000));
                bool gone = await WaitFor(() => _session.Buildings.Get(seg.Id) == null, 3);
                await Wait(0.4);
                await Shot(dir, "defense_breach");
                var open = _authority.EnclosureOf(_authority.Buildings.Get(tc.Id));
                GD.Print($"[auto] defense: segment #{seg.Id} destroyed {gone}, hit seen {view.BuildingHitsSeen > hits1}, ring open {open?.Enclosed == false} ok={gone && open?.Enclosed == false}");
            }
        }
        catch (Exception e)
        {
            GD.Print($"[auto] defense: failed {e.Message} ok=False");
        }
        finally
        {
            menu.PointerOverride = null;
            if (menu.IsOpen) menu.Close();
            _authority.ClearEnemies();
            if (_authority.AlarmActive(team)) _authority.Alarm(team, false);
            _authority.EnemyMode = mode0;
            // 0.34: tear the ring, gate and tower down again (instant in tour runs). The ring closes the stockpile off: its
            // gate lies beyond the path search of workers outside (NavSearch.Margin), so a later step's worker spawned
            // outside could not walk to the stockpile (foodstock's food trip after defense in the same run).
            foreach (var b in _session.Buildings.All.Where(b => !built0.Contains(b.Id)).ToList())
            {
                var bf = b.GetFootprint();
                _authority.UpdatePosition(NetConst.HostNetId, bf.CenterX, bf.Z0 - 0.8, false); // within reach for the authority
                _authority.Handle(NetConst.HostNetId, new RemoveBuildingCommand(b.Id, Timed: false));
            }
            _authority.UpdatePosition(NetConst.HostNetId, p.WorldX, p.WorldZ, false);
            _authority.AllowDebugCommands = debug0;
        }
        GD.Print("[auto] defense: done");
    }

    /// <summary>
    /// Multiplayer step "defense" (roles a and walk): a wolf bites the hero (the others see his health bar drop), a
    /// palisade line, a watchtower manned by the alarm shoots at a wolf (arrow events), debug damage on one segment and
    /// the destruction of another, and last the hero is defeated by a pack: he lies down (input blocked), then stands
    /// again at the town centre after GameAuthority.HeroDownSeconds. Prints "[mp] defense: …" lines; observers log
    /// "[mp] p-health", "[mp] hero-down", "[mp] arrow", "[mp] bld-hp" lines (MpWatchDefense) and "[death] …".
    /// </summary>
    async Task MpDefense()
    {
        var p = _world.Player;
        var units = _world.Units;
        int me = _session.Actions.LocalNetId;
        void ClearWolves() => _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, p.WorldX, p.WorldZ, 0));

        // In the full run the earlier steps leave workers and buildings around the hero: a wolf goes for the nearest
        // target and the tower needs free ground, so the hero first walks to an open spot without workers.
        var lagerDef = BuildingDatabase.Get(VillageRules.Storehouse);
        if ((OpenGround(lagerDef, p.WorldX, p.WorldZ, 9, 90, noUnits: true) ?? OpenGround(lagerDef, p.WorldX, p.WorldZ, 6, 180, noUnits: true)) is { } open)
        {
            p.WalkTo(open.X, open.Z);
            await WaitFor(() => !InGame || Math.Abs(p.WorldX - open.X) + Math.Abs(p.WorldZ - open.Z) < 2.5, 60);
            if (p.HasTarget) p.ClearTarget();
            await Wait(0.5);
            if (!InGame) return;
        }

        // 1) Health bar: a wolf bites.
        // The wolf goes for the nearest hero or worker: it appears right next to the hero (workers may still walk by in
        // the full run, then it bites one of them; up to three tries). Health regenerates meanwhile, so a bite is a drop
        // against the last sample, not against the start.
        float h0 = _session.Vitals.Health;
        bool bitten = false;
        for (int attempt = 0; attempt < 3 && !bitten && InGame; attempt++)
        {
            if (attempt > 0)
            {
                ClearWolves();
                await Wait(0.5);
            }
            GD.Print(Inv($"[mp] defense-bite try {attempt + 1}: hero at ({p.WorldX:0.0}, {p.WorldZ:0.0}), nearest worker {_session.Units.All.Where(u => u.Kind == UnitRules.Worker).Select(u => Dist(u.X, u.Z, p.WorldX, p.WorldZ)).DefaultIfEmpty(-1).Min():0.0} m"));
            float last = _session.Vitals.Health;
            // 0.32: the wolf takes the nearest target; spawn it on the hero's side away from the nearest worker.
            double ox = 1.4, oz = 0.6;
            var near = _session.Units.All.Where(u => u.Kind == UnitRules.Worker).OrderBy(u => Dist(u.X, u.Z, p.WorldX, p.WorldZ)).FirstOrDefault();
            if (near != null && Dist(near.X, near.Z, p.WorldX, p.WorldZ) is > 0.05 and < 8)
            {
                double d = Dist(near.X, near.Z, p.WorldX, p.WorldZ);
                ox = (p.WorldX - near.X) / d * 1.5;
                oz = (p.WorldZ - near.Z) / d * 1.5;
            }
            _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, p.WorldX + ox, p.WorldZ + oz, 1));
            bitten = await WaitFor(() =>
            {
                if (!InGame) return true;
                float h = _session.Vitals.Health;
                if (h < last - 0.5f) return true;
                last = Math.Max(last, h);
                return false;
            }, 15) && InGame;
        }
        await Wait(0.5);
        ClearWolves();
        if (!InGame) return;
        float? bar = units?.PlayerBarFraction(me);
        GD.Print(Inv($"[mp] defense: hero hurt net=#{me} health={h0:0}->{_session.Vitals.Health:0} own-bar={bar ?? -1:0.00} ok={bitten && bar is < 1f}"));

        // 2) Walls, a manned tower shooting, damage and destruction.
        _session.Actions.Send(new DebugGrantCommand("item.wood", 200));
        _session.Actions.Send(new DebugGrantCommand("item.stone", 30));
        await Wait(0.5);
        int hx = (int)Math.Floor(p.WorldX), hz = (int)Math.Floor(p.WorldZ);
        var before = _session.Buildings.All.Select(b => b.Id).ToHashSet();
        _session.Actions.Send(new PlaceWallCommand(DefenseRules.Palisade, hx - 4, hz + 5, hx + 4, hz + 5));
        await WaitFor(() => !InGame || _session.Buildings.All.Count(b => !before.Contains(b.Id) && b.Def == DefenseRules.Palisade) >= 3, 5);
        if (!InGame) return;
        var walls = _session.Buildings.All.Where(b => !before.Contains(b.Id) && b.Def == DefenseRules.Palisade).OrderBy(b => b.X).ToList();
        var towerDef = BuildingDatabase.Get(DefenseRules.Watchtower);
        (int X, int Z)? spot = null;
        string towerProblem = null;
        // The preferred spots first, then any spot within reach that is not in front of the wall line.
        var tries = new List<(int, int)> { (-1, -5), (3, -4), (-5, -3), (4, 1), (-6, 1), (1, -7) };
        for (int r = 2; r <= 8; r++)
            for (int dz = -r; dz <= r; dz++)
                for (int dx = -r; dx <= r; dx++)
                    if (Math.Max(Math.Abs(dx), Math.Abs(dz)) == r && dz < 3) tries.Add((dx, dz));
        foreach (var (dx, dz) in tries)
        {
            string problem = _hud.Build.CheckPlacement(towerDef, hx + dx, hz + dz, 0);
            towerProblem ??= problem;
            if (problem == null)
            {
                spot = (hx + dx, hz + dz);
                break;
            }
        }
        if (spot == null) GD.Print($"[mp] defense: no tower spot near ({hx}, {hz}): {towerProblem}");
        Building tower = null;
        if (spot is { } ts)
        {
            _session.Actions.Send(new PlaceBuildingCommand(towerDef.Id, ts.X, ts.Z, 0));
            await WaitFor(() => !InGame || (tower = _session.Buildings.All.FirstOrDefault(b => b.Def == towerDef.Id && b.X == ts.X && b.Z == ts.Z)) != null, 5);
        }
        if (!InGame) return;
        int arrows = 0;
        void OnArrow(GameEvent e)
        {
            if (e is ArrowEvent a && a.Tower == tower?.Id) arrows++;
        }
        _session.Actions.EventReceived += OnArrow;
        bool manned = false;
        if (tower != null)
        {
            var tf = tower.GetFootprint();
            _session.Actions.Send(new DebugTroopsCommand("spawn", MilitaryRules.Archer, tf.CenterX, tf.Z0 - 1.5, 1)); // 0.34: only Bogenschützen garrison towers
            await Wait(0.5);
            _session.Actions.Send(new AlarmCommand(true));
            manned = await WaitFor(() => !InGame || (_session.Buildings.Get(tower.Id)?.Garrison ?? 0) > 0, 30);
            _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, tf.CenterX + 13, tf.CenterZ, 1));
            await WaitFor(() => !InGame || arrows >= 2, 15);
            ClearWolves();
            _session.Actions.Send(new AlarmCommand(false));
        }
        _session.Actions.EventReceived -= OnArrow;
        if (!InGame) return;
        Building hurt = walls.FirstOrDefault(), broken = walls.LastOrDefault();
        bool damaged = false, destroyed = false;
        if (hurt != null && broken != null && hurt != broken)
        {
            _session.Actions.Send(new DebugDamageBuildingCommand(hurt.Id, 50));
            damaged = await WaitFor(() => !InGame || Math.Abs((_session.Buildings.Get(hurt.Id)?.Damage ?? 0) - 50) < 0.01f, 5);
            _session.Actions.Send(new DebugDamageBuildingCommand(broken.Id, 1000));
            destroyed = await WaitFor(() => !InGame || _session.Buildings.Get(broken.Id) == null, 5);
        }
        if (!InGame) return;
        GD.Print(Inv($"[mp] defense: walls={walls.Count} tower=#{tower?.Id ?? 0} garrison={(manned ? 1 : 0)} arrows={arrows} damaged=#{hurt?.Id ?? 0} destroyed=#{broken?.Id ?? 0} ok={walls.Count >= 3 && tower != null && manned && arrows > 0 && damaged && destroyed}"));

        // 3) Death: a pack defeats the hero (a worker of his may fall too); he lies, then stands again.
        _session.Actions.Send(new DebugSpawnWorkersCommand(1, p.WorldX + 1.5, p.WorldZ - 1.5));
        await Wait(0.8);
        int downs0 = p.DownsSeen, r0 = p.Respawns;
        // 0.37: the lying time in simulation ticks of the server (HeroDownEvent.Tick of the fall and of the stand-up).
        long downTick = -1, upTick = -1;
        void OnDown(GameEvent e)
        {
            if (e is HeroDownEvent hd && hd.NetId == me)
                if (hd.Down) { if (downTick < 0) downTick = hd.Tick; } // the first fall
                else if (downTick >= 0) upTick = hd.Tick;
        }
        _session.Actions.EventReceived += OnDown;
        _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, p.WorldX + 2.5, p.WorldZ + 2, 6));
        bool down = await WaitFor(() => !InGame || p.DownsSeen > downs0, 45);
        // 0.47 (r47b): looked at in every frame while he lies, a single look can fall into a long frame under load.
        bool lying = false;
        bool up = await WaitFor(() =>
        {
            lying |= p.Downed && p.DeathTextShown;
            return !InGame || p.Respawns > r0;
        }, 14);
        // the respawn (to him) and the stand-up event (to all) are two messages: the second may come a frame later
        await WaitFor(() => !InGame || upTick >= 0, 3);
        _session.Actions.EventReceived -= OnDown;
        long layTicks = downTick >= 0 && upTick >= 0 ? upTick - downTick : -1;
        ClearWolves();
        await Wait(1.5);
        if (!InGame) return;
        GD.Print(Inv($"[mp] defense: hero down net=#{me} lay={layTicks} ticks ({layTicks * GameAuthority.TickSeconds:0.00}s, want {TicksOf(GameAuthority.HeroDownSeconds)}) text={lying} stands={up} dim={p.DeathDim:0.00} ok={down && lying && up && TicksMatch(layTicks, GameAuthority.HeroDownSeconds) && !p.Downed}"));
    }

    /// <summary>Observer side: heroes' health and falls, arrows, building hit points ("[mp] p-health", "[mp] hero-down", "[mp] arrow", "[mp] bld-hp").</summary>
    void MpWatchDefense()
    {
        var hp = new Dictionary<long, (int, int)>();
        foreach (var b in _session.Buildings.All)
            hp[b.Id] = ((int)DefenseRules.Health(b), b.Garrison);
        _session.Buildings.Changed += b =>
        {
            var now = ((int)DefenseRules.Health(b), b.Garrison);
            if (hp.TryGetValue(b.Id, out var old) && old == now) return;
            hp[b.Id] = now;
            if (DefenseRules.Destructible(BuildingDatabase.Get(b.Def)) || b.Damage > 0)
                GD.Print($"[mp] bld-hp #{b.Id} {b.Def} hp={now.Item1}/{(int)DefenseRules.MaxHealth(b)} garrison={b.Garrison}");
        };
        _session.Actions.EventReceived += async e =>
        {
            switch (e)
            {
                case PlayerHealthEvent ph:
                    await Frames(2);
                    float? f = _world?.Units?.PlayerBarFraction(ph.NetId);
                    GD.Print(Inv($"[mp] p-health #{ph.NetId} health={ph.Health:0} bar={f ?? -1:0.00}"));
                    break;
                case HeroDownEvent hd:
                    GD.Print(Inv($"[mp] hero-down #{hd.NetId} down={hd.Down} tick={hd.Tick}")); // 0.37: the server's tick (mp_test: lying time in ticks)
                    break;
                case ArrowEvent a:
                    GD.Print($"[mp] arrow tower=#{a.Tower} target=#{a.Target}");
                    break;
            }
        };
    }
}
