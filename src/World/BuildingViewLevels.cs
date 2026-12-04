using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// Levels in the building view (roadmap stage 11, concept K21): heights of platforms, stairs and
/// buildings on platforms, and hiding of upper levels. Automatic: while the local figure stands on
/// level 0 or −1 under a platform, everything from level +1 up within <see cref="FadeRadius"/>
/// metres becomes see-through. Manual: PageUp/PageDown ("Ebene hoch/runter", outside build mode)
/// cycle the view filter „Alle Ebenen“ → „bis Ebene 0“ → „bis Ebene −1“; filtered levels are
/// hidden. Faded and hidden buildings cannot be clicked.
/// </summary>
public partial class BuildingView
{
    public enum LevelFilter { All, UpToGround, UpToCellar }

    /// <summary>Distance (m) around the figure in which upper levels fade while it stands below.</summary>
    public const float FadeRadius = 3.5f;
    const float FadeTransparency = 0.82f;

    /// <summary>Manual view filter (shared by the HUD label).</summary>
    public static LevelFilter Filter { get; private set; }
    /// <summary>Ticks (ms) of the last filter change (the HUD label shows a change for a moment).</summary>
    public static ulong FilterChangedMsec { get; private set; }

    public static string FilterText => Filter switch
    {
        LevelFilter.UpToGround => "Ansicht: bis Ebene 0",
        LevelFilter.UpToCellar => "Ansicht: bis Ebene −1",
        _ => "Ansicht: Alle Ebenen",
    };

    static int? FilterLimit => Filter switch
    {
        LevelFilter.UpToGround => 0,
        LevelFilter.UpToCellar => -1,
        _ => null,
    };

    /// <summary>Steps the filter: down = show fewer levels, up = more (clamped).</summary>
    public static void StepFilter(bool down)
    {
        int i = Mathf.Clamp((int)Filter + (down ? 1 : -1), 0, 2);
        Filter = (LevelFilter)i;
        FilterChangedMsec = Time.GetTicksMsec();
    }

    public static void ResetFilter()
    {
        Filter = LevelFilter.All;
        FilterChangedMsec = 0;
    }

    bool _replaceAll;
    /// <summary>Per building: 0 = shown, 1 = faded (figure below), 2 = hidden (view filter).</summary>
    readonly Dictionary<long, int> _levelState = new();

    /// <summary>True if the building is see-through because the figure stands below it.</summary>
    public bool IsFaded(long id) => _levelState.TryGetValue(id, out int s) && s == 1;
    /// <summary>True if the view filter hides the building.</summary>
    public bool IsHidden(long id) => _levelState.TryGetValue(id, out int s) && s == 2;

    bool Pickable(Building b) => !_levelState.TryGetValue(b.Id, out int s) || s == 0;

    float Ground(double x, double z) => TileBuilder.SurfaceHeight(_view.Generator, x, z);

    /// <summary>Height of a building's origin: platform floor, stairs bottom, the platform floor it stands on, or the ground.</summary>
    float BaseHeight(Building b, BuildingDef def, out float scaleY)
    {
        scaleY = 1f;
        var f = b.GetFootprint(def);
        if (LevelRules.IsPlatform(def)) return LevelRules.FloorOf(b, def, Ground);
        if (CellarRules.IsCellar(def)) return LevelRules.StairEnds(_store, b, def, Ground).Bottom; // model reaches down itself
        if (b.Level < 0) return CellarFloorUnder(f) ?? GroundOf(f) + b.Level * LevelRules.Height;
        if (LevelRules.IsConnector(def))
        {
            var (bottom, top) = LevelRules.StairEnds(_store, b, def, Ground);
            scaleY = Mathf.Clamp((top - bottom) / LevelRules.Height, 0.3f, 3f);
            return bottom;
        }
        if (b.Level >= 1) return LevelRules.SupportHeight(_store, b, def, Ground) ?? GroundOf(f) + b.Level * LevelRules.Height;
        return GroundOf(f) + Mathf.Min(b.Level, 0) * LevelRules.Height;
    }

    void PlaceBuilding(Node3D node, Building b)
    {
        var def = BuildingDatabase.Get(b.Def);
        var f = b.GetFootprint(def);
        float y = BaseHeight(b, def, out float sy);
        node.Position = new Vector3((float)(f.CenterX - _view.OriginX), y, (float)(f.CenterZ - _view.OriginZ));
        // Quarter turns clockwise seen from above = negative yaw.
        node.Rotation = new Vector3(0f, -b.Rotation * Mathf.Pi * 0.5f, 0f);
        node.Scale = new Vector3(1f, sy, 1f);
    }

    /// <summary>Lower end of the pick and highlight box (platforms: just below the deck).</summary>
    float PickBase(Building b, BuildingDef def)
    {
        float y = BaseHeight(b, def, out _);
        return LevelRules.IsPlatform(def) ? y - 0.25f : y;
    }

    void UpdateLevelVisibility(double delta)
    {
        if (_view == null || _store == null) return;
        var p = _view.Player;
        bool below = false;
        double px = 0, pz = 0;
        if (p != null && IsInstanceValid(p) && p.Level <= 0)
        {
            px = p.WorldX;
            pz = p.WorldZ;
            foreach (var (b, _) in _nodes.Values)
            {
                var def = BuildingDatabase.Get(b.Def);
                if (LevelRules.TopLevel(b, def) >= 1 && !LevelRules.IsConnector(def) && b.GetFootprint(def).DistanceTo(px, pz) < 0.6)
                {
                    below = true;
                    break;
                }
            }
        }
        bool inCellar = p != null && IsInstanceValid(p) && p.Level < 0;
        UpdateCellarCut(p, inCellar);
        int? limit = FilterLimit;
        foreach (var (b, node) in _nodes.Values)
        {
            var def = BuildingDatabase.Get(b.Def);
            int top = LevelRules.TopLevel(b, def);
            int state = limit is { } l && top > l ? 2
                : ((below && top >= 1) || (inCellar && top >= 0 && !CellarRules.IsCellar(def))) && b.GetFootprint(def).DistanceTo(px, pz) < FadeRadius ? 1 : 0;
            int old = _levelState.TryGetValue(b.Id, out int o) ? o : 0;
            if (state == old) continue;
            _levelState[b.Id] = state;
            node.Visible = state != 2;
            SetTransparency(node, state == 1 ? FadeTransparency : 0f);
            if (state != 0 && _highlighted != null && _highlighted.Id == b.Id) SetHighlight(null, false);
        }
    }

    static void SetTransparency(Node node, float value)
    {
        if (node is GeometryInstance3D g) g.Transparency = value;
        foreach (var child in node.GetChildren()) SetTransparency(child, value);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!InputMap.HasAction("level_up") || !InputMap.HasAction("level_down")) return;
        bool up = e.IsActionPressed("level_up"), down = e.IsActionPressed("level_down");
        if (!up && !down) return;
        var p = _view?.Player;
        if (p == null || !IsInstanceValid(p) || !p.InputEnabled || p.InBuildMode) return; // build mode: the build menu changes the build level
        StepFilter(down);
        GetViewport().SetInputAsHandled();
    }
}
