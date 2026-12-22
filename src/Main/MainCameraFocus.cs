using System;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks;

// 0.37: the camera point (CameraFocusRules, GameAuthority.CameraFocus.cs). Every frame in game Main checks where the
// camera looks (the rig's focus on the ground, free camera included) and reports it to the authority with a
// CameraFocusCommand when it moved (at most twice a second, sooner after a jump) or when the zoom crossed
// CameraFocusRules.MaxZoomDistance (then Far = true: no camera point, the far view stays coarse). Single player, host
// and guests send it the same way; the authority limits it (anti-spying) and simulates/syncs the units around it.
public partial class Main
{
    double _camSince = double.MaxValue, _camX = double.NaN, _camZ = double.NaN;
    bool _camFar;
    object _camSession;

    /// <summary>Tests: no camera reports while set (the MP step sends a forged spying point itself).</summary>
    bool _camReportsPaused;

    /// <summary>Camera reports sent by this client (tour checks).</summary>
    public int CameraReportsSent { get; private set; }

    void TickCameraFocus(double delta)
    {
        if (_session?.Actions == null || _world?.Rig == null || _camReportsPaused) return;
        if (!ReferenceEquals(_camSession, _session))
        {
            _camSession = _session; // a new world or connection: report at once
            ResetCameraFocus();
        }
        _camSince += delta;
        double x = _world.FocusWorldX, z = _world.FocusWorldZ;
        if (!double.IsFinite(x) || !double.IsFinite(z)) return;
        bool far = CameraFocusRules.TooFar(_world.Rig.Distance);
        double moved = double.IsNaN(_camX) ? double.MaxValue : Math.Sqrt((x - _camX) * (x - _camX) + (z - _camZ) * (z - _camZ));
        if (far && moved < CameraFocusRules.MinMoveFar) moved = 0; // 0.47.1: a far view moves its point too (units and regions of guests)
        if (!CameraFocusRules.ReportDue(_camSince, moved, far != _camFar || double.IsNaN(_camX))) return;
        SendCameraFocus(x, z, far);
    }

    void SendCameraFocus(double x, double z, bool far)
    {
        _camSince = 0;
        _camX = x;
        _camZ = z;
        _camFar = far;
        CameraReportsSent++;
        _session.Actions.Send(new CameraFocusCommand(Math.Round(x, 1), Math.Round(z, 1), far));
    }

    /// <summary>The next frame reports the camera at once.</summary>
    void ResetCameraFocus()
    {
        _camSince = double.MaxValue;
        _camX = _camZ = double.NaN;
        _camFar = false;
    }
}
