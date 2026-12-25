using System;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.40 fisher with boats (rules and numbers: src/Game/Fishing40.cs). Ashore the worker is an ordinary worker of the hut (FisherWork, the workplace
// tick: carry the catch in, wait while the store is full, walk to the jetty). From the jetty on he belongs to his boat: FishingFleet, a class of
// its own since 0.50; this file is the only place where it and the rest of the rules meet.
public sealed partial class GameAuthority
{
    FishingFleet _fishing;
    FishingFleet Fishing => _fishing ??= new FishingFleet(new FishingHost(this), Fleet);

    /// <summary>A fisher's boat started a new part of its trip (tests, logs).</summary>
    public event Action<Boat> FishingChanged { add => Fishing.TaskChanged += value; remove => Fishing.TaskChanged -= value; }
    /// <summary>A boat pulled in a catch: boat, fish, depth of the spot (tests, logs).</summary>
    public event Action<Boat, int, float> FishCaught { add => Fishing.Caught += value; remove => Fishing.Caught -= value; }

    /// <summary>The unit is on a fisher's boat or on the jetty (its orders wait until it is ashore).</summary>
    public bool AtSea(Unit u) => Fishing.AtSea(u);
    /// <summary>Jetty and fishing spots of a hut, null = fishes from the bank.</summary>
    public FishingSite FishingSiteOf(Building b) => Fishing.SiteOf(b);
    /// <summary>Boats of a hut that are not at the jetty (tests).</summary>
    public int BoatsOut(long hutId) => Fishing.BoatsOut(hutId);

    // ---------------------------------------------------------------- ashore: the workplace tick

    void FisherWork(Unit u, Building b, double dt)
    {
        if (FishingSiteOf(b) is not { } site)
        {
            TripWork(u, b, dt); // a pond or an old hut inland: from the bank
            return;
        }
        if (!FoodCanWork(b)) return;
        var j = FoodJobOf(u, b);
        var f = b.GetFootprint();
        if (u.CarryCount > 0 && u.Carry == FoodRules.Fish)
        {
            if (!GoHomeDoor(u, j, f)) return;
            int put = StoreCatch(b, u.CarryCount);
            u.CarryCount -= put;
            if (u.CarryCount <= 0) u.Carry = null;
            if (put > 0) _unitsDirty.Add(u.Id);
            if (u.CarryCount <= 0) return;
            u.Activity = UnitActivity.Idle; // the storage is full: wait for the carriers
            SetWaitReason(u, WaitReasons.StoreFull);
            return;
        }
        if (Room(b, FoodRules.Fish) < FishingRules.RoomForTrip)
        {
            SetWaitReason(u, WaitReasons.StoreFull);
            Rest(u, j, f);
            return;
        }
        var boat = Fishing.FreeBoat(b);
        if (boat == null)
        {
            SetWaitReason(u, FishingRules.TextNoBoat);
            Rest(u, j, f);
            return;
        }
        if (!GoTo(u, j, site.FootX, site.FootZ)) return;
        // Onto the jetty.
        JobOf(u).HasMove = false;
        StopWalking(Brain(u));
        Fishing.Board(u, boat);
    }

    /// <summary>Fish into the hut; returns how many fitted.</summary>
    int StoreCatch(Building b, int count)
    {
        int put = InsertInto(b, FoodRules.Fish, count);
        if (put > 0)
        {
            FoodProduced?.Invoke(b, FoodRules.Fish, put);
            MarkBuildingDirty(b);
        }
        return put;
    }

    sealed class FishingHost : IFishingHost
    {
        readonly GameAuthority _a;
        public FishingHost(GameAuthority a) => _a = a;

        public BuildingStore Buildings => _a.Buildings;
        public UnitStore Units => _a.Units;
        public Func<double, double, float> GroundAt => _a.GroundAt;
        public double JobTime => _a.JobTime;
        public double Now => _a.Changes.Now;
        public long SimTick => _a.SimTick;
        public void AtWork(Unit u) => _a.JobOf(u).AtWork = true;
        public bool IsHungry(Unit u) => _a.NeedsEnabled && WorkerFoodRules.IsHungry(u);

        public void GetHungrier(Unit u, double seconds)
        {
            if (!_a.NeedsEnabled || u.Kind != UnitRules.Worker) return;
            float before = u.Hunger;
            u.Hunger = (float)Math.Min(WorkerFoodRules.MaxHunger, before + seconds * WorkerFoodRules.HungerPerSecond * _a.WorkerHungerScale * _a.SeasonHunger);
            if (u.Hunger >= WorkerFoodRules.EatAt && u.FoodCount > 0) _a.EatFromSlot(u);
            if (WorkerFoodRules.Band(before) != WorkerFoodRules.Band(u.Hunger)) _a._unitsDirty.Add(u.Id);
        }

        public void Changed(Unit u) => _a._unitsDirty.Add(u.Id);
        public void Changed(Building b) => _a.MarkBuildingDirty(b);
        public int StoreCatch(Building hut, int count) => _a.StoreCatch(hut, count);
        public int StoreInVillage(int team, int count) => _a.VillageDeposit(team, FoodRules.Fish, count);
    }
}
