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
        static float Top(BuildingDef def, int look)
        {
            var m = BuildingModels.Create(def, look);
            if (m == null) return 0f;
            var holder = new Node3D();
            holder.AddChild(m);
            float top = BuildingModels.HeightOf(holder, def);
            holder.Free();
            return top;
        }
        var same = new List<string>();
        var flat = new List<string>();
        int checkedLooks = 0;
        foreach (var def in BuildingDatabase.All)
        {
            var all = LevelLooks.All(def); // every combination of its upgrade lines
            int looks = all.Count;
            if (looks < 2) continue;
            var seen = all.Select(l => Print(def, l.Key)).ToList();
            // Each step of the building itself is higher than the one before (the town centre's last ages are about equal).
            var high = all.Where(l => l.Store + l.Speed + l.Focus == 0).Select(l => Top(def, l.Key)).ToList();
            if (high.Count > 1 && !(high[^1] > high[0] * 1.3f) && !StoreRules.IsStore(def)) flat.Add($"{def.Id} {high[0]:0.0}-{high[^1]:0.0}");
            checkedLooks += looks;
            if (seen.Contains("") || seen.Distinct().Count() < looks) same.Add(def.Id);
            await Frames(1);
        }
        GD.Print($"[auto] looks52: {checkedLooks} looks, buildings with two equal looks: {(same.Count == 0 ? "none" : string.Join(" ", same))}, hardly growing: {(flat.Count == 0 ? "none" : string.Join(" ", flat))} ok={same.Count == 0 && flat.Count == 0 && checkedLooks > 150}");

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
