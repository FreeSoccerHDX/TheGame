using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// Shows the placed entities of a world (roadmap stage 5 "Test-Entity"): a simple low-poly model
/// per entity type (the signpost) with its label floating above it. Entities do not change while
/// playing, so the view builds its nodes once and only follows floating-origin shifts.
/// Child of the <see cref="WorldView"/>.
/// </summary>
public partial class EntityView : Node3D
{
    WorldView _view;
    EntityStore _store;
    readonly List<(Entity Entity, Node3D Node)> _nodes = new();
    long _originX = long.MinValue, _originZ = long.MinValue;

    static StandardMaterial3D _post, _board;

    /// <summary>Number of entities shown (for tests).</summary>
    public int Count => _nodes.Count;
    public IEnumerable<(Entity Entity, Node3D Node)> Shown => _nodes;

    public static EntityView For(WorldView view, EntityStore store) => new() { Name = "Entities", _view = view, _store = store };

    public override void _Ready()
    {
        if (_store == null) return;
        foreach (var e in _store.All)
        {
            var node = Create(e);
            AddChild(node);
            _nodes.Add((e, node));
        }
    }

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("entities"); // 0.15 profiler
        if (_view == null || (_view.OriginX == _originX && _view.OriginZ == _originZ)) return;
        _originX = _view.OriginX;
        _originZ = _view.OriginZ;
        foreach (var (e, node) in _nodes)
        {
            float ground = Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, e.X, e.Z), 0f);
            node.Position = new Vector3((float)(e.X - _view.OriginX), ground, (float)(e.Z - _view.OriginZ));
            node.Rotation = new Vector3(0f, e.Facing, 0f);
        }
    }

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = 0.9f };

    /// <summary>The model of an entity type (only "signpost" so far; anything else: a plain post) plus its label.</summary>
    static Node3D Create(Entity e)
    {
        var root = new Node3D { Name = $"Entity{e.Id}" };
        var post = Mat(ref _post, new Color(0.40f, 0.27f, 0.15f));
        var board = Mat(ref _board, new Color(0.74f, 0.58f, 0.36f));
        root.AddChild(new MeshInstance3D
        {
            Name = "Post",
            Mesh = new BoxMesh { Size = new Vector3(0.14f, 2.1f, 0.14f) },
            Position = new Vector3(0f, 1.05f, 0f),
            MaterialOverride = post,
        });
        string model = EntityDatabase.Get(e.Type)?.Model ?? "";
        if (model == "signpost")
        {
            // Two arrow boards pointing in different directions.
            root.AddChild(Board(board, post, 1.75f, 0.35f, 0f));
            root.AddChild(Board(board, post, 1.35f, -0.35f, 0.9f));
        }
        var label = new Label3D
        {
            Name = "Label",
            Text = e.DisplayLabel(),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            FontSize = 48,
            PixelSize = 0.006f,
            OutlineSize = 10,
            Modulate = new Color(1f, 0.96f, 0.86f),
            Position = new Vector3(0f, 2.55f, 0f),
            NoDepthTest = false,
            // 0.42 (playtest: "the start signpost has a z-index error"): blended text never wrote depth, so it was sorted
            // by its centre against the other see-through things (water, glass, smoke, leaves at a distance) and showed in
            // front of or behind the wrong ones. A depth prepass sorts it like a solid object; the edges stay smooth.
            AlphaCut = Label3D.AlphaCutMode.OpaquePrepass,
            Shaded = false,
        };
        root.AddChild(WorldLabel.Limit(label));
        return root;
    }

    static Node3D Board(StandardMaterial3D wood, StandardMaterial3D dark, float y, float offset, float yaw)
    {
        var arm = new Node3D { Position = new Vector3(0f, y, 0f), Rotation = new Vector3(0f, yaw, 0f) };
        arm.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.95f, 0.24f, 0.05f) },
            Position = new Vector3(offset, 0f, 0.09f),
            MaterialOverride = wood,
        });
        // Arrow tip: a small rotated box at the outer end.
        arm.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.17f, 0.17f, 0.05f) },
            Position = new Vector3(offset + Mathf.Sign(offset) * 0.47f, 0f, 0.09f),
            Rotation = new Vector3(0f, 0f, Mathf.Pi * 0.25f),
            MaterialOverride = dark,
        });
        return arm;
    }
}
