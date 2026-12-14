using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.13 town centre services (VillageWindow): taking real items out of the team's stockpile into the
// own inventory (VillageWithdrawCommand at a town centre or storehouse in reach) and drinking at a
// finished town centre (TownDrinkCommand): the water value rises by VillageRules.DrinkPerSecond over
// time while the hero stays near, paid from the team's water stock (VillageRules.Water, one unit per
// VillageRules.DrinkPointsPerWater points); it ends when full, on Stop, when the stock is empty or when
// he walks away. Drinking is transient (not saved); the owner hears TownDrinkEvent at start and end and
// VitalsEvents meanwhile. Wells (VillageRules.Well) fill the water stock while their worker works
// (WorkplaceTick, works with any dt, also the coarse far simulation).
public sealed partial class GameAuthority
{
    /// <summary>Drinking players: net id → town centre id.</summary>
    readonly Dictionary<int, long> _townDrinkers = new();
    /// <summary>Water units already taken from the stock but not drunk yet, per drinking player.</summary>
    readonly Dictionary<int, double> _drinkCredit = new();
    /// <summary>0.36: seconds since a player started drinking at a well, and the sips taken so far (VillageRules.WellSipsDue).</summary>
    readonly Dictionary<int, (double Seconds, int Sips)> _wellSips = new();

    /// <summary>The well's worker: draws VillageRules.WellWaterPerSecond into the team's water stock while it has room.</summary>
    void WellWork(Unit u, Building b, double dt)
    {
        if (b.Construction != null || Village == null || !(dt > 0)) return;
        int team = VillageRules.TeamOf(b);
        int free = FreeOfKey(team, VillageRules.Water);
        if (free <= 0)
        {
            StoreBlocked(u); // the stock is full (0.15: automatic well workers find other work, placed ones rest)
            return;
        }
        var s = b.Food ??= new FoodState();
        s.Progress = Math.Max(0, s.Progress) + dt * VillageRules.WellWaterPerSecond * BiomeRules.WellOutput(BiomeHere(b.X, b.Z));
        int n = Math.Min((int)s.Progress, free);
        if (n <= 0) return;
        s.Progress -= n;
        StockAdd(team, VillageRules.Water, n); // 0.15: clamped to the capacity
        SyncVillage(team, VillageRules.Water);
    }

    /// <summary>
    /// 0.13: every village gets the start water (VillageRules.StartStock) once. New villages got it with the
    /// start stock; an old 0.12 village whose water stock is empty gets it on its first load in 0.13, so a
    /// thirsty hero is not stuck before the first well works. A flag in the village file makes it one-time.
    /// Returns the water given (0 = none).
    /// </summary>
    public int EnsureStartWater(int team)
    {
        if (Village == null || Village.StartWaterGiven(team)) return 0;
        Village.MarkStartWater(team);
        if (Village.Count(team, VillageRules.Water) > 0) return 0;
        int n = VillageRules.StartStock.TryGetValue(VillageRules.Water, out int w) ? w : 0;
        if (n <= 0) return 0;
        n = StockAdd(team, VillageRules.Water, n); // 0.15: clamped to the capacity
        SyncVillage(team, VillageRules.Water);
        return n;
    }

    /// <summary>True while the player drinks at a town centre (or, 0.31, at a well) (tests).</summary>
    public bool IsDrinkingAtTownCentre(int netId) => _townDrinkers.ContainsKey(netId);

    /// <summary>0.31: the building the player drinks at (town centre or well), 0 = none (tests).</summary>
    public long DrinkingAt(int netId) => _townDrinkers.TryGetValue(netId, out long id) ? id : 0;

    /// <summary>0.31: the own team's well or town centre (a clan member's too, with the right to use buildings).</summary>
    bool CanUseWaterOf(int netId, Building b) => VillageRules.TeamOf(b) == TeamOf(netId) || CanControl(netId, VillageRules.TeamOf(b));

