using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// Shows the item piles of a world: small cloth bundles on the ground. 0.40: thousands of them may lie around, so there is no
/// node per pile any more (before: four nodes each, all touched every frame; 1 000 piles 5 ms, 5 000 piles 17 ms):
/// all bundles of a <see cref="ChunkSize"/> m square are one MultiMesh, rebuilt only when a pile there comes, goes or grows.
/// Near the camera the bundle has its knot and a shadow, farther away (<see cref="DetailRadius"/>) it is a simple shape,
/// beyond <see cref="DrawRadius"/> nothing is drawn. A big pile is drawn a little bigger (<see cref="ScaleOf"/>).
/// The floating icon of the main item (on top of everything, so piles stay findable behind trees) is shown for the
/// nearest <see cref="MaxIcons"/> piles around the middle of the picture and the one under the pointer.
/// Follows floating-origin shifts by itself. Child of the <see cref="WorldView"/>.
/// </summary>
public partial class ItemPileView : Node3D
{
    const float IconSize = 0.5f;
    public const int ChunkSize = 32;
    /// <summary>Distance (m) from the camera up to which a chunk shows the detailed bundle; up to <see cref="DrawRadius"/> the simple one.</summary>
    public const float DetailRadius = 70f, DrawRadius = UnitLod.DrawRadius + 10f;
    /// <summary>Icons shown at most, and how far from the middle of the picture (m).</summary>
    public const int MaxIcons = 40;
    public const float IconRadius = 40f;
    /// <summary>Chunks rebuilt per frame at most (a battlefield falling in one tick, a loaded world).</summary>
    const int ChunksPerFrame = 2;

    sealed class Chunk
    {
        public (int X, int Z) Key;
        public readonly List<ItemPile> Piles = new();
        public MultiMeshInstance3D Node;
        public bool Dirty = true, Queued;
        public bool? Detail;
        public float Ground;
    }

    WorldView _view;
    PileStore _piles;
    readonly Dictionary<(int X, int Z), Chunk> _chunks = new();
    readonly Dictionary<long, (int X, int Z)> _where = new();
    readonly Queue<Chunk> _dirty = new();
    readonly List<(Sprite3D Sprite, ItemPile Pile, float Ground, string Item)> _icons = new();
    float _time;

    // Per view (not static), so nothing outlives the world at exit.
    ArrayMesh _bundle, _simple;

    /// <summary>Piles drawn now (in chunks within the draw radius; tests).</summary>
    public int Count
    {
        get
        {
            int n = 0;
            foreach (var c in _chunks.Values)
                if (c.Node is { Visible: true }) n += c.Node.Multimesh.InstanceCount;
            return n;
        }
    }

    /// <summary>Piles known, chunks with a mesh, icons shown (tests, bench).</summary>
    public int Known => _where.Count;
    public int ChunkNodes { get; private set; }
    public int IconsShown { get; private set; }
    /// <summary>Chunk meshes built since the start (tests: nothing is rebuilt while nothing changes).</summary>
    public int ChunkBuilds { get; private set; }

    public void Init(WorldView view, PileStore piles)
    {
        _view = view;
        _piles = piles;
    }

    public override void _Ready()
    {
        _piles.Added += Added;
        _piles.Removed += Remove;
        _piles.Changed += Refresh;
        foreach (var p in _piles.All) Added(p);
    }

    public override void _ExitTree()
    {
        _piles.Added -= Added;
        _piles.Removed -= Remove;
        _piles.Changed -= Refresh;
    }

    /// <summary>How big a pile is drawn: 1 for a few items up to 1.5 for a thousand and more.</summary>
    public static float ScaleOf(ItemPile pile)
    {
        long n = 0;
        if (pile?.Items != null)
            foreach (var e in pile.Items)
                if (e != null) n += e.Count;
        return n <= 20 ? 1f : Mathf.Min(1.5f, 1f + 0.3f * (float)System.Math.Log10(n / 20.0));
    }

    /// <summary>Turn of a pile's bundle (SelectionHighlight draws its outline with the same).</summary>
    public static float YawOf(ItemPile pile) => (pile.Id * 2.399963f) % Mathf.Tau;

