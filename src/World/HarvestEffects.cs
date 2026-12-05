using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// Visual feedback for gathering. While a node is worked on, its decoration instance is hidden
/// (TerrainStreamer.SetProxyHidden) and a stand-alone proxy mesh takes its place, so it can
/// shake, shrink, fall or crumble. Also wood/stone chips and floating "+2 Holz" texts.
/// Keeps world coordinates and follows floating-origin shifts by itself (WorldView.OriginX/Z).
/// Child of the WorldView.
/// </summary>
/// <remarks>
/// Multiplayer: effects follow the authority's node events of every player. The local player
/// holds the proxy of the node it works on (<see cref="Begin(ResourceNode, float)"/> /
/// <see cref="End"/>); a strike, fall or crumble on a node nobody local holds creates the proxy
/// by itself, and a proxy nobody holds goes back to the decoration
/// <see cref="ReleaseAfter"/> seconds after its last strike. Several players on one node share
/// the one proxy.
/// </remarks>
public partial class HarvestEffects : Node3D
{
    const float FallDuration = 1.2f;     // tree: upright → on the ground
    const float SettleTime = 0.55f;      // lying still after the impact
    const float FadeTime = 0.8f;
    const float CrumbleTime = 0.38f;     // rock: full → gone
    const float TextLife = 1.4f;
    const float TextPixelSize = 0.004f;
    const float TextRise = 1.2f;         // metres in the billboard plane (screen-aligned)
    const float TextLine = 0.26f;        // spacing of stacked texts, metres in the billboard plane
    const float TextMinScreenPx = 28f;   // font size on screen never drops below this (far camera)
    /// <summary>Seconds after the last strike until a proxy nobody local holds is handed back to the decoration.</summary>
    public const float ReleaseAfter = 3f;
    /// <summary>End() hands the proxy back at once only when the last strike is at least this old (the shake is over).</summary>
    const float QuietAfter = 2f;

    /// <summary>Visual size of a partly mined rock (1 = untouched) for the units left (0..1).</summary>
    public static float RockSize(float unitsLeftRatio) => 0.45f + 0.55f * Mathf.Clamp(unitsLeftRatio, 0f, 1f);

    enum State { Working, Falling, Crumbling }

    sealed class Proxy
    {
        public ResourceId Id;
        public ResourceNode Node;
        public bool IsTree;
        public double X, Z;
        public float Ground, Height, Radius;
        public MeshInstance3D Mesh;
        public Material[] Materials;
        public State State;
        public float Time;                 // since the last strike (working) or since the state began
        public Vector3 Away = Vector3.Back; // horizontal unit vector pointing away from the hitter
        public float ShakeAmp;
        public float Size = 1f, TargetSize = 1f, CrumbleFrom = 1f;
        public float FallFrom, FallTo;
        public bool Impacted, Fading;
        public float Seed;
        /// <summary>The local player works on the node (Begin until End); not released automatically.</summary>
        public bool Held;
    }

    sealed class Fx
    {
        public Node3D Node;
        public double X, Z;
        public float Y, Age, Life;
    }

    sealed class Text
    {
        public Label3D Node;
        public double X, Z;
        public float Y, Age, Stack, Scale; // Scale: readability scale, 0 = not yet computed
        public Color Color;
    }

    WorldView _view;
    long _originX, _originZ;
    readonly List<Proxy> _proxies = new();
    readonly List<Fx> _bursts = new();
    readonly List<Text> _texts = new();
    /// <summary>Last shown size of partly mined rocks, so working on one again starts where it was.</summary>
    readonly Dictionary<ResourceId, float> _rockSizes = new();

    static StandardMaterial3D _chipMat, _dustMat;
    static Mesh _woodChip, _stoneChip, _bigStoneChip, _leaf, _dust;
    static Curve _shrinkCurve, _dustCurve;

    public void Init(WorldView view)
    {
        _view = view;
        SyncOrigin();
    }

    // ---------------------------------------------------------------- contract

    /// <summary>Starts working on a node: proxy replaces the decoration instance.</summary>
    public void Begin(ResourceNode node) => Begin(node, -1f);

    /// <summary>
    /// Like <see cref="Begin(ResourceNode)"/>; for a partly mined rock the proxy starts at
    /// <see cref="RockSize"/>(<paramref name="unitsLeftRatio"/>) (negative = last known size, else full).
    /// </summary>
    public void Begin(ResourceNode node, float unitsLeftRatio)
    {
        if (node == null) return;
        SyncOrigin();
        var p = Find(node.Id);
        if (p == null) p = Create(node, unitsLeftRatio);
        else if (p.State == State.Working && !p.IsTree && unitsLeftRatio >= 0f) p.TargetSize = RockSize(unitsLeftRatio);
        if (p.State == State.Working) p.Held = true;
    }

