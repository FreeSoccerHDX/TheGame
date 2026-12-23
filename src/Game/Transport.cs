using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// Transport between workplaces and the store. Whoever works in a building only works there: what he makes stays in the
// building until a carrier ("Träger") fetches it, and material comes with a carrier too. A building holds only a few loads
// of a product (OutputCap); when they are there its "Ausgang" is full and work stops until somebody carries them away.
// When carriers of the village set out depends on the workers' level (OutputReady, InputWanted). Godot-free.

/// <summary>What a building needs from the carriers (TransportRules.StateOf).</summary>
public enum TransportNeed : byte
{
    None = 0,
    /// <summary>A product has no room any more: the work stops.</summary>
    OutputFull = 1,
    /// <summary>A material is missing that the store has: the work stops.</summary>
    InputEmpty = 2,
}

/// <summary>Numbers, texts and the pure rules of carriers and building outputs.</summary>
public static class TransportRules
{
    /// <summary>Most of a product a building holds without "outputCap" in data/buildings.json.</summary>
    public const int DefaultOutputCap = 20;
    /// <summary>Level 3: products are fetched from this share of the output on, material is brought from this share down.</summary>
    public const double EarlyOutputShare = 0.75, EarlyInputShare = 0.25;

    /// <summary>Unit.Porter: no carrier, one the village appointed, one the player made.</summary>
    public const byte NoPorter = 0, VillagePorter = 1, PlayerPorter = 2;
    /// <summary>An appointed carrier without anything to carry becomes an ordinary worker again after this long (s).</summary>
    public const double PorterIdleSeconds = 10;
    /// <summary>The team's transport is looked at this often (s).</summary>
    public const double ScanSeconds = 2;
    /// <summary>A building that waits this long for a carrier is reported to the player (s).</summary>
    public const double WarnAfterSeconds = 20;
    /// <summary>The same building is reported again at the earliest after this long (s); different ones with a short break.</summary>
    public const double WarnAgainSeconds = 240, WarnPauseSeconds = 15;
    public const int MaxPorters = 999;

    public const string TextOutputFull = "Ausgang voll – Träger schicken";
    public const string TextInputEmpty = "Material fehlt – Träger schicken";
    public const string TextPorterFree = "Träger – gerade nichts zu holen";
    public const string TextNoWorker = "Kein Arbeiter frei: Wähle einen Arbeiter aus oder gib einem wartenden den Befehl";
    public const string TextNothing = "Hier ist gerade nichts zu holen und nichts zu bringen";
    public const string TextNeedsVillage = "Träger als Beruf gibt es ab Stufe 2 (Dorf koordiniert) – bis dahin schickst du Träger selbst zu einem Gebäude";

    /// <summary>Goods somebody waits for (weapons, tools): they go to the store one by one.</summary>
    public static bool IsUrgent(string item) => GearRules.IsVillageWeapon(item) || ToolMakingRules.IsWorkerTool(item);

    /// <summary>A building whose products and material are carried (workers inside and a storage).</summary>
    public static bool Applies(BuildingDef def) => def != null && def.WorkerSlots > 0 && def.StorageSlots > 0;

    /// <summary>A stored item that leaves the building (no material; switched-off fuel goes back).</summary>
    public static bool IsOutput(Building b, BuildingDef def, string item) =>
        !string.IsNullOrEmpty(item) && (!JobRules.IsInput(def, item) || SmeltRules.Unwanted(b, item));

    /// <summary>Most of a product the building holds (each upgrade step adds half).</summary>
    public static int OutputCap(Building b, BuildingDef def)
    {
        int cap = def?.OutputCap > 0 ? def.OutputCap : DefaultOutputCap;
        return UpgradeRules.CanUpgrade(def) ? cap + cap * UpgradeRules.Tier(b) / 2 : cap;
    }

    /// <summary>Room the next piece of work needs for its yield.</summary>
    public static int OutputStep(string defId, string item) => defId switch
    {
        FoodRules.Field => FoodRules.HarvestRoom, // 0.49
        FoodRules.Fisher => FishingRules.RoomForTrip,
        SawmillRules.Sawmill => SawmillRules.PlanksPerUnit,
        HerdRules.Pasture when item == HerdRules.Meat => HerdRules.Sheep.MeatPerAnimal,
        _ => (SmeltRules.AllOf(defId).FirstOrDefault(p => p.Output == item) ?? SmeltRules.Of(defId))?.OutputCount ?? 1,
    };