    // ---------------------------------------------------------------- store events

    static (int X, int Z) KeyOf(ItemPile p) => ((int)System.Math.Floor(p.X / ChunkSize), (int)System.Math.Floor(p.Z / ChunkSize));

    void Added(ItemPile pile)
    {
        if (_where.ContainsKey(pile.Id)) Remove(pile);
        var key = KeyOf(pile);
        if (!_chunks.TryGetValue(key, out var c)) _chunks[key] = c = new Chunk { Key = key };
        c.Piles.Add(pile);
        _where[pile.Id] = key;
        Touch(c);
    }

    void Remove(ItemPile pile)
    {
        if (!_where.Remove(pile.Id, out var key) || !_chunks.TryGetValue(key, out var c)) return;
        c.Piles.RemoveAll(p => p.Id == pile.Id);
        _heights.Remove(pile.Id);
        Touch(c);
    }

    void Refresh(ItemPile pile)
    {
        if (_where.TryGetValue(pile.Id, out var key) && key == KeyOf(pile)) Touch(_chunks[key]);
        else Added(pile); // moved to another chunk
    }

    void Touch(Chunk c)
    {
        c.Dirty = true;
        if (c.Queued) return;
        c.Queued = true;
        _dirty.Enqueue(c);
        _soon = true;
    }

    // ---------------------------------------------------------------- frame

    float _scan;
    bool _soon, _more;
    long _originX = long.MinValue, _originZ = long.MinValue;
    int _ground = -1;
    ItemPile _hovered;

    public override void _Process(double delta)
    {
        using var prof = ModularSandbox.Game.Profiler.Scope("piles"); // 0.15 profiler
        _time += (float)delta;
        if (_ground != TerrainEditStore.AnyRevision) // a ramp or levelling changed the ground: the bundles lie on the new one
        {
            _ground = TerrainEditStore.AnyRevision;
            _heights.Clear();
            foreach (var c in _chunks.Values) Touch(c);
        }
        bool moved = _originX != _view.OriginX || _originZ != _view.OriginZ;
        if (moved)
        {
            (_originX, _originZ) = (_view.OriginX, _view.OriginZ);
            foreach (var c in _chunks.Values) PlaceChunk(c);
            _scan = 0f;
        }
        for (int i = 0; i < ChunksPerFrame && _dirty.TryDequeue(out var c); i++)
        {
            c.Queued = false;
            if (c.Piles.Count == 0)
            {
                _chunks.Remove(c.Key);
                DropNode(c);
                continue;
            }
            if (c.Node != null) Build(c); // else when it comes into the draw radius (UpdateChunks)
        }
        var hovered = _view.Player is { } p && IsInstanceValid(p) ? p.HoverPile : null;
        _scan -= (float)delta;
        if (_soon && _scan > 0.05f) _scan = 0.05f; // something changed: look a little earlier
        // New piles show on the next frames (counted, not timed); the icons follow with the next scan.
        bool more = _soon || _more;
        _soon = false;
        if (more) UpdateChunks();
        if (_scan <= 0f || hovered != _hovered)
        {
            _scan = 0.25f;
            _hovered = hovered;
            UpdateChunks();
            ChooseIcons();
        }
        foreach (var (sprite, pile, ground, _) in _icons)
            if (sprite.Visible)
                sprite.Position = new Vector3((float)(pile.X - _originX), ground + 0.6f + 0.35f * ScaleOf(pile) + 0.08f * Mathf.Sin(_time * 2.4f + pile.Id), (float)(pile.Z - _originZ));
    }