    /// <summary>
    /// A tool hit: short shake and chips. <paramref name="unitsLeftRatio"/> (0..1) lets a rock shrink.
    /// Without a proxy (a remote player's hit) one is created at <paramref name="ratioBefore"/>
    /// (the size before the hit; negative = last known size, else full).
    /// </summary>
    public void Strike(ResourceNode node, float unitsLeftRatio, double fromX, double fromZ, float ratioBefore = -1f)
    {
        if (node == null) return;
        SyncOrigin();
        var p = Find(node.Id) ?? Create(node, ratioBefore);
        if (p.State != State.Working) return;
        p.Away = AwayFrom(p, fromX, fromZ);
        p.Time = 0f;
        var toHitter = -p.Away;
        if (p.IsTree)
        {
            p.ShakeAmp = 0.085f / Mathf.Sqrt(Mathf.Max(node.Tree.Scale, 0.5f)); // ~3° peak
            float r = Mathf.Max(node.Tree.TrunkRadius, 0.15f) * 0.92f;
            var hit = new Vector3(toHitter.X * r, 1.0f, toHitter.Z * r);
            SpawnChips(p.X + hit.X, p.Z + hit.Z, p.Ground + hit.Y, toHitter, wood: true, 12);
            SpawnLeaves(p, 5);
        }
        else
        {
            p.TargetSize = RockSize(unitsLeftRatio);
            _rockSizes[p.Id] = p.TargetSize;
            float s = node.Rock.Scale * p.Size;
            SpawnChips(p.X + toHitter.X * s * 0.95f, p.Z + toHitter.Z * s * 0.95f, p.Ground + 0.3f * s, toHitter, wood: false, 12);
        }
    }

    /// <summary>The tree is used up: it falls away from (fromX, fromZ), then fades out. The stump comes from the terrain.</summary>
    public void Felled(ResourceNode node, double fromX, double fromZ)
    {
        if (node == null) return;
        SyncOrigin();
        var p = Find(node.Id) ?? Create(node, -1f);
        if (p.State != State.Working) return;
        if (!p.IsTree)
        {
            StartCrumble(p);
            return;
        }
        float tilt = ShakeTilt(p); // continue from the current shake, no jump
        var away = AwayFrom(p, fromX, fromZ);
        if (away.Dot(p.Away) < 0f) tilt = -tilt;
        p.Away = away;
        p.State = State.Falling;
        p.Time = 0f;
        p.FallFrom = tilt;
        p.FallTo = FallTarget(p);
    }

    /// <summary>The rock is used up: it crumbles and disappears.</summary>
    public void Depleted(ResourceNode node)
    {
        if (node == null) return;
        SyncOrigin();
        var p = Find(node.Id) ?? Create(node, -1f);
        if (p.State != State.Working) return;
        if (p.IsTree)
        {
            // A tree should go through Felled; fall away from the last hitter.
            Felled(node, p.X - p.Away.X, p.Z - p.Away.Z);
            return;
        }
        StartCrumble(p);
    }

    /// <summary>
    /// Stops working without using the node up: proxy removed, decoration instance shown again –
    /// at once if the node is quiet, otherwise (another player may still be hitting it) after
    /// <see cref="ReleaseAfter"/> seconds without strikes.
    /// </summary>
    public void End(ResourceNode node)
    {
        if (node == null) return;
        var p = Find(node.Id);
        if (p == null || p.State != State.Working) return; // falling / crumbling proxies finish by themselves
        p.Held = false;
        if (p.Time >= QuietAfter) Finish(p);
    }

