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
        _piles.Added += Add;
        _piles.Removed += Remove;
        _piles.Changed += Refresh;
        foreach (var pile in _piles.All) Add(pile);
    }

    public override void _ExitTree()
    {
        _piles.Added -= Add;
        _piles.Removed -= Remove;
        _piles.Changed -= Refresh;
    }

    public override void _Process(double delta)
    {
        _time += (float)delta;
        foreach (var (pile, node) in _nodes)
        {
            Place(pile, node);
            if (node.GetNodeOrNull<Sprite3D>("Icon") is { } icon)
                icon.Position = new Vector3(0f, 0.95f + 0.08f * Mathf.Sin(_time * 2.4f + pile.Id), 0f);
        }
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

    void Place(ItemPile pile, Node3D node)
    {
        float ground = Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, pile.X, pile.Z), 0f);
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
