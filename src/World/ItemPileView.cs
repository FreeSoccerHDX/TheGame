using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// Shows the item piles of a world: a small cloth bundle on the ground with the icon of its
/// main item floating above it (drawn on top, so piles stay findable behind trees).
/// Follows floating-origin shifts by itself. Child of the <see cref="WorldView"/>.
/// </summary>
public partial class ItemPileView : Node3D
{
    const float IconSize = 0.5f;

    WorldView _view;
    PileStore _piles;
    readonly Dictionary<ItemPile, Node3D> _nodes = new();
    float _time;

    // Per view (not static), so nothing outlives the world at exit.
    Mesh _sack, _knot;
    Material _cloth, _rope;

    public int Count => _nodes.Count;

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
        // The first _Process adds the piles near the camera.
    }

    public override void _ExitTree()
    {
        _piles.Added -= Added;
        _piles.Removed -= Remove;
        _piles.Changed -= Refresh;
    }

    // Many piles (thousands of gnomes far away, 0.12, docs/PERFORMANCE.md): only piles within the draw
    // radius of the camera get nodes; the set is checked a few times a second and the ground height
    // is computed once per pile position.
    float _scan;
    bool _haveCam;
    Vector3 _cam;

    public override void _Process(double delta)
    {
        using var prof = ModularSandbox.Game.Profiler.Scope("piles"); // 0.15 profiler
        _time += (float)delta;
        var cam = _view.Rig?.Camera;
        _haveCam = cam != null && cam.IsInsideTree();
        _cam = _haveCam ? cam.GlobalPosition : Vector3.Zero;
        _scan -= (float)delta;
        if (_scan <= 0f)
        {
            _scan = 0.25f;
            foreach (var pile in _piles.All)
            {
                bool near = IsNear(pile);
                if (near && !_nodes.ContainsKey(pile)) Add(pile);
                else if (!near && _nodes.ContainsKey(pile)) Remove(pile);
            }
        }
        foreach (var (pile, node) in _nodes)
        {
            Place(pile, node);
            if (node.GetNodeOrNull<Sprite3D>("Icon") is { } icon)
                icon.Position = new Vector3(0f, 0.95f + 0.08f * Mathf.Sin(_time * 2.4f + pile.Id), 0f);
        }
    }

    bool IsNear(ItemPile pile)
    {
        if (!_haveCam) return true;
        double dx = pile.X - _view.OriginX - _cam.X, dz = pile.Z - _view.OriginZ - _cam.Z;
        double r = UnitLod.DrawRadius + 10;
        return dx * dx + dz * dz <= r * r;
    }

    void Added(ItemPile pile)
    {
        if (IsNear(pile)) Add(pile);
    }

    void Add(ItemPile pile)
    {
        if (_nodes.ContainsKey(pile)) return;
        EnsureAssets();
        var node = new Node3D { Name = $"Pile{pile.Id}" };
        float yaw = (pile.Id * 2.399963f) % Mathf.Tau;
        node.AddChild(new MeshInstance3D
        {
            Name = "Sack",
            Mesh = _sack,
            MaterialOverride = _cloth,
            Position = new Vector3(0f, 0.17f, 0f),
            Rotation = new Vector3(0.12f, yaw, 0.05f),
        });
        node.AddChild(new MeshInstance3D
        {
            Name = "Knot",
            Mesh = _knot,
            MaterialOverride = _rope,
            Position = new Vector3(0f, 0.38f, 0f),
        });
        var icon = new Sprite3D
        {
            Name = "Icon",
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = true,
            Shaded = false,
            RenderPriority = 10,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        node.AddChild(icon);
        AddChild(node);
        _nodes[pile] = node;
        Refresh(pile);
    }

    void Remove(ItemPile pile)
    {
        _ground.Remove(pile);
        if (!_nodes.Remove(pile, out var node)) return;
        node.QueueFree();
    }

    void Refresh(ItemPile pile)
    {
        if (!_nodes.TryGetValue(pile, out var node)) return;
        var main = pile.Items.Where(s => s.Count > 0).OrderByDescending(s => s.Count).FirstOrDefault();
        var icon = node.GetNode<Sprite3D>("Icon");
        icon.Visible = main != null;
        if (main != null)
        {
            var tex = GameData.Icon(main.Item);
            icon.Texture = tex;
            icon.PixelSize = tex == null ? 0.004f : IconSize / Mathf.Max(1, tex.GetWidth());
        }
        Place(pile, node);
    }

    readonly Dictionary<ItemPile, (double X, double Z, float Ground)> _ground = new();

    void Place(ItemPile pile, Node3D node)
    {
        if (!_ground.TryGetValue(pile, out var g) || g.X != pile.X || g.Z != pile.Z)
            _ground[pile] = g = (pile.X, pile.Z, Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, pile.X, pile.Z), 0f));
        float ground = g.Ground;
        node.Position = new Vector3((float)(pile.X - _view.OriginX), ground, (float)(pile.Z - _view.OriginZ));
    }

    void EnsureAssets()
    {
        if (_sack != null) return;
        _sack = new SphereMesh { Radius = 0.3f, Height = 0.38f, RadialSegments = 10, Rings = 5 };
        _knot = new SphereMesh { Radius = 0.08f, Height = 0.12f, RadialSegments = 8, Rings = 4 };
        _cloth = new StandardMaterial3D { AlbedoColor = new Color(0.62f, 0.5f, 0.34f), Roughness = 0.95f };
        _rope = new StandardMaterial3D { AlbedoColor = new Color(0.36f, 0.27f, 0.17f), Roughness = 0.9f };
    }
}
