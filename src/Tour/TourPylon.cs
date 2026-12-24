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

// 0.33 (agent U): the Hochspannungsmast (building.power_pylon): 20 m to other poles, 8 m to generators and consumers
// (single-player tour step "pylon", multiplayer group "pylon").
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots, key "pylon"; works on its own): a Holzgenerator, a pylon beside it, a second
    /// pylon 19 m away and a lamp beside that one through the build menu: the lamp is lit over the long span, a lamp
    /// 12 m from a pylon stays unconnected, the pylon window names both reaches (screenshots "pylon_line",
    /// "pylon_window", "pylon_window_720p"). Everything is removed again. Prints "[auto] pylon: … ok=…".
    /// </summary>
    async Task TourPylon(string dir)
    {
        var p = _world?.Player;
        var inv = _authority?.InventoryOf(NetConst.HostNetId);
        var genDef = BuildingDatabase.Get(PowerRules.BurnerGenerator);
        var pylonDef = BuildingDatabase.Get(PowerRules.Pylon);
        var lampDef = BuildingDatabase.Get(PowerRules.Lamp);
        if (p == null || inv == null || genDef == null || pylonDef == null || lampDef == null)
        {
            GD.Print("[auto] pylon: setup ok=False (no player, authority or energy buildings)");
            return;
        }
        var placed = new List<Building>();
        var window = GetWindow();
        var oldSize = window.Size;
        var menu = _hud.Build;
        try
        {
            const int team = VillageRules.DefaultTeam;
            foreach (var c in genDef.Cost.Concat(pylonDef.Cost).Concat(pylonDef.Cost).Concat(lampDef.Cost).Concat(lampDef.Cost))
            {
                inv.Add(c.Item, c.Amount);
                if (_session.Village != null) _authority.VillageDeposit(team, c.Item, c.Amount);
            }
            var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
            var tcf = tc?.GetFootprint();
            // a 30 m long free strip (west → east): generator, pylon, 19 m, pylon, lamp; a second lamp 12 m off
            // 0.49: no other power building within a pylon's reach (20 m) of it: poles and lamps of earlier steps joined the network
            // ("Verbunden mit 3 Gebäuden").
            var open = GroundWhere(lampDef, tcf?.CenterX - 26 ?? p.WorldX - 30, tcf?.CenterZ + 22 ?? p.WorldZ + 20, 16, 260, (x, z) => NoPowerNear(x, z, 42));
            if (open is not { } o)
            {
                GD.Print("[auto] pylon: no open ground ok=False");
                return;
            }
            int ox = (int)Math.Floor(o.X) - 12, oz = (int)Math.Floor(o.Z);
            async Task<Building> Place(BuildingDef def, int x, int z)
            {
                _world.TeleportPlayer(x + 0.5, z - 3.0);
                await Frames(2);
                menu.Open();
                menu.Select(def.Id);
                await Frames(2);
                string problem = menu.PlaceAt(x, z);
                await Frames(3);
                menu.Close();
                await WaitFor(() => _session.Buildings.All.Any(q => q.Def == def.Id && q.X == x && q.Z == z), 3);
                var b = _session.Buildings.All.FirstOrDefault(q => q.Def == def.Id && q.X == x && q.Z == z);
                if (b == null) GD.Print($"[auto] pylon: {def.Id} not placed at {x},{z}: {problem}");
                if (b != null && b.Construction != null) _authority.AddBuildWork(b.Id, 1000);
                if (b != null) placed.Add(b);
                return b;
            }
            var gen = await Place(genDef, ox, oz);
            var a = await Place(pylonDef, ox + 3, oz);
            var bP = await Place(pylonDef, ox + 22, oz);
            var lamp = await Place(lampDef, ox + 26, oz);
            var far = await Place(lampDef, ox + 22, oz + 12); // 11.5 m from the second pylon: too far for a building
            if (gen == null || a == null || bP == null || lamp == null || far == null)
            {
                GD.Print("[auto] pylon: placing failed ok=False");
                return;
            }
            _authority.InsertInto(gen, "item.wood", 3);
            await WaitFor(() => _authority.PowerSatisfaction(lamp) > 0.99f, 5);
            _authority.RecomputePower();
            float lit = _authority.PowerSatisfaction(lamp);
            bool farAlone = _authority.PowerNetwork(far).Supply <= 0.01f;
            // the long span from above
            _world.TeleportPlayer(ox + 12.5, oz - 6);
            _world.Rig.RotateTo(0f);
            _world.Rig.ZoomTo(26f, 40f);
            _world.Rig.SnapToTarget();
            await Wait(1.2);
            await Shot(dir, "pylon_line");
            GD.Print(Inv($"[auto] pylon: generator #{gen.Id}, pylons #{a.Id} and #{bP.Id} {bP.X - a.X} m apart, lamp at the far end lit {lit:0.00}, lamp 11.5 m from a pylon unconnected {farAlone} ok={lit > 0.99f && farAlone}"));

            // the pylon's window: both reaches
            _world.TeleportPlayer(bP.X + 0.5, bP.Z - 1.5);
            await Frames(2);
            UseBuildingNow(bP);
            await Wait(0.6);
            var section = PowerSection.Last;
            string title = section?.BuildingId == bP.Id ? section.TitleText : "";
            string detail = section?.BuildingId == bP.Id ? section.DetailText : "";
            await Shot(dir, "pylon_window");
            window.Size = new Vector2I(1280, 720);
            await Wait(0.5);
            var screen = GetViewport().GetVisibleRect().Size;
            var r = _hud.Storage.PanelRect;
            bool fits = r.Size.X > 0 && r.Position.Y >= 0 && r.End.Y <= screen.Y + 0.5f && r.Position.X >= 0;
            await Shot(dir, "pylon_window_720p");
            window.Size = oldSize;
            await Wait(0.4);
            bool texts = title.Contains("20 m zu Masten") && title.Contains("8 m zu Gebäuden") && detail.Contains("Verbunden mit 2");
            GD.Print($"[auto] pylon: window '{title}' '{detail}' 720p fits {fits} ok={texts && fits}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] pylon: failed {e.Message} ok=False");
        }
        finally
        {
            window.Size = oldSize;
            _hud.Storage.Close();
            CloseWindows49();
            menu.Close();
            foreach (var b in placed) _authority.Buildings.Remove(b.Id); // leave the ground as it was
        }
    }

    /// <summary>
    /// Multiplayer test step (roles "a" and "walk", key "pylon"): two Hochspannungsmasten 19 m apart through the build
    /// menu (the hero pays); the mirror's power graph links them. Prints "[mp] pylon: #a #b dist=… linked=… ok=…".
    /// </summary>
    async Task MpPylon()
    {
        string result = "nothing placed";
        bool ok = false;
        var menu = _hud.Build;
        try
        {
            var p = _world.Player;
            var inv = _session.Inventory;
            var def = BuildingDatabase.Get(PowerRules.Pylon);
            foreach (var c in def.Cost) _session.Actions.Send(new DebugHeroItemsCommand(c.Item, c.Amount * 2));
            await WaitFor(() => !InGame || def.Cost.All(c => inv.Count(c.Item) >= c.Amount * 2), 5);
            if (!InGame) return;
            // 0.33: in a long run the village around the hero is full (a pylon keeps 8 m from every building) and spots
            // farther away are out of the hero's reach: find open ground for both poles and walk there first.
            if (OpenGround(def, p.WorldX, p.WorldZ, 12, 150) is { } open && Dist(open.X, open.Z, p.WorldX, p.WorldZ) > 3)
            {
                p.WalkTo(open.X, open.Z);
                await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, open.X, open.Z) < 1.5, 60);
                if (!InGame) return;
                await Wait(0.5);
            }
            int bx = (int)Math.Floor(p.WorldX), bz = (int)Math.Floor(p.WorldZ);
            (int X, int Z)? first = null, second = null;
            // 0.33: a ring search up to 40 m and four directions for the second pole - in a long run the village around
            // the hero is full, and a pylon keeps 8 m from every building.
            var tries = new List<(int, int)> { (-10, 4), (-10, -6), (-10, 10), (-6, -12), (-14, 0) };
            for (int r = 16; r <= 40; r += 8)
                for (int ang = 0; ang < 8; ang++)
                    tries.Add(((int)Math.Round(r * Math.Cos(ang * Math.PI / 4)), (int)Math.Round(r * Math.Sin(ang * Math.PI / 4))));
            foreach (var (dx, dz) in tries)
            {
                first = FreeCell(def, bx + dx, bz + dz);
                if (first is not { } f) continue;
                second = null;
                foreach (var (ux, uz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    for (int k = 19; k >= 16 && second == null; k--)
                        if (menu.CheckPlacement(def, f.X + ux * k, f.Z + uz * k, 0) == null) second = (f.X + ux * k, f.Z + uz * k);
                if (second != null) break;
            }
            if (first is not { } s1 || second is not { } s2)
            {
                result = $"no free spots near ({bx}, {bz})";
                return;
            }
            async Task<Building> Put((int X, int Z) at)
            {
                menu.Open();
                menu.Select(def.Id);
                await Frames(2);
                string problem = menu.PlaceAt(at.X, at.Z);
                Building Found() => _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == at.X && b.Z == at.Z);
                await WaitFor(() => !InGame || Found() != null, 5);
                menu.Close();
                if (Found() == null) GD.Print($"[mp] pylon: not placed at {at.X},{at.Z}: {problem}");
                return Found();
            }
            var a = await Put(s1);
            var b2 = await Put(s2);
            if (a == null || b2 == null)
            {
                result = $"placing failed a={a != null} b={b2 != null}";
                return;
            }
            bool linked = await WaitFor(() => !InGame || (_session.Buildings.Get(a.Id)?.Construction == null && _session.Buildings.Get(b2.Id)?.Construction == null
                && PowerInfo.Graph(_session.Buildings.All).NetworkIds(a.Id)?.Contains(b2.Id) == true), 60);
            if (!InGame) return;
            ok = linked;
            result = $"#{a.Id} #{b2.Id} dist={Math.Abs(s2.X - s1.X) + Math.Abs(s2.Z - s1.Z)} linked={linked}";
        }
        catch (Exception e)
        {
            result = "failed " + e.Message;
        }
        finally
        {
            menu.Close();
            if (InGame) GD.Print($"[mp] pylon: {result} ok={ok}");
        }
    }

    readonly Dictionary<long, string> _seenPylons = new();

    /// <summary>MP sample loop: logs which pylons each pylon is linked with on this mirror ("[mp] seen-pylon id=… linked=…").</summary>
    void LogSeenPylons()
    {
        var store = _session?.Buildings;
        if (store == null || !store.All.Any(b => b.Def == PowerRules.Pylon)) return;
        var graph = PowerInfo.Graph(store.All);
        foreach (var b in store.All)
        {
            if (b.Def != PowerRules.Pylon || b.Construction != null) continue;
            var ids = graph.NetworkIds(b.Id) ?? Array.Empty<long>();
            string linked = string.Join(",", ids.Where(id => id != b.Id && store.Get(id)?.Def == PowerRules.Pylon).OrderBy(id => id));
            if (_seenPylons.TryGetValue(b.Id, out var old) && old == linked) continue;
            _seenPylons[b.Id] = linked;
            GD.Print($"[mp] seen-pylon id={b.Id} linked={(linked.Length == 0 ? "-" : linked)}");
        }
    }
}