    /// <summary>Four times a second: which chunks are drawn, and how detailed.</summary>
    void UpdateChunks()
    {
        _more = false;
        var cam = _view.Rig?.Camera;
        bool have = cam != null && cam.IsInsideTree();
        var at = have ? cam.GlobalPosition : Vector3.Zero;
        int built = 0;
        foreach (var c in _chunks.Values)
        {
            if (c.Piles.Count == 0) continue;
            double dx = System.Math.Max(0, System.Math.Abs((c.Key.X + 0.5) * ChunkSize - _originX - at.X) - ChunkSize * 0.5);
            double dz = System.Math.Max(0, System.Math.Abs((c.Key.Z + 0.5) * ChunkSize - _originZ - at.Z) - ChunkSize * 0.5);
            double d = have ? System.Math.Sqrt(dx * dx + dz * dz) : 0;
            if (d > DrawRadius)
            {
                if (c.Node != null && d > DrawRadius + ChunkSize) DropNode(c);
                else if (c.Node != null) c.Node.Visible = false;
                continue;
            }
            if (c.Node == null || c.Dirty)
            {
                if (built >= ChunksPerFrame)
                {
                    _more = true; // the rest on the next frame
                    continue;
                }
                built++;
                Build(c);
            }
            // A little overlap, so a chunk at the border does not switch back and forth.
            bool detail = c.Detail == true ? d < DetailRadius + 8f : d < DetailRadius;
            if (c.Detail != detail)
            {
                c.Detail = detail;
                c.Node.Multimesh.Mesh = detail ? _bundle : _simple;
                c.Node.CastShadow = detail ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
            }
            c.Node.Visible = true;
        }
    }

    void DropNode(Chunk c)
    {
        if (c.Node == null) return;
        c.Node.QueueFree();
        c.Node = null;
        c.Detail = null;
        c.Dirty = true;
        ChunkNodes--;
    }