    /// <summary>VillageWithdrawCommand / TownDrinkCommand; false = not one of them.</summary>
    bool HandleTownCentre(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case VillageWithdrawCommand c:
                Withdraw(netId, p, c);
                return true;
            case TownDrinkCommand c:
                if (c.Stop) StopTownDrink(netId, VillageRules.TextDrinkStopped);
                else StartTownDrink(netId, p, c.BuildingId);
                return true;
            case DebugVitalsCommand d: // tests: thirst without waiting
                if (AllowDebugCommands)
                {
                    p.Vitals.Set(d.Food, d.Water, d.Health > 0 && p.Vitals.Health > 0 ? d.Health : p.Vitals.Health);
                    AfterIntake(netId, p);
                }
                return true;
            default:
                return HandleHeroWork(netId, p, command); // 0.13: the hero works at a building (GameAuthority.HeroWork.cs)
        }
    }

    void Withdraw(int netId, Player p, VillageWithdrawCommand c)
    {
        if (c.Count <= 0 || !VillageRules.CanWithdraw(c.Item)) return;
        var b = VillageBuildingInReach(netId, p, c.BuildingId, out var def);
        if (b == null) return;
        int team = TeamOf(netId);
        if (!VillageRules.IsDropOff(def) || VillageRules.TeamOf(b) != team)
        {
            Sink?.Send(netId, new NoticeEvent(VillageRules.TextNotVillage, true));
            return;
        }
        int have = Village.Count(team, c.Item);
        if (have <= 0)
        {
            Sink?.Send(netId, new NoticeEvent(VillageRules.TextNothingToTake, true));
            return;
        }
        int space = p.Inventory.SpaceFor(c.Item);
        int n = Math.Min(Math.Min(c.Count, have), space);
        if (n <= 0)
        {
            Sink?.Send(netId, new NoticeEvent(TextInventoryFull, true));
            return;
        }
        int taken = Village.Take(team, c.Item, n);
        int left = p.Inventory.Add(c.Item, taken); // returns what did not fit
        int added = taken - left;
        if (left > 0) Village.Add(team, c.Item, left); // never lose items
        SyncInventory(netId, p);
        SyncVillage(team, c.Item);
        if (added > 0)
            Sink?.Send(netId, new NoticeEvent($"Entnommen: {added} {ItemDatabase.NameOf(c.Item)}" + (space < Math.Min(c.Count, have) ? " (mehr passt nicht ins Inventar)" : ""), false));
    }

    void StartTownDrink(int netId, Player p, long buildingId)
    {
        if (!NeedsEnabled)
        {
            Sink?.Send(netId, new NoticeEvent(VillageRules.TextNeedsOff, true));
            return;
        }
        var b = VillageBuildingInReach(netId, p, buildingId, out var def);
        if (b == null) return;
        if (!VillageRules.CanDrinkAt(def) || !CanUseWaterOf(netId, b))
        {
            Sink?.Send(netId, new NoticeEvent(VillageRules.TextNotVillage, true));
            return;
        }
        bool well = VillageRules.IsWell(def); // 0.31: the hero drinks at the well directly (free)
        if (well && b.Construction != null) return;
        if (!well && !VillageRules.TownCentreDrinkAllowed(Buildings?.All, TeamOf(netId)))
        {
            Sink?.Send(netId, new NoticeEvent(VillageRules.TextUseWell, true));
            return;
        }
        if (!VitalsRules.HasRoom(p.Vitals.Water))
        {
            Sink?.Send(netId, new NoticeEvent(VitalsRules.TextNotThirsty, true));
            return;
        }
        if (well)
        {
            _townDrinkers[netId] = b.Id;
            _drinkCredit[netId] = 0;
            _wellSips[netId] = (0, 0); // 0.36: sips in a fixed rhythm from now on
            Sink?.Send(netId, new TownDrinkEvent(b.Id, true, p.Vitals.Water, VillageRules.DrinkPerSecond));
            return;
        }
        if (Village.Count(TeamOf(netId), VillageRules.Water) <= 0)
        {
            Sink?.Send(netId, new NoticeEvent(VillageRules.TextNoWaterStock, true));
            return;
        }
        _townDrinkers[netId] = b.Id;
        _drinkCredit[netId] = 0;
        Sink?.Send(netId, new TownDrinkEvent(b.Id, true, p.Vitals.Water, VillageRules.DrinkPerSecond));
    }

    void StopTownDrink(int netId, string notice, bool warning = false)
    {
        if (!_townDrinkers.Remove(netId, out long id)) return;
        _wellSips.Remove(netId); // 0.36
        if (_drinkCredit.Remove(netId, out double credit) && credit >= 1 && Village != null)
        {
            int team = TeamOf(netId); // whole units taken but not drunk go back into the stock
            StockAdd(team, VillageRules.Water, (int)Math.Floor(credit)); // 0.15: never above the capacity
            SyncVillage(team, VillageRules.Water);
        }
        if (_players.TryGetValue(netId, out var p))
        {
            AfterIntake(netId, p);
            Sink?.Send(netId, new TownDrinkEvent(id, false, p.Vitals.Water, 0f));
        }
        if (notice != null) Sink?.Send(netId, new NoticeEvent(notice, warning));
    }

    /// <summary>Raises the water of drinking players; ends drinking when full, too far, or the town centre is gone (called from TickVillage).</summary>
    void TickTownDrink(double dt)
    {
        if (_townDrinkers.Count == 0) return;
        foreach (var (netId, id) in _townDrinkers.ToList())
        {
            if (!_players.TryGetValue(netId, out var p))
            {
                _townDrinkers.Remove(netId);
                _drinkCredit.Remove(netId);
                _wellSips.Remove(netId); // 0.36
                continue;
            }
            var b = Buildings?.Get(id);
            var def = BuildingDatabase.Get(b?.Def);
            if (!NeedsEnabled || b == null || b.Construction != null || p.Swimming
                || StationRules.Distance(b, p.X, p.Z) > StationRange + Math.Max(def?.SizeX ?? 1, def?.SizeZ ?? 1) * 0.5 + ReachSlack)
            {
                StopTownDrink(netId, VillageRules.TextDrinkStopped, true);
                continue;
            }
            if (VillageRules.IsWell(def)) // 0.31: at the well the hero draws his own water (free, not from the stock)
            {
                // 0.36: sips in a fixed rhythm (VillageRules.WellSipSeconds), each reported at once, so the water
                // rises exactly when the figure sips (it counts the same sips from the start event).
                var (seconds, sips) = _wellSips.GetValueOrDefault(netId);
                seconds += dt;
                int due = VillageRules.WellSipsDue(seconds);
                _wellSips[netId] = (seconds, Math.Max(sips, due));
                if (due <= sips) continue;
                p.Vitals.Set(p.Vitals.Food, Math.Min(PlayerVitals.Max, p.Vitals.Water + VillageRules.WellSipWater * (due - sips)));
                if (VitalsRules.HasRoom(p.Vitals.Water)) AfterIntake(netId, p);
                if (!VitalsRules.HasRoom(p.Vitals.Water))
                {
                    p.Vitals.Set(p.Vitals.Food, PlayerVitals.Max);
                    StopTownDrink(netId, VillageRules.TextDrinkDone);
                }
                continue;
            }
            // Paid from the water stock: units are taken in small chunks (fewer stockpile events), the rest stays as credit.
            int team = TeamOf(netId);
            double want = Math.Min(VillageRules.DrinkPerSecond * dt, PlayerVitals.Max - p.Vitals.Water) / VillageRules.DrinkPointsPerWater;
            double credit = _drinkCredit.GetValueOrDefault(netId);
            if (credit < want)
            {
                int taken = Village.Take(team, VillageRules.Water, Math.Max(3, (int)Math.Ceiling(want - credit)));
                if (taken > 0) SyncVillage(team, VillageRules.Water);
                credit += taken;
            }
            double units = Math.Min(want, credit);
            _drinkCredit[netId] = credit - units;
            if (units <= 0)
            {
                StopTownDrink(netId, VillageRules.TextNoWaterStock, true);
                continue;
            }
            p.Vitals.Set(p.Vitals.Food, p.Vitals.Water + (float)(units * VillageRules.DrinkPointsPerWater));
            if (!VitalsRules.HasRoom(p.Vitals.Water))
            {
                p.Vitals.Set(p.Vitals.Food, PlayerVitals.Max);
                StopTownDrink(netId, VillageRules.TextDrinkDone);
            }
        }
    }
}
