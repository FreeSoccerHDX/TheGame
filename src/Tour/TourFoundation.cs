using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox;

// Automated check of foundations on slopes (0.10): single-player tour step.
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots), runs after TourPower: finds a slope, places a furnace (stone
    /// plinth), a workbench (wooden posts), a campfire (small base) and a platform on +1 through the build
    /// menu and checks that every floor lies on the highest ground point of the footprint, the
    /// foundation (or the platform's posts) reaches below the lowest one and the build preview shows
    /// a foundation too. Screenshot "foundation". Prints "[auto] foundation: … ok=…".
    /// </summary>
    async Task TourFoundation(string dir)
    {
        var p = _world?.Player;
        var inv = _authority?.InventoryOf(NetConst.HostNetId);
        var menu = _hud.Build;
        var view = _world?.Buildings;
        var store = _session?.Buildings;
        string[] ids = { "building.furnace", "building.workbench", "building.campfire", "building.platform" };
        var defs = ids.Select(BuildingDatabase.Get).ToList();
        if (p == null || inv == null || view == null || store == null || defs.Any(d => d == null))
        {
            GD.Print("[auto] foundation: setup ok=False (no player, authority or buildings)");
            return;
        }
        try
        {
            var slope = FindSlope(p.WorldX + 30, p.WorldZ - 40);
            if (slope is not { } s)
            {
                GD.Print("[auto] foundation: no slope found ok=False");
                return;
            }
            _world.TeleportPlayer(s.X + 0.5, s.Z + 4.5);
            _world.Rig.ZoomTo(11f, 38f);
            _world.Rig.SnapToTarget();
            foreach (var d in defs)
                foreach (var c in d.Cost) inv.Add(c.Item, c.Amount);
            await Wait(0.6);

            menu.Open();
            var placed = new List<Building>();
            var taken = new List<Footprint>();
            foreach (var def in defs)
            {
                menu.Select(def.Id);
                while (menu.BuildRotation != 0) menu.Rotate();
                (int X, int Z)? spot = null;
                float bestSpan = 0f;
                for (int dz = -4; dz <= 2; dz++)
                for (int dx = -6; dx <= 6; dx++)
                {
                    int x = s.X + dx, z = s.Z + dz;
                    var f = Footprint.Of(def, x, z, 0);
                    if (taken.Any(t => t.Overlaps(f)) || f.Contains(p.WorldX, p.WorldZ)) continue;
                    var (lo, hi) = Foundations.GroundSpan(f, p.GroundAt);
                    if (hi - lo <= bestSpan || menu.CheckPlacement(def, x, z, 0) != null) continue;
                    bestSpan = hi - lo;
                    spot = (x, z);
                }
                if (spot is not { } sp)
                {
                    GD.Print($"[auto] foundation: no spot for {def.Id} ok=False");
                    continue;
                }
                string problem = menu.PlaceAt(sp.X, sp.Z);
                await WaitFor(() => store.All.Any(b => b.Def == def.Id && b.X == sp.X && b.Z == sp.Z), 3);
                var b = store.All.FirstOrDefault(b => b.Def == def.Id && b.X == sp.X && b.Z == sp.Z);
                if (b == null)
                {
                    GD.Print($"[auto] foundation: placing {def.Id} at ({sp.X}, {sp.Z}) failed '{problem}' ok=False");
                    continue;
                }
                placed.Add(b);
                taken.Add(b.GetFootprint(def));
            }
            menu.SetMode(ModularSandbox.UI.BuildMenu.Mode.None);
            menu.Close();
            await Frames(3);

            foreach (var b in placed)
            {
                var def = BuildingDatabase.Get(b.Def);
                var (lo, hi) = Foundations.GroundSpan(b.GetFootprint(def), p.GroundAt);
                float floor = view.FloorShown(b.Id);
                if (LevelRules.IsPlatform(def))
                {
                    float posts = view.PostBottom(b.Id);
                    bool okP = posts <= lo + 0.001f && posts >= lo - 0.5f && Mathf.Abs(floor - LevelRules.FloorOf(b, def, p.GroundAt)) < 0.01f;
                    GD.Print(Inv($"[auto] foundation: platform #{b.Id} ground {lo:0.00}..{hi:0.00}, deck {floor:0.00}, posts reach {posts:0.00} ok={okP}"));
                    continue;
                }
                float depth = view.FoundationDepth(b.Id);
                float bottom = floor - depth;
                bool ok = Mathf.Abs(floor - Mathf.Max(hi, 0f)) < 0.01f && bottom <= lo + 0.001f && bottom >= lo - 0.3f && depth > 0f;
                GD.Print(Inv($"[auto] foundation: {b.Def} #{b.Id} ({Foundations.StyleOf(def)}) ground {lo:0.00}..{hi:0.00}, floor {floor:0.00}, foundation down to {bottom:0.00} (depth {depth:0.00}) ok={ok}"));
            }

            // Build preview: a chest ghost on the slope shows its foundation.
            var chest = BuildingDatabase.Get("building.chest");
            (int X, int Z) gs = (s.X, s.Z + 2);
            float gSpan = 0f;
            for (int dx = -6; dx <= 6; dx++)
            {
                var f = Footprint.Of(chest, s.X + dx, s.Z + 2, 0);
                if (taken.Any(t => t.Overlaps(f))) continue;
                var (lo, hi) = Foundations.GroundSpan(f, p.GroundAt);
                if (hi - lo > gSpan)
                {
                    gSpan = hi - lo;
                    gs = (s.X + dx, s.Z + 2);
                }
            }
            view.ShowGhost(chest, gs.X, gs.Z, 0, true);
            await Frames(2);
            float ghostDepth = view.GhostFoundationDepth;
            bool ghostOk = gSpan < 0.05f || Mathf.Abs(ghostDepth - (gSpan + Foundations.Sink)) < 0.01f;
            GD.Print(Inv($"[auto] foundation: preview on {gSpan:0.00} m slope shows a foundation of {ghostDepth:0.00} m ok={ghostOk}"));
            await Wait(0.4);
            await Shot(dir, "foundation");
            view.HideGhost();
        }
        catch (Exception e)
        {
            GD.Print($"[auto] foundation: exception {e.Message} ok=False");
        }
    }

    /// <summary>A place near (x, z) where the ground rises 0.25–0.38 m per metre over about 8 m (buildable but clearly sloped), or null.</summary>
    (int X, int Z)? FindSlope(double x, double z)
    {
        var gen = _world.Generator;
        for (double r = 0; r <= 600; r += 6)
        {
            int n = Math.Max(1, (int)(Math.PI * 2 * r / 6));
            for (int i = 0; i < n; i++)
            {
                double a = i * Math.PI * 2 / n;
                int px = (int)Math.Floor(x + Math.Cos(a) * r), pz = (int)Math.Floor(z + Math.Sin(a) * r);
                if (!gen.InBounds(px, pz) || gen.Height(px, pz) < 3f) continue;
                float gx = (gen.Height(px + 4, pz) - gen.Height(px - 4, pz)) / 8f;
                float gz = (gen.Height(px, pz + 4) - gen.Height(px, pz - 4)) / 8f;
                float g = Mathf.Sqrt(gx * gx + gz * gz);
                if (g < 0.22f || g > 0.36f) continue;
                if (_world.Resources.Near(px, pz, 8).Count > 0) continue;
                return (px, pz);
            }
        }
        return null;
    }
}
