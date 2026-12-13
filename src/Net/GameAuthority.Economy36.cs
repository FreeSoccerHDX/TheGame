using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.36 economy (agent G; rules in src/Game/Economy36.cs):
// - BuildingSettingsCommand: Building.Priority and Building.Disabled of an own building (synced with the building, saved).
// - Store handling time: a worker hands in / takes out each item in StoreRules.SecondsPerItem (DeliverStep, CarryStep).
// - Store levels: StoreRules capacity levels (research "storage.levels" unlocks them) and "Lade-/Entladezeit" levels,
//   built like the 0.15 upgrades (UpgradeBuildingCommand with Kind). Worlds from before 0.36 (stores without
//   StoreLevel) get the level that keeps their old research capacity bonus, once, right after loading.
// - Reserved upgrade materials: an upgrade takes its materials out of the free stock at once (reserved, nothing else can
//   use them) and lists them in Building.UpgradeWait / UpgradeMissing; carriers fetch them from a store ("up:" carry
//   jobs) and bring them to the building, the hero can bring them from his inventory; the work starts when all are there.
//   Once a second a running upgrade whose carried materials got lost (carrier re-ordered, died) reserves them again.
public sealed partial class GameAuthority
{
    /// <summary>0.36: scales the per-item store handling time (1 = StoreRules; 0 = instant, e.g. benchmarks).</summary>
    public double StoreHandlingScale { get; set; } = 1.0;

    /// <summary>0.36: a worker started handing in (true) / taking out (false) items at a store: unit, store, items, seconds (tests, logs).</summary>
    public event Action<Unit, Building, int, double, bool> StoreHandling;
    /// <summary>0.36: materials arrived at an upgrade: building, item, count (tests, logs).</summary>
    public event Action<Building, string, int> UpgradeSupplied;
    /// <summary>0.36: stores of an old world converted to capacity levels (tests, logs).</summary>
    public int StoresConverted { get; private set; }

    double _econTimer;
    readonly Dictionary<long, double> _heroSupplyNotice = new();

    // ---------------------------------------------------------------- settings

    void ApplyBuildingSettings(int netId, BuildingSettingsCommand c)
    {
        var b = Buildings?.Get(c.BuildingId);
        var def = BuildingDatabase.Get(b?.Def);
        if (b == null || def == null) return;
        if (netId != 0 && !CanControl(netId, VillageRules.TeamOf(b)))
        {
            Sink?.Send(netId, new NoticeEvent(UpgradeRules.TextNotOwn, true));
            return;
        }
        bool changed = false;
        if (c.Priority is int pr && BuildingPriorityRules.Applies(def))
        {
            int p = BuildingPriorityRules.Clamp(pr);
            if (p != b.Priority)
            {
                b.Priority = p;
                changed = true;
            }
        }
        if (!string.IsNullOrEmpty(c.Toggle) && BuildingToggleRules.Toggles(def).Contains(c.Toggle))
        {
            if (c.Off && BuildingToggleRules.Enabled(b, c.Toggle) && (b.Disabled?.Count ?? 0) < BuildingToggleRules.MaxEntries)
            {
                (b.Disabled ??= new HashSet<string>(StringComparer.Ordinal)).Add(c.Toggle);
                changed = true;
            }
            else if (!c.Off && b.Disabled != null && b.Disabled.Remove(c.Toggle))
            {
                if (b.Disabled.Count == 0) b.Disabled = null;
                changed = true;
            }
        }
        changed |= ApplySmeltSettings(b, c); // 0.39: fuel order, wood reserve (GameAuthority.Smelting.cs)
        if (changed) BroadcastBuilding(b, netId);
    }

    /// <summary>0.36: an input the building still wants (not switched off).</summary>
    bool InputWanted(Building b, string item) => BuildingToggleRules.Enabled(b, item) && (!SmeltRules.HasReserve(b?.Def) || SmeltWants(b, item)); // 0.39: fuel order, reserve

    // ---------------------------------------------------------------- store levels

    /// <summary>Highest store capacity level the team has unlocked (research "storage.levels").</summary>
    public int StoreMaxLevel(int team) => StoreRules.MaxLevelFor(Modifier(team, StoreRules.KeyLevels));

    /// <summary>Materials of the upgrade of a kind (null = the 0.15 level).</summary>
    static List<BuildCost> UpgradeCost(Building b, BuildingDef def, string kind) => UpgradeLines.Cost(def, kind, UpgradeLines.Done(b, kind)); // 0.40: all lines

