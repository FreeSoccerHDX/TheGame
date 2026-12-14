using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.13: the hero works at a production building himself (HeroWorkCommand, rules in src/Game/HeroWork.cs).
// While he stays within HeroWorkRules.Reach (+ ReachSlack) of a finished field, mill, fisher, hunter,
// gatherer or well of his team he counts like one more worker: the field is sown / harvested, the mill
// grinds, the huts bring one trip's yield per cycle, the well draws water — with the same numbers as the
// workers' ticks (GameAuthority.Food.cs, TownCentre.cs), into the building's storage (never the hero's
// inventory). At a mine he stays at the portal and hews like one miner (the mine's yield table, research
// speed included), each item straight into the team's stockpile; at a forester he plants one sapling per
// cycle (from the forester's store, else the stockpile) on a free spot of the work area (no walking: the
// sapling appears there). It ends on Stop, when he walks away, swims, or the building is gone. Everybody hears
// HeroWorkEvent on start, stop and when "busy" changes (the grain grows: waiting). Transient, not saved.
public sealed partial class GameAuthority
{
    sealed class HeroJob
    {
        public long Building;
        public double Timer;
        public int Stage = -1;
        public bool Busy;
        public string Node;
        // 0.13 mine: the item being hewn, its rate per second and the count of items so far (picks the next).
        public string Item;
        public double Rate;
        public int Trip;
    }

    readonly Dictionary<int, HeroJob> _heroJobs = new();

    /// <summary>Cycles of hero work that produced something (tests, logs).</summary>
    public int HeroWorkDone { get; private set; }

    /// <summary>The building a player works at (0 = none).</summary>
    public long HeroWorkOf(int netId) => _heroJobs.TryGetValue(netId, out var j) ? j.Building : 0;

    /// <summary>True while the player's work at the building goes on right now (not waiting).</summary>
    public bool HeroWorkBusy(int netId) => _heroJobs.TryGetValue(netId, out var j) && j.Busy;

    /// <summary>True while some hero works at the building (food buildings run like with a worker).</summary>
    public bool HeroWorksAt(long buildingId)
    {
        if (_heroJobs.Count == 0) return false;
        foreach (var j in _heroJobs.Values)
            if (j.Building == buildingId) return true;
        return false;
    }

    /// <summary>HeroWorkCommand; false = not one.</summary>
    bool HandleHeroWork(int netId, Player p, GameCommand command)
    {
        if (command is not HeroWorkCommand c) return false;
        if (c.Stop) StopHeroWork(netId, null);
        else StartHeroWork(netId, p, c.BuildingId);
        return true;
    }

    void StartHeroWork(int netId, Player p, long id)
    {
        var b = Buildings?.Get(id);
        if (b == null)
        {
            Sink?.Send(netId, new BuildingRemovedEvent(id, 0));
            return;
        }
        var def = BuildingDatabase.Get(b.Def);
        if (VillageRules.IsWell(def)) // 0.31: the hero drinks at the well; drawing water for the stock is the workers' job
        {
            Sink?.Send(netId, new NoticeEvent(VillageRules.TextWellNoWork, true));
            return;
        }
        if (HeroWorkRules.CanWork(def) && !HeroWorkRules.HeroMayWork(def)) // 0.34: only the field; elsewhere only workers produce
        {
            Sink?.Send(netId, new NoticeEvent(HeroWorkRules.TextOnlyWorkers, true));
            return;
        }
        if (!HeroWorkRules.CanWork(def) || b.Construction != null || VillageRules.TeamOf(b) != TeamOf(netId))
        {
            Sink?.Send(netId, new NoticeEvent(HeroWorkRules.TextCannot, true));
            return;
        }
        if (p.Swimming || !HeroWorkRules.InReach(b.GetFootprint(def), p.X, p.Z, ReachSlack))
        {
            Sink?.Send(netId, new NoticeEvent(TextTooFar, true));
            return;
        }
        if (_heroJobs.TryGetValue(netId, out var old))
        {
            if (old.Building == id) return;
            StopHeroWork(netId, null);
        }
        _heroJobs[netId] = new HeroJob { Building = id };
        Sink?.Broadcast(new HeroWorkEvent(netId, id, true, false));
    }

    void StopHeroWork(int netId, string notice)
    {
        if (!_heroJobs.Remove(netId, out var j)) return;
        Sink?.Broadcast(new HeroWorkEvent(netId, j.Building, false, false));
        if (notice != null) Sink?.Send(netId, new NoticeEvent(notice, true));
    }

