using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.34 sleep (rules and texts in src/Game/Sleep.cs). A worker waiting at his workplace with nothing to do (WorkStep:
// the workplace tick left him Idle at work – no grain at the mill, the field grows) or resting because the store is
// full counts the game hours he waits (JobState.WaitSince, from the world clock: a frozen clock never sends anybody
// home). At night after SleepRules.NightWaitHours, by day after SleepRules.WaitHours he gets the nearest house of his
// team with a free place within SleepRules.HomeReach (0.46; Unit.Home), walks there (HomeStep, also in the coarse far simulation) and goes inside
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

    readonly Dictionary<long, HomeEntry> _homes = new(); // by building id
    readonly Dictionary<int, List<HomeEntry>> _homesOf = new(); // by team
    readonly Dictionary<long, (double Since, double Next)> _sleepers = new();
    UnitStore _homesFor;
    double _homesAt = double.NegativeInfinity;
    int _homesCount = -1;

    /// <summary>Game hours now (null without a world clock: nobody sleeps then).</summary>
    double? SleepHours => Clock?.TotalHours;

    /// <summary>The hours of the Feierabend: who sleeps now sleeps until the morning (0.49: the clock, not the sun).</summary>
    bool SleepNight => Clock != null && SleepRules.IsRestHour(Clock.HourOfDay);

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

    /// <summary>FieldWork: at night a farmer with a free house place does not tend the growing grain but waits (and goes to sleep); whom the player placed there goes on (0.49).</summary>
    bool SleepInsteadOfCare(Unit u, Building field) =>
        u.Auto && SleepNight && !(Clock?.Frozen ?? true) && SleepRules.MaySleep(u, BuildingDatabase.Get(field.Def)) && FindHome(u) != null;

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

    /// <summary>Gives the worker the nearest house of his team with a free place (within <see cref="HomeReach"/>) and sends him there; false = none.</summary>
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
        AddHomeLoad(house.Id, 1);
        { u.Home = house.Id; Mark(u); }
        return true;
    }

    /// <summary>0.46: a house as a bed: beds at its level, who has one, where it stands (kept between two refreshes).</summary>
    sealed class HomeEntry
    {
        public Building House;
        public BuildingDef Def;
        public Footprint Area;
        public int Tier, Places, Load;
        public double Half;
    }

    /// <summary>
    /// The nearest finished house of the worker's team with a free bed, at most SleepRules.HomeReach away (0.46; before he
    /// walked any distance); null = none, he rests where he is. Runs once per worker at dusk: a full house or one
    /// farther than the best costs two compares, nothing is looked up for it.
    /// </summary>
    Building FindHome(Unit u)
    {
        RefreshHomes();
        if (!_homesOf.TryGetValue(u.Team, out var homes)) return null;
        Building best = null;
        double bestD = HomeReach;
        foreach (var h in homes)
        {
            if (h.Load >= h.Places)
            {
                if (h.House.Tier == h.Tier) continue;
                (h.Tier, h.Places) = (h.House.Tier, SleepRules.Places(h.House, h.Def)); // upgraded since the refresh
                if (h.Load >= h.Places) continue;
            }
            if (Math.Abs(h.Area.CenterX - u.X) - h.Half > bestD || Math.Abs(h.Area.CenterZ - u.Z) - h.Half > bestD) continue;
            double d = h.Area.DistanceTo(u.X, u.Z);
            if (d > bestD || (best != null && d >= bestD)) continue;
            var b = h.House;
            if (b.Tier < h.Tier && h.Load >= SleepRules.Places(b, h.Def)) continue; // lost a level since the refresh
            if (b.Construction != null || VillageRules.TeamOf(b) != u.Team || Buildings.Get(b.Id) != b) continue;
            bestD = d;
            best = b;
        }
        return best;
    }

    /// <summary>0.46: farthest house a worker goes to (SleepRules.HomeReach with this world's day length).</summary>
    public double HomeReach => SleepRules.HomeReach(Clock?.DayMinutes ?? WorldClock.DefaultDayMinutes);

    /// <summary>Somebody got (+1) or left (-1) a bed in the house.</summary>
    void AddHomeLoad(long house, int n)
    {
        if (_homes.TryGetValue(house, out var h)) h.Load = Math.Max(0, h.Load + n);
    }

    /// <summary>The houses per team with their loads (from Unit.Home), every few seconds or when buildings came or went.</summary>
    void RefreshHomes()
    {
        if (ReferenceEquals(_homesFor, Units) && Buildings.All.Count == _homesCount && JobTime - _homesAt <= 5 && JobTime >= _homesAt) return;
        _homes.Clear();
        foreach (var list in _homesOf.Values) list.Clear();
        foreach (var b in Buildings.All)
        {
            var def = BuildingDatabase.Get(b.Def);
            if (!SleepRules.IsHouse(def)) continue;
            var f = b.GetFootprint(def);
            var h = new HomeEntry { House = b, Def = def, Area = f, Half = Math.Max(f.W, f.D), Tier = b.Tier, Places = SleepRules.Places(b, def) };
            _homes[b.Id] = h;
            int team = VillageRules.TeamOf(b);
            if (!_homesOf.TryGetValue(team, out var list)) _homesOf[team] = list = new List<HomeEntry>();
            list.Add(h);
        }
        foreach (var x in Units.All)
            if (x.Home != 0) AddHomeLoad(x.Home, 1);
        _homesFor = Units;
        _homesCount = Buildings.All.Count;
        _homesAt = JobTime;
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
            { u.Activity = UnitActivity.Inside; Mark(u); }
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
            if (u.Auto || u.Order != UnitOrder.Work || WorkReady(u) != true) return true;
            WakeUp(u); // 0.49: placed by the player: back as soon as there is something to do
            return false;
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
        if (PowerRules.IsBoiler(b.Def)) return !b.Off && SteamFuelReady(b);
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
        {
            u.Home = 0;
            if (u.Activity == UnitActivity.Inside) u.Activity = UnitActivity.Idle;
            Mark(u);
        }
        _sleepers.Remove(u.Id);
        AddHomeLoad(home, -1);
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
