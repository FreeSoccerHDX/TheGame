using System;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.UI;
using static System.FormattableString;

namespace ModularSandbox;

// Automated tour (--shots): 0.31 profiler drill-down, the hero's sub-sections, render statistics at
// near / mid / far zoom (key "perf").
public partial class Main
{
    /// <summary>
    /// Frame profiler on, the hero walks back and forth with the pointer over the ground (hover runs)
    /// at near and far zoom: the hero's sub-sections are logged. A click on the "Held" row zooms into
    /// it (screenshot), the breadcrumb leads back. Then near / mid / far zoom: FPS, frame time, draw
    /// calls (visible / shadow), objects, triangles and render time are logged per level.
    /// </summary>
    async Task TourPerf(string dir)
    {
        // --perf-world=<name>: measure in a saved world (e.g. a copy of a player's world) instead of the tour world.
        if (_args.Get("perf-world") is { Length: > 0 } worldName)
        {
            var save = SaveSystem.ListWorlds().FirstOrDefault(w => string.Equals(w.Meta?.Name, worldName, StringComparison.OrdinalIgnoreCase));
            GD.Print($"[auto] perf: loading world '{worldName}': {(save != null ? "found" : "missing")}");
            if (save != null)
            {
                World.StaticBatch.Enabled = !_args.Has("no-batch"); // A/B: building models without static batching
                LoadWorld(save);
                await WaitUntil(() => _state == State.Playing, 90);
                await Wait(2.0);
                await WaitUntil(() => _world.Terrain.IsSettled, 40);
                GD.Print(Invariant($"[auto] perf: world '{worldName}' loaded, hero at ({_world.Player.WorldX:0}, {_world.Player.WorldZ:0}), buildings {_session.Buildings.All.Count}"));
            }
        }
        var prof = _hud.Profiling;
        var p = _world.Player;
        // The village without the overlay (look of the batched building models).
        {
            bool f0 = prof.FrameOn;
            if (f0) prof.SetFrame(false);
            _world.Rig.ZoomTo(45f, 50f);
            await Wait(2.5);
            await Shot(dir, "perf_dorf");
            if (f0) prof.SetFrame(true);
        }
        var rig = _world.Rig;
        bool frame0 = prof.FrameOn;
        if (!frame0) prof.SetFrame(true);
        var vp = GetViewport();
        var size = vp.GetVisibleRect().Size;
        // The pointer a little above the screen centre: hover, ground and node picks run every 66 ms.
        p.AimOverride = new Vector2(size.X * 0.42f, size.Y * 0.40f);
        double x0 = p.WorldX, z0 = p.WorldZ;

        foreach (var (label, dist, pitch) in new[] { ("nah", 30f, 50f), ("fern", 170f, 55f) })
        {
            rig.ZoomTo(dist, pitch);
            await Wait(1.5);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            Profiler.Reset();
            // Walk 12 m and back, twice (movement, collision, animation and hover all run).
            for (int i = 0; i < 4; i++)
            {
                p.SetMoveTarget(x0 + (i % 2 == 0 ? 12 : 0), z0 + (i % 2 == 0 ? 4 : 0));
                await Wait(1.0);
            }
            var f = Profiler.Frame;
            f.Compute(Stopwatch.GetTimestamp());
            var hero = f.FindPath("hero");
            GD.Print(Invariant($"[auto] perf hero ({label}, zoom {dist:0} m): {HeroTree(hero)}"));
            if (label == "fern")
            {
                bool tree = hero != null && hero.Children.Count >= 5 && f.FindPath("hero/hero.hover") != null && f.FindPath("hero/hero.move") != null;
                GD.Print(Invariant($"[auto] perf: hero sub-sections measured ({hero?.Children.Count ?? 0}): ok={tree}"));
            }
        }
        p.SetMoveTarget(x0, z0);

        // Drill-down: a click on the "Held" row (same handler as the mouse) zooms in, the breadcrumb leads back.
        rig.ZoomTo(30f, 50f);
        await Wait(2.0);
        prof.Redraw();
        string top = prof.FrameDump;
        var heroS = Profiler.Frame.FindPath("hero");
        prof.ClickMeta(ProfilerOverlay.MetaOf(heroS));
        await Frames(2);
        string zoomed = prof.FrameDump;
        bool inHero = prof.FrameFocus == heroS && zoomed.Contains("› Held") && zoomed.Contains("eigene Zeit") && zoomed.Contains("Bewegung")
            && zoomed.Contains("Zeiger-Ziel");
        bool hint = top.Contains("▸ Held") && top.Contains("Klick zeigt die Unterbereiche");
        GD.Print($"[auto] perf drill-down top level:\n{top}");
        GD.Print($"[auto] perf drill-down into Held:\n{zoomed}");
        GD.Print($"[auto] perf: click on Held zooms in (breadcrumb, own time, sub-sections) {inHero}, top level marks it {hint}: ok={inHero && hint}");
        await Wait(1.0);
        prof.Redraw();
        await Shot(dir, "perf_held_drilldown");
        // One level deeper (the hover) and back to the top with the breadcrumb link.
        var hover = Profiler.Frame.FindPath("hero/hero.hover");
        if (hover != null && hover.Children.Count > 0) prof.ClickMeta(ProfilerOverlay.MetaOf(hover));
        await Frames(2);
        string deeper = prof.FrameDump;
        prof.ClickMeta("top");
        await Frames(2);
        bool back = prof.FrameFocus == null && prof.FrameDump.Contains("nicht erfasst");
        GD.Print($"[auto] perf drill-down into Zeiger-Ziel:\n{deeper}");
        GD.Print($"[auto] perf: second level {deeper.Contains("› Zeiger-Ziel")}, breadcrumb back to the top {back}: ok={deeper.Contains("› Zeiger-Ziel") && back}");
        p.AimOverride = null;

        // Zoom levels: render statistics.
        bool statsOk = true;
        foreach (var (label, dist, pitch) in new[] { ("nah", 20f, 45f), ("mittel", 85f, 55f), ("fern", 170f, 55f), ("max", 250f, 60f) })
        {
            rig.ZoomTo(dist, pitch);
            await Wait(2.0);
            await WaitUntil(() => _world.Terrain.IsSettled, 25);
            await Wait(1.0);
            Profiler.Reset();
            await Wait(2.0);
            RenderStats.Sample(vp);
            var f = Profiler.Frame;
            f.Compute(Stopwatch.GetTimestamp());
            GD.Print(Invariant($"[auto] perf zoom {label} ({dist:0} m): {f.Rate:0} FPS, frame avg {f.AvgMs:0.00} ms p95 {f.P95Ms:0.00} max {f.MaxMs:0.00}, ")
                + Invariant($"draw calls {RenderStats.TotalDrawCalls} (visible {RenderStats.DrawCalls}, shadow {RenderStats.ShadowDrawCalls}), objects {RenderStats.TotalObjects} (visible {RenderStats.Objects}, shadow {RenderStats.ShadowObjects}), ")
                + Invariant($"triangles {RenderStats.TotalPrimitives} (shadow {RenderStats.ShadowPrimitives}), render cpu {RenderStats.CpuMs:0.00} ms gpu {RenderStats.GpuMs:0.00} ms, ")
                + Invariant($"tiles {_world.Terrain.NodeCount}, measured {f.CoveredMs:0.00} ms, hero avg {f.FindPath("hero")?.AvgMs ?? 0:0.000} max {f.FindPath("hero")?.MaxMs ?? 0:0.00}"));
            if (RenderStats.TotalDrawCalls <= 0) statsOk = false;
            if (label == "fern" || label == "max")
            {
                // The fast ground ray (long steps far above the ground) finds the same points as the fine march.
                int rays = 0, same = 0;
                long tFast = 0, tFine = 0;
                for (int gy = 1; gy < 12; gy++)
                for (int gx = 1; gx < 16; gx++)
                {
                    var screen = new Vector2(size.X * gx / 16f, size.Y * gy / 12f);
                    long a0 = Stopwatch.GetTimestamp();
                    bool hitFast = _world.PickGroundTest(screen, false, out double fx, out double fz);
                    long a1 = Stopwatch.GetTimestamp();
                    bool hitFine = _world.PickGroundTest(screen, true, out double sx, out double sz);
                    tFast += a1 - a0;
                    tFine += Stopwatch.GetTimestamp() - a1;
                    rays++;
                    if (hitFast == hitFine && (!hitFast || Math.Abs(fx - sx) + Math.Abs(fz - sz) < 0.5)) same++;
                }
                GD.Print(Invariant($"[auto] perf: ground ray at {label} zoom: {same}/{rays} same points, fast {Profiler.Ms(tFast) / rays:0.000} ms vs fine {Profiler.Ms(tFine) / rays:0.000} ms per ray: ok={same >= rays - 1}"));
            }
            if (label == "fern")
            {
                GD.Print($"[auto] perf scene ({label}): {SceneCensus(_world)}; static batching: {World.StaticBatch.PartsMerged} parts merged into {World.StaticBatch.MeshesBaked} meshes");
                GD.Print($"[auto] perf building meshes left: {BuildingLeftovers(_world.Buildings)}");
                prof.Redraw();
                await Shot(dir, "perf_zoom_fern");
            }
        }
        prof.Redraw();
        string far = prof.FrameDump;
        bool shown = far.Contains("Draw Calls") && far.Contains("Schatten") && far.Contains("Dreiecke") && far.Contains("GPU");
        GD.Print($"[auto] perf: render statistics measured {statsOk} and shown in the overlay {shown}: ok={statsOk && shown}");

        rig.ZoomTo(30f, 50f);
        await Wait(1.0);
        if (!frame0) prof.SetFrame(false);
    }

