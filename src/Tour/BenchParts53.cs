using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;
using static System.FormattableString;

namespace Gnomeworks;

// --bench-city ... --bench-parts: what each part of the picture costs. The game stands still, every part is switched off and on
// five times in turn, the median counts ("(nothing, control)" shows the noise). --bench-hud: the parts of the interface instead.
// --bench-cull: what is drawn although it lies outside the camera's view, and which parts of the interface redraw themselves.
public partial class Main
{
    async Task CityParts(string view, Action busy)
    {
        var vp = GetViewport(); var rid = vp.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(rid, true);
        GetTree().Paused = true;
        var parts = new System.Collections.Generic.List<(string, Action, Action)>();
        void HideAll(string name, System.Collections.Generic.IEnumerable<Node3D> src)
        {
            var l = src.Where(x => x.Visible).ToList();
            if (l.Count > 0) parts.Add(($"{name} x{l.Count}", () => l.ForEach(x => x.Visible = false), () => l.ForEach(x => x.Visible = true)));
        }
        parts.Add(("(nothing, control)", () => { }, () => { }));
        foreach (var c in _world.GetChildren().OfType<Node3D>().Where(x => x.Visible && x.GetChildCount() + (x is GeometryInstance3D ? 1 : 0) > 0)) HideAll("node " + c.Name, new[] { c });
        var tiles = _world.Terrain.FindChildren("*", "GeometryInstance3D", true, false).OfType<GeometryInstance3D>().ToList();
        HideAll("ground", tiles.OfType<MeshInstance3D>());
        HideAll("trees+plants near", tiles.OfType<MultiMeshInstance3D>().Where(x => x.Name.ToString().StartsWith("@")));
        HideAll("trees+plants far", tiles.OfType<MultiMeshInstance3D>().Where(x => !x.Name.ToString().StartsWith("@")));
        var all = GetTree().Root.FindChildren("*", "Node3D", true, false).OfType<Node3D>().ToList();
        var suns = all.OfType<DirectionalLight3D>().Where(x => x.ShadowEnabled).ToList();
        if (suns.Count > 0) parts.Add(("sun shadows", () => suns.ForEach(x => x.ShadowEnabled = false), () => suns.ForEach(x => x.ShadowEnabled = true)));
        void NoShadow(string name, Node root)
        {
            var l = root.FindChildren("*", "GeometryInstance3D", true, false).OfType<GeometryInstance3D>().Where(x => x.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off).Select(x => (N: x, S: x.CastShadow)).ToList();
            if (l.Count > 0) parts.Add(($"shadows of {name} x{l.Count}", () => l.ForEach(x => x.N.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off), () => l.ForEach(x => x.N.CastShadow = x.S)));
        }
        if (_args.Has("bench-shadows"))
        {
            // The buildings' shadows by kind of part, and the same parts hidden altogether.
            var casts = _world.Buildings.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>()
                .Where(x => x.Mesh != null && x.IsVisibleInTree() && x.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off).ToList();
            parts.Clear();
            parts.Add(("(nothing, control)", () => { }, () => { }));
            foreach (var g in casts.GroupBy(x => $"{(x.GetParent().Name.ToString().Contains("ound") || x.GetParent().GetParent().Name.ToString().Contains("ound") ? "foundation " : "")}{(x.Name.ToString().StartsWith("@") || x.Name.ToString().StartsWith("_") ? "unnamed" : x.Name.ToString().TrimEnd("0123456789".ToCharArray()))} surfaces {x.Mesh.GetSurfaceCount()}").OrderByDescending(x => x.Count()).Take(8))
            {
                var l = g.Select(x => (N: x, S: x.CastShadow)).ToList();
                long tris = l.Sum(x => (long)Enumerable.Range(0, x.N.Mesh.GetSurfaceCount()).Sum(i => x.N.Mesh is ArrayMesh a ? a.SurfaceGetArrayIndexLen(i) / 3 : 12));
                parts.Add(($"shadows of {g.Key} x{l.Count} meshes {l.Select(x => x.N.Mesh.GetRid()).Distinct().Count()} k triangles {tris / 1000}", () => l.ForEach(x => x.N.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off), () => l.ForEach(x => x.N.CastShadow = x.S)));
            }
        }
        NoShadow("buildings", _world.Buildings); NoShadow("units", _world.Units); NoShadow("terrain", _world.Terrain);
        HideAll("lamps", all.Where(x => x is OmniLight3D or SpotLight3D));
        foreach (var e in all.Select(x => x.GetWorld3D()?.Environment).Concat(GetTree().Root.FindChildren("*", "WorldEnvironment", true, false).OfType<WorldEnvironment>().Select(x => x.Environment)).Where(x => x != null).Distinct().ToList())
        {
            if (e.SsaoEnabled) parts.Add(("ssao", () => e.SsaoEnabled = false, () => e.SsaoEnabled = true));
            if (e.GlowEnabled) parts.Add(("glow", () => e.GlowEnabled = false, () => e.GlowEnabled = true));
            if (e.FogEnabled) parts.Add(("fog", () => e.FogEnabled = false, () => e.FogEnabled = true));
        }
        var msaa = vp.Msaa3D; if (msaa != Viewport.Msaa.Disabled) parts.Add(("msaa " + msaa, () => vp.Msaa3D = Viewport.Msaa.Disabled, () => vp.Msaa3D = msaa));
        float sc = vp.Scaling3DScale; parts.Add(("half resolution", () => vp.Scaling3DScale = sc * 0.5f, () => vp.Scaling3DScale = sc));
        parts.Add(("interface", () => _hud.Visible = false, () => _hud.Visible = true));
        parts.Add(("all 3D", () => vp.Disable3D = true, () => vp.Disable3D = false));
        async Task Take(System.Collections.Generic.List<double>[] into)
        {
            for (int i = 0; i < 4; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            ulong last = Time.GetTicksUsec();
            for (int i = 0; i < 9; i++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                ulong now = Time.GetTicksUsec(); into[0].Add((now - last) / 1000.0); last = now;
                into[1].Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid)); into[2].Add(RenderingServer.ViewportGetMeasuredRenderTimeCpu(rid) + RenderingServer.GetFrameSetupTimeCpu());
            }
        }
        static System.Collections.Generic.List<double>[] New() => new[] { new System.Collections.Generic.List<double>(), new System.Collections.Generic.List<double>(), new System.Collections.Generic.List<double>() };
        static double Med(System.Collections.Generic.List<double> l) => l.OrderBy(x => x).ElementAt(l.Count / 2);
        if (_args.Has("bench-hud"))
        {
            parts.Clear();
            parts.Add(("(nothing, control)", () => { }, () => { }));
            void Tree(Node n, string path, int depth)
            {
                foreach (var c in n.GetChildren().OfType<CanvasItem>().Where(x => x.IsVisibleInTree()))
                {
                    int items = 1 + c.FindChildren("*", "CanvasItem", true, false).OfType<CanvasItem>().Count(x => x.IsVisibleInTree());
                    if (items < 4) continue;
                    string p = path + "/" + (c.Name.ToString().StartsWith("@") ? c.GetType().Name : c.Name.ToString());
                    parts.Add(($"{p} ({items} items)", () => c.Visible = false, () => c.Visible = true));
                    if (depth < 2) Tree(c, p, depth + 1);
                }
            }
            Tree(_hud.GetParent(), "", 0);
        }
        foreach (var (name, off, on) in parts)
        {
            var a = New(); var b = New(); var diff = new System.Collections.Generic.List<double>();
            for (int k = 0; k < 5; k++)
            {
                var a1 = New(); var b1 = New();
                await Take(a1); off(); await Take(b1); on();
                diff.Add(Med(a1[0]) - Med(b1[0]));
                for (int q = 0; q < 3; q++) { a[q].AddRange(a1[q]); b[q].AddRange(b1[q]); }
            }
            diff.Sort();
            GD.Print(Invariant($"[parts] {view} | {name} | saves {diff[2]:0.00} ms ({diff[1]:0.00}..{diff[3]:0.00}) of {Med(a[0]):0.00} | gpu {Med(a[1]) - Med(b[1]):0.00} of {Med(a[1]):0.00} | cpu {Med(a[2]) - Med(b[2]):0.00} of {Med(a[2]):0.00}"));
        }
        GetTree().Paused = false;
    }

    /// <summary>Instances the engine has to draw (their group touches the view) against those that are in the view themselves.</summary>
    async Task CityCull(string view, Action busy)
    {
        var cam = GetViewport().GetCamera3D();
        var planes = cam.GetFrustum();
        bool Seen(Vector3 p, float r) => planes.All(f => f.DistanceTo(p) <= r);
        bool BoxSeen(Transform3D t, Aabb a)
        {
            var box = t * a;
            return planes.All(f => { var c = box.GetCenter(); var h = box.Size * 0.5f; return f.DistanceTo(c) <= Math.Abs(f.Normal.X) * h.X + Math.Abs(f.Normal.Y) * h.Y + Math.Abs(f.Normal.Z) * h.Z; });
        }
        var sum = new Dictionary<string, (long All, long Drawn, long Seen, long DrawnTris, long SeenTris, int Groups, int DrawnGroups)>();
        foreach (var root in _world.GetChildren().OfType<Node3D>().Where(x => x.IsVisibleInTree()))
            foreach (var g in root.FindChildren("*", "GeometryInstance3D", true, false).OfType<GeometryInstance3D>().Append(root as GeometryInstance3D).Where(x => x != null && x.IsVisibleInTree()))
            {
                float dist = g.GlobalPosition.DistanceTo(cam.GlobalPosition);
                if (g.VisibilityRangeEnd > 0 && dist > g.VisibilityRangeEnd) continue;
                Mesh mesh = g is MultiMeshInstance3D m0 ? m0.Multimesh?.Mesh : (g as MeshInstance3D)?.Mesh;
                if (mesh == null) continue;
                long tris = Enumerable.Range(0, mesh.GetSurfaceCount()).Sum(i => { var a = mesh as ArrayMesh; return a == null ? 12L : (a.SurfaceGetArrayIndexLen(i) is > 0 and var n ? n : a.SurfaceGetArrayLen(i)) / 3; });
                string key = root.Name + (g is MultiMeshInstance3D ? "/grouped" : "/single");
                var s = sum.GetValueOrDefault(key);
                bool drawn = BoxSeen(g.GlobalTransform, g.CustomAabb.Size != Vector3.Zero ? g.CustomAabb : g.GetAabb());
                if (g is MultiMeshInstance3D mi)
                {
                    var mm = mi.Multimesh;
                    int n = mm.VisibleInstanceCount >= 0 ? mm.VisibleInstanceCount : mm.InstanceCount;
                    if (n == 0) continue;
                    s.All += n; s.Groups++;
                    if (drawn)
                    {
                        s.DrawnGroups++; s.Drawn += n; s.DrawnTris += n * tris;
                        float r = mesh.GetAabb().Size.Length() * 0.5f;
                        var mid = mesh.GetAabb().GetCenter();
                        for (int i = 0; i < n; i++)
                        {
                            var t = g.GlobalTransform * mm.GetInstanceTransform(i);
                            if (Seen(t * mid, r * t.Basis.Scale.X)) { s.Seen++; s.SeenTris += tris; }
                        }
                    }
                }
                else
                {
                    s.All++; s.Groups++;
                    if (drawn) { s.Drawn++; s.Seen++; s.DrawnGroups++; s.DrawnTris += tris; s.SeenTris += tris; }
                }
                sum[key] = s;
            }
        foreach (var (k, s) in sum.OrderByDescending(x => x.Value.DrawnTris))
            GD.Print(Invariant($"[cull] {view} | {k} | groups {s.DrawnGroups} of {s.Groups} | things drawn {s.Drawn} of {s.All}, in view {s.Seen} | k triangles drawn {s.DrawnTris / 1000}, in view {s.SeenTris / 1000}"));
        // What throws shadows among the buildings: node name, material, how many nodes and different meshes.
        foreach (var g in _world.Buildings.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>()
                     .Where(x => x.Mesh != null && x.IsVisibleInTree() && x.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off)
                     .GroupBy(x => $"{(x.Name.ToString().StartsWith("@") ? "unnamed" : x.Name.ToString().TrimEnd("0123456789".ToCharArray()))} {x.Mesh.GetType().Name} {x.CastShadow} {(x.MaterialOverride ?? x.Mesh.SurfaceGetMaterial(0))?.GetType().Name} surfaces {x.Mesh.GetSurfaceCount()}")
                     .OrderByDescending(x => x.Count()).Take(30))
            GD.Print($"[cast] {view} | {g.Key} | {g.Count()} nodes, {g.Select(x => x.Mesh.GetRid()).Distinct().Count()} meshes, {g.Select(x => (x.MaterialOverride ?? x.Mesh.SurfaceGetMaterial(0))?.GetRid()).Distinct().Count()} materials");
        static string PathOf(Node n, Node stop)
        {
            string r = "";
            for (; n != null && n != stop; n = n.GetParent()) r = (n.Name.ToString().Contains('@') || n.Name.ToString().StartsWith('_') ? "*" : n.Name.ToString().TrimEnd("0123456789".ToCharArray())) + "/" + r;
            return r;
        }
        foreach (var g in _world.Buildings.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>()
                     .Where(x => x.Mesh is PrimitiveMesh && x.IsVisibleInTree() && x.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off)
                     .GroupBy(x => { var m = (x.MaterialOverride ?? x.Mesh.SurfaceGetMaterial(0)) as BaseMaterial3D; return $"{PathOf(x, _world.Buildings)} {x.Mesh.GetType().Name} {m?.AlbedoColor.ToHtml()} emission {m?.EmissionEnabled} transp {m?.Transparency} meta {string.Join(",", x.GetMetaList())}"; })
                     .OrderByDescending(x => x.Count()).Take(26))
            GD.Print($"[cast2] {view} | {g.Count()} | {g.Key} | size {g.First().Mesh.GetAabb().Size}");
        var draws = new Dictionary<string, int>();
        var hooks = new List<(CanvasItem, Action)>();
        foreach (var c in _hud.GetParent().FindChildren("*", "CanvasItem", true, false).OfType<CanvasItem>().Where(x => x.IsVisibleInTree()))
        {
            string key = c.GetPath().ToString().Split('/', 4).Last();
            Action a = () => draws[key] = draws.GetValueOrDefault(key) + 1;
            c.Draw += a; hooks.Add((c, a));
        }
        for (int i = 0; i < 120; i++) { busy(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        foreach (var (c, a) in hooks) if (IsInstanceValid(c)) c.Draw -= a;
        var rid = GetViewport().GetViewportRid();
        GD.Print($"[cull] {view} | interface: {hooks.Count} visible items, {draws.Values.Sum()} redraws in 120 frames, draw calls {RenderingServer.ViewportGetRenderInfo(rid, RenderingServer.ViewportRenderInfoType.Canvas, RenderingServer.ViewportRenderInfo.DrawCallsInFrame)}, 3D {RenderingServer.ViewportGetRenderInfo(rid, RenderingServer.ViewportRenderInfoType.Visible, RenderingServer.ViewportRenderInfo.DrawCallsInFrame)}, shadows {RenderingServer.ViewportGetRenderInfo(rid, RenderingServer.ViewportRenderInfoType.Shadow, RenderingServer.ViewportRenderInfo.DrawCallsInFrame)}");
        foreach (var (k, n) in draws.OrderByDescending(x => x.Value).Take(14)) GD.Print($"[cull] {view} | redraws {n} {k}");
    }
}
