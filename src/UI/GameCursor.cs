using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.13: game-styled mouse cursors instead of the OS ones (menus and in game). The images come from
/// tools/generate_cursors.py (assets/cursors/&lt;name&gt;_&lt;size&gt;.png, drawn on a 32-unit grid; the
/// hotspots below use the same grid and must match the generator's table).
/// </summary>
/// <remarks>
/// Godot shows a cursor per <see cref="Input.CursorShape"/>; every shape the UI uses gets its image once
/// (and again when the UI scale changes). Only the image of the <see cref="Input.CursorShape.Arrow"/> shape
/// changes at run time: over the world it shows what a click would do there (axe over trees, pickaxe over
/// rocks, hand over usable buildings / piles / own workers, hammer over construction sites, a flag where
/// selected workers would walk, a blocked arrow on an invalid build spot); over an enabled button that keeps
/// the default arrow shape it shows the pointing hand. The world state is read from the hover the player
/// character already computes (<see cref="PlayerCharacter.HoverNode"/> etc., refreshed about 15× a second)
/// and from the build ghost (<see cref="BuildingView.GhostOkShown"/>); only the worker pick (a screen-space distance test) runs here,
/// at the same rate. The image is swapped only when the choice changes.
/// </remarks>
public partial class GameCursor : Node
{
    /// <summary>Sizes written by the generator (pixels; Godot allows up to 256).</summary>
    public static readonly int[] Sizes = { 32, 40, 48, 64 };
    const float Grid = 32f;

    /// <summary>Hotspots in units of the 32 grid (same as HOTSPOTS in tools/generate_cursors.py).</summary>
    static readonly Dictionary<string, Vector2> Hotspots = new()
    {
        ["arrow"] = new(3, 2), ["hand"] = new(12, 2), ["grab"] = new(15, 5), ["ibeam"] = new(16, 16),
        ["move"] = new(16, 16), ["busy"] = new(3, 2), ["wait"] = new(16, 16), ["forbidden"] = new(16, 16),
        ["axe"] = new(3, 15), ["pickaxe"] = new(7, 7), ["hammer"] = new(7, 7), ["movehere"] = new(8, 29),
        ["build_blocked"] = new(3, 2), ["resize_h"] = new(16, 16), ["resize_v"] = new(16, 16),
        ["resize_d1"] = new(16, 16), ["resize_d2"] = new(16, 16),
        ["attack"] = new(3, 3),
    };

    /// <summary>Images of the fixed shapes (the Arrow shape is chosen per frame).</summary>
    static readonly (Input.CursorShape Shape, string Image)[] FixedShapes =
    {
        (Input.CursorShape.PointingHand, "hand"), (Input.CursorShape.Ibeam, "ibeam"),
        (Input.CursorShape.Drag, "grab"), (Input.CursorShape.CanDrop, "grab"), (Input.CursorShape.Move, "move"),
        (Input.CursorShape.Busy, "busy"), (Input.CursorShape.Wait, "wait"), (Input.CursorShape.Forbidden, "forbidden"),
        (Input.CursorShape.Hsize, "resize_h"), (Input.CursorShape.Hsplit, "resize_h"),
        (Input.CursorShape.Vsize, "resize_v"), (Input.CursorShape.Vsplit, "resize_v"),
        (Input.CursorShape.Fdiagsize, "resize_d1"), (Input.CursorShape.Bdiagsize, "resize_d2"),
    };

    /// <summary>The running world (null in the menu).</summary>
    public Func<WorldView> World { get; set; }
    /// <summary>The build menu of the HUD.</summary>
    public Func<BuildMenu> Build { get; set; }
    /// <summary>True while the game is being played (not paused, not in the menu).</summary>
    public Func<bool> Playing { get; set; }
    /// <summary>True while a world loads (hourglass).</summary>
    public Func<bool> Loading { get; set; }

    /// <summary>Image currently shown for the Arrow shape ("arrow", "axe", "hammer", ...).</summary>
    public string ArrowImage { get; private set; } = "";
    /// <summary>Image the player sees right now: the hovered control's shape or <see cref="ArrowImage"/>.</summary>
    public string Active { get; private set; } = "arrow";
    /// <summary>Pixel size of the images in use.</summary>
    public int Size { get; private set; }
    /// <summary>False without a display (headless): nothing is set.</summary>
    public bool Enabled { get; private set; }

    readonly Dictionary<string, Texture2D> _textures = new();
    /// <summary>0.40: the pictures in main memory. Given a texture, Godot reads it back from the graphics card at every change of the cursor: 5..12 ms each time the build preview turned red or the pointer reached a tree.</summary>
    readonly Dictionary<string, Image> _images = new();
    Unit _hoverUnit;
    double _unitTimer;

    public override void _Ready()
    {
        Enabled = DisplayServer.GetName() != "headless";
        if (!Enabled) return;
        ProcessMode = ProcessModeEnum.Always;
        UiScale.Changed += OnScaleChanged;
        ApplyAll();
    }

    public override void _ExitTree()
    {
        UiScale.Changed -= OnScaleChanged;
        if (!Enabled) return;
        // Hand the textures back before the rendering server shuts down (else they leak at exit).
        Input.SetCustomMouseCursor(null, Input.CursorShape.Arrow);
        foreach (var (shape, _) in FixedShapes) Input.SetCustomMouseCursor(null, shape);
        foreach (var tex in _textures.Values) tex?.Dispose();
        _textures.Clear();
        foreach (var picture in _images.Values) picture?.Dispose();
        _images.Clear();
        ArrowImage = "";
    }

    void OnScaleChanged()
    {
        if (SizeFor(UiScale.Factor) != Size) ApplyAll();
    }

