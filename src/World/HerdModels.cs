using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.14 animal husbandry (rules in src/Game/Herds.cs): models of the pasture (8×8 meadow with a wooden fence,
// a gate at the front and a trough) and the chicken coop (3×3: a henhouse on short stilts with a fenced run in
// front), plus the animals. The animals are drawn by a HerdView inside the model: the count and the grass come
// from the building (Building.Food.Herd, synced), where each animal is comes from HerdRules.AnimalPose with the
// game time, so every client sees the same herd without any per-animal traffic. Sheep walk and graze (head
// down), hens walk and peck. Now and then one of them bleats or clucks (quiet, positional, rate-limited).
// Same conventions as BuildingModels: origin at the footprint centre on the ground, front towards −Z.
// Hooked into BuildingModels.Create; FoodModels.Refresh passes every change of the building on.
public static class HerdModels
{
    public const string ViewName = "Herd";

    static StandardMaterial3D _wood, _woodDark, _woodLight, _thatch, _wool, _face, _hoof, _hen, _henBrown, _comb, _beak, _straw, _wire;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough };

    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.55f, 0.37f, 0.21f));
    static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.33f, 0.21f, 0.12f));
    static StandardMaterial3D WoodLight => Mat(ref _woodLight, new Color(0.72f, 0.55f, 0.34f));
    static StandardMaterial3D Thatch => Mat(ref _thatch, new Color(0.74f, 0.60f, 0.30f), 1f);
    internal static StandardMaterial3D Wool => Mat(ref _wool, new Color(0.93f, 0.91f, 0.85f), 1f);
    internal static StandardMaterial3D Face => Mat(ref _face, new Color(0.17f, 0.14f, 0.12f));
    internal static StandardMaterial3D Hoof => Mat(ref _hoof, new Color(0.12f, 0.10f, 0.09f));
    internal static StandardMaterial3D Hen => Mat(ref _hen, new Color(0.95f, 0.93f, 0.88f));
    internal static StandardMaterial3D HenBrown => Mat(ref _henBrown, new Color(0.62f, 0.36f, 0.18f));
    internal static StandardMaterial3D Comb => Mat(ref _comb, new Color(0.85f, 0.15f, 0.12f));
    internal static StandardMaterial3D Beak => Mat(ref _beak, new Color(0.93f, 0.68f, 0.18f));
    static StandardMaterial3D Straw => Mat(ref _straw, new Color(0.86f, 0.74f, 0.42f), 1f);
    static StandardMaterial3D Wire => Mat(ref _wire, new Color(0.62f, 0.62f, 0.60f), 0.5f);

    /// <summary>Model of a herd building id, or null.</summary>
    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        HerdRules.Pasture or "pasture" => Pasture(),
        HerdRules.Coop or "coop" => Coop(),
        _ => null,
    };

    /// <summary>Passes the state of the building to its herd (count, grass, building id).</summary>
    public static void Refresh(Node3D model, Building b)
    {
        if (model?.GetNodeOrNull<HerdView>(ViewName) is { } view) view.Show(b);
    }

    /// <summary>The herd view of a building node (tests), or null.</summary>
    public static HerdView ViewOf(Node3D buildingNode) => buildingNode?.GetNodeOrNull<Node3D>("Model")?.GetNodeOrNull<HerdView>(ViewName);

    // ---------------------------------------------------------------- helpers

    internal static MeshInstance3D Box(Node3D parent, Vector3 size, Material mat, Vector3 pos, Vector3? rotDeg = null)
    {
        var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        return mi;
    }

    internal static MeshInstance3D Cyl(Node3D parent, float r, float height, Material mat, Vector3 pos, int sides = 6)
    {
        var mi = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = r, BottomRadius = r, Height = height, RadialSegments = sides, Rings = 1 },
            MaterialOverride = mat,
            Position = pos,
        };
        parent.AddChild(mi);
        return mi;
    }

    internal static MeshInstance3D Ball(Node3D parent, float r, Material mat, Vector3 pos, Vector3? scale = null)
    {
        var mi = new MeshInstance3D { Mesh = new SphereMesh { Radius = r, Height = r * 2, RadialSegments = 10, Rings = 5 }, MaterialOverride = mat, Position = pos };
        if (scale is { } s) mi.Scale = s;
        parent.AddChild(mi);
        return mi;
    }

    /// <summary>A straight fence from a to b (posts about every <paramref name="spacing"/> m, two rails).</summary>
    static void Fence(Node3D root, Vector2 a, Vector2 b, float height, float spacing, Material post, Material rail, float railH = 0.07f)
    {
        float len = a.DistanceTo(b);
        int n = Math.Max(1, (int)Math.Round(len / spacing));
        for (int i = 0; i <= n; i++)
        {
            var p = a.Lerp(b, i / (float)n);
            Box(root, new Vector3(0.12f, height, 0.12f), post, new Vector3(p.X, height / 2, p.Y));
        }
        var mid = (a + b) / 2;
        float yaw = Mathf.RadToDeg(Mathf.Atan2(b.Y - a.Y, b.X - a.X));
        foreach (float y in new[] { height * 0.42f, height * 0.85f })
            Box(root, new Vector3(len, railH, 0.05f), rail, new Vector3(mid.X, y, mid.Y), new Vector3(0, -yaw, 0));
    }

    // ---------------------------------------------------------------- models

    static Node3D Pasture()
    {
        var root = new Node3D();
        var ground = Box(root, new Vector3(7.9f, 0.1f, 7.9f), new StandardMaterial3D { AlbedoColor = HerdView.GrassColor(1f), Roughness = 1f }, new Vector3(0, 0.05f, 0));
        ground.Name = HerdView.GroundName;
        // Fence with a gate in the middle of the front (−Z).
        const float e = 3.85f, h = 0.95f, gate = 0.75f;
        Fence(root, new Vector2(-e, e), new Vector2(e, e), h, 1.3f, WoodDark, Wood);
        Fence(root, new Vector2(-e, -e), new Vector2(-e, e), h, 1.3f, WoodDark, Wood);
        Fence(root, new Vector2(e, -e), new Vector2(e, e), h, 1.3f, WoodDark, Wood);
        Fence(root, new Vector2(-e, -e), new Vector2(-gate, -e), h, 1.3f, WoodDark, Wood);
        Fence(root, new Vector2(gate, -e), new Vector2(e, -e), h, 1.3f, WoodDark, Wood);
        // The gate, swung half open inwards, with a diagonal brace.
        var hinge = new Node3D { Position = new Vector3(-gate, 0, -e), RotationDegrees = new Vector3(0, -35, 0) };
        root.AddChild(hinge);
        foreach (float y in new[] { 0.35f, 0.8f }) Box(hinge, new Vector3(1.4f, 0.08f, 0.05f), WoodLight, new Vector3(0.72f, y, 0));
        Box(hinge, new Vector3(1.5f, 0.07f, 0.05f), WoodLight, new Vector3(0.72f, 0.57f, 0), new Vector3(0, 0, 18));
        Box(hinge, new Vector3(0.08f, 0.6f, 0.06f), WoodLight, new Vector3(1.4f, 0.57f, 0));
        // Trough with grain in the back right corner, a hay pile in the back left.
        var k = HerdRules.Sheep;
        Box(root, new Vector3(1.1f, 0.28f, 0.45f), Wood, new Vector3((float)k.TroughX, 0.24f, (float)k.TroughZ));
        Box(root, new Vector3(0.95f, 0.06f, 0.32f), Straw, new Vector3((float)k.TroughX, 0.37f, (float)k.TroughZ));
        Ball(root, 0.45f, Straw, new Vector3(-3.0f, 0.15f, 3.0f), new Vector3(1.3f, 0.6f, 1.1f));
        root.AddChild(new HerdView(k) { Name = ViewName });
        return root;
    }

    static Node3D Coop()
    {
        var root = new Node3D();
        var k = HerdRules.Chickens;
        // The run: packed earth with a little grass, a wire fence on short posts.
        var ground = Box(root, new Vector3(2.9f, 0.08f, 2.9f), new StandardMaterial3D { AlbedoColor = HerdView.RunColor(1f), Roughness = 1f }, new Vector3(0, 0.04f, 0));
        ground.Name = HerdView.GroundName;
        const float e = 1.42f, h = 0.6f;
        Fence(root, new Vector2(-e, -e), new Vector2(e, -e), h, 0.7f, WoodDark, Wire, 0.03f);
        Fence(root, new Vector2(-e, -e), new Vector2(-e, 0.3f), h, 0.7f, WoodDark, Wire, 0.03f);
        Fence(root, new Vector2(e, -e), new Vector2(e, 0.3f), h, 0.7f, WoodDark, Wire, 0.03f);
        // The henhouse on stilts at the back, with a ramp down into the run.
        var house = new Node3D { Position = new Vector3(0, 0, 0.85f) };
        root.AddChild(house);
        foreach (var (x, z) in new[] { (-1.2f, -0.5f), (1.2f, -0.5f), (-1.2f, 0.5f), (1.2f, 0.5f) })
            Box(house, new Vector3(0.12f, 0.35f, 0.12f), WoodDark, new Vector3(x, 0.175f, z));
        Box(house, new Vector3(2.6f, 0.08f, 1.2f), WoodDark, new Vector3(0, 0.39f, 0));
        Box(house, new Vector3(2.5f, 0.75f, 1.1f), Wood, new Vector3(0, 0.8f, 0));
        foreach (float y in new[] { 0.55f, 0.8f, 1.05f }) Box(house, new Vector3(2.52f, 0.03f, 1.12f), WoodDark, new Vector3(0, y, 0));
        Box(house, new Vector3(0.32f, 0.38f, 0.04f), Face, new Vector3(-0.6f, 0.62f, -0.56f)); // the hens' door
        Box(house, new Vector3(0.3f, 0.04f, 0.75f), WoodLight, new Vector3(-0.6f, 0.26f, -0.88f), new Vector3(-26, 0, 0)); // ramp
        // Thatched gable roof (ridge along X).
        house.AddChild(new MeshInstance3D
        {
            Mesh = new PrismMesh { Size = new Vector3(1.55f, 0.6f, 2.9f) },
            MaterialOverride = Thatch,
            Position = new Vector3(0, 1.47f, 0),
            RotationDegrees = new Vector3(0, 90, 0),
        });
        // Feed trough in the run.
        Box(root, new Vector3(0.5f, 0.12f, 0.22f), Wood, new Vector3((float)k.TroughX, 0.1f, (float)k.TroughZ));
        Box(root, new Vector3(0.42f, 0.03f, 0.15f), Straw, new Vector3((float)k.TroughX, 0.17f, (float)k.TroughZ));
        root.AddChild(new HerdView(k) { Name = ViewName });
        return root;
    }
}