    /// <summary>
    /// Text rising from a world position (e.g. "+2 Holz"). <paramref name="y"/> is the world height.
    /// The text rises ~1.2 m in the billboard plane over 1.4 s and fades; texts spawned close
    /// together are stacked so they never overlap.
    /// </summary>
    public void FloatingText(double worldX, double worldZ, float y, string text, Color color)
    {
        if (string.IsNullOrEmpty(text)) return;
        SyncOrigin();

        // Stack position in the billboard plane: rise + stack offset. All texts rise at the same
        // speed, so a free slot found now stays free.
        float stack = 0f;
        for (int guard = 0; guard < 32; guard++)
        {
            bool moved = false;
            foreach (var t in _texts)
            {
                double dx = t.X - worldX, dz = t.Z - worldZ;
                if (dx * dx + dz * dz > 2.5 * 2.5 || Mathf.Abs(t.Y - y) > 1.5f) continue;
                float other = t.Stack + Rise(t.Age);
                if (Mathf.Abs(other - stack) < TextLine - 1e-4f)
                {
                    stack = other + TextLine;
                    moved = true;
                }
            }
            if (!moved) break;
        }

        var label = new Label3D
        {
            Name = "FloatingText",
            Text = text,
            FontSize = 48,
            PixelSize = TextPixelSize,
            OutlineSize = 12,
            Modulate = color,
            OutlineModulate = new Color(0.06f, 0.05f, 0.04f, 0.85f * color.A),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = true,
            Shaded = false,
            RenderPriority = 10,
            OutlineRenderPriority = 9,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        var entry = new Text { Node = label, X = worldX, Z = worldZ, Y = y, Stack = stack, Color = color };
        _texts.Add(entry);
        AddChild(label);
        UpdateText(entry);
    }

    // ---------------------------------------------------------------- frame

    public override void _Process(double delta)
    {
        using var prof = ModularSandbox.Game.Profiler.Scope("effects"); // 0.15 profiler
        float dt = (float)delta;
        if (_view != null && !ViewAlive)
        {
            // The world was freed while we live on (not our parent): drop everything quietly.
            _view = null;
            ClearAll();
            return;
        }
        SyncOrigin();

        for (int i = _proxies.Count - 1; i >= 0; i--)
        {
            var p = _proxies[i];
            if (!GodotObject.IsInstanceValid(p.Mesh))
            {
                _proxies.RemoveAt(i);
                continue;
            }
            if (!Step(p, dt)) Finish(p);
            else Place(p);
        }

        for (int i = _bursts.Count - 1; i >= 0; i--)
        {
            var b = _bursts[i];
            b.Age += dt;
            if (b.Age >= b.Life || !GodotObject.IsInstanceValid(b.Node))
            {
                if (GodotObject.IsInstanceValid(b.Node)) b.Node.QueueFree();
                _bursts.RemoveAt(i);
                continue;
            }
            b.Node.Position = Local(b.X, b.Y, b.Z);
        }

        for (int i = _texts.Count - 1; i >= 0; i--)
        {
            var t = _texts[i];
            t.Age += dt;
            if (t.Age >= TextLife || !GodotObject.IsInstanceValid(t.Node))
            {
                if (GodotObject.IsInstanceValid(t.Node)) t.Node.QueueFree();
                _texts.RemoveAt(i);
                continue;
            }
            UpdateText(t);
        }
    }

    public override void _ExitTree()
    {
        // Leaving with the world (or alone): the child nodes go with us; do not touch the terrain,
        // it may be on its way out as well.
        _proxies.Clear();
        _bursts.Clear();
        _texts.Clear();
    }

    /// <summary>Advances a proxy; false when its effect is over.</summary>
    bool Step(Proxy p, float dt)
    {
        p.Time += dt;
        switch (p.State)
        {
            case State.Working:
                if (!p.IsTree) p.Size = Mathf.Lerp(p.Size, p.TargetSize, 1f - Mathf.Exp(-dt * 7f));
                return p.Held || p.Time < ReleaseAfter;

            case State.Crumbling:
            {
                float u = Mathf.Clamp(p.Time / CrumbleTime, 0f, 1f);
                p.Size = p.CrumbleFrom * (1f - u * u);
                return u < 1f;
            }

            case State.Falling:
            {
                float after = p.Time - FallDuration;
                if (after >= 0f && !p.Impacted)
                {
                    p.Impacted = true;
                    SpawnImpact(p);
                }
                float fade = Mathf.Clamp((after - SettleTime) / FadeTime, 0f, 1f);
                if (fade > 0f) SetFade(p, fade);
                return after < SettleTime + FadeTime;
            }
        }
        return false;
    }

    /// <summary>Puts the proxy mesh at its render position, with shake, fall, shrink or jitter applied.</summary>
    void Place(Proxy p)
    {
        var ground = Local(p.X, p.Ground, p.Z);
        if (p.IsTree)
        {
            var t = TileBuilder.TreeTransform(p.Node.Tree, ground);
            float angle = p.State == State.Falling ? FallAngle(p) : ShakeTilt(p);
            if (Mathf.Abs(angle) > 1e-5f)
            {
                var pivot = ground + new Vector3(0f, 0.1f, 0f);
                var axis = Vector3.Up.Cross(p.Away).Normalized();
                var rot = new Transform3D(new Basis(axis, angle), Vector3.Zero);
                t = new Transform3D(Basis.Identity, pivot) * rot * new Transform3D(Basis.Identity, -pivot) * t;
            }
            p.Mesh.Transform = t;
        }
        else
        {
            float size = Mathf.Max(p.Size, 0.001f);
            var t = TileBuilder.RockTransform(p.Node.Rock, ground, size);
            // Jitter: a push away from the hitter plus a fast decaying rattle.
            float scale = p.Node.Rock.Scale * size;
            float k = p.State == State.Crumbling ? 1.6f : Mathf.Exp(-p.Time * 14f);
            float push = p.State == State.Crumbling ? 0f : 0.035f * scale * Mathf.Exp(-p.Time * 18f) * Mathf.Min(p.Time * 60f, 1f);
            float tt = p.Time + p.Seed;
            var rattle = new Vector3(Mathf.Sin(tt * 61f), 0.5f * Mathf.Sin(tt * 47f + 1.3f), Mathf.Sin(tt * 73f + 2.1f)) * (0.025f * scale * k);
            t.Origin += p.Away * push + rattle;
            if (p.Time < 0.5f || p.State == State.Crumbling)
            {
                var wobble = new Basis(new Vector3(Mathf.Sin(tt * 53f), 0f, Mathf.Cos(tt * 59f)).Normalized(), 0.05f * k);
                t.Basis = wobble * t.Basis;
            }
            p.Mesh.Transform = t;
        }
    }

    // ---------------------------------------------------------------- proxies

    /// <summary>The stand-in mesh of a node while it is worked on (or falling/crumbling), else null.</summary>
    public MeshInstance3D ProxyOf(ResourceId id)
    {
        var p = Find(id);
        return p != null && GodotObject.IsInstanceValid(p.Mesh) ? p.Mesh : null;
    }

    Proxy Find(ResourceId id)
    {
        foreach (var p in _proxies)
            if (p.Id == id) return p;
        return null;
    }

    Proxy Create(ResourceNode node, float unitsLeftRatio)
    {
        bool tree = node.IsTree;
        int kind = tree ? (node.Tree.Conifer ? TileBuilder.ConiferKind : TileBuilder.BroadleafKind) : TileBuilder.RockKind;
        var mesh = Decorations.Get(kind);
        // Same colour as the MultiMesh instance: there the instance colour multiplies the
        // (linear) albedo through COLOR; here it is baked into the albedo colour.
        Color tint = tree ? node.Tree.Tint : TileBuilder.RockColor(node.Rock);
        var mi = new MeshInstance3D { Name = "Proxy_" + node.Id, Mesh = mesh };
        int surfaces = mesh.GetSurfaceCount();
        var materials = new Material[surfaces];
        for (int i = 0; i < surfaces; i++)
        {
            var source = mesh.SurfaceGetMaterial(i);
            Material material;
            if (Decorations.IsCrown(source))
            {
                // Tree crown (canopy shader): the tint is a shader parameter, and the copy keeps
                // fading where it hides the player character.
                material = Decorations.CrownCopy(source, tint);
            }
            else
            {
                var mat = source is StandardMaterial3D src ? (StandardMaterial3D)src.Duplicate() : new StandardMaterial3D();
                var lin = mat.AlbedoColor.SrgbToLinear();
                mat.AlbedoColor = new Color(lin.R * tint.R, lin.G * tint.G, lin.B * tint.B).LinearToSrgb() with { A = 1f };
                mat.VertexColorUseAsAlbedo = false;
                material = mat;
            }
            mi.SetSurfaceOverrideMaterial(i, material);
            materials[i] = material;
        }

        // Position from the decoration spot itself, so the proxy covers the instance exactly.
        double x = node.X, z = node.Z;
        float groundY = node.Ground;
        if (tree && node.Tree.Scale > 0f) (x, z, groundY) = (node.Tree.X, node.Tree.Z, node.Tree.Ground);
        else if (!tree && node.Rock.Scale > 0f) (x, z, groundY) = (node.Rock.X, node.Rock.Z, node.Rock.Ground);

        var aabb = mesh.GetAabb();
        var p = new Proxy
        {
            Id = node.Id,
            Node = node,
            IsTree = tree,
            X = x,
            Z = z,
            Ground = groundY,
            Mesh = mi,
            Materials = materials,
            State = State.Working,
            Time = 10f,
            Height = tree ? aabb.End.Y * node.Tree.Scale * node.Tree.Stretch : aabb.End.Y * node.Rock.Scale,
            Radius = tree ? Mathf.Max(aabb.End.X, aabb.End.Z) * node.Tree.Scale : node.Rock.Scale,
            Seed = (float)((uint)node.Id.GetHashCode() % 1000u) * 0.37f,
        };
        if (!tree)
        {
            float size = unitsLeftRatio >= 0f ? RockSize(unitsLeftRatio) : _rockSizes.TryGetValue(node.Id, out var known) ? known : 1f;
            p.Size = p.TargetSize = size;
        }
        _proxies.Add(p);
        Place(p);
        AddChild(mi);
        SetHidden(node.Id, true);
        return p;
    }

    void Finish(Proxy p)
    {
        _proxies.Remove(p);
        if (GodotObject.IsInstanceValid(p.Mesh)) p.Mesh.QueueFree();
        if (Find(p.Id) == null) SetHidden(p.Id, false);
    }

    void StartCrumble(Proxy p)
    {
        p.State = State.Crumbling;
        p.Time = 0f;
        p.CrumbleFrom = Mathf.Max(p.Size, 0.05f);
        _rockSizes.Remove(p.Id);
        float s = p.Node.Rock.Scale * p.Size;
        SpawnCrumble(p.X, p.Z, p.Ground + 0.2f * s, s);
    }

    void SetHidden(ResourceId id, bool hidden)
    {
        if (!ViewAlive) return;
        var terrain = _view.Terrain;
        if (terrain != null && GodotObject.IsInstanceValid(terrain)) terrain.SetProxyHidden(id, hidden);
    }

    void ClearAll()
    {
        foreach (var p in _proxies)
            if (GodotObject.IsInstanceValid(p.Mesh)) p.Mesh.QueueFree();
        foreach (var b in _bursts)
            if (GodotObject.IsInstanceValid(b.Node)) b.Node.QueueFree();
        foreach (var t in _texts)
            if (GodotObject.IsInstanceValid(t.Node)) t.Node.QueueFree();
        _proxies.Clear();
        _bursts.Clear();
        _texts.Clear();
    }

    // ---------------------------------------------------------------- motion

    static Vector3 AwayFrom(Proxy p, double fromX, double fromZ)
    {
        var d = new Vector3((float)(p.X - fromX), 0f, (float)(p.Z - fromZ));
        return d.LengthSquared() > 1e-6f ? d.Normalized() : p.Away;
    }

    /// <summary>Damped tilt (radians) away from the hitter after a strike; the first swing goes away.</summary>
    static float ShakeTilt(Proxy p)
    {
        if (!p.IsTree || p.Time > 2f) return 0f;
        float t = p.Time;
        return p.ShakeAmp * Mathf.Exp(-t * 5.5f) * Mathf.Sin(t * Mathf.Tau * 2.6f);
    }

    /// <summary>Tilt of a falling tree: hesitates, accelerates to the ground, then a small bounce.</summary>
    static float FallAngle(Proxy p)
    {
        float t = p.Time;
        if (t < FallDuration)
        {
            float u = t / FallDuration;
            return p.FallFrom + (p.FallTo - p.FallFrom) * Mathf.Pow(u, 2.3f);
        }
        float a = t - FallDuration;
        float bounce = 0.075f * Mathf.Exp(-a * 7f) * Mathf.Abs(Mathf.Sin(a * Mathf.Pi / 0.24f));
        return p.FallTo - bounce;
    }

    /// <summary>
    /// How far the tree tips over: ~85° on flat ground, less uphill, more when the ground falls
    /// away, so the trunk comes to rest on the terrain along the fall line.
    /// </summary>
    float FallTarget(Proxy p)
    {
        const float flat = 1.48f; // ~85°
        if (!ViewAlive || _view.Generator == null) return flat;
        var gen = _view.Generator;
        float d = Mathf.Max(p.Height * 0.7f, 1.5f);
        float baseY = p.Ground + 0.1f;
        for (float a = 0.9f; a <= 1.75f; a += 0.02f)
        {
            double sx = p.X + p.Away.X * d * Mathf.Sin(a), sz = p.Z + p.Away.Z * d * Mathf.Sin(a);
            float g = Mathf.Max(gen.Height(sx, sz), -0.2f);
            if (baseY + d * Mathf.Cos(a) < g + 0.45f) return Mathf.Max(a - 0.02f, 0.9f);
        }
        return 1.75f;
    }

    void SetFade(Proxy p, float fade)
    {
        if (!p.Fading)
        {
            p.Fading = true;
            foreach (var m in p.Materials)
                if (m is StandardMaterial3D s) s.Transparency = BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass;
        }
        float alpha = 1f - fade;
        foreach (var m in p.Materials)
        {
            if (m is StandardMaterial3D s) s.AlbedoColor = s.AlbedoColor with { A = alpha };
            else Decorations.SetCrownOpacity(m, alpha); // crown: dithered, like the canopy fade
        }
        if (alpha < 0.45f) p.Mesh.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
    }

    // ---------------------------------------------------------------- particles

    void SpawnChips(double x, double z, float y, Vector3 toHitter, bool wood, int amount)
    {
        EnsureResources();
        var colors = wood
            ? Ramp(new Color(0.86f, 0.7f, 0.47f), new Color(0.66f, 0.48f, 0.3f))
            : Ramp(new Color(0.7f, 0.69f, 0.66f), new Color(0.5f, 0.49f, 0.47f));
        var dir = (toHitter * (wood ? 0.75f : 0.55f) + Vector3.Up * (wood ? 0.65f : 0.85f)).Normalized();
        var particles = new CpuParticles3D
        {
            Name = wood ? "WoodChips" : "StoneChips",
            Mesh = wood ? _woodChip : _stoneChip,
            Amount = amount,
            Lifetime = 0.8f,
            OneShot = true,
            Explosiveness = 0.95f,
            Randomness = 0.3f,
            LocalCoords = true,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere,
            EmissionSphereRadius = 0.08f,
            Direction = dir,
            Spread = wood ? 40f : 50f,
            Gravity = new Vector3(0f, -9.8f, 0f),
            InitialVelocityMin = 2.0f,
            InitialVelocityMax = 3.8f,
            DampingMin = 0.3f,
            DampingMax = 1.2f,
            AngularVelocityMin = -720f,
            AngularVelocityMax = 720f,
            AngleMin = 0f,
            AngleMax = 360f,
            ParticleFlagAlignY = true,
            ParticleFlagRotateY = true,
            ScaleAmountMin = 0.6f,
            ScaleAmountMax = 1.25f,
            ScaleAmountCurve = _shrinkCurve,
            ColorInitialRamp = colors,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddBurst(particles, x, y, z, 1.0f);
    }

    void SpawnLeaves(Proxy p, int amount)
    {
        EnsureResources();
        bool conifer = p.Node.Tree.Conifer;
        float s = p.Node.Tree.Scale;
        var baseCol = conifer ? new Color(0.2f, 0.38f, 0.21f) : new Color(0.38f, 0.56f, 0.24f);
        var particles = new CpuParticles3D
        {
            Name = "Leaves",
            Mesh = _leaf,
            Amount = amount,
            Lifetime = 1.8f,
            OneShot = true,
            Explosiveness = 0.85f,
            LocalCoords = true,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Ring,
            EmissionRingAxis = Vector3.Up,
            EmissionRingRadius = (conifer ? 1.9f : 2.0f) * s,
            EmissionRingInnerRadius = (conifer ? 1.2f : 1.4f) * s,
            EmissionRingHeight = 0.6f,
            Direction = Vector3.Up,
            Spread = 70f,
            Gravity = new Vector3(0f, -1.6f, 0f),
            InitialVelocityMin = 0.2f,
            InitialVelocityMax = 0.7f,
            DampingMin = 0.5f,
            DampingMax = 1.0f,
            AngularVelocityMin = -260f,
            AngularVelocityMax = 260f,
            AngleMax = 360f,
            ParticleFlagRotateY = true,
            ScaleAmountMin = conifer ? 0.6f : 0.8f,
            ScaleAmountMax = conifer ? 0.9f : 1.2f,
            ScaleAmountCurve = _shrinkCurve,
            ColorInitialRamp = Ramp(baseCol * 1.15f, baseCol * 0.85f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        float y = p.Ground + (conifer ? 2.2f : 3.1f) * s * p.Node.Tree.Stretch;
        AddBurst(particles, p.X, y, p.Z, 2.0f);
    }

    /// <summary>Dust along the fall line and leaves where the crown hits the ground.</summary>
    void SpawnImpact(Proxy p)
    {
        EnsureResources();
        float sinA = Mathf.Sin(p.FallTo);
        foreach (float f in new[] { 0.25f, 0.5f, 0.75f, 0.95f })
        {
            float d = p.Height * f * sinA;
            double x = p.X + p.Away.X * d, z = p.Z + p.Away.Z * d;
            float g = ViewAlive && _view.Generator != null ? Mathf.Max(_view.Generator.Height(x, z), 0f) : p.Ground;
            SpawnDust(x, z, g + 0.2f, 0.7f + f, f < 0.4f ? 6 : 9, new Color(0.64f, 0.57f, 0.46f));
        }
        float dc = p.Height * 0.7f * sinA;
        double cx = p.X + p.Away.X * dc, cz = p.Z + p.Away.Z * dc;
        float gc = ViewAlive && _view.Generator != null ? Mathf.Max(_view.Generator.Height(cx, cz), 0f) : p.Ground;
        bool conifer = p.Node.Tree.Conifer;
        var leafCol = conifer ? new Color(0.2f, 0.38f, 0.21f) : new Color(0.38f, 0.56f, 0.24f);
        var leaves = new CpuParticles3D
        {
            Name = "ImpactLeaves",
            Mesh = _leaf,
            Amount = 16,
            Lifetime = 1.4f,
            OneShot = true,
            Explosiveness = 0.9f,
            LocalCoords = true,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere,
            EmissionSphereRadius = 1.6f * p.Node.Tree.Scale,
            Direction = Vector3.Up,
            Spread = 60f,
            Gravity = new Vector3(0f, -3f, 0f),
            InitialVelocityMin = 1.2f,
            InitialVelocityMax = 2.8f,
            DampingMin = 0.8f,
            DampingMax = 1.6f,
            AngularVelocityMin = -400f,
            AngularVelocityMax = 400f,
            AngleMax = 360f,
            ParticleFlagRotateY = true,
            ScaleAmountMin = 0.7f,
            ScaleAmountMax = 1.2f,
            ScaleAmountCurve = _shrinkCurve,
            ColorInitialRamp = Ramp(leafCol * 1.15f, leafCol * 0.85f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddBurst(leaves, cx, gc + 0.8f, cz, 1.6f);
        SpawnChips(p.X + p.Away.X * 0.3f, p.Z + p.Away.Z * 0.3f, p.Ground + 0.3f, -p.Away, wood: true, 8);
    }

    void SpawnCrumble(double x, double z, float y, float scale)
    {
        EnsureResources();
        float k = Mathf.Clamp(scale, 0.5f, 2f);
        var particles = new CpuParticles3D
        {
            Name = "Crumble",
            Mesh = _bigStoneChip,
            Amount = 18,
            Lifetime = 0.9f,
            OneShot = true,
            Explosiveness = 0.9f,
            Randomness = 0.3f,
            LocalCoords = true,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere,
            EmissionSphereRadius = 0.45f * scale,
            Direction = Vector3.Up,
            Spread = 75f,
            Gravity = new Vector3(0f, -9.8f, 0f),
            InitialVelocityMin = 1.4f,
            InitialVelocityMax = 3.4f,
            DampingMin = 0.3f,
            DampingMax = 1.0f,
            AngularVelocityMin = -540f,
            AngularVelocityMax = 540f,
            AngleMax = 360f,
            ParticleFlagAlignY = true,
            ParticleFlagRotateY = true,
            ScaleAmountMin = 0.6f * k,
            ScaleAmountMax = 1.3f * k,
            ScaleAmountCurve = _shrinkCurve,
            ColorInitialRamp = Ramp(new Color(0.7f, 0.69f, 0.66f), new Color(0.48f, 0.47f, 0.45f)),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddBurst(particles, x, y, z, 1.1f);
        SpawnDust(x, z, y, 0.6f * k, 10, new Color(0.62f, 0.6f, 0.56f));
    }

    void SpawnDust(double x, double z, float y, float radius, int amount, Color color)
    {
        var particles = new CpuParticles3D
        {
            Name = "Dust",
            Mesh = _dust,
            Amount = amount,
            Lifetime = 1.3f,
            OneShot = true,
            Explosiveness = 0.9f,
            LocalCoords = true,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere,
            EmissionSphereRadius = radius,
            Direction = Vector3.Up,
            Spread = 85f,
            Gravity = new Vector3(0f, 0.25f, 0f),
            InitialVelocityMin = 0.5f,
            InitialVelocityMax = 1.6f,
            DampingMin = 1.2f,
            DampingMax = 2.2f,
            ScaleAmountMin = 0.7f * Mathf.Max(radius, 0.6f),
            ScaleAmountMax = 1.3f * Mathf.Max(radius, 0.6f),
            ScaleAmountCurve = _dustCurve,
            Color = color,
            ColorRamp = FadeRamp(),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddBurst(particles, x, y, z, 1.5f);
    }

    void AddBurst(CpuParticles3D particles, double x, float y, double z, float life)
    {
        particles.Emitting = true;
        var fx = new Fx { Node = particles, X = x, Z = z, Y = y, Life = life };
        particles.Position = Local(x, y, z);
        _bursts.Add(fx);
        AddChild(particles);
    }

    static Gradient Ramp(Color a, Color b) => new()
    {
        Offsets = new[] { 0f, 1f },
        Colors = new[] { a, b },
    };

    static Gradient FadeRamp() => new()
    {
        Offsets = new[] { 0f, 0.15f, 1f },
        Colors = new[] { new Color(1f, 1f, 1f, 0f), new Color(1f, 1f, 1f, 0.42f), new Color(1f, 1f, 1f, 0f) },
    };

    static void EnsureResources()
    {
        if (_chipMat != null) return;
        _chipMat = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            VertexColorIsSrgb = true,
            Roughness = 0.9f,
        };
        _dustMat = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            VertexColorIsSrgb = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            Roughness = 1f,
            DisableReceiveShadows = true,
        };
        _woodChip = new BoxMesh { Size = new Vector3(0.12f, 0.04f, 0.065f), Material = _chipMat };
        _stoneChip = new BoxMesh { Size = new Vector3(0.1f, 0.075f, 0.07f), Material = _chipMat };
        _bigStoneChip = new BoxMesh { Size = new Vector3(0.16f, 0.12f, 0.11f), Material = _chipMat };
        _leaf = new BoxMesh { Size = new Vector3(0.17f, 0.014f, 0.11f), Material = _chipMat };
        _dust = new SphereMesh { Radius = 0.32f, Height = 0.5f, RadialSegments = 8, Rings = 4, Material = _dustMat };

        _shrinkCurve = new Curve();
        _shrinkCurve.AddPoint(new Vector2(0f, 1f));
        _shrinkCurve.AddPoint(new Vector2(0.7f, 1f));
        _shrinkCurve.AddPoint(new Vector2(1f, 0f));
        _dustCurve = new Curve();
        _dustCurve.AddPoint(new Vector2(0f, 0.45f));
        _dustCurve.AddPoint(new Vector2(1f, 1f));
    }

    // ---------------------------------------------------------------- floating text

    static float Rise(float age) => TextRise * Mathf.Clamp(age / TextLife, 0f, 1f);

    void UpdateText(Text t)
    {
        // Rise and stacking happen in the billboard plane (screen-aligned), so stacked texts stay
        // apart at every camera pitch. Offsets are in label pixels, so the whole text block scales
        // uniformly with the node (pop-in and the readability scale keep the stacking intact).
        float pop = Mathf.Clamp(t.Age / 0.12f, 0f, 1f);
        float scale = (0.7f + 0.3f * (1f - (1f - pop) * (1f - pop))) * ReadableScale(t);
        float alpha = 1f - Mathf.Clamp((t.Age / TextLife - 0.55f) / 0.45f, 0f, 1f);
        t.Node.Position = Local(t.X, t.Y, t.Z);
        t.Node.Offset = new Vector2(0f, (t.Stack + Rise(t.Age)) / TextPixelSize);
        t.Node.Scale = new Vector3(scale, scale, scale);
        t.Node.Modulate = t.Color with { A = t.Color.A * alpha };
        t.Node.OutlineModulate = new Color(0.06f, 0.05f, 0.04f, 0.85f * t.Color.A * alpha);
    }

    /// <summary>
    /// 1 near the camera (48 px font × 0.004 m = 0.19 m glyphs); further away the text grows so
    /// its font size stays about <see cref="TextMinScreenPx"/> screen pixels (e.g. ×3.4 at 24 m).
    /// </summary>
    float ReadableScale(Text t)
    {
        float fallback = t.Scale > 0f ? t.Scale : 1f;
        if (!IsInsideTree()) return fallback;
        var vp = GetViewport();
        var cam = vp?.GetCamera3D();
        if (cam == null) return fallback;
        float viewHeight;
        if (cam.Projection == Camera3D.ProjectionType.Orthogonal) viewHeight = cam.Size;
        else
        {
            var to = (GlobalTransform * Local(t.X, t.Y, t.Z)) - cam.GlobalPosition;
            float depth = Mathf.Max(to.Dot(-cam.GlobalBasis.Z), 0.1f);
            viewHeight = 2f * depth * Mathf.Tan(Mathf.DegToRad(cam.Fov) * 0.5f);
        }
        float px = vp.GetVisibleRect().Size.Y;
        if (px <= 0f) return fallback;
        float target = TextMinScreenPx * viewHeight / (48f * TextPixelSize * px);
        // Smooth, so zooming does not make the text jump.
        t.Scale = t.Scale <= 0f ? Mathf.Max(1f, target) : Mathf.Lerp(t.Scale, Mathf.Max(1f, target), 0.25f);
        return t.Scale;
    }

    // ---------------------------------------------------------------- coordinates

    bool ViewAlive => _view != null && GodotObject.IsInstanceValid(_view) && !_view.IsQueuedForDeletion();

    void SyncOrigin()
    {
        if (!ViewAlive) return;
        _originX = _view.OriginX;
        _originZ = _view.OriginZ;
    }

    /// <summary>Render position (relative to the WorldView) of a world position.</summary>
    Vector3 Local(double x, float y, double z) => new((float)(x - _originX), y, (float)(z - _originZ));
}
