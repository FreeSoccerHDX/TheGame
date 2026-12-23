using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.39: markers of the trees and rocks the clan marked with the demolish tool: a red badge with an axe (trees) or a
/// pickaxe (rocks) over the trunk or stone and a red ring on the ground. One MultiMesh per picture, so hundreds of marks are
/// three draw calls. Follows the floating origin; only marks near the camera focus are resolved (a few per frame).
/// Child "ClearMarks" of the world view (Main.BindClearMarks).
/// </summary>
public partial class ClearMarkView : Node3D
{
    public const double Range = 260;
    const int ResolvePerTick = 60;
    const float BadgeSize = 1.25f;

    WorldView _world;
    ClearMarkSet _marks;
    readonly Dictionary<ResourceId, (double X, double Z, float Ground, float Size)> _at = new();
    readonly MultiMeshInstance3D[] _badges = new MultiMeshInstance3D[2];
    readonly List<(ResourceId Id, Vector3 At, float Size)> _list = new(), _part = new();
    MultiMeshInstance3D _rings;
    double _timer;
    int _shape;

    /// <summary>Main: nothing is shown while the hero is underground.</summary>
    public Func<bool> Hidden;
    /// <summary>Markers shown now (tests).</summary>
    public int ShownCount { get; private set; }

    public static ClearMarkView Ensure(WorldView world, ClearMarkSet marks)
    {
        if (world == null) return null;
        var n = world.GetNodeOrNull<ClearMarkView>("ClearMarks");
        if (n == null)
        {
            n = new ClearMarkView { Name = "ClearMarks" };
            world.AddChild(n);
        }
        n._world = world;
        n._marks = marks;
        n._at.Clear();
        n._timer = 0;
        return n;
    }

    public override void _Ready()
    {
        for (int i = 0; i < 2; i++)
            AddChild(_badges[i] = Layer(new QuadMesh { Size = new Vector2(BadgeSize, BadgeSize) }, new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
                BillboardKeepScale = true,
                NoDepthTest = true, // also through the crown
                AlbedoTexture = Badge(i == 0 ? "stone_axe" : "stone_pickaxe"),
                RenderPriority = 6,
            }));
        AddChild(_rings = Layer(new TorusMesh { InnerRadius = 0.84f, OuterRadius = 1f, Rings = 24, RingSegments = 4 }, new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = new Color(1f, 0.32f, 0.2f),
        }));
    }

    static MultiMeshInstance3D Layer(PrimitiveMesh mesh, Material material)
    {
        mesh.Material = material;
        return new MultiMeshInstance3D
        {
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            IgnoreOcclusionCulling = true,
            ExtraCullMargin = 2000,
        };
    }

    static readonly Dictionary<string, ImageTexture> Badges = new();

    /// <summary>A red disc with a white rim and the tool's icon (0.49: painted once, not for every world: 100 ms).</summary>
    static ImageTexture Badge(string icon) => Badges.TryGetValue(icon, out var known) ? known : Badges[icon] = PaintBadge(icon);

    static ImageTexture PaintBadge(string icon)
    {
        const int n = 96, inner = 68;
        var img = Image.CreateEmpty(n, n, false, Image.Format.Rgba8);
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float d = new Vector2(x + 0.5f - n / 2f, y + 0.5f - n / 2f).Length();
            var c = new Color(0.72f, 0.12f, 0.07f).Lerp(Colors.White, Mathf.Clamp(d - (n / 2f - 8f), 0f, 1f));
            img.SetPixel(x, y, new Color(c, Mathf.Clamp(n / 2f - 1f - d, 0f, 1f)));
        }
        string path = $"res://assets/icons/{icon}.png";
        if (ResourceLoader.Exists(path) && GD.Load<Texture2D>(path)?.GetImage() is { } tool)
        {
            if (tool.IsCompressed()) tool.Decompress();
            tool.ClearMipmaps();
            tool.Convert(Image.Format.Rgba8);
            tool.Resize(inner, inner, Image.Interpolation.Lanczos);
            img.BlendRect(tool, new Rect2I(0, 0, inner, inner), new Vector2I((n - inner) / 2, (n - inner) / 2));
        }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    public override void _Process(double delta)
    {
        if (_world == null || _marks == null || !IsInstanceValid(_world)) return;
        if (_world.Session?.Changes is not { } changes || _world.Resources is not { } field) return;
        bool hidden = _marks.Count == 0 || Hidden?.Invoke() == true;
        if (hidden)
        {
            if (ShownCount == 0) return;
            _list.Clear();
            Draw();
            _shape = 0;
            return;
        }
        _timer -= delta;
        int shape = HashCode.Combine(_marks.Version, _world.OriginX, _world.OriginZ);
        if (_timer > 0 && shape == _shape) return;
        _timer = 0.2;
        _shape = shape;
        if (_at.Count > 4 * ClearMarkRules.MaxPerTeam) _at.Clear();
        double fx = _world.FocusWorldX, fz = _world.FocusWorldZ;
        int budget = ResolvePerTick;
        _list.Clear();
        foreach (var id in _marks.Ids)
        {
            double dx = id.CellX - fx, dz = id.CellZ - fz;
            if (dx * dx + dz * dz > Range * Range || changes.IsDepleted(id)) continue;
            if (!_at.TryGetValue(id, out var p))
            {
                if (budget-- <= 0)
                {
                    _timer = 0; // the rest next frame
                    continue;
                }
                var n = field.Get(id);
                if (n == null) continue;
                _at[id] = p = (n.X, n.Z, n.Ground, n.IsTree ? 0.9f : Mathf.Clamp(n.ReachRadius + 0.25f, 0.8f, 2.8f));
            }
            _list.Add((id, new Vector3((float)(p.X - _world.OriginX), p.Ground, (float)(p.Z - _world.OriginZ)), p.Size));
        }
        Draw();
    }

    void Draw()
    {
        for (int k = 0; k < 2; k++)
        {
            _part.Clear();
            foreach (var m in _list)
                if (m.Id.Kind == ResourceKind.Tree == (k == 0)) _part.Add(m);
            var mm = Fit(_badges[k].Multimesh, _part.Count);
            for (int i = 0; i < _part.Count; i++)
                mm.SetInstanceTransform(i, new Transform3D(Basis.Identity, _part[i].At + new Vector3(0, k == 0 ? 2.3f : 0.9f + _part[i].Size * 0.5f, 0)));
        }
        var rings = Fit(_rings.Multimesh, _list.Count);
        for (int i = 0; i < _list.Count; i++)
            rings.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(new Vector3(_list[i].Size, 1f, _list[i].Size)), _list[i].At + new Vector3(0, 0.12f, 0)));
        ShownCount = _list.Count;
    }

    static MultiMesh Fit(MultiMesh mm, int count)
    {
        if (mm.InstanceCount < count) mm.InstanceCount = count + 32;
        mm.VisibleInstanceCount = count;
        return mm;
    }
}
