using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.49 famine: a village whose stockpile holds no food gets out of it by itself. Before, a starving worker did nothing but
// wait for food in the store, and nobody was left to bring it there although huts and mills were full of it.
//   - A hungry worker with an empty slot who finds no food in the store eats at the nearest building of his village that
//     holds food ready to be fetched (FoodSite).
//   - A starving worker goes on, slowly, with everything that brings food (FeedsVillage): food workplaces, carrying food
//     or for a food workplace, building one; and he always finishes a delivery he has in his hands.
//   - His other automatic work ends, and the job board gives him only such work (FeedingJob).
public sealed partial class GameAuthority
{
    /// <summary>Seconds (play time) the list of buildings with food is kept.</summary>
    const double FoodSiteSeconds = 2;

    readonly Dictionary<int, (double At, List<Building> Sites)> _foodSites = new();

    /// <summary>A worker took food straight from a building because the store had none: unit, building, item (tests, logs).</summary>
    public event System.Action<Unit, Building, string> UnitAteAtBuilding;

    bool Starves(Unit u) => NeedsEnabled && WorkerFoodRules.IsStarving(u);

    /// <summary>A workplace that makes food (the forester shares the job category, but nobody eats saplings; water feeds nobody).</summary>
    static bool MakesFood(BuildingDef def) =>
        def != null && def.WorkerSlots > 0 && JobRules.CategoryOf(def) == JobCategory.Food && def.Id != FoodRules.Forester && def.Id != VillageRules.Well;

    bool MakesFood(long building) => building != 0 && MakesFood(BuildingDefOf(building));

    /// <summary>The unit's order helps against the famine: a starving worker goes on with it.</summary>
    bool FeedsVillage(Unit u)
    {
        if (u.CarryCount > 0 && u.Carry != null && (u.Delivering || u.Order == UnitOrder.Carry)) return true; // hands free first
        return u.Order switch
        {
            UnitOrder.Work => MakesFood(u.Target) || BuildingDefOf(u.Target)?.Id == VillageRules.Well,
            UnitOrder.Build => MakesFood(u.Target),
            UnitOrder.Carry => VillageRules.IsFood(u.Want) || MakesFood(u.Target) || MakesFood(u.Source) || (u.Want == null && MakesFood(u.PorterAt)),
            UnitOrder.Haul => HoldsFood(Piles.Get(u.Target)),
            _ => false,
        };
    }

    static bool HoldsFood(ItemPile pile) => pile?.Items != null && pile.Items.Exists(e => e != null && e.Count > 0 && VillageRules.IsFood(e.Item));

    /// <summary>TryAssign: a job a starving worker may take.</summary>
    bool FeedingJob(OpenJob job) => job.Order switch
    {
        UnitOrder.Work or UnitOrder.Build => MakesFood(job.Target),
        UnitOrder.Carry => !job.Up && (VillageRules.IsFood(job.Item) || MakesFood(job.Target) || MakesFood(job.Source)),
        UnitOrder.Haul => VillageRules.IsFood(job.Item),
        _ => false,
    };

    /// <summary>The nearest building of the worker's village with food to fetch (null = none).</summary>
    Building FoodSite(Unit u)
    {
        if (Buildings == null) return null;
        if (!_foodSites.TryGetValue(u.Team, out var known) || JobTime - known.At > FoodSiteSeconds || JobTime < known.At)
        {
            var sites = new List<Building>();
            foreach (var b in Buildings.All)
                if (VillageRules.TeamOf(b) == u.Team && ReadyFood(b) != null) sites.Add(b);
            _foodSites[u.Team] = known = (JobTime, sites);
        }
        Building best = null;
        double bestD = double.MaxValue;
        foreach (var b in known.Sites)
        {
            double d = Dist(u.X, u.Z, b.X, b.Z);
            if (d >= bestD || KickedFrom(u.Id, b.Id) || Buildings.Get(b.Id) != b || ReadyFood(b) == null) continue;
            (best, bestD) = (b, d);
        }
        return best;
    }

    /// <summary>The most nourishing product lying in a building (null = no food, or only material the building needs).</summary>
    static string ReadyFood(Building b)
    {
        if (b?.Storage == null || b.Construction != null) return null;
        var def = BuildingDatabase.Get(b.Def);
        if (def == null || def.StorageSlots <= 0 || (def.WorkerSlots <= 0 && def.Inputs == null)) return null; // chests belong to the player
        string best = null;
        foreach (var s in b.Storage)
            if (s != null && s.Count > 0 && WorkerFoodRules.ValueOf(s.Item) > WorkerFoodRules.ValueOf(best) && TransportRules.IsOutput(b, def, s.Item)) best = s.Item;
        return best;
    }

    /// <summary>Food trip to a building (UnitBrain.FoodAt): takes his share there and eats.</summary>
    void FoodSiteStep(Unit u, UnitBrain b, double dt)
    {
        var site = Buildings.Get(b.FoodAt);
        string item = ReadyFood(site);
        if (item == null)
        {
            EndFoodTrip(u, b);
            return;
        }
        var f = site.GetFootprint();
        var way = WalkToDoor(u, b, site, f, dt);
        if (way == WalkResult.Walking) return;
        if (way == WalkResult.Failed)
        {
            NoWayTo(u, site.Id);
            EndFoodTrip(u, b);
            return;
        }
        StopWalking(b);
        u.Activity = UnitActivity.Idle;
        Face(u, f.CenterX - u.X, f.CenterZ - u.Z);
        int n = ExtractFrom(site, i => i == item, WorkerFoodRules.FamineShare(u.Hunger, item)).Count;
        if (n > 0)
        {
            (u.FoodItem, u.FoodCount) = (item, n);
            _unitsDirty.Add(u.Id);
            UnitFoodTaken?.Invoke(u, item, n);
            UnitAteAtBuilding?.Invoke(u, site, item);
            if (u.Hunger >= WorkerFoodRules.EatAt) EatFromSlot(u);
        }
        EndFoodTrip(u, b);
    }
}
