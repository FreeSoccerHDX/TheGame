using System.Collections.Generic;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.13: sounds of working units. A unit drawn with a full model (near the camera) plays its work hit
// when its swing passes the hit: hammering on a construction site, chopping a tree, mining a rock.
// Positional at the unit, rate-limited per site / node and globally by WorkSounds; played on every
// client from the unit state it already receives (no network traffic).
public partial class UnitView
{
    readonly Dictionary<long, float> _soundPhase = new();
    /// <summary>0.13 field care: the care action each unit had last frame (a new one plays its sound at once).</summary>
    readonly Dictionary<long, string> _careTask = new();
    /// <summary>Field care sounds: at most one per worker this often (seconds), so quick weeding stays quiet.</summary>
    const double CareSoundInterval = 1.6;

    void WorkSound(Vector3 feet, Unit u, WorkerModel model, bool working)
    {
        float ph = model.WorkPhase;
        float last = _soundPhase.TryGetValue(u.Id, out float l) ? l : ph;
        _soundPhase[u.Id] = ph;
        if (_soundPhase.Count > 2048) _soundPhase.Clear();
        bool hit = (last < WorkerModel.HitPhase && ph >= WorkerModel.HitPhase) || (last > ph && ph >= WorkerModel.HitPhase);
        if (u.Order == UnitOrder.Work && CareSound(feet, u, model, working, hit)) return; // 0.13 field care
        if (!working) return;
        if (!hit) return;
        var at = feet + new Vector3(-Mathf.Sin(model.Rotation.Y) * 0.4f, 0.4f, -Mathf.Cos(model.Rotation.Y) * 0.4f);
        switch (u.Order)
        {
            case UnitOrder.Build:
                if (WorkSounds.BuildHit(u.Target, at)) SiteDust.Puff(this, at);
                break;
            case UnitOrder.Gather when !u.Delivering:
            case UnitOrder.Work when UnitRules.Fells(u) && !u.Delivering:
                long key = u.Node is { } n ? 0x5400_0000_0000L ^ n.GetHashCode() : 0x5500_0000_0000L ^ u.Id;
                WorkSounds.TryPlay(u.GatherKind == ResourceKind.Rock ? Sfx.MineRock : Sfx.ChopWood, key, at, -4f);
                break;
        }
    }

    /// <summary>
    /// 0.13 field care: a quiet watering / weeding / loosening sound at the worker when the care action
    /// changes and then on the work hit, at most every <see cref="CareSoundInterval"/> s per worker
    /// (WorkSounds keeps the global budget). True when the unit is tending (no other work sound then).
    /// </summary>
    bool CareSound(Vector3 feet, Unit u, WorkerModel model, bool working, bool hit)
    {
        string task = FieldCareRules.IsTask(u.Want) ? u.Want : null;
        string before = _careTask.TryGetValue(u.Id, out string b) ? b : null;
        if (task != before)
        {
            if (task == null) _careTask.Remove(u.Id);
            else _careTask[u.Id] = task;
            if (_careTask.Count > 2048) _careTask.Clear();
        }
        if (task == null) return false;
        if (!working || (task == before && !hit)) return true;
        var at = feet + new Vector3(-Mathf.Sin(model.Rotation.Y) * 0.5f, 0.15f, -Mathf.Cos(model.Rotation.Y) * 0.5f);
        string id = task switch
        {
            FieldCareRules.Water => Sfx.TendWater,
            FieldCareRules.Loosen => Sfx.TendLoosen,
            _ => Sfx.TendWeed,
        };
        WorkSounds.TryPlay(id, 0x5600_0000_0000L ^ u.Id, at, 0f, CareSoundInterval);
        return true;
    }
}
