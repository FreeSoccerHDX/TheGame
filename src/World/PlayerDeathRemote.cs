using Godot;
using ModularSandbox.Core;

namespace ModularSandbox.World;

/// <summary>
/// 0.14: another player's hero is defeated (HeroDownEvent from the authority): he falls where he stands (DeathPose)
/// with the player death sound at his place, lies there while his states are ignored, disappears when he stands
/// again and reappears at the town centre with the first state from there (the motion buffer restarts: no
/// gliding across the map), fading in.
/// </summary>
public partial class RemotePlayer
{
    bool _down, _awaitUp;
    float _downT, _fadeIn = 1f;
    double _upX, _upZ;

    /// <summary>Lies defeated (tests).</summary>
    public bool IsDown => _down;
    /// <summary>Stood up at the town centre, not shown again yet (tests).</summary>
    public bool AwaitingRespawn => _awaitUp;
    /// <summary>Falls seen (tests).</summary>
    public int DownsSeen { get; private set; }

    /// <summary>The hero fell (down) or stands again at (x, z).</summary>
    public void SetDown(bool down, double x, double z)
    {
        if (down)
        {
            if (_down) return;
            _down = true;
            _awaitUp = false;
            _downT = 0f;
            DownsSeen++;
            AudioManager.PlayAt(Sfx.PlayerDeath, GlobalPosition + new Vector3(0f, 1f, 0f), 0f);
            GD.Print($"[death] player {Info?.NetId} down at ({x:0.0}, {z:0.0}) sound {Sfx.PlayerDeath}");
            return;
        }
        _down = false;
        _awaitUp = true;
        _upX = x;
        _upZ = z;
        Visible = false;
        if (_model != null)
        {
            _model.Position = Vector3.Zero;
            _model.Rotation = new Vector3(0f, _pose.Facing, 0f);
        }
        GD.Print($"[death] player {Info?.NetId} stands again at ({x:0.0}, {z:0.0})");
        SpawnShield.Attach(this); // 0.36: the others see his protection too
    }

    /// <summary>Per frame: true = the death handles this frame (no movement).</summary>
    bool ProcessDeath(float dt)
    {
        if (_down)
        {
            _downT += dt;
            var (tilt, lift, _) = DeathPose.At(_downT, sink: false);
            if (_model != null)
            {
                _model.Rotation = new Vector3(tilt, _pose.Facing, 0f);
                _model.Position = new Vector3(0f, lift, 0f);
                _model.Animate(dt, 0f, false, false, -1f, false);
            }
            return true;
        }
        if (_awaitUp)
        {
            Visible = false;
            return true;
        }
        if (_fadeIn < 1f && _model != null)
        {
            _fadeIn = Mathf.Min(1f, _fadeIn + dt / 0.6f);
            DeathPose.Fade(_model, _fadeIn);
        }
        return false;
    }
}
