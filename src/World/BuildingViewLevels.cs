using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// Levels in the building view (roadmap stage 11, concept K21): heights of platforms, stairs and
/// buildings on platforms, and fading of upper levels: while the local figure stands on level 0
/// under a platform, everything from level +1 up within <see cref="FadeRadius"/> metres becomes
/// see-through and cannot be clicked. (The manual view filter on PageUp/PageDown and the cellar
/// were removed in 0.10.)
/// </summary>
public partial class BuildingView
{
    /// <summary>Distance (m) around the figure in which upper levels fade while it stands below.</summary>
    public const float FadeRadius = 3.5f;
    const float FadeTransparency = 0.82f;

    bool _replaceAll;
    /// <summary>Per building: 0 = shown, 1 = faded (figure below).</summary>
    readonly Dictionary<long, int> _levelState = new();

    /// <summary>True if the building is see-through because the figure stands below it.</summary>
    public bool IsFaded(long id) => _levelState.TryGetValue(id, out int s) && s == 1;

    bool Pickable(Building b) => !_levelState.TryGetValue(b.Id, out int s) || s == 0;

    float Ground(double x, double z) => TileBuilder.SurfaceHeight(_view.Generator, x, z);

    /// <summary>Height of a building's origin: platform floor, stairs bottom, the platform floor it stands on, or the ground.</summary>
    float BaseHeight(Building b, BuildingDef def, out float scaleY)
    {
        scaleY = 1f;
        var f = b.GetFootprint(def);
        if (LevelRules.IsPlatform(def)) return LevelRules.FloorOf(b, def, Ground);
        if (LevelRules.IsConnector(def))
        {
            var (bottom, top) = LevelRules.StairEnds(_store, b, def, Ground);
            scaleY = Mathf.Clamp((top - bottom) / LevelRules.Height, 0.3f, 3f);
            return bottom;
        }
        if (b.Level >= 1) return LevelRules.SupportHeight(_store, b, def, Ground) ?? GroundOf(f) + b.Level * LevelRules.Height;
        if (HasFoundation(b, def)) return Foundations.Floor(f, Ground); // on the highest ground point, a plinth below (BuildingViewFoundation.cs)
        return GroundOf(f) + Mathf.Min(b.Level, 0) * LevelRules.Height;
    }

    void PlaceBuilding(Node3D node, Building b)
    {
        var def = BuildingDatabase.Get(b.Def);
        var f = b.GetFootprint(def);
        float y = BaseHeight(b, def, out float sy);
        _baseCache[b.Id] = (b, y); // 0.31: picking reuses the placed height
        node.Position = new Vector3((float)(f.CenterX - _view.OriginX), y, (float)(f.CenterZ - _view.OriginZ));
        // Quarter turns clockwise seen from above = negative yaw.
        node.Rotation = new Vector3(0f, -Mathf.DegToRad(BuildAngle.Degrees(b.Rotation)), 0f); // 0.36: gates also at 45°
        UpdateDiagonalGate(node, b, def); // 0.36 (BuildingViewDiagonal.cs)
        node.Scale = new Vector3(1f, sy, 1f);
        BuildingModels.FitToFootprint(node.GetNodeOrNull<Node3D>("Model"), def); // 0.37: a size change (conversion) rescales the model
        UpdateSupports(node, b, def, y, sy);
        // 0.35: a finished mine at a cliff is set into the face (MineModels.SetIntoCliff); not the preview.
        if (MineRules.IsMine(def) && node != _ghost && b.Construction == null && _view?.Generator is { } gen)
            MineModels.SetIntoCliff(node, MineRules.FaceRise(b, def, (gx, gz) => gen.Height(gx, gz)) - (y - gen.Height(f.CenterX, f.CenterZ)),
                BuildingSizeRules.ModelScale(def, string.IsNullOrEmpty(def.Model) ? def.Id : def.Model)); // 0.37: the bigger mine (5×4: the model keeps its 0.36 size, scale 1)
    }

    /// <summary>Lower end of the pick and highlight box (platforms: just below the deck).</summary>
    float PickBase(Building b, BuildingDef def)
    {
        // 0.31: the height the building was placed at (PlaceBuilding). Computing it samples the ground
        // over the whole footprint; for every building on every hover update (15 per second) that cost
        // up to 11 ms per update with 80 buildings (profiler: Held › Zeiger-Ziel › Gebäude unter Zeiger).
        float y;
        if (_baseCache.TryGetValue(b.Id, out var c) && ReferenceEquals(c.B, b)) y = c.Y;
        else
        {
            y = BaseHeight(b, def, out _);
            _baseCache[b.Id] = (b, y);
        }
        return LevelRules.IsPlatform(def) ? y - 0.25f : y;
    }

    /// <summary>0.31: base height per building as last placed (the mirror replaces the object on every change, so a new object misses).</summary>
    readonly Dictionary<long, (Building B, float Y)> _baseCache = new();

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
        foreach (var (b, node) in _nodes.Values)
        {
            var def = BuildingDatabase.Get(b.Def);
            int top = LevelRules.TopLevel(b, def);
            int state = below && top >= 1 && b.GetFootprint(def).DistanceTo(px, pz) < FadeRadius ? 1 : 0;
            int old = _levelState.TryGetValue(b.Id, out int o) ? o : 0;
            if (state == old) continue;
            _levelState[b.Id] = state;
            SetTransparency(node, state == 1 ? FadeTransparency : 0f);
            if (state != 0 && _highlighted != null && _highlighted.Id == b.Id) SetHighlight(null, false);
        }
    }

    static void SetTransparency(Node node, float value)
    {
        if (node is GeometryInstance3D g) g.Transparency = value;
        foreach (var child in node.GetChildren()) SetTransparency(child, value);
    }
}
