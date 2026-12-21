using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks;

// 0.47 (package A) "Vogelschau" (Game/WideCamera47.cs): while the local team has the research, the free camera's focus is
// kept on the clan's land (hero circle or 150 m around an own building) instead of the hero circle. The buildings are
// collected twice a second (cheap: one footprint per building, no allocation once the list has its size). Loading around
// the camera needs nothing new here: the terrain streams around the camera, the camera point (MainCameraFocus.cs) brings
// the exact simulation and, for guests, the regions and units around it; WorldView rebases on the free camera's focus.
public partial class Main
{
    readonly List<WideCameraRules.Anchor> _wideAnchors = new();
    double _wideRefresh;
    System.Func<Vector3, Vector3, Vector3> _wideBounds;

    /// <summary>True while the local team has "Vogelschau" (tests).</summary>
    public bool LocalWideCamera => _session != null && WideCameraRules.Has(_session.Tech?.Of(VillageRules.LocalTeam));

    void TickWideCamera(double delta)
    {
        var rig = _world?.Rig;
        if (rig == null) return;
        if (!LocalWideCamera)
        {
            if (rig.FreeBounds != null)
            {
                rig.FreeBounds = null;
                rig.FreeAnchors = null;
            }
            return;
        }
        _wideRefresh -= delta;
        if (_wideRefresh <= 0 || rig.FreeBounds == null)
        {
            _wideRefresh = 0.5;
            WideCameraRules.CollectAnchors(_session.Buildings?.All, VillageRules.LocalTeam, _wideAnchors);
        }
        if (rig.FreeBounds == null)
        {
            rig.FreeBounds = _wideBounds ??= WideBounds;
            rig.FreeAnchors = _wideAnchors;
        }
    }

    /// <summary>Refreshes the land of the wide free camera at once (tests after placing a building).</summary>
    void RefreshWideCamera() => _wideRefresh = 0;

    Vector3 WideBounds(Vector3 focus, Vector3 hero)
    {
        var w = _world;
        if (w?.Rig == null) return focus;
        double ox = w.OriginX, oz = w.OriginZ;
        var (x, z, _) = WideCameraRules.Clamp(focus.X + ox, focus.Z + oz, hero.X + ox, hero.Z + oz, w.Rig.FreeRadius, _wideAnchors);
        return new Vector3((float)(x - ox), focus.Y, (float)(z - oz));
    }
}
