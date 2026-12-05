using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.World;

/// <summary>
/// 0.14: health bars over the heroes (the own one and remote players), drawn by the same overlay and in the same
/// look as the bars of workers and enemies (UnitViewCombat.cs). A bar appears only when the hero takes damage
/// (its health drops) and fades out <see cref="PlayerBarSeconds"/> after the last hit; healing alone shows none.
/// The own hero's health comes from the local vitals, the others' from PlayerHealthEvents (the authority sends
/// them on change only, GameAuthority.PlayerHealth.cs).
/// </summary>
public partial class UnitView
{
    /// <summary>Seconds a hero's bar stays after the last hit (the last of them fading out).</summary>
    public const double PlayerBarSeconds = 4.0, PlayerBarFade = 1.0;
    /// <summary>Height of the bar over the hero's feet (m): over the head, below the name tag of remote players.</summary>
    const float PlayerBarHeight = 1.95f;

    sealed class HeroBar
    {
        public float Health = PlayerVitals.Max;
        public double ShowUntil;
    }

    readonly Dictionary<int, HeroBar> _heroBars = new();
    double _heroClock;

    /// <summary>Heroes' bars drawn in the last frame (tests).</summary>
    public int PlayerBarsShown { get; private set; }

    /// <summary>The share of health a hero's bar shows right now, or null when it is hidden (tests).</summary>
    public float? PlayerBarFraction(int netId) =>
        _heroBars.TryGetValue(netId, out var b) && b.ShowUntil > _heroClock ? b.Health / PlayerVitals.Max : null;

    HeroBar BarOf(int netId)
    {
        if (!_heroBars.TryGetValue(netId, out var b)) _heroBars[netId] = b = new HeroBar();
        return b;
    }

    void SetHeroHealth(int netId, float health)
    {
        var b = BarOf(netId);
        if (health < b.Health - 0.01f) b.ShowUntil = _heroClock + PlayerBarSeconds; // a hit: show (again)
        b.Health = health;
    }

    void OnPlayerHealth(PlayerHealthEvent e)
    {
        if (_combatActions != null && e.NetId == _combatActions.LocalNetId) return; // the own vitals are finer
        SetHeroHealth(e.NetId, e.Health);
    }

    void AddPlayerBars(Camera3D cam, double cx, double cz, float r2)
    {
        _heroClock = Time.GetTicksMsec() / 1000.0;
        int shown = 0;
        int me = _combatActions?.LocalNetId ?? NetConst.HostNetId;
        if (_view.Session?.Vitals is { } v) SetHeroHealth(me, v.Health);
        foreach (var (netId, b) in _heroBars)
        {
            double left = b.ShowUntil - _heroClock;
            if (left <= 0) continue;
            Vector3 feet;
            double wx, wz;
            if (netId == me)
            {
                var p = _view.Player;
                if (p == null || !IsInstanceValid(p) || !p.Visible) continue;
                feet = p.GlobalPosition;
                (wx, wz) = (p.WorldX, p.WorldZ);
            }
            else
            {
                var r = _view.Remotes?.Get(netId);
                if (r == null || !IsInstanceValid(r) || !r.Visible) continue;
                feet = r.GlobalPosition;
                (wx, wz) = (r.WorldX, r.WorldZ);
            }
            double dx = wx - cx, dz = wz - cz;
            if (dx * dx + dz * dz > r2) continue;
            var top = feet + new Vector3(0f, PlayerBarHeight, 0f);
            if (cam.IsPositionBehind(top)) continue;
            float alpha = (float)Mathf.Clamp(left / PlayerBarFade, 0.0, 1.0);
            _bars.Entries.Add((cam.UnprojectPosition(top), Mathf.Clamp(b.Health / PlayerVitals.Max, 0f, 1f), false, alpha));
            shown++;
        }
        PlayerBarsShown = shown;
    }
}