/// <summary>
/// Draws the animals of one herd building (see HerdModels): one small node per animal, moved every frame to
/// HerdRules.AnimalPose at the game time, with a simple walk / graze animation and the ground's colour following
/// the grass. Plays a quiet bleat or cluck now and then.
/// </summary>
public partial class HerdView : Node3D
{
    public const string GroundName = "Ground";

    readonly HerdKind _kind;
    readonly List<Animal> _animals = new();
    long _buildingId;
    int _count;
    double _grass = 1;
    WorldView _world;
    double _nextSound = -1;
    readonly Random _rng = new();

    sealed class Animal
    {
        public Node3D Root, Head;
        public Node3D[] Legs;
        public float Phase;
    }

    public HerdView(HerdKind kind)
    {
        _kind = kind;
    }

    public HerdView() { }

    /// <summary>Animals drawn (tests).</summary>
    public int AnimalCount => _animals.Count;
    /// <summary>Animals walking right now (tests).</summary>
    public int Walking { get; private set; }
    /// <summary>Animal sounds played by this herd (tests).</summary>
    public int Sounds { get; private set; }

    public static Color GrassColor(float share) => new Color(0.62f, 0.56f, 0.30f).Lerp(new Color(0.33f, 0.56f, 0.22f), Mathf.Clamp(share, 0f, 1f));
    public static Color RunColor(float share) => new Color(0.48f, 0.38f, 0.26f).Lerp(new Color(0.42f, 0.50f, 0.26f), Mathf.Clamp(share, 0f, 1f));