    /// <summary>Visible geometry per part of the world view: instances, mesh surfaces (draw calls of one pass), shadow casters.</summary>
    static string SceneCensus(Node world)
    {
        var parts = new System.Collections.Generic.Dictionary<string, (int Nodes, int Surfaces, int Casters, int Multi)>();
        void Walk(Node n, string part)
        {
            if (n is Node3D n3 && !n3.Visible) return;
            if (n is GeometryInstance3D g)
            {
                int surfaces = g switch
                {
                    MeshInstance3D mi => mi.Mesh?.GetSurfaceCount() ?? 0,
                    MultiMeshInstance3D mm => mm.Multimesh?.Mesh?.GetSurfaceCount() ?? 0,
                    _ => 1,
                };
                parts.TryGetValue(part, out var c);
                parts[part] = (c.Nodes + 1, c.Surfaces + surfaces, c.Casters + (g.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off ? surfaces : 0), c.Multi + (g is MultiMeshInstance3D ? 1 : 0));
            }
            foreach (var child in n.GetChildren())
            {
                string name = child.Name.ToString();
                // Terrain: tile mesh, near decoration and far decoration apart.
                string sub = part == "Terrain" && child is MultiMeshInstance3D ? (name.StartsWith("Far") ? "Terrain/far" : "Terrain/decor") : part;
                Walk(child, sub);
            }
        }
        foreach (var child in world.GetChildren()) Walk(child, child.Name.ToString());
        return string.Join(", ", parts.OrderByDescending(kv => kv.Value.Surfaces)
            .Select(kv => Invariant($"{kv.Key} {kv.Value.Nodes} nodes/{kv.Value.Surfaces} surfaces/{kv.Value.Casters} casting/{kv.Value.Multi} multimesh")));
    }