    /// <summary>
    /// Worlds from before 0.36: stores without a StoreLevel get the level that keeps at least their team's old storage
    /// research bonus (+20/25/25/50 % of the base game's four researches, plus any "storage.capacity" of mods). A world
    /// where any store already has a level is a 0.36 world: its unset stores (should not exist) start at 0.
    /// </summary>
    public int ConvertStoreLevels()
    {
        if (Buildings == null) return 0;
        List<Building> unset = null;
        bool newWorld = false;
        foreach (var b in Buildings.All)
        {
            if (!StoreRules.IsStore(BuildingDatabase.Get(b.Def))) continue;
            if (b.StoreLevel == null) (unset ??= new List<Building>()).Add(b);
            else newWorld = true;
        }
        if (unset == null) return 0;
        int n = 0;
        foreach (var b in unset)
        {
            int level = 0;
            if (!newWorld)
            {
                int team = VillageRules.TeamOf(b);
                var t = Tech?.Of(team);
                double percent = Tech?.Modifier(team, TechRules.KeyStorage) ?? 0;
                if (t != null)
                    foreach (var (id, p) in StoreRules.LegacyPercent)
                        if (t.Has(id)) percent += p;
                level = StoreRules.LevelForPercent(percent);
            }
            b.StoreLevel = level;
            if (level > 0) n++;
            BroadcastBuilding(b, 0);
        }
        _capCache.Clear();
        StoresConverted += n;
        return n;
    }

    /// <summary>Seconds a worker needs to hand in or take out <paramref name="items"/> items at a store (0 = no store/no time).</summary>
    public double HandlingSeconds(Building store, int items)
    {
        if (store == null || items <= 0 || !(StoreHandlingScale > 0)) return 0;
        var def = BuildingDatabase.Get(store.Def);
        if (!StoreRules.IsStore(def)) return 0;
        int age = TechRules.AgeIndex(Tech?.Of(VillageRules.TeamOf(store)));
        return items * StoreRules.SecondsPerItem(store, def, age) * StoreHandlingScale;
    }

    /// <summary>
    /// A worker at a store waits the handling time once before handing in / taking out (true = still waiting; the
    /// caller returns). Works with the coarse step: the wait runs down by dt in StepUnit.
    /// </summary>
    bool StoreHandlingWait(Unit u, UnitBrain b, Building store, int items, bool handIn)
    {
        if (b.Handled)
        {
            if (b.Wait > 0) return true;
            b.Handled = false;
            return false;
        }
        double t = HandlingSeconds(store, items);
        if (t <= 0) return false;
        b.Handled = true;
        b.Wait = t;
        u.Activity = UnitActivity.Work;
        StoreHandling?.Invoke(u, store, items, t, handIn);
        return true;
    }

    // ---------------------------------------------------------------- reserved upgrade materials

    /// <summary>The building's running upgrade still has reserved <paramref name="item"/> in the store (carriers fetch it).</summary>
    static bool UpgradeFetch(Building b, string item) => UpgradeRunning(b) && UpgradeSupplyRules.Waiting(b, item) > 0;

    /// <summary>A carrier takes up to <paramref name="max"/> reserved items of the upgrade from the store; returns the count.</summary>
    int TakeUpgradeMaterial(Building b, string item, int max)
    {
        int n = Math.Min(UpgradeSupplyRules.Waiting(b, item), max);
        if (n <= 0) return 0;
        b.UpgradeWait[item] -= n;
        b.UpgradeWait = UpgradeSupplyRules.Clean(b.UpgradeWait);
        BroadcastBuilding(b, 0);
        return n;
    }

    /// <summary>A carrier arrives with items for the upgrade: the part in transit is taken; returns the count.</summary>
    int DeliverUpgradeMaterial(Building b, string item, int count)
    {
        if (!UpgradeRunning(b)) return 0;
        int n = UpgradeSupplyRules.Deliver(b, item, count, own: false, out _);
        if (n <= 0) return 0;
        BroadcastBuilding(b, 0);
        UpgradeSupplied?.Invoke(b, item, n);
        return n;
    }

    /// <summary>Tests and debug commands: the reserved materials of a running upgrade are on site at once.</summary>
    public void SupplyUpgradeNow(Building b)
    {
        if (b?.UpgradeMissing == null) return;
        b.UpgradeMissing = b.UpgradeWait = null;
        MarkBuildingDirty(b);
    }