    /// <summary>The building changed: animal count and grass.</summary>
    public void Show(Building b)
    {
        if (_kind == null || b == null) return;
        _buildingId = b.Id;
        var h = b.Food?.Herd;
        _count = b.Construction != null ? 0 : h?.Count ?? _kind.Start;
        _grass = h == null ? 1 : Math.Clamp(h.Grass / _kind.GrassMax, 0, 1);
        var ground = GetParent()?.GetNodeOrNull<MeshInstance3D>(GroundName);
        if (ground?.MaterialOverride is StandardMaterial3D m)
            m.AlbedoColor = _kind.WalkIn ? GrassColor((float)_grass) : RunColor((float)_grass);
        while (_animals.Count < _count) _animals.Add(_kind.WalkIn ? Sheep(_animals.Count) : Hen(_animals.Count));
        while (_animals.Count > _count)
        {
            _animals[^1].Root.QueueFree();
            _animals.RemoveAt(_animals.Count - 1);
        }
        Place(0);
    }

    double Now()
    {
        if (_world == null || !IsInstanceValid(_world))
        {
            _world = null;
            for (Node n = GetParent(); n != null && _world == null; n = n.GetParent()) _world = n as WorldView;
        }
        return _world?.Session?.Changes != null ? _world.Session.Changes.Now : Time.GetTicksMsec() / 1000.0;
    }