    /// <summary>Every tick (TickVillage): checks the distance and runs the work of every working hero.</summary>
    void TickHeroWork(double dt)
    {
        if (_heroJobs.Count == 0 || !(dt > 0)) return;
        foreach (var (netId, j) in _heroJobs.ToList())
        {
            if (!_players.TryGetValue(netId, out var p))
            {
                _heroJobs.Remove(netId);
                Sink?.Broadcast(new HeroWorkEvent(netId, j.Building, false, false));
                continue;
            }
            var b = Buildings?.Get(j.Building);
            var def = BuildingDatabase.Get(b?.Def);
            if (b == null || def == null || b.Construction != null || p.Swimming
                || !HeroWorkRules.InReach(b.GetFootprint(def), p.X, p.Z, ReachSlack + 0.5))
            {
                StopHeroWork(netId, HeroWorkRules.TextStopped);
                continue;
            }
            int done = HeroWorkDone;
            bool busy = HeroWorkStep(j, b, def, dt * HeroWorkFactor(netId)); // 0.16: "Arbeitstempo" (GameAuthority.HeroSkills.cs)
            if (HeroWorkDone > done) GainXp(netId, (HeroWorkDone - done) * SkillDatabase.Data.Xp.HeroWork);
            if (busy == j.Busy) continue;
            j.Busy = busy;
            Sink?.Broadcast(new HeroWorkEvent(netId, b.Id, true, busy));
        }
    }