    /// <summary>Cursor size for a UI scale factor: 32 px at 100 % and below, then the next generated size.</summary>
    public static int SizeFor(float factor)
    {
        float want = Grid * Mathf.Max(1f, factor);
        int best = Sizes[0];
        foreach (int s in Sizes)
            if (Mathf.Abs(s - want) < Mathf.Abs(best - want)) best = s;
        return best;
    }

    void ApplyAll()
    {
        Size = SizeFor(UiScale.Factor);
        foreach (var (shape, image) in FixedShapes) Set(image, shape);
        string arrow = ArrowImage.Length > 0 ? ArrowImage : "arrow";
        ArrowImage = "";
        SetArrow(arrow);
    }

    void Set(string image, Input.CursorShape shape)
    {
        string key = $"{image}_{Size}";
        if (!_images.TryGetValue(key, out var picture)) _images[key] = picture = Texture(image, Size)?.GetImage();
        if (picture == null) return;
        var hs = Hotspots.TryGetValue(image, out var h) ? h : Vector2.Zero;
        Input.SetCustomMouseCursor(picture, shape, (hs * Size / Grid).Round());
    }

    Texture2D Texture(string image, int size)
    {
        string key = $"{image}_{size}";
        if (!_textures.TryGetValue(key, out var tex))
        {
            string path = $"res://assets/cursors/{key}.png";
            tex = ResourceLoader.Exists(path) ? GD.Load<Texture2D>(path) : null;
            if (tex == null) GD.PushWarning($"cursor image missing: {path}");
            _textures[key] = tex;
        }
        return tex;
    }

    void SetArrow(string image)
    {
        if (image == ArrowImage) return;
        ArrowImage = image;
        Set(image, Input.CursorShape.Arrow);
    }

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("ui"); // 0.15 profiler
        if (!Enabled) return;
        _unitTimer -= delta;
        var vp = GetViewport();
        var world = World?.Invoke();
        var p = world != null && IsInstanceValid(world) ? world.Player : null;
        // Tests aim without the real mouse (as the hover and the build preview do): no control hover then.
        bool aimed = p != null && IsInstanceValid(p) && p.AimOverride != null || Build?.Invoke()?.PointerOverride != null;
        var hovered = aimed ? null : vp.GuiGetHoveredControl();
        string image;
        if (hovered != null)
        {
            var shape = hovered.MouseDefaultCursorShape;
            image = ForControl(hovered);
            Active = shape == Control.CursorShape.Arrow ? image : ImageOf((Input.CursorShape)shape) ?? "arrow";
        }
        else
        {
            image = Loading?.Invoke() == true ? "wait" : ForWorld(world, p, vp);
            Active = image;
        }
        SetArrow(image);
    }

    /// <summary>Image of a fixed shape, or null if it keeps the OS cursor.</summary>
    public static string ImageOf(Input.CursorShape shape)
    {
        if (shape == Input.CursorShape.Arrow) return "arrow";
        foreach (var (s, img) in FixedShapes)
            if (s == shape) return img;
        return null;
    }

    /// <summary>
    /// Arrow-shape image for a hovered control: the pointing hand over an enabled button that keeps the
    /// default arrow shape (also when a pass-through child of it is hovered), else the arrow.
    /// </summary>
    public static string ForControl(Control c)
    {
        for (int i = 0; c != null && i < 4; i++)
        {
            if (c is BaseButton b) return !b.Disabled && b.MouseDefaultCursorShape == Control.CursorShape.Arrow ? "hand" : "arrow";
            if (c.MouseFilter != Control.MouseFilterEnum.Pass) break;
            c = c.GetParent() as Control;
        }
        return "arrow";
    }

    /// <summary>Image over the world (no control hovered) from the hover the player character already keeps.</summary>
    string ForWorld(WorldView world, PlayerCharacter p, Viewport vp)
    {
        if (Playing?.Invoke() != true || p == null || !IsInstanceValid(p) || !p.InputEnabled) return "arrow";
        var menu = Build?.Invoke();
        if (p.InBuildMode && menu != null)
        {
            if (menu.Current == BuildMenu.Mode.Place)
                return world.Buildings is { GhostVisible: true, GhostOkShown: false } ? "build_blocked" : "arrow";
            return p.HoverBuilding != null ? "hammer" : p.HoverNode is { } mark ? mark.IsTree ? "axe" : "pickaxe" : "arrow"; // tear down; 0.39: mark
        }
        var units = world.Units;
        if (units != null && _unitTimer <= 0)
        {
            _unitTimer = 0.066;
            var screen = p.AimOverride ?? vp.GetMousePosition();
            var u = units.PickUnit(screen);
            _hoverUnit = u != null && u.Team == units.LocalTeam ? u : null;
        }
        if (units == null) _hoverUnit = null;
        if (units?.HoverEnemy != null) return p.Who.ShipsOnly ? "arrow" : "attack";
        if (_hoverUnit != null) return "grab";
        if (units?.Dragging == true) return "arrow";
        // Otherwise the image of what the right click does now, for the hero or the selection (ClickCommands).
        bool hero = p.Who.Hero;
        return p.HoverCommand switch
        {
            ClickCommand.Attack or ClickCommand.Siege => "attack",
            ClickCommand.Gather => p.HoverNode is { IsTree: true } ? "axe" : "pickaxe",
            ClickCommand.Build or ClickCommand.Repair or ClickCommand.Demolish => "hammer",
            ClickCommand.Walk or ClickCommand.Sail when !hero => "movehere",
            ClickCommand.Walk or ClickCommand.Sail or ClickCommand.None => p.HoverBuilding is { } b && PlayerCharacter.HasWindow(b, BuildingDatabase.Get(b.Def)) ? "hand" : "arrow",
            _ => "grab",
        };
    }
}