    /// <summary>Material one batch takes (below it the work stops).</summary>
    public static int InputBatch(string defId, string item)
    {
        if (defId == FoodRules.Mill && item == FoodRules.Grain) return FoodRules.GrainPerBread;
        if (SmeltRules.Is(defId)) return Math.Max(1, SmeltRules.AllOf(defId).Max(p => p.Need(item))); // 0.46: several series, two materials
        int most = 1;
        foreach (var product in WeaponRules.ProductsOf(defId))
            foreach (var c in product.Inputs)
                if (c.Item == item) most = Math.Max(most, c.Amount);
        return most;
    }

    /// <summary>The product has no room for the next piece of work.</summary>
    public static bool OutputFull(Building b, BuildingDef def, string item) =>
        Applies(def) && IsOutput(b, def, item) && BuildingStock.Room(b, def, item) < OutputStep(def.Id, item);

    /// <summary>The product that stops the work here, or null.</summary>
    public static string FullOutput(Building b, BuildingDef def)
    {
        if (!Applies(def) || b?.Storage == null) return null;
        foreach (var s in b.Storage)
            if (s != null && s.Count > 0 && OutputFull(b, def, s.Item)) return s.Item;
        return null;
    }

    /// <summary>Carriers of a village on this level fetch the product now: level 2 only when the output is full, level 3 from 75 % on.</summary>
    public static bool OutputReady(Building b, BuildingDef def, string item, int count, int level)
    {
        if (count <= 0) return false;
        if (IsUrgent(item) || SmeltRules.Unwanted(b, item) || OutputFull(b, def, item)) return true;
        return level >= IntelligenceRules.PlanLevel && count >= OutputCap(b, def) * EarlyOutputShare;
    }

    /// <summary>Carriers of a village on this level bring the material now: level 2 only when it is used up, level 3 from 25 % down; a building with priority "Hoch" is kept full.</summary>
    public static bool InputWanted(Building b, string item, int have, int amount, int level)
    {
        if (amount <= 0 || have >= amount) return false;
        if (BuildingPriorityRules.Of(b) == BuildingPriorityRules.High) return true;
        double below = Math.Min(amount, InputBatch(b?.Def, item));
        if (level >= IntelligenceRules.PlanLevel) below = Math.Min(amount, Math.Max(below * 2, amount * EarlyInputShare + 1e-6)); // never less than one batch to spare
        return have < below;
    }

    /// <summary>What stops a building right now; <paramref name="stock"/> = what the store can give it, <paramref name="item"/> = the product or material.</summary>
    public static TransportNeed StateOf(Building b, BuildingDef def, Func<string, int> stock, out string item)
    {
        item = null;
        if (b == null || b.Construction != null || !Applies(def)) return TransportNeed.None;
        if ((item = FullOutput(b, def)) != null) return TransportNeed.OutputFull;
        int Stock(string i) => SmeltRules.Available(b, i, stock?.Invoke(i) ?? 0);
        int Stored(string i)
        {
            int n = 0;
            foreach (var s in b.Storage ?? new List<SlotData>())
                if (s != null && s.Item == i) n += Math.Max(0, s.Count);
            return n;
        }
        if (def.Id == ToolMakingRules.Toolmaker) return TransportNeed.None; // makes tools on demand only (GameAuthority.Toolmaker.cs)
        if (def.Id == WeaponRules.Smith)
        {
            foreach (var p in WeaponRules.Products)
            {
                if (p.Tech != null) continue; // 0.45: it may not be researched; its material is the same iron and wood
                if (!BuildingToggleRules.Enabled(b, p.Item) || Stock(p.Item) + Stored(p.Item) >= WeaponRules.StockCap) continue;
                string lack = null;
                bool there = true;
                foreach (var c in p.Inputs)
                    if (Stored(c.Item) < c.Amount)
                    {
                        lack ??= c.Item;
                        there &= Stored(c.Item) + Stock(c.Item) >= c.Amount;
                    }
                if (lack == null)
                {
                    item = null;
                    return TransportNeed.None; // something can be made
                }
                if (there) item ??= lack;
            }
            return item != null ? TransportNeed.InputEmpty : TransportNeed.None;
        }
        bool fuelThere = false;
        string fuel = null;
        foreach (var c in def.Inputs ?? new List<BuildCost>())
        {
            if (c == null || c.Amount <= 0 || string.IsNullOrEmpty(c.Item) || !BuildingToggleRules.Enabled(b, c.Item) || FactoryRules.Leftover(b, c.Item)) continue;
            int have = Stored(c.Item), batch = Math.Min(c.Amount, InputBatch(def.Id, c.Item));
            bool choice = SmeltRules.HasFuelOrder(def.Id) && SmeltRules.IsFuel(c.Item) || ForestryRules.IsSapling(c.Item); // any one of them will do
            if (choice)
            {
                if (have > 0) fuelThere = true;
                else if (Stock(c.Item) >= 1) fuel ??= c.Item;
                continue;
            }
            if (have < batch && Stock(c.Item) + have >= batch) item ??= c.Item;
        }
        if (item == null && !fuelThere && b.BurnLeft <= 0) item = fuel;
        return item != null ? TransportNeed.InputEmpty : TransportNeed.None;
    }

