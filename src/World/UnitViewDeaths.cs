using System.Collections.Generic;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.World;

/// <summary>
/// 0.14: death animation of workers. A worker killed in a fight (a CombatHitEvent with Killed, sent to every
/// player near the fight, then the removal from the unit store) does not vanish: a model of him staggers, falls on
/// his back, lies still for a few seconds and sinks into the ground (DeathPose). The worker death sound plays at
/// the hit (UnitViewCombat.OnCombatEvent).
/// </summary>
public partial class UnitView
{
    sealed class DyingWorker
    {
        public Node3D Root;
        public WorkerModel Model;
        public float T;
    }

    readonly List<DyingWorker> _dyingWorkers = new();

    /// <summary>Worker death animations started (tests) and running now.</summary>
    public int WorkerDeathsSeen { get; private set; }
    public int DyingWorkers => _dyingWorkers.Count;

    /// <summary>A worker left the store (OnRemoved): killed and visible = he falls; else nothing.</summary>
    void WorkerRemoved(Unit u, Shown s)
    {
        if (u == null || CombatRules.IsHostile(u) || TroopModels.OwnModel(u.Kind) || !_killed.Remove(u.Id) || s == null || !s.Visible) return; // 0.33: Reiter and Rammbock fall with their own model
        var root = new Node3D { Name = "DyingWorker", Position = s.Pos, Rotation = new Vector3(0f, s.Facing, 0f) };
        var model = new WorkerModel { Name = "Model" };
        root.AddChild(model);
        AddChild(root);
        if (s.Full != null) model.SetTool(s.Full.Model.Tool);
        TeamColour(model, u.Team);
        SoldierLook.Apply(model, u); // 0.33: a fallen soldier keeps his gear
        _dyingWorkers.Add(new DyingWorker { Root = root, Model = model });
        WorkerDeathsSeen++;
    }

    void TeamColour(WorkerModel model, int team)
    {
        var (r, g, b) = PlayerPalette.Rgb(System.Math.Max(0, team - 1));
        model.SetTeamColor(new Color(r, g, b));
    }

    void ProcessWorkerDeaths(float dt)
    {
        for (int i = _dyingWorkers.Count - 1; i >= 0; i--)
        {
            var d = _dyingWorkers[i];
            d.T += dt;
            if (d.T >= DeathPose.SinkEnd || !IsInstanceValid(d.Root))
            {
                if (IsInstanceValid(d.Root)) d.Root.QueueFree();
                _dyingWorkers.RemoveAt(i);
                continue;
            }
            var (tilt, lift, alpha) = DeathPose.At(d.T, sink: true);
            d.Model.Rotation = new Vector3(tilt, 0f, 0f);
            d.Model.Position = new Vector3(0f, lift, 0f);
            if (alpha < 1f) DeathPose.Fade(d.Model, alpha);
        }
    }
}
