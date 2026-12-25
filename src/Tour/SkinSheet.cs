using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks.Tour;

/// <summary>
/// Developer tool for the hero's looks (Net/HeroSkin.cs, World/CharacterModelSkin.cs).
/// Run: Godot --path . res://src/Tour/SkinSheet.tscn -- --settings=FILE and one or more of
/// --skin-out=DIR: pictures of the skin editor, page by page and costume by costume;
/// --skin-check=N: no picture; takes all costumes, every option at every extreme size and N random looks, in several poses,
///   and proves that no solid of the figure floats: each must cut through or lie in another one that leads to the coat.
/// --held-out=DIR: 0.52: pictures of the hero with the crossbow in every phase, from the side, the front and above.
/// Prints "[skin] … ok=True/False"; exit code 1 on a failure.
/// </summary>
public partial class SkinSheet : Node
{
    public override async void _Ready()
    {
        bool ok = true;
        try
        {
            string dir = null, settings = null, held = null;
            int check = -1;
            foreach (string a in OS.GetCmdlineUserArgs())
            {
                if (a.StartsWith("--skin-out=")) dir = a["--skin-out=".Length..];
                if (a.StartsWith("--held-out=")) held = a["--held-out=".Length..];
                if (a.StartsWith("--settings=")) settings = a["--settings=".Length..];
                if (a.StartsWith("--skin-check=")) check = int.Parse(a["--skin-check=".Length..]);
            }
            if (settings == null) throw new ArgumentException("--settings=FILE is missing (the player's own settings must stay untouched)");
            GameSettings.Load(settings);
            if (check >= 0) ok &= Check(check);
            if (dir != null) ok &= await Pictures(dir);
            if (held != null) await HeldPictures(held);
        }
        catch (Exception e)
        {
            GD.PrintErr($"[skin] {e}");
            ok = false;
        }
        GetTree().Quit(ok ? 0 : 1);
    }