    public static string TextOf(TransportNeed need) => need switch
    {
        TransportNeed.OutputFull => TextOutputFull,
        TransportNeed.InputEmpty => TextInputEmpty,
        _ => "",
    };

    /// <summary>Farther from a store than this no carrier of the village comes by himself (his own way to the goods adds to it, JobRules.MaxJobDistance).</summary>
    public const double MaxStoreDistance = 120;

    /// <summary>Metres from the building to the nearest store of its team (double.MaxValue = none).</summary>
    public static double StoreDistance(IEnumerable<Building> all, Building b)
    {
        double best = double.MaxValue;
        var at = b.GetFootprint();
        foreach (var o in all)
            if (o.Construction == null && VillageRules.TeamOf(o) == VillageRules.TeamOf(b) && BuildingDatabase.Get(o.Def)?.DropOff == true)
                best = Math.Min(best, o.GetFootprint().DistanceTo(at.CenterX, at.CenterZ));
        return best;
    }

    /// <summary>What the player can do about it, by the village's level, its number of carriers and the way to the store.</summary>
    public static string Advice(int level, int porters, int quota, double storeDistance = 0) =>
        level < IntelligenceRules.BoardLevel ? "Öffne das Gebäude und drücke „Träger schicken“."
        : storeDistance > MaxStoreDistance ? "Das Lager ist zu weit weg: Baue eins in der Nähe."
        : quota <= 0 ? "Das Dorf hat keine Träger: Stelle welche ein (Dorfzentrum, Reiter „Arbeit“)."
        : porters < quota ? "Kein Arbeiter ist als Träger frei: Bilde Arbeiter aus oder nimm einen von seiner Arbeit."
        : "Alle Träger sind beschäftigt: Stelle mehr ein (Dorfzentrum, Reiter „Arbeit“).";

    /// <summary>HUD notice about a building that waits for a carrier.</summary>
    public static string Warning(string building, TransportNeed need, string item, int level, int porters, int quota, double storeDistance = 0) =>
        $"{building}: {(need == TransportNeed.OutputFull ? "Ausgang voll" : "Material fehlt")} ({ItemDatabase.NameOf(item)}) und niemand trägt. {Advice(level, porters, quota, storeDistance)}";

    /// <summary>
    /// Carriers a village may have: the number the player set (<paramref name="wanted"/> ≥ 0), else a share of its workers by
    /// the priority of "Transport", at least one; none while the priority is "Aus".
    /// </summary>
    public static int Quota(int workers, int priority, int? wanted)
    {
        if (priority <= 0 || workers <= 0) return 0;
        if (wanted is { } w && w >= 0) return Math.Min(w, workers);
        double share = priority switch { JobRules.VeryLow => 0.1, JobRules.Low => 0.2, JobRules.Normal => 0.3, JobRules.High => 0.45, _ => 0.6 };
        return Math.Clamp((int)Math.Ceiling(workers * share - 1e-9), 1, workers);
    }

    /// <summary>0.43: "Träger 6/8, ausgelastet 75 % · automatisch" for the village window (carriers now / quota, share of them at work).</summary>
    public static string PortersText(int porters, int busy, int quota, bool automatic) =>
        $"Träger {porters}/{quota}" + (porters > 0 ? $", ausgelastet {Load(porters, busy)} %" : "") + (automatic ? " · automatisch nach Priorität" : " · fest eingestellt");

    /// <summary>Share of the carriers at work in percent (0..100).</summary>
    public static int Load(int porters, int busy) => porters <= 0 ? 0 : (int)Math.Round(100.0 * Math.Clamp(busy, 0, porters) / porters);
}