    public override void _Process(double delta)
    {
        using var prof = ModularSandbox.Game.Profiler.Scope("herds"); // 0.15 profiler
        if (_kind == null || _animals.Count == 0 || !IsVisibleInTree()) return;
        Place((float)delta);
        PlaySounds();
    }

    void Place(float dt)
    {
        if (_kind == null) return;
        double now = Now();
        int walking = 0;
        for (int i = 0; i < _animals.Count; i++)
        {
            var a = _animals[i];
            var (x, z, facing, moving) = HerdRules.AnimalPose(_kind, _buildingId, i, now);
            float y = _kind.WalkIn ? 0.1f : 0.08f;
            a.Root.Position = new Vector3((float)x, y, (float)z);
            a.Root.Rotation = new Vector3(0, (float)facing, 0);
            if (moving) walking++;
            Animate(a, moving, dt, i);
        }
        Walking = walking;
    }

    void Animate(Animal a, bool moving, float dt, int i)
    {
        bool sheep = _kind.WalkIn;
        a.Phase += dt * (moving ? (sheep ? 7f : 14f) : (sheep ? 1.2f : 6f));
        float s = Mathf.Sin(a.Phase);
        if (moving)
        {
            for (int l = 0; l < a.Legs.Length; l++)
                a.Legs[l].Rotation = new Vector3(s * ((l % 2 == 0) == (l < 2) ? 0.5f : -0.5f), 0, 0);
            a.Head.Rotation = new Vector3(sheep ? 0.1f : 0.15f * s, 0, 0);
            a.Root.Position += new Vector3(0, Mathf.Abs(s) * (sheep ? 0.03f : 0.02f), 0);
        }
        else
        {
            foreach (var leg in a.Legs) leg.Rotation = Vector3.Zero;
            // Sheep graze with the head down (slow nodding), hens peck now and then.
            float graze = sheep ? 0.85f + 0.12f * s : (Mathf.Sin(a.Phase * 0.5f + i) > 0.3f ? 0.9f * Mathf.Abs(Mathf.Sin(a.Phase * 2.4f)) : 0f);
            a.Head.Rotation = new Vector3(-graze, 0, 0); // positive X would lift the head
        }
    }

    void PlaySounds()
    {
        double t = Time.GetTicksMsec() / 1000.0;
        bool sheep = _kind.WalkIn;
        if (_nextSound < 0) _nextSound = t + _rng.NextDouble() * 6;
        if (t < _nextSound) return;
        _nextSound = t + (sheep ? 7 + _rng.NextDouble() * 9 : 4 + _rng.NextDouble() * 6) * Math.Max(1, 4.0 / Math.Max(1, _animals.Count));
        var a = _animals[_rng.Next(_animals.Count)];
        if (WorkSounds.TryPlay(sheep ? Sfx.SheepBleat : Sfx.ChickenCluck, 0x5300_0000_0000L ^ _buildingId, a.Root.GlobalPosition, sheep ? -12f : -15f))
            Sounds++;
    }

