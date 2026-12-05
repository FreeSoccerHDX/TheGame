using System;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// The hero works at a production building (0.13, HeroWorkRules): while <see cref="BeginHeroWork"/> is
/// active the figure stands next to the field, mill, hut or well facing it and works with the fitting pose
/// (field: hoe swing, mill: hammer, huts and well: hands) as long as the authority reports the work as busy
/// (HeroWorkEvent; Main sets <see cref="HeroWorkBusy"/>), otherwise it waits there. The swing goes out in the
/// MoveState like gathering, so other players see it. Walking (WASD), a new click target, gathering, building,
/// swimming or the building being gone ends it (<see cref="HeroWorkEnded"/>; Main sends the stop).
/// </summary>
public partial class PlayerCharacter
{
    long _heroWorkId;
    string _heroWorkDef;
    double _heroTimer;

    /// <summary>Building the hero works at (0 = none).</summary>
    public long HeroWorkId => _heroWorkId;
    /// <summary>True while the hero works at a building (or waits there for the next work).</summary>
    public bool IsHeroWorking => _heroWorkId != 0;
    /// <summary>The authority says the work goes on right now (false: waiting, e.g. the grain grows).</summary>
    public bool HeroWorkBusy { get; set; }
    /// <summary>Swings of the hero's work animation so far (tests).</summary>
    public int HeroWorkSwings { get; private set; }

    /// <summary>Raised with the building id when the work ended on this side (not after <see cref="EndHeroWork"/> with quiet).</summary>
    public event Action<long> HeroWorkEnded;

    /// <summary>Starts working at a building next to the figure.</summary>
    public void BeginHeroWork(Building b)
    {
        if (b == null) return;
        StopGathering();
        StopPickup();
        StopDrinking();
        EndBuildWork();
        if (_useId != b.Id) StopUsing();
        if (HasTarget) ClearTarget();
        _heroWorkId = b.Id;
        _heroWorkDef = b.Def;
        HeroWorkBusy = false;
        _phase = 0f;
        var f = b.GetFootprint();
        double dx = f.CenterX - WorldX, dz = f.CenterZ - WorldZ;
        if (dx * dx + dz * dz > 1e-4) Facing = Mathf.Atan2((float)-dx, (float)-dz);
    }

    /// <summary>Stops working; <paramref name="quiet"/> = the authority ended it (no <see cref="HeroWorkEnded"/>).</summary>
    public void EndHeroWork(bool quiet = false)
    {
        if (_heroWorkId == 0) return;
        long id = _heroWorkId;
        _heroWorkId = 0;
        _heroWorkDef = null;
        HeroWorkBusy = false;
        if (_job == null && _buildSite == 0) _working = false;
        if (!quiet) HeroWorkEnded?.Invoke(id);
    }

    /// <summary>Per frame after the gathering job: true while the figure works or waits at the building (no walking).</summary>
    bool UpdateHeroWork(float dt, bool moveInput)
    {
        if (_heroWorkId == 0) return false;
        var b = _session?.Buildings.Get(_heroWorkId);
        bool walkingBack = _useId == _heroWorkId; // a second click on the same building
        if (!InputEnabled || moveInput || Swimming || _job != null || _buildSite != 0 || _pileJob != null || _drinking
            || (HasTarget && !walkingBack) || (_useId != 0 && !walkingBack) || b == null || b.Construction != null
            || !HeroWorkRules.InReach(b.GetFootprint(), WorldX, WorldZ, 0.3))
        {
            EndHeroWork();
            return false;
        }
        if (walkingBack) return false;
        WorkLabel = HeroWorkRules.ActivityText(_heroWorkDef);
        if (!HeroWorkBusy)
        {
            // Waiting (the grain grows, the storage is full …): the HUD shows why (Main.UpdateInteraction).
            _working = false;
            string status = FieldCareRules.StatusText(b, _session.Changes.Now, _session.Units?.All); // 0.13: "wird gepflegt"
            WorkLabel += status.Length > 0 ? $" – {status}" : " – wartet";
            _heroTimer = 0;
            _shownProgress = 0f;
            return true;
        }
        _working = true;
        // A local estimate of the cycle for the HUD bar (the authority decides when it is done).
        _heroTimer += dt;
        double cycle = Math.Max(0.5, HeroWorkRules.CycleSeconds(_heroWorkDef));
        _shownProgress = (float)(_heroTimer % cycle / cycle);
        ShowTool(HeroWorkRules.ToolOf(_heroWorkDef));
        float before = _phase;
        _phase += dt / HeroWorkRules.Cycle;
        if (before < CharacterModel.StrikePhase && _phase >= CharacterModel.StrikePhase) HeroWorkSwings++;
        if (_phase >= 1f) _phase -= 1f;
        return true;
    }
}
