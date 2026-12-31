using System;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks.World;

/// <summary>
/// 0.13: work area circles on the ground (ForestryRules.WorkRadius: forester, hunter, gatherer, fisher,
/// drop-offs with their gathering area). Shown for the build preview (PowerView.Ghost, set by
/// BuildingView.ShowGhost — no build menu hook needed), for the building whose window is open
/// (storage, village) and, fainter, for the building under the mouse. For a forester, hunter or
/// gatherer whose window is open the window itself offers "Arbeitsbereich verschieben" (0.36: WorkAreaSection; the big
/// panel at the top is gone): the circle then follows the mouse (clamped so the house stays inside, at most on the edge),
/// a left click sends SetWorkAreaCommand, right click or Esc cancels. 0.36: while choosing, the camera looks down from
/// above (free camera: WASD pans) and every window is closed; afterwards camera and windows come back. A small hint
/// panel at the top says what to do. While an area is moved its old place stays visible as a pale dashed circle, and the
/// areas of the own buildings nearby are thin, pale circles with the building's name; these are also shown while a new
/// building with an area is placed (AreaOverlayNeighbours.cs). Child of the WorldView (Attach from Main).
/// </summary>
public partial class AreaOverlay : Node3D
{
    const int Segments = 120;
    const float Width = 0.22f, ThinWidth = 0.09f, Lift = 0.14f;
    static readonly Color PreviewColor = new(0.45f, 1f, 0.55f, 0.85f);
    static readonly Color SelectedColor = new(1f, 0.85f, 0.35f, 0.9f);
    static readonly Color MoveColor = new(0.35f, 0.85f, 1f, 1f);
    static readonly Color HoverColor = new(1f, 1f, 1f, 0.45f);

    sealed class Ring
    {
        public MeshInstance3D Node;
        public ImmediateMesh Mesh;
        public StandardMaterial3D Material;
        public double X, Z, R;
        public long OX, OZ;
        public bool Built;
        /// <summary>Half width of the line, and a dashed one (the old place of a moved area).</summary>
        public float Half = Width;
        public bool Dashed;
    }

    WorldView _view;
    WorldSession _session;
    Hud _hud;
    readonly Ring[] _rings = new Ring[3];
    PanelContainer _panel;
    Label _title, _info;
    Button _move, _reset;
    long _panelBuilding, _moveBuilding;
    double _mouseX, _mouseZ;
    bool _mouseValid;

    /// <summary>The overlay of the running world (tests).</summary>
    public static AreaOverlay Current { get; private set; }
    /// <summary>0.38: the radius slider of this building's window is being dragged: the circle shows <see cref="PreviewRadius"/> until the authority confirms.</summary>
    public static long PreviewBuilding;
    public static double PreviewRadius;
    /// <summary>Circles drawn this frame: preview, selected/moving, hover (tests).</summary>
    public bool PreviewShown => _rings[0]?.Node.Visible == true;
    public bool SelectedShown => _rings[1]?.Node.Visible == true;
    public double SelectedRadius => _rings[1]?.R ?? 0;
    public (double X, double Z) SelectedCentre => _rings[1] == null ? (0, 0) : (_rings[1].X, _rings[1].Z);
    /// <summary>The window of the shown building offers "Arbeitsbereich verschieben" (0.36: in the window, WorkAreaSection).</summary>
    public bool PanelShown => _panelBuilding != 0;
    /// <summary>0.36: the hint panel while choosing the area (tests).</summary>
    public bool HintShown => _panel != null && _panel.Visible;
    /// <summary>Waiting for the click that places the work area of this building (0 = no).</summary>
    public long Moving => _moveBuilding;

    /// <summary>Creates the overlay under the world view (replaces an older one).</summary>
    public static AreaOverlay Attach(WorldView view, WorldSession session, Hud hud)
    {
        if (view == null) return null;
        view.GetNodeOrNull<AreaOverlay>("AreaOverlay")?.QueueFree();
        var o = new AreaOverlay { Name = "AreaOverlay", _view = view, _session = session, _hud = hud };
        view.AddChild(o);
        return o;
    }