    void Build(Chunk c)
    {
        EnsureAssets();
        c.Dirty = false;
        ChunkBuilds++;
        if (c.Node == null)
        {
            c.Node = new MultiMeshInstance3D
            {
                Name = $"Piles{c.Key.X}_{c.Key.Z}",
                Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = _simple },
            };
            c.Detail = null;
            AddChild(c.Node);
            ChunkNodes++;
        }
        double x0 = (double)c.Key.X * ChunkSize, z0 = (double)c.Key.Z * ChunkSize;
        c.Ground = GroundOf(c.Piles[0]);
        var buffer = new float[c.Piles.Count * 12];
        int k = 0;
        foreach (var p in c.Piles)
        {
            float s = ScaleOf(p);
            var b = Basis.FromEuler(new Vector3(0f, YawOf(p), 0f)).Scaled(new Vector3(s, s, s));
            // Row by row: basis x, y, z and the origin (MultiMesh.Buffer).
            buffer[k++] = b.X.X; buffer[k++] = b.Y.X; buffer[k++] = b.Z.X; buffer[k++] = (float)(p.X - x0);
            buffer[k++] = b.X.Y; buffer[k++] = b.Y.Y; buffer[k++] = b.Z.Y; buffer[k++] = GroundOf(p) - c.Ground;
            buffer[k++] = b.X.Z; buffer[k++] = b.Y.Z; buffer[k++] = b.Z.Z; buffer[k++] = (float)(p.Z - z0);
        }
        var mm = c.Node.Multimesh;
        if (mm.InstanceCount != c.Piles.Count) mm.InstanceCount = c.Piles.Count;
        mm.Buffer = buffer;
        PlaceChunk(c);
    }

    void PlaceChunk(Chunk c)
    {
        if (c.Node != null) c.Node.Position = new Vector3((float)((double)c.Key.X * ChunkSize - _view.OriginX), c.Ground, (float)((double)c.Key.Z * ChunkSize - _view.OriginZ));
    }

    /// <summary>Ground height under each pile as last looked up (rebuilding a chunk of 100 piles cost several ms without it).</summary>
    readonly Dictionary<long, (double X, double Z, float Y)> _heights = new();

    float GroundOf(ItemPile p)
    {
        if (_heights.TryGetValue(p.Id, out var known) && known.X == p.X && known.Z == p.Z) return known.Y;
        float y = Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, p.X, p.Z), 0f);
        _heights[p.Id] = (p.X, p.Z, y);
        return y;
    }

    // ---------------------------------------------------------------- icons

    readonly List<(double D2, ItemPile Pile)> _candidates = new();

    /// <summary>Gives the icons to the hovered pile and the nearest ones around the middle of the picture.</summary>
    void ChooseIcons()
    {
        _candidates.Clear();
        if (_view.Rig is { } rig)
        {
            double fx = rig.Focus.X + _view.OriginX, fz = rig.Focus.Z + _view.OriginZ;
            int x0 = (int)System.Math.Floor((fx - IconRadius) / ChunkSize), x1 = (int)System.Math.Floor((fx + IconRadius) / ChunkSize);
            int z0 = (int)System.Math.Floor((fz - IconRadius) / ChunkSize), z1 = (int)System.Math.Floor((fz + IconRadius) / ChunkSize);
            for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
                if (_chunks.TryGetValue((x, z), out var c))
                    foreach (var p in c.Piles)
                    {
                        double d2 = (p.X - fx) * (p.X - fx) + (p.Z - fz) * (p.Z - fz);
                        if (d2 <= IconRadius * IconRadius && p != _hovered) _candidates.Add((d2, p));
                    }
            _candidates.Sort((a, b) => a.D2 != b.D2 ? a.D2.CompareTo(b.D2) : a.Pile.Id.CompareTo(b.Pile.Id));
        }
        if (_hovered != null && _where.ContainsKey(_hovered.Id)) _candidates.Insert(0, (0, _hovered));
        int n = System.Math.Min(_candidates.Count, MaxIcons);
        IconsShown = 0;
        for (int i = 0; i < System.Math.Max(n, _icons.Count); i++)
        {
            var main = i < n ? MainItem(_candidates[i].Pile) : null;
            if (main == null)
            {
                if (i < _icons.Count) _icons[i].Sprite.Visible = false;
                else _icons.Add((NewIcon(), null, 0f, null));
                continue;
            }
            var pile = _candidates[i].Pile;
            if (i >= _icons.Count) _icons.Add((NewIcon(), null, 0f, null));
            var (sprite, old, _, item) = _icons[i];
            if (item != main)
            {
                var tex = GameData.Icon(main);
                sprite.Texture = tex;
                sprite.PixelSize = tex == null ? 0.004f : IconSize / Mathf.Max(1, tex.GetWidth());
            }
            _icons[i] = (sprite, pile, GroundOf(pile), main);
            sprite.Visible = true;
            IconsShown++;
        }
    }

    /// <summary>The item a pile holds most of (null = empty).</summary>
    static string MainItem(ItemPile pile)
    {
        SlotData best = null;
        foreach (var e in pile.Items)
            if (e != null && e.Count > 0 && (best == null || e.Count > best.Count)) best = e;
        return best?.Item;
    }

    Sprite3D NewIcon()
    {
        var icon = new Sprite3D
        {
            Name = "Icon",
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = true,
            Shaded = false,
            RenderPriority = 10,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        AddChild(icon);
        return icon;
    }

    // ---------------------------------------------------------------- meshes

    void EnsureAssets()
    {
        if (_bundle != null) return;
        var cloth = new StandardMaterial3D { AlbedoColor = new Color(0.62f, 0.5f, 0.34f), Roughness = 0.95f };
        var rope = new StandardMaterial3D { AlbedoColor = new Color(0.36f, 0.27f, 0.17f), Roughness = 0.9f };
        var sackAt = new Transform3D(Basis.FromEuler(new Vector3(0.12f, 0f, 0.05f)), new Vector3(0f, 0.17f, 0f));
        _bundle = new ArrayMesh();
        Surface(_bundle, new SphereMesh { Radius = 0.3f, Height = 0.38f, RadialSegments = 10, Rings = 5 }, sackAt, cloth);
        Surface(_bundle, new SphereMesh { Radius = 0.08f, Height = 0.12f, RadialSegments = 8, Rings = 4 }, new Transform3D(Basis.Identity, new Vector3(0f, 0.38f, 0f)), rope);
        _simple = new ArrayMesh();
        Surface(_simple, new SphereMesh { Radius = 0.3f, Height = 0.44f, RadialSegments = 5, Rings = 1 }, new Transform3D(Basis.Identity, new Vector3(0f, 0.19f, 0f)), cloth);
    }

    static void Surface(ArrayMesh into, Mesh mesh, Transform3D at, Material material)
    {
        var st = new SurfaceTool();
        st.AppendFrom(mesh, 0, at);
        st.SetMaterial(material);
        st.Commit(into);
    }
}
