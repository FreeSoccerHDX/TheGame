using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.34 sleep (rules and texts in src/Game/Sleep.cs). A worker waiting at his workplace with nothing to do (WorkStep:
// the workplace tick left him Idle at work – no grain at the mill, the field grows) or resting because the store is
// full counts the game hours he waits (JobState.WaitSince, from the world clock: a frozen clock never sends anybody
// home). At night after SleepRules.NightWaitHours, by day after SleepRules.WaitHours he gets the nearest house of his
// team with a free place (Unit.Home), walks there (HomeStep, also in the coarse far simulation) and goes inside
// (UnitActivity.Inside: hidden like a miner). Asleep he only compares a timer (SleepInsideStep, every
// SleepRules.CheckSeconds of play time): at night he stays; by day he wakes when his work can go on (WorkReady) or,
// where that can not be told, after SleepRules.NapHours. Waking puts him out at the door; his order and workplace stay,
// so the workplace tick walks him back. Any new order (Reset) wakes him at once. Unit.Home goes to clients with
// UnitUpsertEvent and is saved with the unit; house loads and wake timers are rebuilt from it.
public sealed partial class GameAuthority
{
    /// <summary>A worker went to sleep in a house (true) or woke and came out (false) (tests, logs).</summary>
    public event Action<Unit, Building, bool> WorkerSlept;

    /// <summary>Workers that fell asleep / woke so far (tests).</summary>
    public int SleepsStarted { get; private set; }
    public int SleepsEnded { get; private set; }

    readonly Dictionary<long, int> _homeLoad = new();
    readonly Dictionary<long, (double Since, double Next)> _sleepers = new();
    readonly List<Building> _houses = new();
    UnitStore _homeLoadFor;
    double _homeLoadAt = double.NegativeInfinity, _housesAt = double.NegativeInfinity;
    int _housesCount = -1;

    /// <summary>Game hours now (null without a world clock: nobody sleeps then).</summary>
    double? SleepHours => Clock?.TotalHours;

    bool SleepNight => Clock != null && SleepRules.IsNight(Clock.Night);

    /// <summary>WorkStep, after the workplace tick: counts the wait of a worker idle at his workplace, sends him home when it is long.</summary>
    void SleepAfterWork(Unit u, JobState st, BuildingDef def)
    {
        if (SleepHours is not double now) return;
        bool waiting = u.Activity == UnitActivity.Idle && st.AtWork && !st.HasMove && u.CarryCount <= 0 && !u.Fetching && !u.FoodTrip;
        if (!waiting)
        {
            st.WaitSince = double.NaN;
            return;
        }
        WaitedLong(u, st, now, def);
    }

    /// <summary>StepUnits, a resting worker (the store is full): counts the wait like SleepAfterWork.</summary>
    void SleepWhileResting(Unit u)
    {
        if (SleepHours is not double now || u.Order == UnitOrder.Idle) return; // idle workers get jobs from the board instead
        var st = JobOf(u);
        WaitedLong(u, st, now, u.Order == UnitOrder.Work ? BuildingDefOf(u.Target) : null);
    }

    /// <summary>FieldWork: at night a farmer with a free house place does not tend the growing grain but waits (and goes to sleep).</summary>
    bool SleepInsteadOfCare(Unit u, Building field) =>
        SleepNight && !(Clock?.Frozen ?? true) && SleepRules.MaySleep(u, BuildingDatabase.Get(field.Def)) && FindHome(u) != null;

    void WaitedLong(Unit u, JobState st, double now, BuildingDef def)
    {
        if (double.IsNaN(st.WaitSince) || st.WaitSince > now)
        {
            st.WaitSince = now;
            return;
        }
        double need = SleepNight ? SleepRules.NightWaitHours : SleepRules.WaitHours;
        if (now - st.WaitSince < need) return;
        st.WaitSince = now; // no house: try again after another wait
        if (SleepRules.MaySleep(u, def)) GoHome(u);
    }

    /// <summary>Gives the worker the nearest house of his team with a free place and sends him there; false = none.</summary>
    public bool GoHome(Unit u)
    {
        if (u == null || u.Home != 0 || Units.Get(u.Id) != u) return false;
        var house = FindHome(u);
        if (house == null) return false;
        var st = JobOf(u);
        st.AtWork = false; // not at work while away (WorkersAt), the workplace tick walks him back
        st.HasMove = false;
        st.WaitSince = double.NaN;
        StopWalking(Brain(u));
        _homeLoad[house.Id] = _homeLoad.GetValueOrDefault(house.Id) + 1;
        Mark(u, () => u.Home = house.Id);
        return true;
    }

    Building FindHome(Unit u)
    {
        RefreshHomes();
        Building best = null;
        double bestD = double.MaxValue;
        foreach (var h in _houses)
        {
            if (VillageRules.TeamOf(h) != u.Team || h.Construction != null || Buildings.Get(h.Id) != h) continue;
            if (_homeLoad.GetValueOrDefault(h.Id) >= SleepRules.Places(h, BuildingDatabase.Get(h.Def))) continue;
            double d = h.GetFootprint().DistanceTo(u.X, u.Z);
            if (d < bestD)
            {
                bestD = d;
                best = h;
            }
        }
        return best;
    }

    /// <summary>The house list (every few seconds or when buildings came or went) and the loads (rebuilt from Unit.Home now and then).</summary>
    void RefreshHomes()
    {
        if (Buildings.All.Count != _housesCount || JobTime - _housesAt > 5 || JobTime < _housesAt)
        {
            _houses.Clear();
            foreach (var b in Buildings.All)
                if (SleepRules.IsHouse(BuildingDatabase.Get(b.Def))) _houses.Add(b);
            _housesCount = Buildings.All.Count;
            _housesAt = JobTime;
        }
        if (!ReferenceEquals(_homeLoadFor, Units) || JobTime - _homeLoadAt > 10 || JobTime < _homeLoadAt)
        {
            _homeLoad.Clear();
            foreach (var x in Units.All)
                if (x.Home != 0) _homeLoad[x.Home] = _homeLoad.GetValueOrDefault(x.Home) + 1;
            _homeLoadFor = Units;
            _homeLoadAt = JobTime;
        }
    }

    /// <summary>StepUnits: a worker on the way home (any simulation level); goes inside at the door.</summary>
    void HomeStep(Unit u, UnitBrain b, double dt)
    {
        var house = Buildings.Get(u.Home);
        if (house == null || house.Construction != null)
        {
            WakeUp(u);
            return;
        }
        var f = house.GetFootprint();
        var way = WalkToDoor(u, b, house, f, dt); // 0.39: at the entrance (GameAuthority.Entrances.cs)
        if (way == WalkResult.Arrived)
        {
            StopWalking(b);
            Face(u, f.CenterX - u.X, f.CenterZ - u.Z);
            Mark(u, () => u.Activity = UnitActivity.Inside);
            _sleepers[u.Id] = (SleepHours ?? 0, JobTime + SleepRules.CheckSeconds);
            SleepsStarted++;
            WorkerSlept?.Invoke(u, house, true);
            return;
        }
        if (way == WalkResult.Failed) WakeUp(u); // no way there: wait at work as before
    }

    /// <summary>StepUnits: a sleeping worker; true = sleeps on (only a timer compare), false = woke (the normal step runs).</summary>
    bool SleepInsideStep(Unit u)
    {
        if (!_sleepers.TryGetValue(u.Id, out var s)) s = (SleepHours ?? 0, JobTime); // after loading a world
        if (JobTime < s.Next && JobTime >= s.Next - SleepRules.CheckSeconds * 2) return true;
        _sleepers[u.Id] = (s.Since, JobTime + SleepRules.CheckSeconds);
        var house = Buildings.Get(u.Home);
        if (house == null || house.Construction != null || SleepHours is not double now)
        {
            WakeUp(u);
            return false;
        }
        if (SleepNight)
        {
            _sleptNight.Add(u.Id); // 0.45 house bonus (GameAuthority.Housing45.cs)
            return true;
        }
        bool? ready = WorkReady(u);
        if (ready == true || (ready == null && now - s.Since >= SleepRules.NapHours) || now < s.Since)
        {
            WakeUp(u);
            return false;
        }
        return true;
    }

    /// <summary>Can the sleeper's work go on? null = can not be told (he wakes after a nap).</summary>
    bool? WorkReady(Unit u)
    {
        if (u.Resting) return !StillBlocked(u);
        if (u.Order != UnitOrder.Work) return null;
        var b = Buildings.Get(u.Target);
        if (b == null || b.Construction != null) return true; // the order ends when he is back
        if (!HasRequiredPower(b)) return false; // 0.46: sleeps until the power is back
        if (b.Def == FoodRules.Mill) return MillCanGrind(b);
        if (b.Def == SawmillRules.Sawmill) return SawmillCanSaw(b);
        if (b.Def == HarbourRules.Harbour) return HarbourNeeded(b); // 0.40
        if (SmeltRules.Is(b.Def)) return SmeltReady(b);
        if (b.Def == PowerRules.SteamEngine) return !b.Off && SteamFuelReady(b);
        if (b.Def == FoodRules.Fisher && FishingSiteOf(b) != null) return Room(b, FoodRules.Fish) >= FishingRules.RoomForTrip; // 0.40
        return null;
    }

    /// <summary>Ends the sleep (or the way home): out at the door, the order goes on.</summary>
    void WakeUp(Unit u)
    {
        if (u == null || u.Home == 0) return;
        long home = u.Home;
        var house = Buildings.Get(home);
        bool wasIn = u.Activity == UnitActivity.Inside;
        if (wasIn) PlaceAtDoor(u, house); // 0.39
        Mark(u, () =>
        {
            u.Home = 0;
            if (u.Activity == UnitActivity.Inside) u.Activity = UnitActivity.Idle;
        });
        _sleepers.Remove(u.Id);
        if (_homeLoad.TryGetValue(home, out int n)) _homeLoad[home] = Math.Max(0, n - 1);
        var st = JobOf(u);
        st.WaitSince = double.NaN;
        if (wasIn)
        {
            SleepsEnded++;
            NoteNightInHouse(u, house); // 0.45
            if (house != null) WorkerSlept?.Invoke(u, house, false);
        }
    }

    /// <summary>Hook of Reset: a new order wakes the worker.</summary>
    void SleepOnReset(Unit u)
    {
        if (u.Home != 0) WakeUp(u);
    }

    /// <summary>Tests: workers of a team asleep in houses / on the way home.</summary>
    public (int Asleep, int Going) SleepCounts(int team)
    {
        int asleep = 0, going = 0;
        foreach (var u in Units.All)
        {
            if (u.Home == 0 || u.Team != team) continue;
            if (u.Activity == UnitActivity.Inside) asleep++;
            else going++;
        }
        return (asleep, going);
    }
}
