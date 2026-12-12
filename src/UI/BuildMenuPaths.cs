using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.World;

namespace ModularSandbox.UI;

// 0.38 paths in build mode (playtest: "Wege nutzen als Vorschau das von Mauern, statt einfach auf dem Boden zu
// markieren"): a path line is previewed as flat tiles lying on the ground (green = will be built, red = blocked, too far
// or no material left) instead of the wall posts, in its chosen width (1–4 cells; R, + / − or the mouse wheel while
// drawing) with the corner fill of diagonal steps (PathLines.Cells). The width goes out with the PlaceWallCommand.
public partial class BuildMenu
{
    int _pathWidth = 1;
    MeshInstance3D _pathPreview;
    StandardMaterial3D _pathPreviewMat;
    static readonly Color PathOk = new(0.35f, 0.95f, 0.45f, 0.5f), PathBad = new(1f, 0.3f, 0.25f, 0.5f);

    /// <summary>Width (cells) of the next path line (1–4).</summary>
    public int PathWidth
    {
        get => _pathWidth;
        set => _pathWidth = PathLines.ClampWidth(value);
    }

    /// <summary>Path tiles shown in the preview (tests).</summary>
    public int PathPreviewTiles { get; private set; }

    /// <summary>Cells a line of <paramref name="def"/> covers: paths in their width with the corner fill, walls one per cell.</summary>
    List<(int X, int Z)> LineCellsOf(BuildingDef def, int x0, int z0, int x1, int z1) =>
        WayRules.IsPath(def) ? PathLines.Cells(x0, z0, x1, z1, PathWidth) : DefenseRules.LineCells(x0, z0, x1, z1);

    /// <summary>R, + / − (also on the number pad) and, while the button is held, the mouse wheel change the path width.</summary>
    bool PathWidthInput(InputEvent e)
    {
        if (!WayRules.IsPath(_selected)) return false;
        int step = 0;
        if (e.IsActionPressed("build_rotate")) step = PathWidth >= PathLines.MaxWidth ? 1 - PathWidth : 1; // cycles 1..4
        else if (e is InputEventKey { Pressed: true } k && !k.IsEcho())
        {
            if (k.Keycode is Key.Plus or Key.KpAdd or Key.Equal) step = 1;
            else if (k.Keycode is Key.Minus or Key.KpSubtract) step = -1;
        }
        else if (_lineActive && e is InputEventMouseButton { Pressed: true } mb)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp) step = 1;
            else if (mb.ButtonIndex == MouseButton.WheelDown) step = -1;
        }
        if (step == 0) return false;
        PathWidth += step;
        UpdatePreview();
        return true;
    }

    /// <summary>The path preview: one mesh of flat tiles on the ground for every cell of the line.</summary>
    void UpdatePathPreview(Node3D view, int ok, List<(int X, int Z, bool Ok)> cells)
    {
        foreach (var mi in _linePreview)
            if (IsInstanceValid(mi)) mi.Visible = false;
        if (_pathPreview == null || !IsInstanceValid(_pathPreview))
        {
            _pathPreview = new MeshInstance3D { Name = "PathPreview", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            view.AddChild(_pathPreview);
        }
        _pathPreviewMat ??= new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            VertexColorUseAsAlbedo = true,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        var gen = _world.Generator;
        double ox = _world.OriginX, oz = _world.OriginZ;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 P(double x, double z) => new((float)(x - ox), Mathf.Max(TileBuilder.SurfaceHeight(gen, x, z), 0f) + 0.07f, (float)(z - oz));
        foreach (var (cx, cz, good) in cells)
        {
            const double m = 0.04; // a thin gap shows the single cells
            var a = P(cx + m, cz + m);
            var b = P(cx + 1 - m, cz + m);
            var c = P(cx + m, cz + 1 - m);
            var d = P(cx + 1 - m, cz + 1 - m);
            st.SetColor(good ? PathOk : PathBad);
            st.AddVertex(a);
            st.AddVertex(b);
            st.AddVertex(c);
            st.AddVertex(d);
            st.AddVertex(c);
            st.AddVertex(b);
        }
        _pathPreview.Mesh = cells.Count > 0 ? st.Commit() : null;
        _pathPreview.MaterialOverride = _pathPreviewMat;
        _pathPreview.Visible = cells.Count > 0;
        PathPreviewTiles = cells.Count;
        WallPreviewOk = ok;
        WallPreviewCount = cells.Count;
        WallPreviewJoints = 0;
        string costText = string.Join(", ", _selected.Cost.Where(c => c != null && c.Amount > 0).Select(c => $"{ok * c.Amount} {ItemDatabase.NameOf(c.Item)}"));
        string width = $"Breite {PathWidth} ({KeyLabel("build_rotate")}, + / −{(_lineActive ? ", Mausrad" : "")})";
        _status.Text = _lineActive
            ? $"{_selected.Name}: {ok} von {cells.Count} Feldern · {width} · {costText} · loslassen: bauen"
            : $"{_selected.Name} · {width} · Linksklick halten und ziehen: Weglinie · Umschalt halten: mehrere · Rechtsklick: fertig";
        _status.AddThemeColorOverride("font_color", ok == 0 && _lineActive ? UiTheme.Warning : UiTheme.TextDim);
    }

    void HidePathPreview()
    {
        if (_pathPreview != null && IsInstanceValid(_pathPreview)) _pathPreview.Visible = false;
        PathPreviewTiles = 0;
    }
}