    public override void _Ready()
    {
        Current = this;
        for (int i = 0; i < _rings.Length; i++)
        {
            _rings[i] = NewRing($"Ring{i}", Width);
        }
        _oldRing = NewRing("OldRing", Width);
        _oldRing.Dashed = true;
        BuildPanel();
    }

    Ring NewRing(string name, float half)
    {
        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            RenderPriority = 2,
        };
        var mesh = new ImmediateMesh();
        var node = new MeshInstance3D { Name = name, Mesh = mesh, MaterialOverride = mat, Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(node);
        return new Ring { Node = node, Mesh = mesh, Material = mat, Half = half };
    }

    public override void _ExitTree()
    {
        if (_view?.Rig != null && IsInstanceValid(_view.Rig)) _view.Rig.PitchLimit = CameraRig.MaxPitch; // 0.36
        if (Current == this) Current = null;
        if (_panel != null && IsInstanceValid(_panel)) _panel.QueueFree();
    }

    void BuildPanel()
    {
        if (_hud == null) return;
        _panel = new PanelContainer { Name = "WorkArea", Visible = false, MouseFilter = Control.MouseFilterEnum.Stop };
        _panel.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _panel.GrowHorizontal = Control.GrowDirection.Both;
        _panel.OffsetTop = 136; // 0.36: below the "Freie Kamera" badge (the choice uses the free camera)
        var margin = new MarginContainer();
        foreach (var side in new[] { "left", "right" }) margin.AddThemeConstantOverride("margin_" + side, 12);
        foreach (var side in new[] { "top", "bottom" }) margin.AddThemeConstantOverride("margin_" + side, 6);
        _panel.AddChild(margin);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 4);
        margin.AddChild(box);
        _title = new Label { Text = "Arbeitsbereich", HorizontalAlignment = HorizontalAlignment.Center };
        _info = new Label { HorizontalAlignment = HorizontalAlignment.Center };
        _info.AddThemeFontSizeOverride("font_size", 14);
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", 6);
        _move = new Button { Text = ForestryRules.TextMoveArea, TooltipText = "Danach auf den Boden klicken: dort liegt die Mitte des Bereichs (Rechtsklick oder Esc bricht ab)." };
        _move.Pressed += () =>
        {
            if (_moveBuilding != 0) CancelMove();
            else BeginMove(_panelBuilding);
        };
        _reset = new Button { Text = "Zurücksetzen", TooltipText = "Der Bereich liegt wieder um das Gebäude." };
        _reset.Pressed += () =>
        {
            if (_panelBuilding != 0) _session?.Actions?.Send(new Net.SetWorkAreaCommand(_panelBuilding, 0, 0, true));
            CancelMove();
        };
        _reset.Visible = false; // 0.36: "Zurücksetzen" is in the building window (WorkAreaSection)
        row.AddChild(_move);
        row.AddChild(_reset);
        box.AddChild(_title);
        box.AddChild(_info);
        box.AddChild(row);
        _hud.AddChild(_panel);
    }

    /// <summary>Starts moving the work area of a building (panel button; tests).</summary>
    public void BeginMove(long buildingId)
    {
        var b = _session?.Buildings.Get(buildingId);
        if (b == null || !ForestryRules.AreaMovable(b.Def)) return;
        if (_moveBuilding == 0) EnterChoosing(b); // 0.36: top-down view, windows closed
        _moveBuilding = buildingId;
    }

    public void CancelMove()
    {
        if (_moveBuilding == 0) return;
        _moveBuilding = 0;
        LeaveChoosing();
    }

    /// <summary>Places the moved area at world (x, z) (the click; tests).</summary>
    public void CommitMove(double x, double z)
    {
        if (_moveBuilding == 0) return;
        _session?.Actions?.Send(new Net.SetWorkAreaCommand(_moveBuilding, x, z));
        Core.AudioManager.Play(Core.Sfx.UiClick);
        _moveBuilding = 0;
        LeaveChoosing();
    }

    // ---------------------------------------------------------------- 0.36: top-down view while choosing

    bool _choosing, _savedFree, _savedInventory, _savedCombined;
    float _savedPitch, _savedDistance;
    long _savedStorage;

    /// <summary>0.36: the top-down view of the area choice is on (tests).</summary>
    public bool Choosing => _choosing;
    /// <summary>0.36: highest camera pitch while choosing (degrees).</summary>
    public const float TopDownPitch = 88f;

    void EnterChoosing(Building b)
    {
        if (_choosing) return;
        _choosing = true;
        var rig = _view?.Rig;
        if (rig != null)
        {
            _savedFree = rig.FreeMode;
            _savedPitch = rig.TargetPitch;
            _savedDistance = rig.TargetDistance;
        }
        _savedInventory = _hud?.Inventory.IsOpen == true;
        _savedCombined = _hud != null && HeroInventoryDock.Find(_hud) is { Combined: true };
        _savedStorage = _hud?.Storage.IsOpen == true ? _hud.Storage.BuildingId : 0;
        if (_hud != null)
        {
            _hud.Build.Close();
            _hud.Crafting.Close();
            _hud.Storage.Close();
            if (HeroInventoryDock.Find(_hud) is { } dock) dock.CloseAll();
            _hud.Inventory.Close();
            CharacterWindow.Find(_hud)?.Close();
            VillageWindow.Find(_hud)?.Close();
            StationWindow.Find(_hud)?.Close();
            foreach (var c in _hud.GetChildren())
                if (c is MachineWindow { IsOpen: true } m) m.Close();
        }
        if (rig == null) return;
        var (cx, cz) = ForestryRules.AreaCentre(b);
        double r = ForestryRules.MaxAreaRadius(b); // 0.38: the whole reach of the centre
        rig.SetFreeMode(true); // WASD and the window edge pan the camera, the hero stands
        rig.PitchLimit = TopDownPitch;
        rig.ZoomTo(Mathf.Clamp((float)(r * 3.2), 30f, 200f), TopDownPitch);
        var view = _view;
        rig.LookAway(() => new Vector3((float)(cx - view.OriginX), Mathf.Max(TileBuilder.SurfaceHeight(view.Generator, cx, cz), 0f), (float)(cz - view.OriginZ)));
    }

    void LeaveChoosing()
    {
        if (!_choosing) return;
        _choosing = false;
        var rig = _view?.Rig;
        if (rig != null && IsInstanceValid(rig))
        {
            rig.PitchLimit = CameraRig.MaxPitch;
            rig.ZoomTo(_savedDistance, _savedPitch);
            rig.SetFreeMode(_savedFree);
        }
        if (_hud == null || _session?.Inventory == null || !_savedInventory) return;
        if (_savedCombined && _savedStorage == 0 && HeroInventoryDock.Find(_hud) is { } dock) dock.Toggle();
        else _hud.Inventory.Open(_session.Inventory);
        if (_savedStorage != 0 && _session.Buildings.Get(_savedStorage) != null) _hud.Storage.Open(_savedStorage);
    }

    public override void _Input(InputEvent e)
    {
        if (_moveBuilding == 0) return;
        if (e is InputEventKey { Pressed: true, Keycode: Key.Escape })
        {
            CancelMove();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (e is not InputEventMouseButton { Pressed: true } mb) return;
        if (_panel != null && _panel.Visible && _panel.GetGlobalRect().HasPoint(mb.Position)) return; // the panel's buttons
        if (mb.ButtonIndex == MouseButton.Right)
        {
            CancelMove();
            GetViewport().SetInputAsHandled();
        }
        else if (mb.ButtonIndex == MouseButton.Left)
        {
            if (_view.PickGround(mb.Position, out double x, out double z)) CommitMove(x, z);
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("overlays"); // 0.15 profiler
        if (_view == null || _session == null) return;
        var buildings = _session.Buildings;

        // Preview of the build menu.
        var ghost = PowerView.Ghost;
        Show(_rings[0], ghost, PreviewColor, null);

        // The building whose window is open (or whose area is being moved).
        Building selected = null;
        if (_moveBuilding != 0) selected = buildings.Get(_moveBuilding);
        if (selected == null && _hud != null)
        {
            if (_hud.Storage.IsOpen) selected = buildings.Get(_hud.Storage.BuildingId);
            if (selected == null && VillageWindow.Find(_hud) is { IsOpen: true } vw) selected = buildings.Get(vw.BuildingId);
        }
        if (_moveBuilding != 0 && selected == null) CancelMove(); // the building is gone (0.36: camera and windows come back)
        (double, double)? moveCentre = null;
        if (_moveBuilding != 0)
        {
            var mouse = _view.GetViewport().GetMousePosition();
            _mouseValid = _view.PickGround(mouse, out _mouseX, out _mouseZ);
            if (_mouseValid) moveCentre = ForestryRules.ClampCentre(selected, _mouseX, _mouseZ);
        }
        Show(_rings[1], selected, _moveBuilding != 0 ? MoveColor : SelectedColor, moveCentre);
        Show(_oldRing, _moveBuilding != 0 ? selected : null, OldColor, null); // where the area lies now
        ShowNeighbours(_moveBuilding != 0 ? selected : ghost, moveCentre, delta);

        var hover = _view.Player?.HoverBuilding;
        Show(_rings[2], hover != null && hover.Id != selected?.Id && ghost == null ? buildings.Get(hover.Id) ?? hover : null, HoverColor, null);

        UpdatePanel(selected);
    }

    void UpdatePanel(Building b)
    {
        if (_panel == null) return;
        bool show = b != null && ForestryRules.AreaMovable(b.Def) && b.Construction == null;
        _panelBuilding = show ? b.Id : 0;
        _panel.Visible = show && _moveBuilding != 0; // 0.36: only the hint while choosing; the button is in the building window
        if (!_panel.Visible) return;
        var def = BuildingDatabase.Get(b.Def);
        _title.Text = $"Arbeitsbereich festlegen · {def?.Name ?? b.Def}";
        _info.Text = KeyText.Resolve("Klicke auf den Boden: dort liegt die Mitte · {key:move} oder Mausrand: Kamera schieben · {key:command} oder Esc: abbrechen");
        _move.Text = "Abbrechen";
    }

    /// <summary>0.36: "Radius 16 m · 3 Setzlinge wachsen · 2 auf Lager" of a building's work area (building window).</summary>
    public static string AreaInfo(Building b, WorldSession session, double? radius = null) // 0.54: radius = the slider's while it is dragged
    {
        var def = BuildingDatabase.Get(b?.Def);
        if (def == null) return "";
        string text = $"Radius {radius ?? ForestryRules.AreaRadius(b):0} m (höchstens {ForestryRules.MaxAreaRadius(b, def):0} m)" + (b.Food?.AreaSet == true ? " · verschoben" : " · um das Gebäude"); // 0.38: radius set in the window
        if (b.Def == FoodRules.Forester && session?.Changes != null)
        {
            var (cx, cz) = ForestryRules.AreaCentre(b);
            double r = ForestryRules.AreaRadius(b) + 1; // 0.38
            int growing = session.Changes.Find((id, s) => ForestryRules.IsSapling(s) && Math.Sqrt((s.Plant.X - cx) * (s.Plant.X - cx) + (s.Plant.Z - cz) * (s.Plant.Z - cz)) <= r).Count;
            int stock = Net.GameAuthority.StoredCount(b, ForestryRules.SaplingBroadleaf) + Net.GameAuthority.StoredCount(b, ForestryRules.SaplingConifer);
            text += Plural.Text(growing, " · {0} Setzling wächst · {1} auf Lager", " · {0} Setzlinge wachsen · {1} auf Lager", stock);
        }
        return text;
    }

    /// <summary>Radius of the circle of a building (0 = none): the set one, the slider's while it is dragged.</summary>
    double RadiusOf(Building b) => b == null ? 0
        : b.Def == FoodRules.Fisher && _view.Fishers?.HasBoats(b) == true ? 0 // his boats fish far out, the circle would only mark the bank
        : b.Id != 0 && b.Id == PreviewBuilding && PreviewRadius > 0 ? PreviewRadius : ForestryRules.AreaRadius(b);

    void Show(Ring ring, Building b, Color color, (double X, double Z)? centre)
    {
        double r = RadiusOf(b);
        if (r <= 0)
        {
            ring.Node.Visible = false;
            return;
        }
        var (x, z) = centre ?? ForestryRules.AreaCentre(b);
        ring.Material.AlbedoColor = color;
        ring.Node.Visible = true;
        if (ring.Built && ring.X == x && ring.Z == z && ring.R == r && ring.OX == _view.OriginX && ring.OZ == _view.OriginZ) return;
        ring.X = x;
        ring.Z = z;
        ring.R = r;
        ring.OX = _view.OriginX;
        ring.OZ = _view.OriginZ;
        ring.Built = true;
        Draw(ring, x, z, r);
    }

    SurfaceMemo _ground;

    void Draw(Ring ring, double cx, double cz, double r)
    {
        var mesh = ring.Mesh;
        var gen = _view.Generator;
        if (_ground?.Generator != gen) _ground = gen == null ? null : new SurfaceMemo(gen); // 0.40: the ring of the building in the hand moves with every cell
        mesh.ClearSurfaces();
        Vector3 At(int i, double rr)
        {
            double a = i * Math.PI * 2 / Segments;
            double x = cx + Math.Cos(a) * rr, z = cz + Math.Sin(a) * rr;
            float y = gen != null ? Mathf.Max(_ground.Height(x, z), 0f) : 0f;
            return new Vector3((float)(x - _view.OriginX), y + Lift, (float)(z - _view.OriginZ));
        }
        mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        for (int i = 0; i < Segments; i++)
        {
            if (ring.Dashed && i % 4 >= 2) continue;
            Vector3 a = At(i, r - ring.Half), b = At(i, r + ring.Half), c = At(i + 1, r - ring.Half), d = At(i + 1, r + ring.Half);
            foreach (var v in new[] { a, b, c, c, b, d }) mesh.SurfaceAddVertex(v);
        }
        mesh.SurfaceEnd();
        if (ring.Half < Width || ring.Dashed) return; // the cross only marks the middle of the main circles
        // A small cross in the middle (only when the area is moved away from the building it matters).
        mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        float cy = gen != null ? Mathf.Max(TileBuilder.SurfaceHeight(gen, cx, cz), 0f) + Lift : Lift;
        var o = new Vector3((float)(cx - _view.OriginX), cy, (float)(cz - _view.OriginZ));
        foreach (var (dx, dz) in new[] { (1f, 0f), (0f, 1f) })
        {
            var along = new Vector3(dx, 0, dz) * 0.8f;
            var side = new Vector3(-dz, 0, dx) * 0.12f;
            mesh.SurfaceAddVertex(o - along - side);
            mesh.SurfaceAddVertex(o + along - side);
            mesh.SurfaceAddVertex(o + along + side);
            mesh.SurfaceAddVertex(o - along - side);
            mesh.SurfaceAddVertex(o + along + side);
            mesh.SurfaceAddVertex(o - along + side);
        }
        mesh.SurfaceEnd();
    }
}