    async Task Wait(int frames)
    {
        for (int i = 0; i < frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    /// <summary>One sheet per view: the phases of a crossbow shot side by side, first carried.</summary>
    async Task HeldPictures(string dir)
    {
        Directory.CreateDirectory(dir);
        var phases = new[] { -1f, 0.45f, 0.58f, 0.75f, 0.95f, 0.17f, 0.3f };
        var models = new List<CharacterModel>();
        AddChild(new DirectionalLight3D { Rotation = new Vector3(-0.9f, 0.5f, 0f), ShadowEnabled = true });
        AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.45f, 0.5f, 0.55f), AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.White, AmbientLightEnergy = 0.6f } });
        var cam = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 5.4f, KeepAspect = Camera3D.KeepAspectEnum.Width };
        AddChild(cam);
        cam.MakeCurrent();
        foreach (var (view, yaw, pitch) in new[] { ("left", -1.2f, 0f), ("right", 1.57f, 0f), ("front", 3.0f, 0f), ("above", 0.3f, 0.9f) })
        {
            foreach (var m in models) m.QueueFree();
            models.Clear();
            for (int i = 0; i < phases.Length; i++)
            {
                var m = new CharacterModel { Position = new Vector3((i - (phases.Length - 1) * 0.5f) * 0.76f, 0f, 0f), Rotation = new Vector3(0f, yaw, 0f) };
                AddChild(m);
                m.SetTool("crossbow");
                for (int n = 0; n < 60; n++) m.Animate(0.03f, 0f, false, false, phases[i]);
                models.Add(m);
                GD.Print($"[skin] crossbow {view} phase {phases[i]:0.00}: hand gap {m.CrossbowHandGap:0.000} m");
            }
            cam.Position = new Vector3(0f, 0.7f + 4f * Mathf.Sin(pitch), 4f * Mathf.Cos(pitch));
            cam.Rotation = new Vector3(-pitch, 0f, 0f);
            await Wait(20);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, $"crossbow_{view}.png"));
        }
    }

    async Task<bool> Pictures(string dir)
    {
        Directory.CreateDirectory(dir);
        var root = new Control { Theme = UiTheme.Create() };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(root);
        var editor = new SkinEditor();
        root.AddChild(editor);
        GameSettings.Current.Skin = null;
        editor.Open();
        async Task Shot(string name)
        {
            await Wait(50);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
        }
        await Shot("page0");
        for (int page = 1; page < 6; page++)
        {
            editor.ShowPage(page);
            await Shot("page" + page);
        }
        editor.ShowPage(0);
        for (int i = 0; i < HeroSkin.Costumes.Count; i++)
        {
            editor.PressCostume(i);
            await Shot("costume_" + i.ToString("00"));
            editor.ShowPage(5);
            await Shot("back_" + i.ToString("00"));
            editor.ShowPage(0);
        }
        editor.PressCostume(1);
        editor.Apply();
        var stored = GameSettings.ReadFile(GameSettings.FilePath, out string problem);
        bool ok = !editor.Visible && problem == null && HeroSkin.Parse(stored?.Skin).Equals(HeroSkin.Costumes[1].Skin);
        GD.Print($"[skin] editor stores the look ok={ok} ({stored?.Skin})");
        return ok;
    }

    // ---------------------------------------------------------------- nothing floats

    sealed class Solid
    {
        public string Name;
        public Vector3[] V;
        public int[] T;
        public Aabb Box;
    }

    bool Check(int random)
    {
        var model = new CharacterModel();
        AddChild(model);
        var looks = HeroSkin.Costumes.Select(c => (c.Name, c.Skin)).ToList();
        // Each size at both ends, for every option of every style.
        foreach (var style in HeroSkin.Specs.Where(s => s.Kind == SkinKind.Style))
            for (int option = 0; option <= style.Max; option++)
                foreach (bool high in new[] { false, true })
                {
                    var skin = HeroSkin.Costumes[4].Skin.With(style.Slot, option); // the clown: no beard hides the face
                    foreach (var size in HeroSkin.Specs.Where(s => s.Kind == SkinKind.Size)) skin = skin.With(size.Slot, high ? size.Max : size.Min);
                    looks.Add(($"{style.Slot}={style.Options[option]} {(high ? "max" : "min")}", skin));
                }
        var rng = new Random(48);
        for (int i = 0; i < random; i++) looks.Add(($"random {i}", HeroSkin.Random(rng)));

        int bad = 0, solids = 0, limit = Math.Max(1, System.Environment.ProcessorCount / 2);
        var running = new List<Task>();
        var results = new List<Task<(string Look, List<Solid> Loose)>>();
        foreach (var (name, skin) in looks)
        {
            model.SetSkin(skin);
            foreach (var (pose, speed, swim, work, air) in new[] { ("stand", 0f, false, -1f, false), ("run", 7f, false, -1f, false), ("swim", 1.5f, true, -1f, false), ("hit", 0f, false, 0.55f, false), ("jump", 3f, false, -1f, true) })
            {
                if (pose != "stand" && !(name.StartsWith("random") || HeroSkin.Costumes.Any(c => c.Name == name))) continue;
                for (int i = 0; i < 40; i++) model.Animate(0.05f + (float)rng.NextDouble() * 0.01f, speed, swim, false, work, air);
                var all = Solids(model);
                solids += all.Count;
                // The search is plain arithmetic: on other cores, at most half of them.
                while (running.Count >= limit) running.RemoveAt(Task.WaitAny(running.ToArray()));
                var task = Task.Run(() => (Look: $"'{name}' ({pose})", Loose: Loose(all)));
                running.Add(task);
                results.Add(task);
            }
        }
        foreach (var (look, loose) in results.Select(t => t.Result))
        {
            if (loose.Count == 0) continue;
            bad++;
            if (bad <= 40) GD.Print($"[skin] floating in {look}: {string.Join(", ", loose.Select(s => $"{s.Name} @ {s.Box.GetCenter()}").Take(5))}");
        }
        GD.Print($"[skin] nothing floats ok={bad == 0} ({looks.Count} looks, {solids} solids, {bad} with loose parts)");
        // 0.52: the crossbow in his hands, in every phase of the shot, carried, running, with the smallest and the largest looks.
        int held = 0, heldBad = 0;
        model.SetTool("crossbow");
        foreach (var (name, skin) in looks.Where(l => l.Name.EndsWith("min") || l.Name.EndsWith("max") || HeroSkin.Costumes.Any(c => c.Name == l.Name)).Where((_, i) => i % 4 == 0))
        {
            model.SetSkin(skin);
            foreach (var (speed, work) in new[] { (0f, -1f), (7f, -1f), (0f, 0.48f), (0f, 0.58f), (0f, 0.7f), (0f, 0.95f), (0f, 0.17f), (0f, 0.3f) })
            {
                for (int i = 0; i < 60; i++) model.Animate(0.05f, speed, false, false, work);
                var loose = Loose(Solids(model));
                held++;
                bool grips = model.CrossbowHandGap < 0.05f;
                if (loose.Count == 0 && grips) continue;
                if (++heldBad <= 20) GD.Print($"[skin] crossbow in '{name}' phase {work}: loose {string.Join(", ", loose.Select(s => s.Name).Take(5))}, right hand {model.CrossbowHandGap:0.000} m off");
            }
        }
        model.SetTool(null);
        GD.Print($"[skin] crossbow in his hands, nothing floats ok={heldBad == 0} ({held} poses, {heldBad} bad)");
        bad += heldBad;
        // The check itself: a nose pulled off the face must be found.
        model.SetSkin(HeroSkin.Costumes[4].Skin);
        var nose = (Node3D)model.FindChildren("Skin_nose1", "MeshInstance3D", true, false)[0];
        nose.Position += new Vector3(0f, 0f, -0.3f);
        bool found = Loose(Solids(model)).Any(s => s.Name.StartsWith("Skin_nose1"));
        GD.Print($"[skin] a loose nose is found ok={found}");
        model.QueueFree();
        return bad == 0 && found;
    }

    /// <summary>Every closed solid the figure consists of (triangles that hang together), in world coordinates.</summary>
    static List<Solid> Solids(CharacterModel model)
    {
        var list = new List<Solid>();
        foreach (var node in model.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>())
        {
            if (!node.IsVisibleInTree() || node.Mesh == null) continue;
            var at = node.GlobalTransform;
            for (int s = 0; s < node.Mesh.GetSurfaceCount(); s++)
            {
                var arrays = node.Mesh.SurfaceGetArrays(s);
                var raw = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var index = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
                var weld = new Dictionary<Vector3I, int>();
                var points = new List<Vector3>();
                var map = new int[raw.Length];
                for (int i = 0; i < raw.Length; i++)
                {
                    var key = new Vector3I(Mathf.RoundToInt(raw[i].X * 20000f), Mathf.RoundToInt(raw[i].Y * 20000f), Mathf.RoundToInt(raw[i].Z * 20000f));
                    if (!weld.TryGetValue(key, out map[i]))
                    {
                        weld[key] = map[i] = points.Count;
                        points.Add(at * raw[i]);
                    }
                }
                var parent = Enumerable.Range(0, points.Count).ToArray();
                int Find(int i)
                {
                    while (parent[i] != i) i = parent[i] = parent[parent[i]];
                    return i;
                }
                for (int i = 0; i < index.Length; i += 3)
                {
                    parent[Find(map[index[i]])] = Find(map[index[i + 1]]);
                    parent[Find(map[index[i + 1]])] = Find(map[index[i + 2]]);
                }
                foreach (var group in Enumerable.Range(0, index.Length / 3).GroupBy(t => Find(map[index[t * 3]])))
                {
                    var tris = group.SelectMany(t => new[] { map[index[t * 3]], map[index[t * 3 + 1]], map[index[t * 3 + 2]] }).ToArray();
                    var box = new Aabb(points[tris[0]], Vector3.Zero);
                    foreach (int i in tris) box = box.Expand(points[i]);
                    list.Add(new Solid { Name = $"{node.Name}/{node.GetActiveMaterial(s)?.ResourceName}", V = points.ToArray(), T = tris, Box = box });
                }
            }
        }
        return list;
    }

    static List<Solid> Loose(List<Solid> all)
    {
        var reached = new HashSet<Solid>();
        var queue = new Queue<Solid>(all.Where(s => s.Name == "Coat/coat"));
        foreach (var s in queue) reached.Add(s);
        while (queue.Count > 0)
        {
            var a = queue.Dequeue();
            foreach (var b in all)
                if (!reached.Contains(b) && a.Box.Intersects(b.Box) && Touch(a, b))
                {
                    reached.Add(b);
                    queue.Enqueue(b);
                }
        }
        return all.Where(s => !reached.Contains(s)).ToList();
    }

    static bool Touch(Solid a, Solid b) => Inside(a.V[a.T[0]], b) || Inside(b.V[b.T[0]], a) || Cuts(a, b) || Cuts(b, a);

    /// <summary>An odd number of faces above the point.</summary>
    static bool Inside(Vector3 p, Solid s)
    {
        if (!s.Box.HasPoint(p)) return false;
        int hits = 0;
        var ray = new Vector3(0.0137f, 1f, 0.0213f) * 5f;
        for (int i = 0; i < s.T.Length; i += 3)
            if (Hit(p, p + ray, s.V[s.T[i]], s.V[s.T[i + 1]], s.V[s.T[i + 2]])) hits++;
        return hits % 2 == 1;
    }

    /// <summary>An edge of a goes through a face of b.</summary>
    static bool Cuts(Solid a, Solid b)
    {
        var both = a.Box.Intersection(b.Box).Grow(0.0005f);
        var faces = new List<(Vector3 A, Vector3 B, Vector3 C)>();
        for (int i = 0; i < b.T.Length; i += 3)
        {
            Vector3 p = b.V[b.T[i]], q = b.V[b.T[i + 1]], r = b.V[b.T[i + 2]];
            if (Near(both, p.Min(q).Min(r), p.Max(q).Max(r))) faces.Add((p, q, r));
        }
        for (int i = 0; i < a.T.Length; i++)
        {
            int k = i % 3 == 2 ? i - 2 : i + 1;
            if (a.T[i] > a.T[k]) continue; // every edge belongs to two faces
            Vector3 p = a.V[a.T[i]], q = a.V[a.T[k]];
            if (!Near(both, p.Min(q), p.Max(q))) continue;
            foreach (var (x, y, z) in faces)
                if (Hit(p, q, x, y, z)) return true;
        }
        return false;
    }

    static bool Near(Aabb box, Vector3 lo, Vector3 hi) =>
        lo.X <= box.End.X && hi.X >= box.Position.X && lo.Y <= box.End.Y && hi.Y >= box.Position.Y && lo.Z <= box.End.Z && hi.Z >= box.Position.Z;

    static bool Hit(Vector3 from, Vector3 to, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 d = to - from, e1 = b - a, e2 = c - a, h = d.Cross(e2);
        float det = e1.Dot(h);
        if (Mathf.Abs(det) < 1e-14f) return false;
        var s = from - a;
        float u = s.Dot(h) / det;
        if (u < 0f || u > 1f) return false;
        var q = s.Cross(e1);
        float v = d.Dot(q) / det;
        if (v < 0f || u + v > 1f) return false;
        float t = e2.Dot(q) / det;
        return t is >= 0f and <= 1f;
    }
}
