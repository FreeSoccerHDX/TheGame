using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.40 (agent F) the fisher in his boat: the rod goes out, the float bobs, at the end the line comes in with a fish on it;
// on the way home a box with the catch lies in the bow. Seen from Boat.Task and Boat.Load only.
public partial class BoatView
{
    /// <summary>Parts of a fishing boat that move (built when first needed).</summary>
    sealed class Gear
    {
        public Node3D Root, Rod, Catch, Float, Fish;
        public MeshInstance3D Line;
        public ImmediateMesh LineMesh;
        public float Time;
    }

    readonly System.Collections.Generic.Dictionary<long, Gear> _gear = new();
    static Mesh _rodMesh, _floatMesh, _fishMesh, _boxMesh;
    static StandardMaterial3D _lineMat;
    const float RodLength = 2.3f;

    /// <summary>The rod of a fishing boat is out (tests).</summary>
    public bool RodOut(long id) => _gear.TryGetValue(id, out var g) && g.Root.Visible;

    static Mesh Boxes(params (Vector3 At, Vector3 Size, Color Color)[] boxes)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        foreach (var (at, size, color) in boxes) BoatModels.Box(st, at, size, color);
        st.GenerateNormals();
        return st.Commit();
    }

    Gear GearOf(Shown s)
    {
        if (_gear.TryGetValue(s.Boat.Id, out var g) && IsInstanceValid(g.Root) && g.Root.GetParent() == s.Parts.Root) return g;
        Color wood = new(0.50f, 0.36f, 0.2f), silver = new(0.66f, 0.75f, 0.82f), belly = new(0.86f, 0.89f, 0.9f), red = new(0.85f, 0.2f, 0.15f), crate = new(0.55f, 0.4f, 0.24f);
        _rodMesh ??= Boxes((new Vector3(0, 0, -0.45f), new Vector3(0.05f, 0.05f, 0.9f), wood), (new Vector3(0, 0, -1.3f), new Vector3(0.035f, 0.035f, 0.9f), wood.Lightened(0.1f)), (new Vector3(0, 0, -2.0f), new Vector3(0.022f, 0.022f, 0.62f), wood.Lightened(0.2f)));
        _floatMesh ??= Boxes((new Vector3(0, 0.05f, 0), new Vector3(0.11f, 0.12f, 0.11f), red), (new Vector3(0, -0.05f, 0), new Vector3(0.1f, 0.1f, 0.1f), Colors.White), (new Vector3(0, 0.16f, 0), new Vector3(0.03f, 0.12f, 0.03f), red));
        // Head up on the hook: snout, two body parts with a light belly, thin root, forked tail, fin.
        _fishMesh ??= Boxes((new Vector3(0, -0.04f, 0), new Vector3(0.05f, 0.08f, 0.07f), silver.Darkened(0.25f)), (new Vector3(0, -0.14f, 0), new Vector3(0.075f, 0.14f, 0.13f), silver), (new Vector3(0, -0.15f, 0.06f), new Vector3(0.06f, 0.2f, 0.04f), belly),
            (new Vector3(0, -0.26f, 0), new Vector3(0.055f, 0.12f, 0.1f), silver), (new Vector3(0, -0.34f, 0), new Vector3(0.03f, 0.06f, 0.04f), silver.Darkened(0.2f)),
            (new Vector3(0, -0.4f, 0.045f), new Vector3(0.02f, 0.08f, 0.05f), silver.Darkened(0.3f)), (new Vector3(0, -0.4f, -0.045f), new Vector3(0.02f, 0.08f, 0.05f), silver.Darkened(0.3f)), (new Vector3(0, -0.18f, -0.08f), new Vector3(0.02f, 0.1f, 0.05f), silver.Darkened(0.3f)));
        _boxMesh ??= Boxes((new Vector3(0, 0.1f, 0), new Vector3(0.62f, 0.2f, 0.46f), crate), (new Vector3(-0.12f, 0.22f, 0.02f), new Vector3(0.14f, 0.1f, 0.36f), silver), (new Vector3(0.06f, 0.23f, -0.02f), new Vector3(0.13f, 0.1f, 0.38f), silver.Darkened(0.1f)),
            (new Vector3(0.2f, 0.21f, 0.04f), new Vector3(0.1f, 0.08f, 0.3f), belly));
        _lineMat ??= new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.95f, 0.96f, 0.98f, 0.8f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha };
        g = new Gear { Root = new Node3D { Name = "Gear", Visible = false }, LineMesh = new ImmediateMesh() };
        s.Parts.Root.AddChild(g.Root);
        g.Rod = new Node3D { Name = "Rod", Position = new Vector3(0.2f, 0.85f, 0.0f) };
        g.Rod.AddChild(new MeshInstance3D { Mesh = _rodMesh, MaterialOverride = BoatModels.Material() });
        g.Root.AddChild(g.Rod);
        g.Float = new MeshInstance3D { Name = "Float", Mesh = _floatMesh, MaterialOverride = BoatModels.Material(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        g.Root.AddChild(g.Float);
        g.Fish = new MeshInstance3D { Name = "Fish", Mesh = _fishMesh, MaterialOverride = BoatModels.Material() };
        g.Root.AddChild(g.Fish);
        g.Line = new MeshInstance3D { Name = "Line", Mesh = g.LineMesh, MaterialOverride = _lineMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        g.Root.AddChild(g.Line);
        g.Catch = new MeshInstance3D { Name = "Catch", Mesh = _boxMesh, MaterialOverride = BoatModels.Material(), Position = new Vector3(0, 0.16f, -1.2f), Visible = false };
        s.Parts.Root.AddChild(g.Catch);
        return _gear[s.Boat.Id] = g;
    }

    /// <summary>Every drawn frame of a fishing boat.</summary>
    void UpdateFishing(Shown s, float dt)
    {
        var b = s.Boat;
        if (b.Kind != BoatRules.Fishing) return;
        bool out_ = b.Task == FishingTask.Fishing, load = b.Load != null;
        if (!out_ && !load && !_gear.ContainsKey(b.Id)) return;
        var g = GearOf(s);
        g.Catch.Visible = load;
        if (g.Root.Visible != out_)
        {
            g.Root.Visible = out_;
            g.Time = 0;
        }
        if (!out_) return;
        g.Time += dt;
        float t = g.Time, end = (float)FishingRules.FishSeconds;
        // Cast (1.4 s), wait with small pulls, the last 2.2 s pull in.
        float cast = Mathf.SmoothStep(0f, 1f, Mathf.Clamp(t / 1.4f, 0f, 1f)), pull = Mathf.SmoothStep(0f, 1f, Mathf.Clamp((t - end + 2.2f) / 1.6f, 0f, 1f));
        float bite = Mathf.Max(0f, Mathf.Sin(t * 1.9f) - 0.82f) * 2.2f;
        float up = Mathf.Lerp(1.25f, 0.32f, cast) + pull * 0.65f + bite * 0.09f;
        g.Rod.Rotation = new Vector3(up, -1.15f, 0); // over the right side, a little forward
        var tip = g.Rod.Position + g.Rod.Basis * new Vector3(0, 0, -RodLength);
        var flat = new Vector3(tip.X, 0, tip.Z) - new Vector3(g.Rod.Position.X, 0, g.Rod.Position.Z);
        var on = new Vector3(g.Rod.Position.X, 0, g.Rod.Position.Z) + flat.Normalized() * (RodLength + 1.1f * cast);
        var float_ = new Vector3(on.X, 0.02f + Mathf.Sin(_time * 2.1f + s.Phase) * 0.03f - bite * 0.12f, on.Z);
        var hang = tip + new Vector3(0, -0.9f, 0);
        var target = cast < 1f ? hang.Lerp(float_, cast) : float_.Lerp(hang, pull);
        bool fish = pull > 0.15f;
        g.Float.Visible = !fish;
        g.Fish.Visible = fish;
        g.Float.Position = target;
        g.Fish.Position = target;
        g.Fish.Rotation = new Vector3(0, _time * 6f, Mathf.Sin(_time * 18f) * 0.25f);
        g.LineMesh.ClearSurfaces();
        g.LineMesh.SurfaceBegin(Mesh.PrimitiveType.LineStrip);
        float slack = cast >= 1f && !fish ? 0.16f : 0f;
        for (int i = 0; i <= 6; i++)
        {
            float u = i / 6f;
            g.LineMesh.SurfaceAddVertex(tip.Lerp(target, u) + new Vector3(0, -slack * 4f * u * (1f - u), 0));
        }
        g.LineMesh.SurfaceEnd();
    }
}
