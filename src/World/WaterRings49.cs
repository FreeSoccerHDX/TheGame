using Godot;

namespace Gnomeworks.World;

/// <summary>
/// 0.49: tells the water shader (shaders/water.gdshader) where figures stand or swim in it: no shore foam on their bodies, a
/// narrow ring of ripples around them instead. The hero and the other players near him, at most <see cref="Max"/>.
/// </summary>
public sealed class WaterRings
{
    const int Max = 8;
    const float Deep = 0.12f, SwimRadius = 0.40f, WadeRadius = 0.26f, Reach = 120f;
    static readonly StringName Param = "swimmers", CountParam = "swimmer_count";
    readonly Vector4[] _at = new Vector4[Max];
    int _count, _sent = -1;

    /// <summary>Figures with a ring now (tests).</summary>
    public int Count => _count;

    public void Update(WorldView view)
    {
        _count = 0;
        if (view.Player is { InCave: false } p) Add(view, p.WorldX, p.WorldZ, p.Elevation, p.Swimming, p.GroundSpeed);
        if (view.Remotes != null)
            foreach (var (x, z, y, swims, speed) in view.Remotes.InWater()) Add(view, x, z, y, swims, speed);
        if (_count == 0 && _sent == 0) return;
        if (_count > 0) TerrainMaterials.Water.SetShaderParameter(Param, _at);
        if (_count != _sent) TerrainMaterials.Water.SetShaderParameter(CountParam, _sent = _count);
    }

    void Add(WorldView view, double x, double z, float feet, bool swims, float speed)
    {
        if (_count >= Max || !swims && feet > -Deep) return;
        var at = new Vector2((float)(x - view.OriginX), (float)(z - view.OriginZ));
        if (at.DistanceTo(new Vector2(view.Rig.Focus.X, view.Rig.Focus.Z)) > Reach) return;
        _at[_count++] = new Vector4(at.X, at.Y, swims ? SwimRadius : WadeRadius, Mathf.Clamp(speed / 3f, 0f, 1f));
    }
}
