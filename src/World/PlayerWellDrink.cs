using System;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.World;

// 0.31: drinking at a well. A left click on a finished well walks the hero there (StartUsing); Main sends a
// TownDrinkCommand for the well (MainWell.cs) and the authority raises the water over a few seconds for free
// (GameAuthority.TownCentre.cs). Meanwhile the figure stands at the well with a short drinking gesture and the HUD
// shows "Trinkt am Brunnen" with the water as the bar. Moving ends it (stop command); the authority ends it when full,
// when the hero walks away or the well is gone. Workers keep drawing water for the stock as before.
// 0.36: the water comes in sips of a fixed rhythm (VillageRules.WellSipSeconds); the gesture and the bar count the same
// sips from the start event, so the figure sips exactly when the water rises.
public partial class PlayerCharacter
{
    public const string TextWellDrinking = "Trinkt am Brunnen";
    /// <summary>0.34: seconds of one scoop-and-sip of the drinking gesture.</summary>
    const float DrinkCycle = VillageRules.WellSipSeconds; // 0.36: the authority's sip rhythm

    long _wellDrinkId;
    float _wellWater;
    double _wellSince;
    long _wellStartTick = -1;
    readonly System.Collections.Generic.List<long> _wellSipTicks = new();

    /// <summary>0.38: simulation tick of the drink's start event (GameEvent.Tick; -1 = unknown).</summary>
    public long WellDrinkStartTick => _wellStartTick;
    /// <summary>0.38: simulation ticks of the sips of the current (or last) drink, from their VitalsEvents (tests).</summary>
    public System.Collections.Generic.IReadOnlyList<long> WellSipTicks => _wellSipTicks;

    /// <summary>
    /// 0.38: phase (0..1) of the drinking gesture at simulation tick <paramref name="tick"/>, counted from the start
    /// event's tick like the authority's sips (-1 without a known start). Tests check the sips in ticks with this.
    /// </summary>
    public float WellPhaseAtTick(long tick)
    {
        if (_wellStartTick < 0 || tick < _wellStartTick) return -1f;
        double s = (tick - _wellStartTick) * GameAuthority.TickSeconds / DrinkCycle;
        return (float)(s - Math.Floor(s));
    }

    /// <summary>
    /// 0.38: a sip arrived (the water rose while drinking at a well): the gesture is re-anchored to the simulated time
    /// of the sip's tick, so the figure sips with the water even when the frame clock and the simulation drift apart
    /// (a slow host, a guest under load).
    /// </summary>
    void OnWellSip(VitalsEvent v)
    {
        if (_wellDrinkId == 0 || _wellStartTick < 0 || v.Tick < _wellStartTick) return;
        _wellSipTicks.Add(v.Tick);
        _wellSince = _clock - (v.Tick - _wellStartTick) * GameAuthority.TickSeconds;
    }

    /// <summary>The well the hero drinks at (0 = none).</summary>
    public long WellDrinkId => _wellDrinkId;
    /// <summary>Drinks at a well started so far (tests).</summary>
    public int WellDrinks { get; private set; }
    /// <summary>0.34: the tool (or gesture) the model shows now (tests: CharacterModel.DrinkTool while drinking).</summary>
    public string ShownTool => _model?.ToolClass;

    void OnWellDrink(TownDrinkEvent d)
    {
        var def = BuildingDatabase.Get(_session?.Buildings.Get(d.BuildingId)?.Def);
        if (!VillageRules.IsWell(def)) return;
        if (d.Active)
        {
            if (_wellDrinkId != d.BuildingId) WellDrinks++;
            _wellDrinkId = d.BuildingId;
            _wellStartTick = d.Tick; // 0.38: the sips count from this tick (GameAuthority.TownCentre.cs)
            _wellSipTicks.Clear();
            _wellWater = d.Water;
            _wellSince = _clock;
            _phase = 0f;
        }
        else if (_wellDrinkId == d.BuildingId)
        {
            _wellDrinkId = 0;
            _working = false;
            _shownProgress = 0f;
        }
    }

    bool UpdateWellDrink(float dt, bool moveInput)
    {
        if (_wellDrinkId == 0) return false;
        var b = _session?.Buildings.Get(_wellDrinkId);
        if (b == null || !InputEnabled || moveInput || HasTarget || _job != null || _heroWorkId != 0)
        {
            if (b != null) _session.Actions?.Send(new TownDrinkCommand(_wellDrinkId, true));
            _wellDrinkId = 0;
            _working = false;
            return false;
        }
        // Face the well: scoop with both hands and drink (0.34: CharacterModel.DrinkKeys, no tool swing).
        var f = b.GetFootprint();
        double dx = f.CenterX - WorldX, dz = f.CenterZ - WorldZ;
        if (dx * dx + dz * dz > 1e-4) Facing = Mathf.Atan2((float)-dx, (float)-dz);
        _working = true;
        ShowTool(CharacterModel.DrinkTool);
        // 0.36: the gesture runs off the time since the drink started, like the authority's sips: each sip of the
        // figure (WellSipPhase) is when the water rises (fixed rhythm, no restart on frame hitches).
        double drank = Math.Max(0, _clock - _wellSince);
        _phase = (float)(drank / DrinkCycle - Math.Floor(drank / DrinkCycle));
        WorkLabel = TextWellDrinking;
        float water = Mathf.Min(PlayerVitals.Max, _wellWater + VillageRules.WellSipWater * VillageRules.WellSipsDue(drank)); // 0.36: in sips
        _shownProgress = Mathf.Clamp(water / PlayerVitals.Max, 0f, 1f);
        return true;
    }
}
