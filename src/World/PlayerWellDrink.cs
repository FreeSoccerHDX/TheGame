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
public partial class PlayerCharacter
{
    public const string TextWellDrinking = "Trinkt am Brunnen";
    /// <summary>0.34: seconds of one scoop-and-sip of the drinking gesture.</summary>
    const float DrinkCycle = 2.4f;

    long _wellDrinkId;
    float _wellWater, _wellRate;
    double _wellSince;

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
            _wellWater = d.Water;
            _wellRate = d.PerSecond;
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
        _phase += dt / DrinkCycle;
        if (_phase >= 1f) _phase -= 1f;
        WorkLabel = TextWellDrinking;
        float water = Mathf.Min(PlayerVitals.Max, _wellWater + _wellRate * (float)(_clock - _wellSince));
        _shownProgress = Mathf.Clamp(water / PlayerVitals.Max, 0f, 1f);
        return true;
    }
}
