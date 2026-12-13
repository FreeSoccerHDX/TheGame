using System.Collections.Generic;
using Godot;
using ModularSandbox.Core;

namespace ModularSandbox.World;

// 0.40 (playtest: no footsteps in first person): the steps of the cave boss (heavy, positional, with a slight shake of
// the first-person view nearby). The heroes' steps: CaveFootsteps.cs.
public partial class UnitView
{
    readonly Dictionary<ulong, int> _bossSteps = new();
    /// <summary>0.40: steps of cave bosses heard so far (tests).</summary>
    public int BossStepsHeard { get; private set; }

    void BossSteps(EnemyModel m)
    {
        ulong id = m.GetInstanceId();
        if (!_bossSteps.TryGetValue(id, out int before))
        {
            if (_bossSteps.Count > 16) _bossSteps.Clear();
            before = m.Steps;
        }
        _bossSteps[id] = m.Steps;
        if (m.Steps == before) return;
        BossStepsHeard++;
        AudioManager.PlayAt(Sfx.TrollStep, m.GlobalPosition);
        _view.Rig?.Shake(m.GlobalPosition, 0.03f, 11f);
    }
}
