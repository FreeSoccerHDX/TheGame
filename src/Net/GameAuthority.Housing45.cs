using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.45 house bonus (rules and texts in src/Game/Housing45.cs). A worker who sleeps in a house during the night is noted
// (SleepInsideStep); when he comes out by day, he gets Unit.SleptAt/SleptDay and, if the house's needs are met, Rested.
// The bonus ends by itself at midnight (the day is compared, nobody has to be changed). The needs of a house are looked
// up at most once per HouseCacheSeconds and only when somebody wakes there; the factor itself is two compares.
public sealed partial class GameAuthority
{
    const double HouseCacheSeconds = 5;

    /// <summary>Workers asleep in a house during this night (not saved: the next check of a sleeper finds him again).</summary>
    readonly HashSet<long> _sleptNight = new();
    readonly Dictionary<long, (bool Ok, double At)> _houseBonus = new();
    double _restDayAt = double.NaN;
    int _restDay;

    int RestDay()
    {
        if (_restDayAt != JobTime)
        {
            _restDayAt = JobTime;
            _restDay = Clock?.Day ?? 0;
        }
        return _restDay;
    }

    /// <summary>Work speed factor of a worker from last night's sleep (1 = none).</summary>
    public double RestFactor(Unit u) => u == null || !u.Rested ? 1.0 : HousingRules.WorkFactor(u, RestDay());

    /// <summary>Work speed factor of one worker: hero auras and the house bonus.</summary>
    public double WorkerSpeedFactor(Unit u) => WorkAuraFactor(u) * RestFactor(u);

    /// <summary>WakeUp, after he came out of the house: by day the night in the house counts.</summary>
    void NoteNightInHouse(Unit u, Building house)
    {
        if (!_sleptNight.Remove(u.Id) || house == null || Clock == null || SleepNight) return;
        bool rested = HouseGivesBonus(house);
        int day = Clock.Day;
        Mark(u, () => (u.SleptAt, u.SleptDay, u.Rested) = (house.Id, day, rested));
    }

    bool HouseGivesBonus(Building house)
    {
        var def = BuildingDatabase.Get(house.Def);
        if (!HousingRules.HasNeeds(def)) return SleepRules.IsHouse(def);
        if (_houseBonus.TryGetValue(house.Id, out var c) && JobTime >= c.At && JobTime - c.At < HouseCacheSeconds) return c.Ok;
        if (_houseBonus.Count > 4096) _houseBonus.Clear();
        bool ok = HousingRules.GivesBonus(house, def, Buildings.All, Village);
        _houseBonus[house.Id] = (ok, JobTime);
        return ok;
    }
}
