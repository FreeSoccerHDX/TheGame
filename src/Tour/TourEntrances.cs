using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;
using static System.FormattableString;

namespace Gnomeworks;

// Tour steps "towerdoor" (a tower turns its door to a free side, DoorRules.cs) and "smithy" (the Waffenschmiede is as high
// as its neighbours, only the chimney rises above the closed roof).
public partial class Main
{
    async Task TourTowerDoor(string dir)
    {
        var p = _world?.Player;
        if (p == null || _authority == null)
        {
            GD.Print("[auto] towerdoor: setup ok=False");
            return;
        }
        double hx = p.WorldX, hz = p.WorldZ;
        var placed = new List<Building>();
        var menu = _hud.Build;
        try
        {
            foreach (var (item, n) in new[] { ("item.wood", 300), ("item.stone", 100) }) _authority.VillageDeposit(VillageRules.DefaultTeam, item, n);
            var def = BuildingDatabase.Get(DefenseRules.Watchtower);
            var o = OpenGround(BuildingDatabase.Get(VillageRules.House), hx, hz, 10, 300, noUnits: true) ?? (hx, hz);
            int x = (int)o.Item1, z = (int)o.Item2;
            var house = PutForPicture(VillageRules.House, x - 1, z - 4); // its back wall on the tower's north side
            placed.Add(house);
            _world.TeleportPlayer(x + 5, z + 4);
            _world.Rig.RotateTo(0f);
            _world.Rig.ZoomTo(20f, 50f);
            _world.Rig.SnapToTarget();
            menu.Open();
            menu.Select(def.Id);
            menu.SetRotation(2); // the player's choice looks south
            menu.SetRotation(0); // and now into the house
            await Wait(0.6);
            menu.PointerOverride = _world.Rig.Camera.UnprojectPosition(new Vector3((float)(x + 1 - _world.OriginX), (float)_world.Generator.Height(x + 1, z + 1), (float)(z + 1 - _world.OriginZ)));
            await Frames(4);
            await Shot(dir, "towerdoor_preview");
            menu.PointerOverride = null;
            string problem = menu.PlaceAt(x, z);
            await WaitFor(() => _session.Buildings.All.Any(b => b.Def == def.Id && b.X == x && b.Z == z), 3);
            menu.Close();
            CancelAutoBuild();
            StopHeroBuild();
            var t = _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == x && b.Z == z);
            if (t == null) { GD.Print($"[auto] towerdoor: not placed '{problem}' ok=False"); return; }
            placed.Add(t);
            _authority.AddBuildWork(t.Id, 1000);
            await Wait(0.6);
            bool free = !EntranceRules.Cells(t.GetFootprint(), t.Rotation).Any(c => house.GetFootprint().Contains(c.X + 0.5, c.Z + 0.5));
            await Shot(dir, "towerdoor_house");
            GD.Print($"[auto] towerdoor: next to a house the door turns to side {t.Rotation} free {free} ok={free && t.Rotation != 0}");
            // A fence drawn along its door side: the door turns again.
            var cell = EntranceRules.Cells(t.GetFootprint(), t.Rotation)[0];
            int turn = t.Rotation;
            bool alongZ = turn % 2 == 1;
            _session.Actions.Send(alongZ ? new Net.PlaceWallCommand(DefenseRules.Palisade, cell.X, z - 1, cell.X, z + 4) : new Net.PlaceWallCommand(DefenseRules.Palisade, x - 2, cell.Z, x + 4, cell.Z));
            await WaitFor(() => t.Rotation != turn, 3);
            foreach (var w in _session.Buildings.All.Where(b => b.Def == DefenseRules.Palisade && b.GetFootprint().DistanceTo(x + 1, z + 1) < 8).ToList())
            {
                placed.Add(w);
                _authority.AddBuildWork(w.Id, 1000);
            }
            CancelAutoBuild();
            await Wait(0.8);
            var now = _session.Buildings.Get(t.Id);
            bool clear = now != null && !EntranceRules.Cells(now.GetFootprint(), now.Rotation).Any(c => _session.Buildings.All.Any(b => b.Id != now.Id && b.GetFootprint().Contains(c.X + 0.5, c.Z + 0.5)));
            float yaw = _world.Buildings.NodeOf(t.Id)?.Rotation.Y ?? 99f;
            bool shown = now != null && Math.Abs(Mathf.AngleDifference(yaw, -Mathf.DegToRad(BuildAngle.Degrees(now.Rotation)))) < 0.02f;
            await Shot(dir, "towerdoor_wall");
            GD.Print($"[auto] towerdoor: a fence in front of it: side {turn} -> {now?.Rotation}, free {clear}, model turned {shown} ok={now != null && now.Rotation != turn && clear && shown}");
        }
        finally
        {
            menu.PointerOverride = null;
            menu.SetRotation(0);
            menu.Close();
            RemovePictures(placed);
            _world.TeleportPlayer(hx, hz);
            await Frames(3);
        }
    }

    /// <summary>MP step "doors": the guest's tower beside a house and a fence drawn past it; her mirror shows the turns. "[mp] doors: … ok=…".</summary>
    Task MpDoors() => MpInRoom49("doors", 12, MpDoorsHere); // 0.49: beside the full village there was no room for house, tower and fence

    async Task MpDoorsHere()
    {
        var p = _world.Player;
        var hd = BuildingDatabase.Get(VillageRules.House);
        if (Spot38(hd, (int)Math.Floor(p.WorldX) + 4, (int)Math.Floor(p.WorldZ) - 6, 5) is not { } s)
        {
            GD.Print("[mp] doors: no room ok=False");
            return;
        }
        int x = s.X + 1, z = s.Z + hd.SizeZ;
        foreach (var (item, n) in new[] { ("item.wood", 120), ("item.stone", 20) }) _session.Actions.Send(new Net.DebugGrantCommand(item, n));
        _session.Actions.Send(new Net.DebugTroopsCommand("building", VillageRules.House, s.X, s.Z, 0));
        Building Tower() => _session.Buildings.All.FirstOrDefault(b => b.Def == DefenseRules.Watchtower && b.X == x && b.Z == z);
        await WaitFor(() => !InGame || _session.Buildings.All.Any(b => b.Def == VillageRules.House && b.X == s.X && b.Z == s.Z), 10);
        await Wait(1);
        if (!InGame) return;
        // To the tower's far side first, so the hero stands beside it.
        var tf = Footprint.Of(BuildingDatabase.Get(DefenseRules.Watchtower), x, z, 0);
        if (tf.DistanceTo(p.WorldX, p.WorldZ) > 6.5)
        {
            double wx = x + tf.W / 2.0, wz = z + tf.D + 2.5;
            p.WalkTo(wx, wz);
            await WaitFor(() => !InGame || tf.DistanceTo(p.WorldX, p.WorldZ) <= 6.5 && Math.Abs(p.WorldX - wx) + Math.Abs(p.WorldZ - wz) < 2, 60);
            if (!InGame) return;
        }
        _session.Actions.Send(new Net.PlaceBuildingCommand(DefenseRules.Watchtower, x, z, 0)); // its door would open into the house
        await WaitFor(() => !InGame || Tower() != null, 10);
        if (!InGame) return;
        var t = Tower();
        int first = t?.Rotation ?? -1, then = -1;
        bool shown = false;
        if (t != null && first != 0)
        {
            var c = EntranceRules.Cells(t.GetFootprint(), first)[0];
            _session.Actions.Send(first % 2 == 1 ? new Net.PlaceWallCommand(DefenseRules.Palisade, c.X, z, c.X, z + 3) : new Net.PlaceWallCommand(DefenseRules.Palisade, x - 1, c.Z, x + 3, c.Z));
            await WaitFor(() => !InGame || Tower()?.Rotation is { } r && r != first, 10);
            if (!InGame) return;
            await Wait(0.5);
            then = Tower()?.Rotation ?? -1;
            float yaw = _world.Buildings.NodeOf(t.Id)?.Rotation.Y ?? 99f;
            shown = Math.Abs(Mathf.AngleDifference(yaw, -Mathf.DegToRad(BuildAngle.Degrees(then)))) < 0.02f;
        }
        GD.Print($"[mp] doors: tower beside a house wanted side 0 got {first}, after a fence in front {then}, model turned {shown} ok={first > 0 && then > 0 && then != first && shown}");
    }

    async Task TourSmithy(string dir)
    {
        var p = _world?.Player;
        if (p == null || _authority == null)
        {
            GD.Print("[auto] smithy: setup ok=False");
            return;
        }
        double hx = p.WorldX, hz = p.WorldZ;
        var placed = new List<Building>();
        bool hud = _hud.Visible;
        try
        {
            var o = OpenGround(BuildingDatabase.Get(VillageRules.House), hx, hz, 14, 300) ?? (hx, hz);
            int x = (int)o.Item1, z = (int)o.Item2;
            placed.Add(PutForPicture(VillageRules.House, x - 8, z - 2));
            var smith = PutForPicture(WeaponRules.Smith, x - 2, z - 2);
            placed.Add(smith);
            placed.Add(PutForPicture(SawmillRules.Sawmill, x + 5, z - 2));
            smith.Food ??= new FoodState();
            smith.Food.Working = true;
            _session.Buildings.Upsert(smith);
            _world.TeleportPlayer(x - 4, z - 4);
            _hud.Visible = false;
            foreach (var (name, yaw, distance, pitch) in new[] { ("front", Mathf.Pi, 22f, 28f), ("back", 0f, 22f, 40f), ("gable", -Mathf.Pi / 2, 18f, 22f), ("above", Mathf.Pi * 0.8f, 30f, 55f) })
            {
                _world.Rig.RotateTo(yaw);
                _world.Rig.ZoomTo(distance, pitch);
                _world.Rig.SnapToTarget();
                await Wait(0.6);
                await Shot(dir, "smithy_" + name);
            }
            float height = BuildingDatabase.Get(WeaponRules.Smith).Height, neighbour = BuildingDatabase.Get(VillageRules.House).Height;
            var model = BuildingModels.Create(BuildingDatabase.Get(WeaponRules.Smith)); // a fresh one: the placed model's parts are one mesh
            int over = 0;
            float top = 0f;
            foreach (var mi in model?.GetChildren().OfType<MeshInstance3D>() ?? Enumerable.Empty<MeshInstance3D>())
            {
                var box = mi.Transform * mi.GetAabb();
                float high = box.End.Y * model.Scale.Y, wide = box.Size.X * model.Scale.X;
                top = Math.Max(top, high);
                if (high > height + 0.15f && wide > 1.3f) over++;
            }
            model?.Free();
            GD.Print(Inv($"[auto] smithy: height {height:0.0} (house {neighbour:0.0}), chimney up to {top:0.0}, wide parts above the roof {over}, fire {WeaponModels.FireOn(_world.Buildings.NodeOf(smith.Id))} ok={height <= neighbour && over == 0 && top > height + 0.5f && top < height + 2f}"));
        }
        finally
        {
            _hud.Visible = hud;
            RemovePictures(placed);
            _world.TeleportPlayer(hx, hz);
            _world.Rig.RotateTo(0f);
            _world.Rig.ZoomTo(30f, 50f);
            await Frames(3);
        }
    }
}
