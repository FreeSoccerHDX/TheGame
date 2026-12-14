using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks;

// Building sizes: single-player tour step "sizes37" and the multiplayer step (group "sizes37", tools/mp_test.ps1). Drawn sizes
// in src/Game/ModelSizes.cs; models scaled in BuildingModels.FitToFootprint.
public partial class Main
{
    /// <summary>
    /// Tour step "sizes37" (list workers,village before it): a town centre and a house on open ground; footprints 6×6 and 4×4,
    /// models scaled to them (town centre ×1.5, the house is drawn for 4×4), a look at the house with the hero at its door
    /// ("sizes37_house"). Prints "[auto] sizes37: … ok=…".
    /// </summary>
    async Task TourSizes37(string dir)
    {
        var p = _world?.Player;
        var view = _world?.Buildings;
        if (p == null || view == null || _authority == null || _session?.Buildings == null)
        {
            GD.Print("[auto] sizes37: setup ok=False");
            return;
        }
        if (_hud.Storage.IsOpen) _hud.Storage.Close();
        if (_hud.Build.IsOpen) _hud.Build.Close();
        if (_hud.Inventory.IsOpen) _hud.Inventory.Toggle(_session.Inventory);
        var placed = new List<long>();
        double hx = p.WorldX, hz = p.WorldZ;
        float yaw0 = _world.Rig.TargetYaw, pitch0 = _world.Rig.TargetPitch;
        bool debug0 = _authority.AllowDebugCommands;
        try
        {
            _authority.AllowDebugCommands = true;
            _authority.ClearEnemies(p.WorldX, p.WorldZ, 250);
            if (SizesArea(p.WorldX + 30, p.WorldZ) is not { } area)
            {
                GD.Print("[auto] sizes37: no open ground ok=False");
                return;
            }
            int ox = (int)Math.Floor(area.X), oz = (int)Math.Floor(area.Z);
            _authority.DebugClearNodes(Enumerable.Range(-16, 33).SelectMany(dz => Enumerable.Range(-16, 33).Select(dx => (ox + dx, oz + dz))));
            Building Put(string def, int x, int z)
            {
                var b = _session.Buildings.Add(new Building { Def = def, X = x, Z = z, Team = VillageRules.DefaultTeam, Owner = Core.GameSettings.Current.PlayerId });
                placed.Add(b.Id);
                return b;
            }
            Building centre = Put(VillageRules.TownCenter, ox - 8, oz), house = Put(VillageRules.House, ox + 1, oz);
            var hf = house.GetFootprint();
            var tf = centre.GetFootprint();
            var door = EntranceRules.CellsOf(house, BuildingDatabase.Get(house.Def)).FirstOrDefault();
            _world.TeleportPlayer(door.X + 0.5, door.Z - 1.2);
            _world.Rig.RotateTo(Mathf.Pi - 0.45f); // from the north (radians), looking at the door side
            _world.Rig.ZoomTo(11f, 22f);
            _world.Rig.SnapToTarget();
            float Scale(Building b) => view.NodeOf(b.Id)?.GetNodeOrNull<Node3D>("Model")?.Scale.X ?? -1f;
            await WaitFor(() => Scale(house) > 0 && Scale(centre) > 0, 5);
            await Wait(0.5);
            await Shot(dir, "sizes37_house");
            float cs = Scale(centre), hs = Scale(house);
            bool ok = hf is { W: 4, D: 4 } && tf is { W: 6, D: 6 } && Math.Abs(cs - 1.5f) < 0.01f && Math.Abs(hs - 1f) < 0.01f;
            GD.Print(Inv($"[auto] sizes37: town centre {tf.W}×{tf.D} model ×{cs:0.00}, house {hf.W}×{hf.D} model ×{hs:0.00} ok={ok}"));
        }
        finally
        {
            foreach (var id in placed) _session.Buildings.Remove(id);
            _world.TeleportPlayer(hx, hz);
            _world.Rig.RotateTo(yaw0);
            _world.Rig.ZoomTo(14f, pitch0);
            _authority.AllowDebugCommands = debug0;
            await Frames(3);
        }
    }

