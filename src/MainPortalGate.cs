using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.40 a hero's portal journey on the client (rules src/Game/PortalGate.cs, authority src/Net/GameAuthority.PortalGate.cs):
// PortalGateEvent "start" shows light and sound at both portals for everybody (World/PortalFx.cs); for the own hero the
// window closes, he walks into the gate by himself and the ground at the target is loaded ahead. At the departure a veil
// covers the jump until that ground is there (at most VeilMaxSeconds), then it fades. "closed": the gate took him but has no
// way for him, the window opens.
public partial class Main
{
    /// <summary>Longest time the veil waits for the ground at the target.</summary>
    const double VeilMaxSeconds = 3.0;
    const float VeilFadeSeconds = 0.7f;

    readonly Dictionary<int, PortalFx> _portalFx = new();
    ColorRect _portalVeil;
    double _veilHold;
    (double X, double Z)? _veilFor;
    /// <summary>Seconds the veil covered the last own arrival, and whether the ground was loaded then (tests).</summary>
    double _portalVeilSeconds;
    bool _portalVeilReady;

    PortalFx FxOf(int netId) => _portalFx.TryGetValue(netId, out var fx) && IsInstanceValid(fx) && !fx.IsQueuedForDeletion() ? fx : null;
    bool IsOwnTrip(int netId) => netId != 0 && netId == _portalActions?.LocalNetId && _world?.Player != null;

    /// <summary>A new world (BindPortals): nothing left over from the last one.</summary>
    void ResetPortalGate()
    {
        foreach (var fx in _portalFx.Values)
            if (IsInstanceValid(fx) && !fx.IsQueuedForDeletion()) fx.QueueFree();
        _portalFx.Clear();
        _veilFor = null;
        if (_portalVeil != null && IsInstanceValid(_portalVeil)) _portalVeil.Visible = false;
    }

    void OnPortalGate(PortalGateEvent g)
    {
        var from = _session.Buildings.Get(g.From);
        bool own = IsOwnTrip(g.NetId);
        switch (g.Op)
        {
            case "start":
                FxOf(g.NetId)?.Cancel();
                var to = _session.Buildings.Get(g.To);
                _portalFx[g.NetId] = PortalFx.Start(_world, g.NetId, from, to, g.Seconds);
                if (!own) return;
                PortalWindow.Find(_hud)?.Close();
                if (to != null) _world.Terrain.Ahead = PortalGateRules.Middle(to, BuildingDatabase.Get(to.Def));
                if (from != null && !PortalGateRules.Takes(from, BuildingDatabase.Get(from.Def), _world.Player.WorldX, _world.Player.WorldZ)) _world.Player.WalkIntoPortal(from);
                break;
            case "cancel":
                FxOf(g.NetId)?.Cancel();
                _portalFx.Remove(g.NetId);
                if (own) _world.Terrain.Ahead = null;
                break;
            case "closed":
                if (!own || from == null) return;
                _world.Player.ClearTarget();
                PortalUsed(from, BuildingDatabase.Get(from.Def));
                break;
        }
    }

    /// <summary>The trip happened: both ends flare. Null = no journey shown here (a unit, or joined in between).</summary>
    PortalFx PortalDeparted(PortalTravelEvent t)
    {
        if (t.NetId == 0 || FxOf(t.NetId) is not { Warming: true } fx) return null;
        fx.Depart();
        _portalFx.Remove(t.NetId);
        return fx;
    }

    /// <summary>The own hero stands at the target: the veil hides the jump until the ground there is loaded.</summary>
    void PortalArrived(PortalTravelEvent t)
    {
        _veilFor = (t.X, t.Z);
        _world.Terrain.Ahead = _veilFor; // until the camera's own plan covers it
        _veilHold = 0;
        if (_portalVeil == null || !IsInstanceValid(_portalVeil))
        {
            var layer = new CanvasLayer { Name = "PortalVeil", Layer = 5 }; // above the world, below the interface (10)
            AddChild(layer);
            layer.AddChild(_portalVeil = new ColorRect { MouseFilter = Control.MouseFilterEnum.Ignore });
            _portalVeil.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        }
        _portalVeil.Color = VeilColor(1f);
        _portalVeil.Visible = true;
    }

    /// <summary>Soft blue-violet instead of white: no hard flash, also at night.</summary>
    static Color VeilColor(float a) => new(0.30f, 0.32f, 0.60f, a);

    /// <summary>Every frame (Main._Process).</summary>
    void TickPortalVeil(double delta)
    {
        if (_portalVeil == null || !IsInstanceValid(_portalVeil) || !_portalVeil.Visible) return;
        if (_veilFor is { } at)
        {
            _veilHold += delta;
            bool ready = _world?.Terrain == null || _world.Terrain.ReadyAt(at.X, at.Z);
            if (_veilHold < 0.12 || (!ready && _veilHold < VeilMaxSeconds)) return;
            _portalVeilSeconds = _veilHold;
            _portalVeilReady = ready;
            _veilFor = null;
            if (_world?.Terrain != null) _world.Terrain.Ahead = null;
            return;
        }
        float a = _portalVeil.Color.A - (float)delta / VeilFadeSeconds;
        _portalVeil.Color = VeilColor(Mathf.Max(a, 0f));
        if (a <= 0f) _portalVeil.Visible = false;
    }
}
