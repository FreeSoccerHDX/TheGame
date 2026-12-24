using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using static System.FormattableString;

namespace Gnomeworks;

// 0.37 portals: single-player tour step "portals" and multiplayer step (group "portals", tools/mp_test.ps1). Rules in
// src/Game/Portals.cs, authority src/Net/GameAuthority.Portals.cs, client src/Main/MainPortals.cs and src/UI/PortalWindow.cs.
public partial class Main
{
    /// <summary>
    /// Tour step "portals" (list workers,village before it). The Dorf age; a portal placed through the build menu (tab
    /// "Dorf", ghost "portals_build"), a second one ~150 m away and a third ~520 m away (beyond the 400 m range). A click
    /// on the first opens the window ("portals_window": the second in range, the third too far); "Reisen" takes the hero
    /// there and the store pays 100 Nahrung, 10 Stein, 50 Holz ("portals_arrived"). There the far one is bound as
    /// Heimportal and reached; two workers sent onto it step through to its Heimportal (the first); the preview refuses
    /// a portal at a settlement; a bandit next to the middle portal attacks it. Prints "[auto] portals: … ok=…".
    /// </summary>
    async Task TourPortals(string dir)
    {
        var p = _world?.Player;
        var menu = _hud?.Build;
        var window = PortalWindow.Find(_hud);
        if (p == null || menu == null || window == null || _authority == null || _session?.Village == null)
        {
            GD.Print("[auto] portals: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        const int me = NetConst.HostNetId;
        bool debug0 = _authority.AllowDebugCommands;
        _authority.AllowDebugCommands = true;
        var placed = new List<long>();
        var def = BuildingDatabase.Get(PortalRules.Portal);
        double startX = p.WorldX, startZ = p.WorldZ;
        if (_hud.Storage.IsOpen) _hud.Storage.Close();
        if (menu.IsOpen) menu.Close();
        try
        {
            await CloseEventCard();
            await WaitFor(() => !_authority.HeroIsDown(me), GameAuthority.HeroDownSeconds + 20);
            if (_authority.VitalsOf(me) is { } hv) hv.Set(Math.Max(hv.Food, 80), Math.Max(hv.Water, 80), 100);
            _authority.ClearEnemies(p.WorldX, p.WorldZ, 300);
            _session.Actions.Send(new DebugTroopsCommand("age", "age.craft"));
            _authority.VillageDeposit(team, "item.wood", 200); // the build preview (OpenGround) checks the cost too
            _authority.VillageDeposit(team, "item.stone", 200);
            await Wait(5); // the "Neues Zeitalter" banner fades (screenshots)

            // Three spots on one level: A near the hero, B ~150 m east, C ~520 m away (out of range).
            (double X, double Z)? Spot(double x, double z) => OpenGround(def, x, z, 4, 120, noUnits: true);
            var a = Spot(startX + 12, startZ + 6);
            (double X, double Z)? b = null, c = null;
            for (int k = 0; k < 48 && a != null && (b == null || c == null); k++) // 0.40: 16 directions, the portal is 6 wide
            {
                double ang = k * Math.PI / 8, dx = Math.Cos(ang), dz = Math.Sin(ang);
                b = Spot(a.Value.X + dx * 150, a.Value.Z + dz * 150);
                double out3 = 540 + k / 16 * 90;
                c = b == null ? null : Spot(a.Value.X + dx * out3, a.Value.Z + dz * out3);
                if (c != null && PortalRules.Distance(new Building { Def = def.Id, X = (int)b.Value.X, Z = (int)b.Value.Z }, new Building { Def = def.Id, X = (int)c.Value.X, Z = (int)c.Value.Z }) <= 410) c = null;
            }
            if (a == null || b == null || c == null)
            {
                GD.Print($"[auto] portals: no open ground A {a != null} B {b != null} C {c != null} (here: {menu.CheckPlacement(def, (int)startX + 6, (int)startZ + 6, 0, true, 0) ?? "free"}) ok=False");
                return;
            }
            var (ax, az) = ((int)Math.Floor(a.Value.X) - 1, (int)Math.Floor(a.Value.Z) - 1);
            _authority.DebugClearNodes(Enumerable.Range(-3, 9).SelectMany(dz => Enumerable.Range(-3, 12).Select(dx => (ax + dx, az + dz))));

            // 1) The build menu: tab "Dorf", the portal's ghost; placed, then finished.
            _world.TeleportPlayer(ax + 3, az + 7.5);
            _world.Rig.RotateTo(0f);
            _world.Rig.ZoomTo(16f, 50f);
            _world.Rig.SnapToTarget();
            menu.Open();
            menu.Select(PortalRules.Portal);
            menu.PointerOverride = CellScreen(def, ax, az, 0);
            await Frames(4);
            string lockText = TechRules.BuildingLock(def, _session.Tech.Of(team));
            await Shot(dir, "portals_build");
            string problem = menu.PlaceAt(ax, az);
            menu.PointerOverride = null;
            menu.Close();
            Building pa = null;
            await WaitFor(() => (pa = _session.Buildings.All.FirstOrDefault(x => x.Def == PortalRules.Portal && x.X == ax && x.Z == az)) != null, 3);
            if (pa != null)
            {
                placed.Add(pa.Id);
                _authority.AddBuildWork(pa.Id, 1e6);
            }
            await WaitFor(() => pa?.Construction == null, 3);
            GD.Print($"[auto] portals: build menu tab '{def.Category}', locked '{lockText ?? "-"}', placed {problem ?? "ok"} #{pa?.Id} finished {pa?.Construction == null} ok={def.Category == "Dorf" && lockText == null && problem == null && pa != null && pa.Construction == null}");
            if (pa == null) return;
            Building Put((double X, double Z) s)
            {
                _session.Actions.Send(new PortalCommand("debug-place", 0, X: (int)Math.Floor(s.X) - 1, Z: (int)Math.Floor(s.Z) - 1));
                var nb = _session.Buildings.All.FirstOrDefault(x => x.Def == PortalRules.Portal && x.X == (int)Math.Floor(s.X) - 1 && x.Z == (int)Math.Floor(s.Z) - 1);
                if (nb != null) placed.Add(nb.Id);
                return nb;
            }
            var pb = Put(b.Value);
            var pc = Put(c.Value);
            if (pb == null || pc == null)
            {
                GD.Print($"[auto] portals: second/third portal not placed B {pb != null} C {pc != null} ok=False");
                return;
            }

            // 2) The window at the first portal: B in range, C too far; "Reisen" to B pays the fee.
            _session.Actions.Send(new DebugGrantCommand(VillageRules.Food, 400));
            _authority.VillageDeposit(team, "item.wood", 200);
            _authority.VillageDeposit(team, "item.stone", 100);
            var paf = pa.GetFootprint();
            _world.TeleportPlayer(paf.CenterX + 0.5, paf.Z1 + 3.5);
            _world.Rig.RotateTo(0f);
            _world.Rig.SnapToTarget();
            await Frames(3);
            p.WalkToAndOpen(pa);
            bool opened = await WaitFor(() => window.IsOpen && window.PortalId == pa.Id, 8);
            await Frames(4);
            string shown = window.ShownText;
            await Shot(dir, "portals_window");
            bool listOk = shown.Contains(PortalRules.Label(pb)) && shown.Contains("zu weit") && shown.Contains("100 Nahrung, 10 Stein, 50 Holz");
            int food0 = _session.Village.Count(team, VillageRules.Food), stone0 = _session.Village.Count(team, "item.stone"), wood0 = _session.Village.Count(team, "item.wood");
            window.Travel(pb.Id);
            var pbf = pb.GetFootprint();
            bool there = await WaitFor(() => pbf.DistanceTo(p.WorldX, p.WorldZ) < 6, 8); // 0.40: 2.5 s warm-up
            await Wait(1.2); // the veil fades
            await Shot(dir, "portals_arrived");
            int paidFood = food0 - _session.Village.Count(team, VillageRules.Food), paidStone = stone0 - _session.Village.Count(team, "item.stone"), paidWood = wood0 - _session.Village.Count(team, "item.wood");
            GD.Print(Invariant($"[auto] portals: window opened {opened} ({shown}), trip to B {there} at ({p.WorldX:0}, {p.WorldZ:0}), paid {paidFood} Nahrung {paidStone} Stein {paidWood} Holz ok={opened && listOk && there && paidFood >= 100 && paidStone == 10 && paidWood == 50 && !window.IsOpen}"));

            // 3) At B: C bound as Heimportal (at any distance), the trip there.
            await Wait(0.3);
            p.WalkToAndOpen(pb);
            bool openedB = await WaitFor(() => window.IsOpen && window.PortalId == pb.Id, 8);
            window.Bind(pc.Id);
            bool bound = await WaitFor(() => pb.PortalHome == pc.Id, 3);
            bool shownHome = await WaitFor(() => window.ShownText.Contains("Heimportal: " + PortalRules.Label(pc)), 2); // the window refreshes twice a second
            await Frames(4);
            string shownB = window.ShownText;
            await Shot(dir, "portals_bound");
            window.Travel(pc.Id);
            var pcf = pc.GetFootprint();
            bool far = await WaitFor(() => pcf.DistanceTo(p.WorldX, p.WorldZ) < 6, 8);
            double dist = PortalRules.Distance(pb, pc);
            GD.Print(Invariant($"[auto] portals: Heimportal bound {bound} ({shownB}), trip over {dist:0} m (range {_authority.PortalRange(team):0}) {far} ok={openedB && bound && shownHome && far && dist > _authority.PortalRange(team)}"));

            // 4) Two workers sent onto C step through to its Heimportal A (a quarter of the fee each).
            _session.Actions.Send(new PortalCommand("bind", pc.Id, pa.Id));
            await WaitFor(() => pc.PortalHome == pa.Id, 3);
            var before = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(2, pcf.CenterX + 4, pcf.Z1 + 4));
            await WaitFor(() => _session.Units.All.Count(u => !before.Contains(u.Id) && u.Team == team) >= 2, 3);
            var ids = _session.Units.All.Where(u => !before.Contains(u.Id) && u.Team == team).Select(u => u.Id).Take(2).ToList();
            stone0 = _session.Village.Count(team, "item.stone");
            _world.Units?.Select(ids);
            _session.Actions.Send(new UnitOrderCommand(ids, UnitOrder.Build, pcf.CenterX, pcf.CenterZ, null, pc.Id));
            bool through = await WaitFor(() => ids.All(id => _session.Units.Get(id) is { } u && paf.DistanceTo(u.X, u.Z) < 8), 40);
            await Frames(3);
            int unitStone = stone0 - _session.Village.Count(team, "item.stone");
            GD.Print($"[auto] portals: {ids.Count} workers sent onto the portal stepped through to its Heimportal {through}, paid {unitStone} Stein ok={ids.Count == 2 && through && unitStone == 6}");
            _world.Units?.Select(Array.Empty<long>());

            // 5) The preview refuses a portal near an NPC settlement or a camp.
            string near = null;
            var site = _world.Generator?.Factions?.Sites.FirstOrDefault(s => _session.Factions?.Get(s.Id) is not { Abandoned: true });
            if (site != null)
            {
                int sx = (int)Math.Floor(site.X + site.Radius + 20), sz = (int)Math.Floor(site.Z);
                near = menu.CheckPlacement(def, sx, sz, 0, true, 0);
            }
            GD.Print($"[auto] portals: preview near '{site?.Name ?? "-"}': {near ?? "free"} ok={site != null && near?.StartsWith("Zu nah") == true}");

            // 6) A bandit next to B attacks it (the hero is at A, far away).
            float dmg0 = pb.Damage;
            _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Bandit, pbf.CenterX + 5, pbf.CenterZ, 1));
            bool hit = await WaitFor(() => pb.Damage > dmg0 || _session.Buildings.Get(pb.Id) == null, 25);
            GD.Print(Invariant($"[auto] portals: a bandit next to the portal attacks it: damage {pb.Damage:0}/{DefenseRules.MaxHealth(pb):0} ok={hit}"));
            _authority.ClearEnemies(pbf.CenterX, pbf.CenterZ, 60);
            await Tour38Portals(dir, pa.Id, pb.Id, pc.Id);
        }
        catch (Exception e)
        {
            GD.Print($"[auto] portals: failed {e.Message} ok=False");
        }
        finally
        {
            window = PortalWindow.Find(_hud) ?? window; // 0.38: the step reloads the world (new HUD objects)
            menu = _hud?.Build ?? menu;
            window.Close();
            menu.PointerOverride = null;
            if (menu.IsOpen) menu.Close();
            foreach (long id in placed)
                _session.Buildings.Remove(id); // 0.40: directly (the command was refused: the hero stands far from some of them)
            _world.TeleportPlayer(startX, startZ);
            _world.Rig.SnapToTarget();
            _authority.AllowDebugCommands = debug0;
            await Frames(3);
        }
    }

    /// <summary>
    /// 0.38 part of the tour step "portals" (after the bandit; the hero stands at C): a wolf and the raider of a hostile
    /// NPC faction attack portal B, the raider of a neutral one doesn't; two workers sent onto C (Heimportal B) stop where
    /// they are when B is destroyed on their way (one notice); two more sent onto C (Heimportal A) are on their way when
    /// the world is saved and loaded again, and after loading they finish the trip to A. Sim-time waits only.
    /// </summary>
    async Task Tour38Portals(string dir, long aId, long bId, long cId)
    {
        const int team = VillageRules.DefaultTeam;
        const int me = NetConst.HostNetId;
        var pb = _session.Buildings.Get(bId);
        var pc = _session.Buildings.Get(cId);
        if (pb == null || pc == null)
        {
            GD.Print($"[auto] portals: 0.38 portals missing B {pb != null} C {pc != null} ok=False");
            return;
        }
        var pbf = pb.GetFootprint();
        var pcf = pc.GetFootprint();
        var mode0 = _authority.EnemyMode;
        if (!CombatRules.Aggressive(mode0)) _authority.EnemyMode = EnemyMode.Normal; // wolves attack only in aggressive modes

        // 1) A wolf next to B attacks it.
        float d0 = pb.Damage;
        _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, pbf.X1 + 5, pbf.CenterZ, 1));
        bool wolf = await WaitFor(() => pb.Damage > d0, 40);
        GD.Print(Invariant($"[auto] portals: a wolf next to the portal attacks it: damage {d0:0} -> {pb.Damage:0} ok={wolf}"));
        _authority.ClearEnemies(pbf.CenterX, pbf.CenterZ, 60);

        // 2) Raiders of an NPC faction: neutral leave B alone, hostile attack it.
        var faction = _session.Factions?.All.FirstOrDefault(f => !f.Abandoned);
        if (faction == null) GD.Print("[auto] portals: raider not checked, no inhabited NPC faction in this world ok=False");
        else
        {
            double rel0 = FactionRules.Relation(faction, team);
            _authority.Handle(me, new DebugFactionCommand(faction.Id, "relation", 0));
            float n0 = pb.Damage;
            _authority.Handle(me, new PortalCommand("debug-raider", bId, faction.Id));
            await Wait(12);
            bool calm = pb.Damage <= n0;
            _authority.Handle(me, new DebugFactionCommand(faction.Id, "relation", -80));
            bool hostile = await WaitFor(() => pb.Damage > n0, 40);
            GD.Print(Invariant($"[auto] portals: raider of faction {faction.Id}: neutral leaves the portal alone {calm}, hostile attacks it {hostile} (damage {n0:0} -> {pb.Damage:0}) ok={calm && hostile}"));
            _authority.Handle(me, new DebugFactionCommand(faction.Id, "clear-raiders"));
            _authority.Handle(me, new DebugFactionCommand(faction.Id, "relation", rel0));
            _authority.ClearEnemies(pbf.CenterX, pbf.CenterZ, 60);
        }
        _authority.EnemyMode = mode0;

        // 3) Heimportal B destroyed while two workers walk to C: they stop where they are, one notice.
        var notices = new List<string>();
        void OnNotice(GameEvent e) { if (e is NoticeEvent n) notices.Add(n.Text); }
        _session.Actions.EventReceived += OnNotice;
        List<long> Spawn()
        {
            var (wx, wz) = FlatWalkTarget(pcf.CenterX, pcf.Z1 + 2, 18, Math.PI / 2);
            var before = _session.Units.All.Select(u => u.Id).ToHashSet();
            _authority.Handle(me, new DebugSpawnWorkersCommand(2, wx, wz));
            return _session.Units.All.Where(u => !before.Contains(u.Id) && u.Team == team).Select(u => u.Id).Take(2).ToList();
        }
        _authority.VillageDeposit(team, "item.stone", 50);
        _session.Actions.Send(new DebugGrantCommand(VillageRules.Food, 200));
        _authority.VillageDeposit(team, "item.wood", 200);
        _session.Actions.Send(new PortalCommand("bind", cId, bId));
        var ids = Spawn();
        _session.Actions.Send(new UnitOrderCommand(ids, UnitOrder.Build, pcf.CenterX, pcf.CenterZ, null, cId));
        bool walking = await WaitFor(() => ids.Count == 2 && ids.All(id => _session.Units.Get(id) is { PortalTrip: var t } && t == cId), 3);
        string status = ids.Count > 0 && _session.Units.Get(ids[0]) is { } su ? UnitRules.StatusText(su) : "-";
        _session.Actions.Send(new DebugDamageBuildingCommand(bId, 1e6f));
        bool stopped = await WaitFor(() => ids.All(id => _session.Units.Get(id) is { PortalTrip: 0, Order: not UnitOrder.Move }), 3);
        bool notAtB = ids.All(id => _session.Units.Get(id) is { } u && pbf.DistanceTo(u.X, u.Z) > 50);
        int told = notices.Count(n => n.StartsWith(PortalRules.TextHomeGone));
        _session.Actions.EventReceived -= OnNotice;
        GD.Print($"[auto] portals: workers on the way ({status}) {walking}; Heimportal destroyed: B gone {_session.Buildings.Get(bId) == null}, they stop {stopped} (not through {notAtB}), notices {told} ok={walking && status.Contains(PortalRules.TextUnitTrip) && _session.Buildings.Get(bId) == null && stopped && notAtB && told == 1}");

        // 4) Two workers on their way to C (Heimportal A) when the world is saved and loaded again.
        _session.Actions.Send(new PortalCommand("bind", cId, aId));
        await WaitFor(() => pc.PortalHome == aId, 3);
        ids = Spawn();
        _session.Actions.Send(new UnitOrderCommand(ids, UnitOrder.Build, pcf.CenterX, pcf.CenterZ, null, cId));
        bool sent = await WaitFor(() => ids.Count == 2 && ids.All(id => _session.Units.Get(id) is { PortalTrip: var t } && t == cId), 3);
        await Wait(0.5);
        bool midway = ids.All(id => _session.Units.Get(id) is { } u && pcf.DistanceTo(u.X, u.Z) > PortalRules.UnitStepIn + 2);
        string folder = _save.FolderPath;
        SaveNow(quiet: true);
        SaveSystem.WaitForWrites("tour");
        EnterMenu();
        await Wait(0.3);
        LoadWorld(SaveSystem.ListWorlds().First(sv => sv.FolderPath == folder));
        await WaitUntil(() => _state == State.Playing, 60);
        bool kept = ids.All(id => _session.Units.Get(id) is { PortalTrip: var t, Order: UnitOrder.Move } && t == cId);
        var pa = _session.Buildings.Get(aId);
        var paf = pa?.GetFootprint();
        bool arrived = paf != null && await WaitFor(() => ids.All(id => _session.Units.Get(id) is { PortalTrip: 0 } u && paf.Value.DistanceTo(u.X, u.Z) < 8), 40);
        GD.Print($"[auto] portals: trip under way when saved (sent {sent}, midway {midway}); after loading kept {kept}, stepped through to the Heimportal {arrived} ok={sent && midway && kept && arrived}");
        await Shot(dir, "portals_reload");
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// 0.38 part of the multiplayer step "portals" (the guest stands at A, B ~120 m away): two workers sent onto A
    /// (Heimportal B) are seen on their trip by the client, the server puts its units through a save and a load
    /// ("debug-reload") and they still step through; a wolf and a hostile faction's raider attack B, a neutral one's
    /// doesn't; B destroyed while two more walk to A stops them (notice, no trip left).
    /// </summary>
    async Task MpPortals38(long aId, long bId)
    {
        int myTeam = VillageRules.LocalTeam;
        var notices = new List<string>();
        void OnNotice(GameEvent e) { if (e is NoticeEvent n) notices.Add(n.Text); }
        _session.Actions.EventReceived += OnNotice;
        try
        {
            var a = _session.Buildings.Get(aId);
            var b = _session.Buildings.Get(bId);
            if (a == null || b == null) return;
            var af = a.GetFootprint();
            var bf = b.GetFootprint();
            foreach (var (item, n) in new[] { (VillageRules.Food, 200), ("item.stone", 40), ("item.wood", 100) })
                _session.Actions.Send(new DebugGrantCommand(item, n));
            _session.Actions.Send(new PortalCommand("bind", aId, bId));
            await WaitFor(() => !InGame || _session.Buildings.Get(aId)?.PortalHome == bId, 5);
            async Task<List<long>> Spawn()
            {
                var (wx, wz) = FlatWalkTarget(af.CenterX, af.Z1 + 2, 20, Math.PI / 2);
                var before = _session.Units.All.Select(u => u.Id).ToHashSet();
                _session.Actions.Send(new DebugSpawnWorkersCommand(2, wx, wz));
                await WaitFor(() => !InGame || _session.Units.All.Count(u => !before.Contains(u.Id) && u.Team == myTeam) >= 2, 5);
                return _session.Units.All.Where(u => !before.Contains(u.Id) && u.Team == myTeam).Select(u => u.Id).Take(2).ToList();
            }
            bool OnTrip(List<long> ids) => ids.Count == 2 && ids.All(id => _session.Units.Get(id) is { PortalTrip: var t } && t == aId);

            // 1) Before any worker stands at B: a wolf attacks B; a neutral faction's raider doesn't, a hostile one does.
            float d0 = _session.Buildings.Get(bId)?.Damage ?? 0;
            _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, bf.X1 + 5, bf.CenterZ, 1));
            bool wolf = await WaitFor(() => !InGame || (_session.Buildings.Get(bId)?.Damage ?? 0) > d0, 40);
            _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, bf.CenterX, bf.CenterZ, 0));
            if (!InGame) return;
            GD.Print(Invariant($"[mp] portals: a wolf attacks the portal {wolf} (damage {d0:0} -> {_session.Buildings.Get(bId)?.Damage ?? -1:0}) ok={wolf}"));
            var faction = _session.Factions?.All.FirstOrDefault(f => !f.Abandoned);
            if (faction == null) GD.Print("[mp] portals: raider not checked, no inhabited NPC faction in this world ok=False");
            else
            {
                double rel0 = FactionRules.Relation(faction, myTeam);
                _session.Actions.Send(new DebugFactionCommand(faction.Id, "relation", 0));
                await Wait(0.5);
                float n0 = _session.Buildings.Get(bId)?.Damage ?? 0;
                _session.Actions.Send(new PortalCommand("debug-raider", bId, faction.Id));
                await Wait(12);
                bool calm = (_session.Buildings.Get(bId)?.Damage ?? 0) <= n0;
                _session.Actions.Send(new DebugFactionCommand(faction.Id, "relation", -80));
                bool hostile = await WaitFor(() => !InGame || (_session.Buildings.Get(bId)?.Damage ?? 0) > n0, 40);
                _session.Actions.Send(new DebugFactionCommand(faction.Id, "clear-raiders"));
                _session.Actions.Send(new DebugFactionCommand(faction.Id, "relation", rel0));
                if (!InGame) return;
                GD.Print(Invariant($"[mp] portals: raider of faction {faction.Id}: neutral leaves the portal alone {calm}, hostile attacks it {hostile} (damage {n0:0} -> {_session.Buildings.Get(bId)?.Damage ?? -1:0}) ok={calm && hostile}"));
            }

            // 2) The trip is synced; a save and load on the server keeps it.
            var ids = await Spawn();
            _session.Actions.Send(new UnitOrderCommand(ids, UnitOrder.Build, af.CenterX, af.CenterZ, null, aId));
            bool seen = await WaitFor(() => !InGame || OnTrip(ids), 5);
            string status = ids.Count > 0 && _session.Units.Get(ids[0]) is { } su ? UnitRules.StatusText(su) : "-";
            bool midway = ids.All(id => _session.Units.Get(id) is { } u && af.DistanceTo(u.X, u.Z) > PortalRules.UnitStepIn + 2);
            _session.Actions.Send(new PortalCommand("debug-reload", 0));
            bool through = await WaitFor(() => !InGame || ids.All(id => _session.Units.Get(id) is { PortalTrip: 0 } u && bf.DistanceTo(u.X, u.Z) < 10), 45);
            if (!InGame) return;
            GD.Print($"[mp] portals: trip seen by the client {seen} ({status}), midway {midway}; after a save and load on the server stepped through {through} ok={seen && status.Contains(PortalRules.TextUnitTrip) && midway && through}");

            // 3) B destroyed while two more walk to A: they stop, no trip left, the client is told.
            ids = await Spawn();
            _session.Actions.Send(new UnitOrderCommand(ids, UnitOrder.Build, af.CenterX, af.CenterZ, null, aId));
            bool walking = await WaitFor(() => !InGame || OnTrip(ids), 5);
            _session.Actions.Send(new DebugDamageBuildingCommand(bId, 1e6f));
            bool gone = await WaitFor(() => !InGame || _session.Buildings.Get(bId) == null, 5);
            bool stopped = await WaitFor(() => !InGame || ids.All(id => _session.Units.Get(id) is { PortalTrip: 0, Order: not UnitOrder.Move }), 5);
            bool told = await WaitFor(() => !InGame || notices.Any(n => n.StartsWith(PortalRules.TextHomeGone)), 5);
            await Wait(1);
            bool stayed = ids.All(id => _session.Units.Get(id) is { } u && bf.DistanceTo(u.X, u.Z) > 50);
            if (!InGame) return;
            GD.Print($"[mp] portals: destination destroyed while walking: on the way {walking}, gone {gone}, stopped {stopped}, told {told}, not through {stayed} ok={walking && gone && stopped && told && stayed}");
        }
        finally
        {
            _session.Actions.EventReceived -= OnNotice;
        }
    }

    /// <summary>
    /// Multiplayer step "portals" (role a, a guest): a portal placed near the hero (finished by a test command), a second
    /// ~120 m away; the window's "Reisen" takes her there (fee from the store), she binds the first as Heimportal there,
    /// two workers sent onto the second step through to it, and "Zum Heimportal" brings her back. Then both are removed.
    /// </summary>
    async Task MpPortals(bool gateOnly = false) // 0.40: gateOnly = the guest of a host (role walk): only the 0.40 part, the host watches
    {
        var placed = new List<long>();
        try
        {
            var p = _world.Player;
            var def = BuildingDatabase.Get(PortalRules.Portal);
            var window = PortalWindow.Find(_hud);
            const int team = VillageRules.DefaultTeam;
            int myTeam = VillageRules.LocalTeam;
            _session.Actions.Send(new DebugTroopsCommand("age", "age.craft"));
            foreach (var cst in def.Cost)
                if (_session.Inventory.Count(cst.Item) < cst.Amount) _session.Actions.Send(new DebugHeroItemsCommand(cst.Item, cst.Amount - _session.Inventory.Count(cst.Item)));
            await WaitFor(() => !InGame || def.Cost.All(cst => _session.Inventory.Count(cst.Item) >= cst.Amount) && TechRules.BuildingLock(def, _session.Tech.Of(myTeam)) == null, 8);
            if (!InGame) return;
            // 0.45 fix (r45b, shard M2): the portal stood behind a weapon bench of an earlier step, which blocked its gate.
            if (Spot38(def, (int)Math.Floor(p.WorldX), (int)Math.Floor(p.WorldZ), margin: 2, front: 5) == null
                || _session.Buildings.All.Any(o => o.GetFootprint().DistanceTo(p.WorldX, p.WorldZ) < 14))
            {
                for (int r = 20; r <= 60; r += 10)
                {
                    (int X, int Z)? open = null;
                    foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, -1), (1, -1), (-1, 1) })
                        if ((open = Spot38(def, (int)Math.Floor(p.WorldX) + dx * r, (int)Math.Floor(p.WorldZ) + dz * r, margin: 8, front: 4)) != null) break;
                    if (open is not { } o) continue;
                    _session.Actions.Send(new DebugInterestCommand("teleport", o.X - 1, o.Z + 0.5));
                    await Wait(3);
                    break;
                }
                if (!InGame) return;
            }
            var a = await MpPlace(def);
            for (int k = 0; k < 4 && a == null && InGame; k++) // something came into the way meanwhile: the same some metres on
            {
                p.WalkTo(p.WorldX + new[] { 12, 0, -24, 0 }[k], p.WorldZ + new[] { 0, 12, 0, -24 }[k]);
                await WaitFor(() => !InGame || !p.HasTarget, 15);
                a = await MpPlace(def);
            }
            if (!InGame) return;
            if (a == null)
            {
                GD.Print("[mp] portals: first portal not placed ok=False");
                return;
            }
            placed.Add(a.Id);
            _session.Actions.Send(new PortalCommand("debug-finish", a.Id));
            await WaitFor(() => !InGame || _session.Buildings.Get(a.Id) is { Construction: null }, 6);
            foreach (var (item, n) in new[] { (VillageRules.Food, 400), ("item.stone", 160), ("item.wood", 240) })
                _session.Actions.Send(new DebugGrantCommand(item, n)); // the trips, and the preview's cost check for the second portal
            await WaitFor(() => !InGame || _session.Village.Count(myTeam, "item.stone") >= 100 && _session.Village.Count(myTeam, "item.wood") >= 200, 6); // 0.40: the wood comes last
            var af = a.GetFootprint();
            (int X, int Z)? spotB = null;
            for (int k = 0; k < 16 && spotB == null; k++)
            {
                double ang = k * Math.PI / 8;
                int bx = (int)Math.Floor(af.CenterX + Math.Cos(ang) * 120), bz = (int)Math.Floor(af.CenterZ + Math.Sin(ang) * 120);
                for (int r = 0; r <= 30 && spotB == null; r += 3)
                for (int d = 0; d < 8 && spotB == null; d++)
                {
                    int x = bx + (int)Math.Round(Math.Cos(d * Math.PI / 4) * r), z = bz + (int)Math.Round(Math.Sin(d * Math.PI / 4) * r);
                    if (_hud.Build.CheckPlacement(def, x, z, 0, true, 0) == null && _hud.Build.CheckPlacement(def, x, z + 5, 0, true, 0) == null) spotB = (x, z);
                }
            }
            if (spotB is not { } sb)
            {
                GD.Print("[mp] portals: no spot for the second portal ok=False");
                return;
            }
            _session.Actions.Send(new PortalCommand("debug-place", 0, X: sb.X, Z: sb.Z));
            Building b = null;
            await WaitFor(() => !InGame || (b = _session.Buildings.All.FirstOrDefault(x => x.Def == PortalRules.Portal && x.X == sb.X && x.Z == sb.Z)) != null, 6);
            if (b == null)
            {
                GD.Print("[mp] portals: second portal not placed ok=False");
                return;
            }
            placed.Add(b.Id);
            if (gateOnly)
            {
                _world.TeleportPlayer(af.CenterX + 0.5, af.Z0 - 3);
                await Wait(1);
                await MpPortalGate40(a.Id, b.Id);
                return;
            }

            // The trip: window at A, "Reisen" to B. She stands behind the portal beside its opening: the journey must not end
            // because she walks round to the front. On foot: the server takes back a guest's jump of some metres.
            p.WalkTo(af.CenterX - 2.5, af.Z1 + 1.2);
            await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, af.CenterX - 2.5, af.Z1 + 1.2) < 0.6, 15);
            p.WalkToAndOpen(_session.Buildings.Get(a.Id));
            bool opened = await WaitFor(() => !InGame || window.IsOpen && window.PortalId == a.Id, 8);
            int stone0 = _session.Village.Count(myTeam, "item.stone");
            window.Travel(b.Id);
            var bf = b.GetFootprint();
            bool there = await WaitFor(() => !InGame || bf.DistanceTo(p.WorldX, p.WorldZ) < 6, 12);
            bool paid = await WaitFor(() => !InGame || stone0 - _session.Village.Count(myTeam, "item.stone") == 10, 4);
            if (!InGame) return;
            GD.Print(Invariant($"[mp] portals: trip window {opened}, at the second portal {there} ({p.WorldX:0}, {p.WorldZ:0}), fee paid {paid} ok={opened && there && paid}"));

            // Bind A as Heimportal of B; two workers sent onto B step through to A.
            await Wait(0.5);
            p.WalkToAndOpen(_session.Buildings.Get(b.Id));
            bool openedB = await WaitFor(() => !InGame || window.IsOpen && window.PortalId == b.Id, 8);
            window.Bind(a.Id);
            bool bound = await WaitFor(() => !InGame || _session.Buildings.Get(b.Id)?.PortalHome == a.Id, 5);
            var before = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(2, bf.CenterX + 4, bf.Z1 + 4));
            await WaitFor(() => !InGame || _session.Units.All.Count(u => !before.Contains(u.Id) && u.Team == myTeam) >= 2, 5);
            var ids = _session.Units.All.Where(u => !before.Contains(u.Id) && u.Team == myTeam).Select(u => u.Id).Take(2).ToList();
            _session.Actions.Send(new UnitOrderCommand(ids, UnitOrder.Build, bf.CenterX, bf.CenterZ, null, b.Id));
            bool through = await WaitFor(() => !InGame || ids.Count == 2 && ids.All(id => _session.Units.Get(id) is { } u && af.DistanceTo(u.X, u.Z) < 10), 45);
            if (!InGame) return;
            GD.Print($"[mp] portals: Heimportal bound {bound} (window {openedB}), {ids.Count} workers stepped through {through} ok={openedB && bound && ids.Count == 2 && through}");

            // "Zum Heimportal" brings her back to A.
            if (!window.IsOpen)
            {
                p.WalkToAndOpen(_session.Buildings.Get(b.Id));
                await WaitFor(() => !InGame || window.IsOpen, 8);
            }
            window.Travel(a.Id);
            bool back = await WaitFor(() => !InGame || af.DistanceTo(p.WorldX, p.WorldZ) < 6, 12);
            if (!InGame) return;
            GD.Print($"[mp] portals: back through the Heimportal {back} ok={back}");
            _ = team;
            await MpPortalGate40(a.Id, b.Id); // 0.40 (TourPortalGate40.cs)
            await MpPortals38(a.Id, b.Id);
        }
        catch (Exception e)
        {
            GD.Print($"[mp] portals: failed {e.Message} ok=False");
        }
        finally
        {
            PortalWindow.Find(_hud)?.Close();
            foreach (long id in placed)
                if (InGame && _session.Buildings.Get(id) != null) _session.Actions.Send(new RemoveBuildingCommand(id));
        }
    }
}
