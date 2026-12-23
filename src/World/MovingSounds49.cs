using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.49: what moves and sounds while it does; the AudioManager bundles them (AudioManager.Loops49.cs). Keys are only unique
// within one sound; positions are render positions.
public partial class BoatView
{
    /// <summary>Boats on their way that are drawn.</summary>
    public void Sailing(List<(long Key, Vector3 At)> into)
    {
        foreach (var (id, s) in _shown)
            if (s.Node.Visible && s.Boat.Speed > 0.4f) into.Add((id, s.Node.Position));
    }
}

public partial class DroneView46
{
    /// <summary>Drones of the ports in the air.</summary>
    public void Flying(List<(long Key, Vector3 At)> into)
    {
        foreach (var ((port, slot), s) in _shown)
            if (s.Visible && s.Placed && s.Phase != DronePhase.Docked) into.Add((port * 256 + slot + 1, s.Pos));
    }
}

public partial class UnitView
{
    /// <summary>Combat drones drawn as models, friend and foe.</summary>
    public void FlyingUnits(List<(long Key, Vector3 At)> into)
    {
        foreach (var (id, m) in _enemyModels)
            if (m.Visible && m is CombatDroneModel d) into.Add((-id - 1, d.GlobalPosition + Vector3.Up * d.Altitude));
    }
}