    /// <summary>Which building meshes are not batched: the first named node on the way up (or "auto") and the material type, most common first.</summary>
    static string BuildingLeftovers(Node buildings)
    {
        var counts = new System.Collections.Generic.Dictionary<string, int>();
        void Walk(Node n, string named)
        {
            if (n is Node3D n3 && !n3.Visible) return;
            string nm = n.Name.ToString();
            string here = nm.StartsWith('@') || nm.StartsWith("Building") || nm == "Model" ? named : (named ?? nm);
            if (n is MeshInstance3D mi && !nm.StartsWith("Batched"))
            {
                var mat = mi.Mesh != null && mi.Mesh.GetSurfaceCount() > 0 ? mi.GetActiveMaterial(0) : null;
                string why = here ?? "auto";
                string m = mat switch { null => "none", StandardMaterial3D sm => sm.Transparency != BaseMaterial3D.TransparencyEnum.Disabled ? "alpha" : sm.ShadingMode != BaseMaterial3D.ShadingModeEnum.PerPixel ? "unshaded" : sm.EmissionEnabled ? "emission" : sm.AlbedoTexture != null ? "texture" : sm.VertexColorUseAsAlbedo ? "vcol" : "plain", _ => mat.GetType().Name };
                string key = $"{why}:{m}:{mi.Mesh?.GetType().Name}";
                counts[key] = counts.TryGetValue(key, out int c) ? c + 1 : 1;
            }
            foreach (var child in n.GetChildren()) Walk(child, here);
        }
        Walk(buildings, null);
        return string.Join(", ", counts.OrderByDescending(kv => kv.Value).Take(25).Select(kv => $"{kv.Key}={kv.Value}"));
    }

    /// <summary>"hero 0.41/7.2 ms: hover 0.30/7.0 [ground 0.25/6.9 …] …" (avg/max of each sub-section, most expensive first).</summary>
    static string HeroTree(ProfileSection s, int depth = 0)
    {
        if (s == null) return "-";
        var sb = new StringBuilder();
        sb.Append(Invariant($"{s.Name} {s.AvgMs:0.000}/{s.MaxMs:0.00}"));
        if (s.Children.Count > 0 && depth < 3)
        {
            sb.Append(" [");
            sb.Append(string.Join(", ", s.Children.OrderByDescending(c => c.AvgMs).Where(c => c.MaxMs > 0).Select(c => HeroTree(c, depth + 1))));
            sb.Append(Invariant($", self {s.SelfAvgMs:0.000}/{s.SelfMaxMs:0.00}]"));
        }
        return sb.ToString();
    }
}