    /// <summary>
    /// A spot near (x, z) for the test village: the rectangle −20..+18 × −12..+16 m around it is one level (±0.4 m, on land),
    /// without buildings and workers (trees and rocks are cleared by the step). Rings of 8 m up to 400 m; null if none.
    /// </summary>
    (double X, double Z)? SizesArea(double x, double z)
    {
        var p = _world.Player;
        for (double r = 0; r <= 400; r += 8)
        {
            int n = r == 0 ? 1 : Math.Max(6, (int)(2 * Math.PI * r / 8));
            for (int i = 0; i < n; i++)
            {
                double a = 2 * Math.PI * i / n;
                int cx = (int)Math.Floor(x + r * Math.Cos(a)), cz = (int)Math.Floor(z + r * Math.Sin(a));
                float h = p.GroundAt(cx, cz);
                if (h < 1f) continue;
                bool ok = true;
                for (int dz = -12; dz <= 16 && ok; dz += 2)
                for (int dx = -20; dx <= 18 && ok; dx += 2)
                {
                    float q = p.GroundAt(cx + dx, cz + dz);
                    ok = q > 0.5f && Math.Abs(q - h) < 0.4f;
                }
                if (!ok) continue;
                if (_session.Buildings.Near(cx, cz, 30).Any(b => b.GetFootprint().Overlaps(new Footprint(cx - 24, cz - 16, 46, 36)))) continue;
                if (_session.Units.All.Any(u => u.X > cx - 24 && u.X < cx + 22 && u.Z > cz - 16 && u.Z < cz + 20)) continue;
                return (cx + 0.5, cz + 0.5);
            }
        }
        return null;
    }

    /// <summary>
    /// Multiplayer step "sizes37" (client "a"): the guest places a house through the build menu; the server takes the 4×4
    /// footprint, the guest's mirror has it 4×4 with the model drawn for it, a chest sent into its far corner is refused by
    /// the server, and the town centre in the mirror is 6×6 with its model scaled ×1.5. Prints "[mp] sizes37: … ok=…".
    /// </summary>
    async Task MpSizes37()
    {
        try
        {
            if (_session.Inventory.Count("item.wood") < 60) _session.Actions.Send(new DebugHeroItemsCommand("item.wood", 60 - _session.Inventory.Count("item.wood")));
            if (_session.Inventory.Count("item.planks") < 10) _session.Actions.Send(new DebugHeroItemsCommand("item.planks", 10 - _session.Inventory.Count("item.planks")));
            await WaitFor(() => !InGame || _session.Inventory.Count("item.wood") >= 60 && _session.Inventory.Count("item.planks") >= 10, 8);
            if (!InGame) return;
            var houseDef = BuildingDatabase.Get(VillageRules.House);
            // Placed through the build menu (the cost may come from the hero or the stockpile: only the house counts here).
            var p = _world.Player;
            var spot = FreeCell(houseDef, (int)Math.Floor(p.WorldX) + 2, (int)Math.Floor(p.WorldZ))
                       ?? FreeCell(houseDef, (int)Math.Floor(p.WorldX) - 6, (int)Math.Floor(p.WorldZ));
            if (spot is not { } s)
            {
                GD.Print(Inv($"[mp] sizes37: no free spot for a house near ({p.WorldX:0.0}, {p.WorldZ:0.0}) ok=False"));
                return;
            }
            var menu = _hud.Build;
            menu.Select(houseDef.Id);
            string problem = menu.PlaceAt(s.X, s.Z);
            Building house = null;
            await WaitFor(() => !InGame || (house = _session.Buildings.All.FirstOrDefault(b => b.Def == houseDef.Id && b.X == s.X && b.Z == s.Z)) != null, 8);
            menu.SetMode(UI.BuildMenu.Mode.None);
            if (!InGame) return;
            if (house == null)
            {
                GD.Print($"[mp] sizes37: house not placed at ({s.X}, {s.Z}): {problem ?? "sent, no building"} ok=False");
                return;
            }
            var f = house.GetFootprint(houseDef);
            // A chest into the far corner cell of the new footprint (free in 0.36): the server refuses it.
            _session.Actions.Send(new PlaceBuildingCommand("building.chest", f.X1 - 1, f.Z1 - 1, 0));
            await Wait(1.5);
            bool refused = !_session.Buildings.All.Any(b => b.Def == "building.chest" && b.X == f.X1 - 1 && b.Z == f.Z1 - 1);
            await WaitFor(() => !InGame || _world.Buildings.NodeOf(house.Id) != null, 5);
            // The site turns into the house model when finished; the site model is drawn for the footprint (no scale).
            var tc = _session.Buildings.All.Where(b => b.Def == VillageRules.TownCenter && b.Construction == null)
                .OrderBy(b => Math.Abs(b.X - f.X0) + Math.Abs(b.Z - f.Z0)).FirstOrDefault();
            var tcF = tc?.GetFootprint();
            float tcScale = (tc == null ? null : _world.Buildings.NodeOf(tc.Id)?.GetNodeOrNull<Node3D>("Model"))?.Scale.X ?? -1f;
            bool ok = f.W == 4 && f.D == 4 && refused && tcF is { W: 6, D: 6 } && Math.Abs(tcScale - 1.5f) < 0.01f;
            GD.Print(Inv($"[mp] sizes37: house #{house.Id} {f.W}×{f.D} on the guest, chest in its far corner refused {refused}, town centre {tcF?.W}×{tcF?.D} model ×{tcScale:0.00} ok={ok}"));
            _session.Actions.Send(new RemoveBuildingCommand(house.Id));
        }
        catch (Exception e)
        {
            GD.Print($"[mp] sizes37: failed {e.Message} ok=False");
        }
    }
}