    /// <summary>One tick of the hero's work at the building; true while it goes on (false = waiting).</summary>
    bool HeroWorkStep(HeroJob j, Building b, BuildingDef def, double dt)
    {
        double now = Changes.Now;
        if (MineRules.IsMine(def)) return HeroMineStep(j, b, def, dt); // 0.13
        if (b.Def == FoodRules.Forester) return HeroForesterStep(j, b, dt); // 0.13
        var s = b.Food ??= new FoodState();
        switch (b.Def)
        {
            case FoodRules.Field:
            {
                int stage = FoodRules.FieldStage(s, now);
                bool sow = stage == 0, harvest = stage == FoodRules.RipeStage && Room(b, FoodRules.Grain) >= FoodRules.GrainPerHarvest;
                if (stage != j.Stage)
                {
                    j.Stage = stage;
                    j.Timer = 0;
                }
                if (!sow && !harvest) return false; // the grain grows, or the storage is full
                j.Timer += dt;
                if (j.Timer < (sow ? FoodRules.SowSeconds : FoodRules.HarvestSeconds)) return true;
                j.Timer = 0;
                if (sow) s.Sown = Math.Max(now, 1e-3);
                else
                {
                    int put = InsertInto(b, FoodRules.Grain, FoodRules.GrainPerHarvest);
                    if (put > 0) FoodProduced?.Invoke(b, FoodRules.Grain, put);
                    s.Sown = 0;
                }
                s.Stage = FoodRules.FieldStage(s, now);
                j.Stage = s.Stage;
                MarkBuildingDirty(b);
                HeroWorkDone++;
                return true;
            }
            case FoodRules.Mill:
            {
                if (Count(b, FoodRules.Grain) < FoodRules.GrainPerBread || Room(b, FoodRules.Bread) < 1) return false;
                _millWorked[b.Id] = now;
                if (!s.Working)
                {
                    s.Working = true;
                    MarkBuildingDirty(b);
                }
                s.Progress += dt; // with a worker as well: twice as fast
                if (s.Progress < FoodRules.MillSeconds) return true;
                s.Progress = 0;
                var (item, taken) = ExtractFrom(b, it => it == FoodRules.Grain, FoodRules.GrainPerBread);
                if (item == null || taken < FoodRules.GrainPerBread)
                {
                    if (taken > 0) InsertInto(b, FoodRules.Grain, taken);
                    return true;
                }
                int put = InsertInto(b, FoodRules.Bread, 1);
                if (put > 0) FoodProduced?.Invoke(b, FoodRules.Bread, put);
                HeroWorkDone++;
                return true;
            }
            case FoodRules.Fisher:
            case FoodRules.Hunter:
            {
                bool fish = b.Def == FoodRules.Fisher;
                string item = fish ? FoodRules.Fish : FoodRules.Venison;
                var (max, regen) = FoodRules.StockOf(b.Def);
                if (FoodRules.StockLeft(s, max, regen, now) < 1 || Room(b, item) < 1) return false;
                j.Timer += dt;
                if (j.Timer < (fish ? FoodRules.FishSeconds : FoodRules.HuntSeconds) + HeroWorkRules.TripSeconds) return true;
                j.Timer = 0;
                int load = FoodRules.TakeStock(s, max, regen, now, fish ? FoodRules.FishPerTrip : FoodRules.VenisonPerTrip);
                int put = load > 0 ? InsertInto(b, item, load) : 0;
                if (put > 0) FoodProduced?.Invoke(b, item, put);
                MarkBuildingDirty(b);
                HeroWorkDone++;
                return true;
            }
            case FoodRules.Gatherer:
            {
                if (Room(b, FoodRules.Apple) < 1) return false;
                var f = b.GetFootprint(def);
                if (j.Node == null || !ResourceId.TryParse(j.Node, out var nid) || NodeGone(nid))
                {
                    j.Node = HeroAppleTree(b, s, f, now);
                    if (j.Node == null) return false; // no tree with apples near
                }
                j.Timer += dt;
                if (j.Timer < FoodRules.PickSeconds + HeroWorkRules.TripSeconds) return true;
                j.Timer = 0;
                s.Picked ??= new List<PickedTree>();
                s.Picked.RemoveAll(pt => now - pt.At >= FoodRules.TreeRegrowSeconds || pt.Node == j.Node);
                s.Picked.Add(new PickedTree { Node = j.Node, At = now });
                j.Node = null;
                int put = InsertInto(b, FoodRules.Apple, FoodRules.ApplesPerTree);
                if (put > 0) FoodProduced?.Invoke(b, FoodRules.Apple, put);
                MarkBuildingDirty(b);
                HeroWorkDone++;
                return true;
            }
            case VillageRules.Well:
            {
                if (Village == null) return false;
                int team = VillageRules.TeamOf(b);
                int free = FreeOfKey(team, VillageRules.Water);
                if (free <= 0) return false;
                s.Progress = Math.Max(0, s.Progress) + dt * VillageRules.WellWaterPerSecond * BiomeRules.WellOutput(BiomeHere(b.X, b.Z));
                int n = Math.Min((int)s.Progress, free);
                if (n <= 0) return true;
                s.Progress -= n;
                StockAdd(team, VillageRules.Water, n); // 0.15: clamped to the capacity
                SyncVillage(team, VillageRules.Water);
                HeroWorkDone++;
                return true;
            }
            case HerdRules.Pasture: // 0.14 (GameAuthority.Herds.cs)
            case HerdRules.Coop:
                return HeroHerdStep(ref j.Timer, b, dt);
            default:
                return false;
        }
    }

    /// <summary>Items the hero hewed at mines so far (tests, logs).</summary>
    public int HeroMined { get; private set; }

    /// <summary>
    /// The hero at a mine: hews like one miner (MineRules.Pick per item, the team's rock gathering speed) and
    /// puts each item straight into the team's stockpile; waits while the store is full or no drop-off exists.
    /// </summary>
    bool HeroMineStep(HeroJob j, Building b, BuildingDef def, double dt)
    {
        int team = VillageRules.TeamOf(b);
        if (j.Item == null)
        {
            (j.Item, j.Rate) = MinePick(b, def, -1 - team, j.Trip); // 0.34: iron veins
            if (j.Item == null) return false;
            MineLoadStarted(b);
        }
        if (Village == null || !Buildings.All.Any(o => VillageRules.TeamOf(o) == team && IsDropOff(o)) || FreeOf(team, j.Item, fresh: false) <= 0) return false;
        j.Timer += dt * j.Rate * GatherFactor(team, ResourceKind.Rock);
        if (j.Timer < 1) return true;
        j.Timer -= 1;
        string item = j.Item;
        int put = Deposit(team, item, 1);
        if (put <= 0) return false;
        j.Item = null;
        j.Trip++;
        HeroMined += put;
        MineProduced?.Invoke(b, item, put);
        HeroWorkDone++;
        return true;
    }

    /// <summary>Saplings the hero planted at foresters so far (tests, logs).</summary>
    public int HeroPlanted { get; private set; }

