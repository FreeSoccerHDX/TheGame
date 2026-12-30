using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.52.1 tour step "looks52": every building with levels looks different on each of them, the town centre in every age; a building
// that is upgraded in the world changes its model at once, and so does the town centre when its team reaches another age.
public partial class Main
{
    async Task TourLooks52(string dir)
    {
        // 1) The models themselves: parts, places and materials differ between two looks.
        static string Print(BuildingDef def, int look)
        {
            var m = BuildingModels.Create(def, look);
            if (m == null) return "";
            var parts = m.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>()
                .Select(p => $"{p.Position.Snapped(Vector3.One * 0.05f)}{(p.Mesh?.GetAabb().Size ?? default).Snapped(Vector3.One * 0.05f)}{((p.MaterialOverride ?? p.GetActiveMaterial(0)) as BaseMaterial3D)?.AlbedoColor.ToHtml()}");
            string all = string.Join("|", parts.OrderBy(t => t, StringComparer.Ordinal));
            m.Free();
            return all;
        }
        var same = new List<string>();
        int checkedLooks = 0;
        foreach (var def in BuildingDatabase.All)
        {
            bool town = StoreRules.IsTownCentre(def);
            if (!town && !LevelLooks.Has(def) && !HousingRules.HasLevels(def)) continue;
            int looks = town ? TechDatabase.Ages.Count : 3;
            var seen = Enumerable.Range(0, looks).Select(i => Print(def, i)).ToList();
            checkedLooks += looks;
            if (seen.Contains("") || seen.Distinct().Count() < looks) same.Add(def.Id);
            await Frames(1);
        }
        GD.Print($"[auto] looks52: {checkedLooks} looks, buildings with two equal looks: {(same.Count == 0 ? "none" : string.Join(" ", same))} ok={same.Count == 0 && checkedLooks > 60}");

        // 2) In the world: an upgrade and a new age change the model that stands there.
        var made = new List<long>();
        int team = VillageRules.DefaultTeam;
        string before = _session.Tech.Team(team).Age;
        void Age(string age)
        {
            _session.Tech.Team(team).Age = age;
            _session.Tech.Raise(team);
        }
        try
        {
            var spot = OpenSpot49(30) ?? (_world.Player.WorldX, _world.Player.WorldZ);
            int x = (int)Math.Floor(spot.Item1), z = (int)Math.Floor(spot.Item2);
            var mill = _authority.Buildings.Add(new Building { Def = FoodRules.Mill, X = x - 8, Z = z, Team = team });
            var hall = _authority.Buildings.Add(new Building { Def = "building.town_center", X = x + 3, Z = z, Team = team });
            made.Add(mill.Id);
            made.Add(hall.Id);
            await Frames(6);
            Node3D Model(long id) => _world.Buildings.NodeOf(id)?.GetNodeOrNull<Node3D>("Model");
            var millOld = Model(mill.Id);
            ulong old = millOld?.GetInstanceId() ?? 0;
            var better = mill.Clone();
            better.Tier = 2;
            _authority.Buildings.Upsert(better);
            await Frames(6);
            bool changed = Model(mill.Id) is { } m && m.GetInstanceId() != old;
            GD.Print($"[auto] looks52: the upgraded mill changes its model ok={changed}");

            _world.TeleportPlayer(x + 5, z - 2.5); // before the hall's door, the camera looks at its front
            _world.Rig.RotateTo(Mathf.Pi - 0.6f);
            _world.Rig.ZoomTo(20f, 30f);
            _world.Rig.SnapToTarget();
            var ids = new HashSet<ulong>();
            foreach (string age in new[] { "age.settlement", "age.castle", "age.gnometech" })
            {
                Age(age);
                await Frames(8);
                if (GetTree().Root.FindChild("AgeAnnouncement", true, false) is CanvasItem banner) banner.Visible = false; // not over the picture
                if (Model(hall.Id) is { } h) ids.Add(h.GetInstanceId());
                await Shot(dir, "looks52_" + age[4..]);
            }
            GD.Print($"[auto] looks52: the town centre has another model in each of three ages ok={ids.Count == 3}");
        }
        finally
        {
            foreach (long id in made) _authority.Buildings.Remove(id);
            Age(before);
            await Frames(4);
        }
    }
}
