using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using static System.FormattableString;

namespace ModularSandbox;

// 0.37 portals: single-player tour step "portals" and multiplayer step (group "portals", tools/mp_test.ps1). Rules in
// src/Game/Portals.cs, authority src/Net/GameAuthority.Portals.cs, client src/MainPortals.cs and src/UI/PortalWindow.cs.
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
            _session.Actions.Send(new DebugTroopsCommand("age", "age.village"));
            _authority.VillageDeposit(team, "item.wood", 200); // the build preview (OpenGround) checks the cost too
            _authority.VillageDeposit(team, "item.stone", 200);
            await Wait(5); // the "Neues Zeitalter" banner fades (screenshots)

            // Three spots on one level: A near the hero, B ~150 m east, C ~520 m away (out of range).
            (double X, double Z)? Spot(double x, double z) => OpenGround(def, x, z, 4, 120, noUnits: true);
            var a = Spot(startX + 12, startZ + 6);
            (double X, double Z)? b = null, c = null;
            for (int k = 0; k < 8 && a != null && (b == null || c == null); k++)
            {
                double ang = k * Math.PI / 4, dx = Math.Cos(ang), dz = Math.Sin(ang);
                b = Spot(a.Value.X + dx * 150, a.Value.Z + dz * 150);
                c = b == null ? null : Spot(a.Value.X + dx * 540, a.Value.Z + dz * 540);
                if (c != null && PortalRules.Distance(new Building { Def = def.Id, X = (int)b.Value.X, Z = (int)b.Value.Z }, new Building { Def = def.Id, X = (int)c.Value.X, Z = (int)c.Value.Z }) <= 410) c = null;
            }
            if (a == null || b == null || c == null)
            {
                GD.Print($"[auto] portals: no open ground A {a != null} B {b != null} C {c != null} (here: {menu.CheckPlacement(def, (int)startX + 6, (int)startZ + 6, 0, true, 0) ?? "free"}) ok=False");
                return;
            }
            var (ax, az) = ((int)Math.Floor(a.Value.X) - 1, (int)Math.Floor(a.Value.Z) - 1);
            _authority.DebugClearNodes(Enumerable.Range(-3, 9).SelectMany(dz => Enumerable.Range(-3, 9).Select(dx => (ax + dx, az + dz))));

            // 1) The build menu: tab "Dorf", the portal's ghost; placed, then finished.
            _world.TeleportPlayer(ax + 1.5, az + 7.5);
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
            p.StartUsing(pa);
            bool opened = await WaitFor(() => window.IsOpen && window.PortalId == pa.Id, 8);
            await Frames(4);
            string shown = window.ShownText;
            await Shot(dir, "portals_window");
            bool listOk = shown.Contains(PortalRules.Label(pb)) && shown.Contains("zu weit") && shown.Contains("100 Nahrung, 10 Stein, 50 Holz");
            int food0 = _session.Village.Count(team, VillageRules.Food), stone0 = _session.Village.Count(team, "item.stone"), wood0 = _session.Village.Count(team, "item.wood");
            window.Travel(pb.Id);
            var pbf = pb.GetFootprint();
            bool there = await WaitFor(() => pbf.DistanceTo(p.WorldX, p.WorldZ) < 6, 5);
            await Frames(6);
            await Shot(dir, "portals_arrived");
            int paidFood = food0 - _session.Village.Count(team, VillageRules.Food), paidStone = stone0 - _session.Village.Count(team, "item.stone"), paidWood = wood0 - _session.Village.Count(team, "item.wood");
            GD.Print(Invariant($"[auto] portals: window opened {opened} ({shown}), trip to B {there} at ({p.WorldX:0}, {p.WorldZ:0}), paid {paidFood} Nahrung {paidStone} Stein {paidWood} Holz ok={opened && listOk && there && paidFood >= 100 && paidStone == 10 && paidWood == 50 && !window.IsOpen}"));

            // 3) At B: C bound as Heimportal (at any distance), the trip there.
            await Wait(0.3);
            p.StartUsing(pb);
            bool openedB = await WaitFor(() => window.IsOpen && window.PortalId == pb.Id, 8);
            window.Bind(pc.Id);
            bool bound = await WaitFor(() => pb.PortalHome == pc.Id, 3);
            bool shownHome = await WaitFor(() => window.ShownText.Contains("Heimportal: " + PortalRules.Label(pc)), 2); // the window refreshes twice a second
            await Frames(4);
            string shownB = window.ShownText;
            await Shot(dir, "portals_bound");
            window.Travel(pc.Id);
            var pcf = pc.GetFootprint();
            bool far = await WaitFor(() => pcf.DistanceTo(p.WorldX, p.WorldZ) < 6, 5);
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
            GD.Print($"[auto] portals: preview near '{site?.Name ?? "-"}': {near ?? "free"} ok={site == null || near?.StartsWith("Zu nah") == true}");

            // 6) A bandit next to B attacks it (the hero is at A, far away).
            float dmg0 = pb.Damage;
            _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Bandit, pbf.CenterX + 5, pbf.CenterZ, 1));
            bool hit = await WaitFor(() => pb.Damage > dmg0 || _session.Buildings.Get(pb.Id) == null, 25);
            GD.Print(Invariant($"[auto] portals: a bandit next to the portal attacks it: damage {pb.Damage:0}/{DefenseRules.MaxHealth(pb):0} ok={hit}"));
            _authority.ClearEnemies(pbf.CenterX, pbf.CenterZ, 60);
        }
        catch (Exception e)
        {
            GD.Print($"[auto] portals: failed {e.Message} ok=False");
        }
        finally
        {
            window.Close();
            menu.PointerOverride = null;
            if (menu.IsOpen) menu.Close();
            foreach (long id in placed)
                if (_session.Buildings.Get(id) != null) _session.Actions.Send(new RemoveBuildingCommand(id));
            _world.TeleportPlayer(startX, startZ);
            _world.Rig.SnapToTarget();
            _authority.AllowDebugCommands = debug0;
            await Frames(3);
        }
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// Multiplayer step "portals" (role a, a guest): a portal placed near the hero (finished by a test command), a second
    /// ~120 m away; the window's "Reisen" takes her there (fee from the store), she binds the first as Heimportal there,
    /// two workers sent onto the second step through to it, and "Zum Heimportal" brings her back. Then both are removed.
    /// </summary>
    async Task MpPortals()
    {
        var placed = new List<long>();
        try
        {
            var p = _world.Player;
            var def = BuildingDatabase.Get(PortalRules.Portal);
            var window = PortalWindow.Find(_hud);
            const int team = VillageRules.DefaultTeam;
            int myTeam = VillageRules.LocalTeam;
            _session.Actions.Send(new DebugTroopsCommand("age", "age.village"));
            foreach (var cst in def.Cost)
                if (_session.Inventory.Count(cst.Item) < cst.Amount) _session.Actions.Send(new DebugHeroItemsCommand(cst.Item, cst.Amount - _session.Inventory.Count(cst.Item)));
            await WaitFor(() => !InGame || def.Cost.All(cst => _session.Inventory.Count(cst.Item) >= cst.Amount) && TechRules.BuildingLock(def, _session.Tech.Of(myTeam)) == null, 8);
            if (!InGame) return;
            var a = await MpPlace(def);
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
            await WaitFor(() => !InGame || _session.Village.Count(myTeam, "item.stone") >= 100, 6);
            var af = a.GetFootprint();
            (int X, int Z)? spotB = null;
            for (int k = 0; k < 16 && spotB == null; k++)
            {
                double ang = k * Math.PI / 8;
                int bx = (int)Math.Floor(af.CenterX + Math.Cos(ang) * 120), bz = (int)Math.Floor(af.CenterZ + Math.Sin(ang) * 120);
                for (int r = 0; r <= 12 && spotB == null; r += 3)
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

            // The trip: window at A, "Reisen" to B.
            _world.TeleportPlayer(af.CenterX + 0.5, af.Z1 + 2.5);
            await Wait(0.5);
            p.StartUsing(_session.Buildings.Get(a.Id));
            bool opened = await WaitFor(() => !InGame || window.IsOpen && window.PortalId == a.Id, 8);
            int stone0 = _session.Village.Count(myTeam, "item.stone");
            window.Travel(b.Id);
            var bf = b.GetFootprint();
            bool there = await WaitFor(() => !InGame || bf.DistanceTo(p.WorldX, p.WorldZ) < 6, 8);
            bool paid = await WaitFor(() => !InGame || stone0 - _session.Village.Count(myTeam, "item.stone") == 10, 4);
            if (!InGame) return;
            GD.Print(Invariant($"[mp] portals: trip window {opened}, at the second portal {there} ({p.WorldX:0}, {p.WorldZ:0}), fee paid {paid} ok={opened && there && paid}"));

            // Bind A as Heimportal of B; two workers sent onto B step through to A.
            await Wait(0.5);
            p.StartUsing(_session.Buildings.Get(b.Id));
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
                p.StartUsing(_session.Buildings.Get(b.Id));
                await WaitFor(() => !InGame || window.IsOpen, 8);
            }
            window.Travel(a.Id);
            bool back = await WaitFor(() => !InGame || af.DistanceTo(p.WorldX, p.WorldZ) < 6, 8);
            if (!InGame) return;
            GD.Print($"[mp] portals: back through the Heimportal {back} ok={back}");
            _ = team;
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