    /// <summary>Tests and tours: the reserved materials arrive at once, then the work is added (true = finished).</summary>
    public bool AddUpgradeWorkSupplied(Building b, double workSeconds)
    {
        SupplyUpgradeNow(b);
        return AddUpgradeWork(b, workSeconds);
    }

    /// <summary>The hero builds on an upgrade with missing materials: matching items of his inventory go in, reserved ones go back to the stock.</summary>
    void HeroSupplyUpgrade(int netId, Player p, Building b)
    {
        SettleOwnStock(b); // 0.39
        if (!UpgradeSupplyRules.AnyMissing(b) || p?.Inventory == null) return;
        int team = VillageRules.TeamOf(b);
        bool any = false;
        foreach (var item in b.UpgradeMissing.Keys.ToList())
        {
            int have = p.Inventory.Count(item);
            if (have <= 0) continue;
            int n = UpgradeSupplyRules.Deliver(b, item, have, own: true, out int freed);
            if (n <= 0) continue;
            p.Inventory.Remove(item, n);
            if (freed > 0 && Village != null)
            {
                Village.Add(team, item, freed);
                SyncVillage(team, item);
            }
            UpgradeSupplied?.Invoke(b, item, n);
            any = true;
            if (b.UpgradeMissing == null) break;
        }
        if (any)
        {
            SyncInventory(netId, p);
            BroadcastBuilding(b, netId);
        }
        if (UpgradeSupplyRules.AnyMissing(b))
        {
            double now = Changes.Now;
            if (_heroSupplyNotice.TryGetValue(netId, out double t) && now >= t && now - t < 4) return;
            _heroSupplyNotice[netId] = now;
            Sink?.Send(netId, new NoticeEvent($"{UpgradeSupplyRules.TextMissing}: {UpgradeSupplyRules.MissingText(b)} – Träger holen es aus dem Lager", true));
        }
    }

    /// <summary>Once a second: converts old stores; re-reserves upgrade materials whose carriers lost them.</summary>
    void TickEconomy36(double dt)
    {
        if (Buildings == null) return;
        _econTimer += dt;
        if (_econTimer < 1.0) return;
        _econTimer = 0;
        ConvertStoreLevels();
        TickCollective(); // 0.40: waiting upgrades (GameAuthority.CollectiveUpgrades.cs)
        foreach (var b in Buildings.All.Where(b => UpgradeRunning(b) && b.UpgradeWait != null).ToList()) SettleOwnStock(b); // 0.39 (GameAuthority.Payments39.cs)
        List<Building> open = null;
        foreach (var b in Buildings.All)
            if (UpgradeRunning(b) && b.UpgradeMissing != null && b.UpgradeMissing.Keys.Any(k => UpgradeSupplyRules.InTransit(b, k) > 0))
                (open ??= new List<Building>()).Add(b);
        if (open == null || Units == null) return;
        var carried = new Dictionary<(long, string), int>();
        foreach (var u in Units.All)
            if ((u.Order == UnitOrder.Carry && u.Target != 0 && u.CarryCount > 0 && u.Carry != null) || BringsToUpgrade(u)) // 0.39: builders bring it too
                carried[(u.Target, u.Carry)] = carried.GetValueOrDefault((u.Target, u.Carry)) + u.CarryCount;
        foreach (var b in open)
        {
            int team = VillageRules.TeamOf(b);
            bool changed = false;
            foreach (var item in b.UpgradeMissing.Keys.ToList())
            {
                int lost = UpgradeSupplyRules.InTransit(b, item) - carried.GetValueOrDefault((b.Id, item));
                if (lost <= 0) continue;
                int got = Village?.Take(team, item, lost) ?? 0; // reserved again from the free stock
                if (got > 0) SyncVillage(team, item);
                (b.UpgradeWait ??= new Dictionary<string, int>(StringComparer.Ordinal))[item] = UpgradeSupplyRules.Waiting(b, item) + got;
                if (got < lost) b.UpgradeMissing[item] -= lost - got; // not in the stock any more: forgiven (it was paid when the upgrade started)
                changed = true;
            }
            if (!changed) continue;
            b.UpgradeWait = UpgradeSupplyRules.Clean(b.UpgradeWait);
            b.UpgradeMissing = UpgradeSupplyRules.Clean(b.UpgradeMissing);
            BroadcastBuilding(b, 0);
        }
    }
}
