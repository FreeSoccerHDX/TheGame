using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.37 (agent K) bigger buildings: single-player tour step "sizes37" and the multiplayer step (group "sizes37",
// tools/mp_test.ps1). Rules in src/Game/BuildingSizes.cs, the one-time conversion of older worlds in
// src/Net/GameAuthority.BuildingSizes.cs, MainBuildingSizes.cs; models scaled in BuildingModels.FitToFootprint.
public partial class Main
{
    /// <summary>
    /// Tour step "sizes37" (list workers,village before it). On open ground a village is laid out as in 0.36 (the grown
    /// building types get their 0.36 footprint back for a moment): town centre, two rows of houses one cell apart, a Lager,
    /// workshops, a field, a palisade with a gate ("sizes37_before"). Then the 0.37 sizes come back and the conversion of an
    /// older world runs on just these buildings ("sizes37_after"): no overlaps, walls/gate/field unchanged, models scaled
    /// (town centre ×1.5, house drawn for 4×4). A close look at a 4×4 house with the hero at the door ("sizes37_house").
    /// Everything placed is removed again. Prints "[auto] sizes37: … ok=…".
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
        const int team = VillageRules.DefaultTeam;
        bool debug0 = _authority.AllowDebugCommands;
        _authority.AllowDebugCommands = true;
        if (_hud.Storage.IsOpen) _hud.Storage.Close();
        if (_hud.Build.IsOpen) _hud.Build.Close();
        var placed = new List<long>();
        var saved = BuildingSizeRules.OldSizes.Keys.Select(BuildingDatabase.Get).Where(d => d != null).ToDictionary(d => d, d => (d.SizeX, d.SizeZ, d.Height));
        double hx = p.WorldX, hz = p.WorldZ;
        Action restoreFollow = () => { };
        float yaw0 = _world.Rig.TargetYaw, pitch0 = _world.Rig.TargetPitch;
        try
        {
            _authority.ClearEnemies(p.WorldX, p.WorldZ, 250);
            var area = SizesArea(p.WorldX + 30, p.WorldZ);
            if (area == null)
            {
                GD.Print("[auto] sizes37: no open ground ok=False");
                return;
            }
            int ox = (int)Math.Floor(area.Value.X) + 1, oz = (int)Math.Floor(area.Value.Z) - 2;
            float h0 = p.GroundAt(ox + 2, oz + 2);
            float spread = 0f;
            for (int z = oz - 8; z <= oz + 12; z += 2)
            for (int x = ox - 16; x <= ox + 14; x += 2)
                spread = Math.Max(spread, Math.Abs(p.GroundAt(x, z) - h0));
            var clear = new List<(int, int)>();
            for (int z = oz - 30; z <= oz + 34; z++)
            for (int x = ox - 40; x <= ox + 38; x++)
                clear.Add((x, z));
            _authority.DebugClearNodes(clear);

            // 1) The 0.36 village: the grown types get their old footprint back while it is laid out.
            foreach (var (def, _) in saved)
            {
                var old = BuildingSizeRules.OldSizes[def.Id];
                def.SizeX = old.X;
                def.SizeZ = old.Z;
            }
            Building Put(string def, int x, int z, int rot = 0)
            {
                var b = _session.Buildings.Add(new Building { Def = def, X = x, Z = z, Rotation = rot, Team = team, Owner = Core.GameSettings.Current.PlayerId });
                placed.Add(b.Id);
                return b;
            }
            var grown = new List<Building> { Put(VillageRules.TownCenter, ox, oz) };
            for (int i = 0; i < 6; i++)
            {
                grown.Add(Put(VillageRules.House, ox - 8 + i * 3, oz + 7, 2));
                grown.Add(Put(VillageRules.House, ox - 8 + i * 3, oz - 5, 0));
            }
            grown.Add(Put(VillageRules.Storehouse, ox + 6, oz, 1));
            grown.Add(Put("building.woodcutter_hut", ox + 6, oz + 3));
            grown.Add(Put("building.toolmaker", ox - 4, oz, 3));
            grown.Add(Put(VillageRules.Well, ox - 7, oz + 1));
            var fixedOnes = new List<Building> { Put(FoodRules.Field, ox - 14, oz) };
            for (int x = ox - 10; x <= ox + 12; x++)
                if (x < ox || x > ox + 2) fixedOnes.Add(Put(DefenseRules.Palisade, x, oz + 10));
            fixedOnes.Add(Put(DefenseRules.Gate, ox, oz + 10));
            var before = fixedOnes.ToDictionary(b => b.Id, b => (b.X, b.Z, b.Rotation));
            _world.TeleportPlayer(ox - 12, oz + 2); // on the field (walk-over), beside the village
            if (_hud.Inventory.IsOpen) _hud.Inventory.Toggle(_session.Inventory);
            // The camera looks at the middle of the village (not at the hero) for the two pictures.
            var follow0 = _world.Rig.FollowTarget;
            var mid = new Vector3((float)(ox + 1 - _world.OriginX), h0, (float)(oz + 2 - _world.OriginZ));
            _world.Rig.FollowTarget = () => mid;
            restoreFollow = () => _world.Rig.FollowTarget = follow0;
            _world.Rig.RotateTo(0f);
            _world.Rig.ZoomTo(40f, 62f);
            _world.Rig.SnapToTarget();
            await Frames(6);
            await Wait(0.6);
            float oldScale = (view.NodeOf(grown[0].Id)?.GetNodeOrNull<Node3D>("Model")?.Scale.X) ?? -1f;
            await Shot(dir, "sizes37_before");

            // 2) The 0.37 sizes come back; the conversion of an older world runs on these buildings only.
            foreach (var (def, s) in saved)
            {
                def.SizeX = s.SizeX;
                def.SizeZ = s.SizeZ;
                def.Height = s.Height;
            }
            var ids = grown.Select(b => b.Id).ToHashSet();
            var report = _authority.ConvertBuildingSizes037(b => ids.Contains(b.Id));
            GD.Print($"[auto] sizes37: conversion {report}");
            await Frames(6);
            await Wait(0.6);
            await Shot(dir, "sizes37_after");
            var mine = _session.Buildings.All.Where(b => placed.Contains(b.Id)).ToList();
            int overlaps = 0;
            var near = _session.Buildings.All.Where(b => b.Level == 0 && Math.Abs(b.X - ox) < 60 && Math.Abs(b.Z - oz) < 60).ToList();
            foreach (var a in mine)
            foreach (var o in near)
            {
                if (a.Id == o.Id) continue;
                var da = BuildingDatabase.Get(a.Def);
                var dO = BuildingDatabase.Get(o.Def);
                if (LevelRules.Conflicts(da, a.Level, dO, o.Level) && a.GetFootprint(da).Overlaps(o.GetFootprint(dO))) overlaps++;
            }
            bool wallsKept = fixedOnes.All(b => _session.Buildings.Get(b.Id) is { } c && before[b.Id] == (c.X, c.Z, c.Rotation));
            var tcNode = view.NodeOf(grown[0].Id)?.GetNodeOrNull<Node3D>("Model");
            var houseNode = view.NodeOf(grown[1].Id)?.GetNodeOrNull<Node3D>("Model");
            float tcScale = tcNode?.Scale.X ?? -1f, houseScale = houseNode?.Scale.X ?? -1f;
            var tcF = grown[0].GetFootprint();
            bool ok = report.Grown == grown.Count && report.Unplaced == 0 && overlaps == 0 && wallsKept
                      && Math.Abs(oldScale - 1f) < 0.01f && Math.Abs(tcScale - 1.5f) < 0.01f && Math.Abs(houseScale - 1f) < 0.01f
                      && tcF.W == 6 && grown.Skip(1).Take(12).All(h => h.GetFootprint().W == 4);
            GD.Print(Inv($"[auto] sizes37: village of {grown.Count} grown + {fixedOnes.Count} fixed (ground spread {spread:0.00} m): grown {report.Grown}, moved {report.Moved}, unplaced {report.Unplaced}, overlaps {overlaps}, walls/gate/field kept {wallsKept}, model scale before {oldScale:0.00} after: town centre {tcScale:0.00} house {houseScale:0.00} ok={ok}"));

            // The notice an older world shows once after the conversion (here with this village's numbers), also at 1280×720.
            ShowUpgradeNotice(new[] { BuildingSizeRules.Section(report, "2026-12-11_10-00_vor-groesse-037.zip") }); // 0.38 combined notice
            await Frames(3);
            await Shot(dir, "sizes37_notice");
            var window = GetWindow();
            var oldSize = window.Size;
            window.Size = new Vector2I(1280, 720);
            await Frames(6);
            await Shot(dir, "sizes37_notice_720p");
            window.Size = oldSize;
            _overlay.Close();
            await Frames(4);
            restoreFollow();
            // 3) A 4×4 house close up with the hero at its door.
            var house = grown[2]; // a house of the south row, door to −Z
            var hf = house.GetFootprint();
            var door = EntranceRules.CellsOf(house, BuildingDatabase.Get(house.Def)).FirstOrDefault();
            _world.TeleportPlayer(door.X + 0.5, door.Z - 1.2);
            _world.Rig.RotateTo(Mathf.Pi - 0.45f); // from the north (radians), looking at the door side
            _world.Rig.ZoomTo(11f, 22f);
            _world.Rig.SnapToTarget();
            await Frames(6);
            await Wait(0.5);
            await Shot(dir, "sizes37_house");
            GD.Print(Inv($"[auto] sizes37: close look at house #{house.Id} {hf.W}×{hf.D}, height {BuildingDatabase.Get(house.Def).Height:0.0} m, hero at the door ok={hf.W == 4 && hf.D == 4}"));
        }
        finally
        {
            restoreFollow();
            foreach (var (def, s) in saved)
            {
                def.SizeX = s.SizeX;
                def.SizeZ = s.SizeZ;
                def.Height = s.Height;
            }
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
            if (_session.Inventory.Count("item.wood") < 40) _session.Actions.Send(new DebugHeroItemsCommand("item.wood", 40 - _session.Inventory.Count("item.wood")));
            if (_session.Inventory.Count("item.planks") < 10) _session.Actions.Send(new DebugHeroItemsCommand("item.planks", 10 - _session.Inventory.Count("item.planks")));
            await WaitFor(() => !InGame || _session.Inventory.Count("item.wood") >= 40 && _session.Inventory.Count("item.planks") >= 10, 8);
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