    /// <summary>
    /// The hero at a forester: every FoodRules.PlantSeconds + HeroWorkRules.TripSeconds one sapling from the
    /// forester's store (else the team's stockpile) is planted on a free spot of the work area. Waits without
    /// saplings, with a full area (FoodRules.MaxSaplings) or without a free spot.
    /// </summary>
    bool HeroForesterStep(HeroJob j, Building b, double dt)
    {
        int team = VillageRules.TeamOf(b);
        string item = Count(b, ForestryRules.SaplingBroadleaf) > 0 ? ForestryRules.SaplingBroadleaf
            : Count(b, ForestryRules.SaplingConifer) > 0 ? ForestryRules.SaplingConifer
            : VillageCount(team, ForestryRules.SaplingBroadleaf) > 0 ? ForestryRules.SaplingBroadleaf
            : VillageCount(team, ForestryRules.SaplingConifer) > 0 ? ForestryRules.SaplingConifer : null;
        if (item == null || GrowingSaplings(b) >= FoodRules.MaxSaplings) return false;
        j.Timer += dt;
        if (j.Timer < FoodRules.PlantSeconds + HeroWorkRules.TripSeconds) return j.Stage != 1; // Stage 1: no free spot last time (waiting)
        if (!HeroForestSpot(b, j, out var id, out double x, out double z))
        {
            j.Stage = 1;
            j.Timer = FoodRules.PlantSeconds + HeroWorkRules.TripSeconds - 2; // no room: wait, look again in 2 s
            return false;
        }
        j.Stage = -1;
        j.Timer = 0;
        bool fromStore = Count(b, item) > 0;
        if (fromStore)
        {
            var (got, n) = ExtractFrom(b, it => it == item, 1);
            if (got == null || n <= 0) return true;
        }
        else
        {
            if (Village.Take(team, item, 1) <= 0) return true;
            SyncVillage(team, item);
        }
        PlantAt(id, x, z, ForestryRules.ConiferOf(item), b.Id, 0);
        HeroPlanted++;
        HeroWorkDone++;
        return true;
    }

    /// <summary>A free spot in the forester's work area that no worker is about to plant (random, like the worker's).</summary>
    bool HeroForestSpot(Building b, HeroJob j, out ResourceId id, out double x, out double z)
    {
        var busy = new HashSet<string>(_foodJobs.Values.Where(fj => fj.Node != null).Select(fj => fj.Node));
        var (cx, cz) = ForestryRules.AreaCentre(b);
        var rng = new Random(unchecked((int)(b.Id * 7919 + (long)(Changes.Now * 10) + j.Trip * 31)));
        j.Trip++;
        for (int i = 0; i < 40; i++)
        {
            double a = rng.NextDouble() * Math.PI * 2, r = Math.Sqrt(rng.NextDouble()) * (ForestryRules.AreaRadius(b) - 0.5); // 0.38: the set radius
            x = cx + Math.Cos(a) * r;
            z = cz + Math.Sin(a) * r;
            id = ForestryRules.CellOf(x, z);
            if (!busy.Contains(id.ToString()) && PlantSpotOk(id, x, z, busy)) return true;
        }
        id = default;
        x = z = 0;
        return false;
    }

    /// <summary>The nearest broadleaf tree around the gatherer's hut that bears apples and nobody picks (null = none).</summary>
    string HeroAppleTree(Building b, FoodState s, Footprint f, double now)
    {
        var picked = new HashSet<string>((s.Picked ?? new List<PickedTree>()).Where(pt => now - pt.At < FoodRules.TreeRegrowSeconds).Select(pt => pt.Node));
        foreach (var jb in _foodJobs.Values)
            if (jb.Node != null) picked.Add(jb.Node);
        foreach (var hj in _heroJobs.Values)
            if (hj.Node != null) picked.Add(hj.Node);
        string best = null;
        double bestD = double.MaxValue;
        foreach (var (id, facts) in Nodes.Near(f.CenterX, f.CenterZ, FoodRules.GatherRange))
        {
            if (id.Kind != ResourceKind.Tree || facts.Def?.Id != ResourceDatabase.BroadleafTree || NodeGone(id)) continue;
            string key = id.ToString();
            if (picked.Contains(key)) continue;
            double d = FoodDist(facts.X, facts.Z, f.CenterX, f.CenterZ);
            if (d < bestD)
            {
                bestD = d;
                best = key;
            }
        }
        return best;
    }
}
