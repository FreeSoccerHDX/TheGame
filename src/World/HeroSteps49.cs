using System.Collections.Generic;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.49: soft steps of the own hero and of other heroes outside while the camera is near (in caves: <see cref="CaveFootsteps"/>).
/// Counted by the way walked; meadow, sand and snow, rock and paths sound different. None while swimming, wading deep, jumping
/// or aboard. Child of the <see cref="WorldView"/>; no network traffic.
/// </summary>
public partial class HeroSteps49 : Node
{
    /// <summary>Metres per step when walking; every m/s above a walk lengthens it by <see cref="StridePerSpeed"/>.</summary>
    const float Stride = 1.25f, StridePerSpeed = 0.14f;
    const float GameWater = Net.GameAuthority.WaterLevel;
    const float MaxSpeed = 25f, WadeDepth = 0.35f, OthersRadius = 30f;
    /// <summary>Camera distance up to which steps are heard (m).</summary>
    public const float NearZoom = 38f;

    sealed class Walker
    {
        public double X, Z;
        public float Way;
    }

    readonly Dictionary<int, Walker> _walkers = new();
    WorldView _view;

    /// <summary>Steps heard so far and the sound of the last one (tests).</summary>
    public int Steps { get; private set; }
    public int OtherSteps { get; private set; }
    public string LastSound { get; private set; }

    public static HeroSteps49 For(WorldView view) => new() { Name = "HeroSteps", _view = view };

    public override void _Process(double delta)
    {
        var p = _view?.Player;
        if (p == null || delta <= 0 || _view.Rig is not { FirstPerson: false } rig || rig.Distance > NearZoom)
        {
            if (_walkers.Count > 0) _walkers.Clear();
            return;
        }
        float dt = (float)delta;
        bool walks = p.Ship == null && !p.Swimming && !p.Airborne;
        if (Step(0, p.WorldX, p.WorldZ, dt, walks) && Sound(p.WorldX, p.WorldZ) is { } own)
        {
            Steps++;
            LastSound = own;
            AudioManager.PlayAt(own, p.Position, p.Sprinting ? 2f : 0f);
        }
        if (_view.Remotes is not { } others) return;
        foreach (int id in others.NetIds)
        {
            if (others.Get(id) is not { HasState: true } r) continue;
            double dx = r.WorldX - _view.FocusWorldX, dz = r.WorldZ - _view.FocusWorldZ;
            if (dx * dx + dz * dz > OthersRadius * OthersRadius)
            {
                _walkers.Remove(id);
                continue;
            }
            if (!Step(id, r.WorldX, r.WorldZ, dt, true) || Sound(r.WorldX, r.WorldZ) is not { } sound) continue;
            OtherSteps++;
            AudioManager.PlayAt(sound, r.GlobalPosition);
        }
    }

    /// <summary>The step sound of the ground there; null in deeper water.</summary>
    string Sound(double x, double z)
    {
        var gen = _view.Generator;
        bool path = _view.Ways?.PathFactor(x, z) > 1f;
        if (!path && gen.Height(x, z) < GameWater - WadeDepth && PierDecks.Shown?.Has(x, z) != true) return null;
        return AudioRules.StepSound(gen.BiomeName(x, z), path);
    }

    /// <summary>Adds the way walked since the last frame; true when a foot comes down.</summary>
    bool Step(int id, double x, double z, float dt, bool walks)
    {
        if (!_walkers.TryGetValue(id, out var w)) _walkers[id] = w = new Walker { X = x, Z = z, Way = Stride * 0.5f };
        float way = new Vector2((float)(x - w.X), (float)(z - w.Z)).Length(), speed = way / dt;
        (w.X, w.Z) = (x, z);
        if (!walks || speed > MaxSpeed) return false;
        w.Way += way;
        if (w.Way < Stride + StridePerSpeed * Mathf.Max(0f, speed - 4f)) return false;
        w.Way = 0f;
        return true;
    }
}
