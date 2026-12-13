using System.Collections.Generic;
using Godot;
using ModularSandbox.Core;

namespace ModularSandbox.World;

/// <summary>
/// 0.40 (playtest): footsteps in the first-person view, that is in caves. The own hero's steps sound by the way he
/// really walked (longer strides when running), other heroes in the cave are heard where they are. First person exists
/// only in caves, so there is one surface: rock. Child of <see cref="CaveFirstPerson"/>; no network traffic.
/// </summary>
public partial class CaveFootsteps : Node
{
    /// <summary>Metres per step when walking and how much each m/s above a walk lengthens it.</summary>
    const float Stride = 1.15f, StridePerSpeed = 0.13f;
    /// <summary>Faster than this between two frames is a teleport (m/s).</summary>
    const float MaxSpeed = 25f;
    /// <summary>Other heroes are heard within this distance (m).</summary>
    const float OthersRadius = 30f;

    sealed class Walker
    {
        public double X, Z;
        public float Way;
    }

    readonly Dictionary<int, Walker> _walkers = new();
    WorldView _view;
    CaveFirstPerson _first;
    float _airborne;

    /// <summary>Own steps and steps of other heroes so far (tests).</summary>
    public int OwnSteps { get; private set; }
    public int OtherSteps { get; private set; }

    public static CaveFootsteps For(WorldView view, CaveFirstPerson first) => new() { Name = "CaveFootsteps", _view = view, _first = first };

    public override void _Process(double delta)
    {
        var p = _view?.Player;
        if (p == null || _first?.Active != true || delta <= 0)
        {
            if (_walkers.Count > 0) _walkers.Clear();
            _airborne = 0f;
            return;
        }
        float dt = (float)delta;
        if (p.Airborne)
        {
            _airborne += dt;
            Step(0, p.WorldX, p.WorldZ, dt, 0f); // keeps the place, no steps in the air
        }
        else
        {
            bool landed = _airborne > 0.15f;
            _airborne = 0f;
            if (Step(0, p.WorldX, p.WorldZ, dt, 1f) || landed)
            {
                OwnSteps++;
                AudioManager.Play(Sfx.StepRock, landed ? 3f : p.Sprinting ? 2f : 0f);
            }
        }
        if (_view.Remotes is not { } others) return;
        foreach (int id in others.NetIds)
        {
            if (others.Get(id) is not { HasState: true } r) continue;
            double dx = r.WorldX - p.WorldX, dz = r.WorldZ - p.WorldZ;
            if (dx * dx + dz * dz > OthersRadius * OthersRadius)
            {
                _walkers.Remove(id);
                continue;
            }
            if (!Step(id, r.WorldX, r.WorldZ, dt, 1f)) continue;
            OtherSteps++;
            AudioManager.PlayAt(Sfx.StepRock, r.GlobalPosition, 3f);
        }
    }

    /// <summary>Adds the way walked since the last frame; true when a foot comes down.</summary>
    bool Step(int id, double x, double z, float dt, float share)
    {
        if (!_walkers.TryGetValue(id, out var w)) _walkers[id] = w = new Walker { X = x, Z = z, Way = Stride * 0.5f };
        float way = new Vector2((float)(x - w.X), (float)(z - w.Z)).Length(), speed = way / dt;
        (w.X, w.Z) = (x, z);
        if (speed > MaxSpeed) return false;
        w.Way += way * share;
        float stride = Stride + StridePerSpeed * Mathf.Max(0f, speed - 3f);
        if (w.Way < stride) return false;
        w.Way = 0f;
        return true;
    }
}