    // ---------------------------------------------------------------- animal models (front towards −Z)

    Animal Sheep(int index)
    {
        var root = new Node3D { Name = $"Sheep{index}" };
        AddChild(root);
        float size = 0.9f + 0.2f * (float)((index * 0.618) % 1.0);
        root.Scale = new Vector3(size, size, size);
        var legs = new Node3D[4];
        int n = 0;
        foreach (var (x, z) in new[] { (-0.13f, -0.2f), (0.13f, -0.2f), (-0.13f, 0.22f), (0.13f, 0.22f) })
        {
            var pivot = new Node3D { Position = new Vector3(x, 0.36f, z) };
            root.AddChild(pivot);
            HerdModels.Cyl(pivot, 0.04f, 0.36f, HerdModels.Hoof, new Vector3(0, -0.18f, 0));
            legs[n++] = pivot;
        }
        HerdModels.Ball(root, 0.3f, HerdModels.Wool, new Vector3(0, 0.52f, 0.02f), new Vector3(1f, 0.85f, 1.35f));
        HerdModels.Ball(root, 0.16f, HerdModels.Wool, new Vector3(0, 0.68f, -0.18f));
        HerdModels.Ball(root, 0.14f, HerdModels.Wool, new Vector3(0, 0.62f, 0.28f));
        var head = new Node3D { Position = new Vector3(0, 0.62f, -0.36f) };
        root.AddChild(head);
        HerdModels.Box(head, new Vector3(0.17f, 0.2f, 0.26f), HerdModels.Face, new Vector3(0, -0.02f, -0.12f), new Vector3(-20, 0, 0));
        HerdModels.Ball(head, 0.1f, HerdModels.Wool, new Vector3(0, 0.08f, -0.02f));
        foreach (float x in new[] { -0.12f, 0.12f })
            HerdModels.Box(head, new Vector3(0.12f, 0.04f, 0.06f), HerdModels.Face, new Vector3(x, 0.04f, -0.04f), new Vector3(0, 0, x < 0 ? 20 : -20));
        return new Animal { Root = root, Head = head, Legs = legs, Phase = index * 1.7f };
    }

    Animal Hen(int index)
    {
        var root = new Node3D { Name = $"Hen{index}" };
        AddChild(root);
        var feathers = index % 3 == 1 ? HerdModels.HenBrown : HerdModels.Hen;
        var legs = new Node3D[2];
        int n = 0;
        foreach (float x in new[] { -0.04f, 0.04f })
        {
            var pivot = new Node3D { Position = new Vector3(x, 0.11f, 0) };
            root.AddChild(pivot);
            HerdModels.Cyl(pivot, 0.012f, 0.11f, HerdModels.Beak, new Vector3(0, -0.055f, 0), 4);
            legs[n++] = pivot;
        }
        HerdModels.Ball(root, 0.11f, feathers, new Vector3(0, 0.2f, 0.01f), new Vector3(0.9f, 0.85f, 1.25f));
        HerdModels.Box(root, new Vector3(0.05f, 0.14f, 0.1f), feathers, new Vector3(0, 0.27f, 0.13f), new Vector3(-30, 0, 0)); // tail
        var head = new Node3D { Position = new Vector3(0, 0.27f, -0.09f) };
        root.AddChild(head);
        HerdModels.Ball(head, 0.06f, feathers, new Vector3(0, 0.04f, -0.03f));
        HerdModels.Box(head, new Vector3(0.015f, 0.05f, 0.06f), HerdModels.Comb, new Vector3(0, 0.1f, -0.03f));
        HerdModels.Box(head, new Vector3(0.025f, 0.025f, 0.05f), HerdModels.Beak, new Vector3(0, 0.03f, -0.1f));
        return new Animal { Root = root, Head = head, Legs = legs, Phase = index * 2.3f };
    }
}
