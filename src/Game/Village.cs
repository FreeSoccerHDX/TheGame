using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ModularSandbox.Game;

// Village economy (0.11, roadmap stage 31 part): the shared stockpile of a team, food values,
// population, construction sites and worker training. Godot-free (also compiled into CoreTests).
//
// Stockpile keys are item ids ("item.wood", "item.planks", …) plus the abstract resource
// VillageRules.Food ("Nahrung"): 0.15: edible items (an item with a "food" value in items.json) stay
// real items in the stockpile (apples, bread, fish, …) and can be taken out; "village.food" is the
// sum of their food values in Nahrung points (VillageStore.Count) — costs in "village.food" are paid
// from the food items (VillageStore.Take), refunds come back as bread/apples (VillageStore.Add). The
// raw "village.food" entry only holds the small change of such payments (and the Nahrung of a 0.14
// save until its migration on load). 0.32: every food item has its own storage capacity ("foodItemCap",
// lower than "storageCap"); Nahrung is only their sum and has no capacity of its own.
// Other items of category "resource" stay what they are. Tools are never deposited.

/// <summary>Rules and constants of the village economy.</summary>
public static class VillageRules
{
    /// <summary>Co-op: every player belongs to this team (factions come later).</summary>
    public const int DefaultTeam = 1;
    /// <summary>Stockpile key of the abstract food resource ("Nahrung").</summary>
    public const string Food = "village.food";
    /// <summary>0.13: stockpile key of the abstract water stock ("Wasser"; filled by wells, drunk at the town centre).</summary>
    public const string Water = "village.water";
    public const string TownCenter = "building.town_center";
    public const string Storehouse = "building.storehouse";
    public const string House = "building.house";
    /// <summary>Build menu tab of the village buildings.</summary>
    public const string Category = "Dorf";
    /// <summary>0.36: the buildings the tours and MP tests gate and build as sites ("Dorf" tab plus the barracks,
    /// which moved to "Verteidigung" in 0.36 but keeps its old test behaviour; 0.39: also the forester and the Werkzeugmacher, now in "Produktion").</summary>
    public static bool TestVillageBuilding(BuildingDef def) => def != null && (def.Category == Category || def.Id is "building.barracks" or "building.forester" or "building.toolmaker");
    /// <summary>Trainable unit of a town centre ("trains" in buildings.json).</summary>
    public const string UnitWorker = "worker";

    /// <summary>Most units waiting in one building's training queue.</summary>
    public const int MaxQueue = 10;
    /// <summary>Upper limit of the population of a team, whatever the houses say.</summary>
    public const int MaxPopulation = 200;
    /// <summary>Seconds of work one hero click cycle adds to a construction site.</summary>
    public const double HeroWorkPerCycle = 1.0;
    /// <summary>The hero adds work at most this often (seconds; the client sends one command per cycle).</summary>
    public const double HeroCycle = 1.0;

    /// <summary>What a new village (new world, or an old save without a village file) owns at the start.</summary>
    public static IReadOnlyDictionary<string, int> StartStock { get; } = new Dictionary<string, int> { [Food] = 100, [Water] = 60 };

    /// <summary>Resources shown in the HUD bar (the rest in its expanded list).</summary>
    public static readonly string[] BarKeys = { "item.wood", "item.stone", Food, Water, "item.planks" };

    public const string TextSite = "Noch im Bau";
    public const string TextNoRoom = "Kein Wohnraum mehr – baue ein Haus";
    public const string TextQueueFull = "Die Warteschlange ist voll";
    public const string TextWaiting = "Wartet auf Wohnraum";
    public const string TextNothingToStore = "Nichts zum Einlagern";
    /// <summary>0.32: Shift/Ctrl+click on an item that does not go into the stockpile (worn tools, weapons …).</summary>
    public const string TextCannotStore = "Das kommt nicht ins Dorflager";
    public const string TextNotVillage = "Das ist kein Dorfgebäude";

    /// <summary>Team of a player by its net id (co-op: always <see cref="DefaultTeam"/>).</summary>
    public static int TeamOfPlayer(long netId) => DefaultTeam;

    /// <summary>0.19: team of the local player as this client sees it (player factions; MainDiplomacy keeps it in step). The UI shows this team's stock, research and workers.</summary>
    public static int LocalTeam { get; set; } = DefaultTeam;

    /// <summary>Team of a building (buildings of older saves have no team: <see cref="DefaultTeam"/>).</summary>
    public static int TeamOf(Building b) => b != null && b.Team > 0 ? b.Team : DefaultTeam;

    /// <summary>Nahrung points one item of <paramref name="item"/> gives in the stockpile (its "food" value, at least 1), 0 = not food.</summary>
    public static int FoodValue(string item)
    {
        var def = ItemDatabase.Get(item);
        return def != null && def.Food > 0f ? Math.Max(1, (int)Math.Round(def.Food)) : 0;
    }

    /// <summary>True if the item may go into the stockpile (resources and food; not tools or seeds).</summary>
    public static bool CanDeposit(string item)
    {
        var def = ItemDatabase.Get(item);
        return def != null && (def.Category == "resource" || def.Category == "seed" || FoodValue(item) > 0 // 0.13: saplings go into the store too
            || GearRules.IsVillageWeapon(item)); // 0.34: swords, spears and bows of the Waffenschmiede (troop training)
    }

    /// <summary>0.39: what workers bring into the stockpile from a workplace: everything it stores (CanDeposit) and the toolmaker's tools.</summary>
    public static bool CanBringIn(string item) => CanDeposit(item) || ToolMakingRules.IsWorkerTool(item);

    /// <summary>
    /// 0.13: an unused tool in this inventory slot that "Alles einlagern" puts into the stockpile (workers
    /// take tools from there); the best tool of each class stays with the hero.
    /// </summary>
    public static bool IsSpareTool(Inventory inv, int slot)
    {
        var s = inv?[slot] ?? ItemStack.Empty;
        if (s.IsEmpty || s.Wear != 0) return false;
        var def = ItemDatabase.Get(s.Item);
        if (def == null || !def.IsTool) return false;
        if (inv.GearSlotOf(def.ToolClass) >= 0 || (GearRules.SlotFor(def) == GearRules.Weapon && !inv.Gear(GearRules.Weapon).IsEmpty)) return true; // 0.34: the hero works with his gear slots
        return inv.BestToolSlot(def.ToolClass) != slot;
    }

    /// <summary>
    /// Storage capacity key of a deposited item and how much one item counts. 0.15: food items are stored as
    /// themselves; 0.32: they also have their own capacity per item (no shared Nahrung capacity), so this is
    /// always (item, 1).
    /// </summary>
    public static (string Key, int PerItem) KeyOf(string item) => (item, 1);

    /// <summary>German name of a stockpile key ("Nahrung", "Holz", …).</summary>
    public static string NameOf(string key) => key == Food ? "Nahrung" : key == Water ? "Wasser" : ItemDatabase.NameOf(key);

    /// <summary>Item whose icon stands for a stockpile key (Nahrung: the apple).</summary>
    public static string IconItemOf(string key) => key == Food ? "item.apple" : key;

    /// <summary>Seconds of work a construction site of this type needs: "buildSeconds", else from the cost (½ s per item, 3..60 s).</summary>
    public static float BuildSeconds(BuildingDef def)
    {
        if (def == null) return 0f;
        if (def.BuildSeconds is { } s) return Math.Max(0f, s);
        int items = def.Cost?.Sum(c => c.Amount) ?? 0;
        return Math.Clamp(items * 0.5f, 3f, 60f);
    }

    public static bool IsSite(Building b) => b?.Construction != null;

    /// <summary>Share of the work done on a site, 0..1 (1 for finished buildings).</summary>
    public static float Progress(Building b, BuildingDef def = null)
    {
        if (b?.Construction == null) return 1f;
        float total = BuildSeconds(def ?? BuildingDatabase.Get(b.Def));
        return total <= 0f ? 1f : Math.Clamp(b.Construction.Value / total, 0f, 1f);
    }

    public static bool IsDropOff(BuildingDef def) => def?.DropOff == true;
    public static bool Trains(BuildingDef def) => !string.IsNullOrEmpty(def?.Trains);

    /// <summary>Population limit of a team: "population" of its finished buildings (town centre 5, house 5), at most <see cref="MaxPopulation"/>.</summary>
    public static int Capacity(IEnumerable<Building> buildings, int team)
    {
        int cap = 0;
        foreach (var b in buildings ?? Enumerable.Empty<Building>())
        {
            if (b.Construction != null || TeamOf(b) != team) continue;
            cap += Math.Max(0, BuildingDatabase.Get(b.Def)?.Population ?? 0);
        }
        return Math.Min(cap, MaxPopulation);
    }

    /// <summary>Units waiting in the training queues of a team's buildings.</summary>
    public static int Queued(IEnumerable<Building> buildings, int team) =>
        (buildings ?? Enumerable.Empty<Building>()).Where(b => TeamOf(b) == team).Sum(b => b.Training?.Queued ?? 0);

    /// <summary>"50 Nahrung" of a training cost.</summary>
    public static string CostText(IEnumerable<BuildCost> cost) =>
        string.Join(", ", (cost ?? Enumerable.Empty<BuildCost>()).Select(c => $"{c.Amount} {NameOf(c.Item)}"));

    // ---- 0.13: taking items out of the stockpile, drinking at the town centre (GameAuthority.TownCentre.cs)

    /// <summary>Water points per second while the hero drinks at a town centre (0 → full in about 8 s).</summary>
    public const float DrinkPerSecond = 12f;
    /// <summary>
    /// 0.36 (playtest: "am Brunnen trinkt der Held sehr unregelmäßig schnell"): at a well the hero drinks in sips of a
    /// fixed rhythm, one every <see cref="WellSipSeconds"/> (one scoop-and-sip of the drinking gesture), each worth
    /// <see cref="WellSipWater"/>; the sip lands at <see cref="WellSipPhase"/> of the gesture. Authority and figure
    /// count the sips from the start of the drink, so the water rises exactly when the figure sips (SP and MP).
    /// </summary>
    public const float WellSipSeconds = 2.4f;
    /// <summary>Share of the gesture (0..1) at which the sip lands (CharacterModel.DrinkKeys: the sip key).</summary>
    public const float WellSipPhase = 0.6f;
    /// <summary>Water points of one sip (same average speed as before: DrinkPerSecond).</summary>
    public const float WellSipWater = DrinkPerSecond * WellSipSeconds;

    /// <summary>Sips taken <paramref name="seconds"/> after the drink started (0 before the first sip).</summary>
    public static int WellSipsDue(double seconds)
    {
        double first = WellSipPhase * WellSipSeconds;
        if (!(seconds >= first - 1e-5)) return 0;
        return (int)Math.Floor((seconds - first) / WellSipSeconds + 1e-5) + 1;
    }
    /// <summary>Water vital points one unit of the water stock gives (a full drink from 0 takes 50 units).</summary>
    public const int DrinkPointsPerWater = 2;
    /// <summary>Building id of the well (fills the water stock with an employed worker).</summary>
    public const string Well = "building.well";
    /// <summary>Water units per second a well adds to the stockpile while its worker works (30 a minute).</summary>
    public const double WellWaterPerSecond = 0.5;
    public const string TextNoWaterStock = "Kein Wasser im Lager";
    public const string TextDrinkDone = "Du hast deinen Durst gestillt";
    public const string TextDrinkStopped = "Trinken abgebrochen";
    public const string TextNeedsOff = "Hunger und Durst sind in dieser Welt aus";
    public const string TextNothingToTake = "Davon ist nichts im Dorflager";

    /// <summary>True if a stockpile key can be taken out into an inventory (real items; not the abstract Nahrung).</summary>
    public static bool CanWithdraw(string key) => !string.IsNullOrEmpty(key) && key != Food && ItemDatabase.Get(key) != null;

    /// <summary>True for buildings where the hero can drink (finished town centres: the buildings that train; 0.31: wells).</summary>
    public static bool CanDrinkAt(BuildingDef def) => Trains(def) || IsWell(def);

    // ---- 0.31: drinking at the well (GameAuthority.TownCentre.cs)

    /// <summary>0.31: a well (the hero drinks there directly, for free; workers draw water there for the stock).</summary>
    public static bool IsWell(BuildingDef def) => def?.Id == Well;
    public const string TextDrinkAtWell = "Du trinkst am Brunnen …";
    /// <summary>0.31: the town centre refers to the well once the village has one.</summary>
    public const string TextUseWell = "Getrunken wird am Brunnen: Linksklick auf den Brunnen";
    /// <summary>0.31: the hero does not work at the well (only workers do).</summary>
    public const string TextWellNoWork = "Am Brunnen schöpfen nur Arbeiter – Linksklick auf den Brunnen zum Trinken";

    /// <summary>
    /// 0.31: may the hero drink at the town centre? Only while his team has no finished well (the start, older worlds
    /// without a well); afterwards he drinks at the well.
    /// </summary>
    public static bool TownCentreDrinkAllowed(IEnumerable<Building> buildings, int team) =>
        !(buildings ?? Enumerable.Empty<Building>()).Any(b => b.Def == Well && b.Construction == null && TeamOf(b) == team);

    // ---- 0.15: food as real items (VillageStore.Count/Take/Add with the key Food)

    /// <summary>True for an edible item (a "food" value in items.json).</summary>
    public static bool IsFood(string item) => item != null && item != Food && FoodValue(item) > 0;

    /// <summary>Items a Nahrung amount turns into when it is put back (refunds, grants, old saves): the best first.</summary>
    public static readonly string[] FoodChangeItems = { "item.bread", "item.apple" };

    static IReadOnlyCollection<ItemDef> _foodItemsFor;
    static string[] _foodItems = Array.Empty<string>();

    /// <summary>All edible item ids of the item database (cached per database).</summary>
    public static IReadOnlyList<string> FoodItems()
    {
        var all = ItemDatabase.All;
        if (!ReferenceEquals(all, _foodItemsFor))
        {
            _foodItems = all.Where(d => d.Food > 0f).Select(d => d.Id).OrderBy(id => id, StringComparer.Ordinal).ToArray();
            _foodItemsFor = all;
        }
        return _foodItems;
    }

    /// <summary>Count of a key in a stockpile view (VillageStore.Of); Food = the Nahrung points of its food items plus the change entry.</summary>
    public static int CountIn(IReadOnlyDictionary<string, int> stock, string key)
    {
        if (stock == null || key == null) return 0;
        if (key != Food) return stock.TryGetValue(key, out int n) ? n : 0;
        long sum = 0;
        foreach (var kv in stock)
            if (kv.Value > 0) sum += kv.Key == Food ? kv.Value : (long)kv.Value * FoodValue(kv.Key);
        return (int)Math.Min(sum, int.MaxValue);
    }

    /// <summary>Stockpile keys a change of <paramref name="key"/> may touch: Food stands for every food item plus its change entry.</summary>
    public static IEnumerable<string> ExpandKeys(IEnumerable<string> keys)
    {
        foreach (var k in keys ?? Enumerable.Empty<string>())
        {
            yield return k;
            if (k == Food)
                foreach (var f in FoodItems()) yield return f;
        }
    }

    /// <summary>"Nahrung 120: 3 Brot, 2 Apfel …" lines for tooltips (per food item: count and points).</summary>
    public static string FoodBreakdown(IReadOnlyDictionary<string, int> items)
    {
        var lines = new List<string>();
        foreach (var kv in (items ?? new Dictionary<string, int>()).Where(kv => kv.Value > 0 && IsFood(kv.Key)).OrderByDescending(kv => kv.Value * FoodValue(kv.Key)))
            lines.Add($"{kv.Value} {ItemDatabase.NameOf(kv.Key)} ({FoodValue(kv.Key)} Nahrung pro Stück)");
        if (items != null && items.TryGetValue(Food, out int rest) && rest > 0) lines.Add($"{rest} Nahrung als Rest");
        return lines.Count == 0 ? "keine Lebensmittel" : string.Join("\n", lines);
    }
}

/// <summary>Training queue of a building that trains units (town centre).</summary>
public sealed class TrainingState
{
    /// <summary>Units ordered and paid, still waiting (the first one is in training).</summary>
    public int Queued { get; set; }
    /// <summary>Seconds of training done on the first unit.</summary>
    public double Progress { get; set; }
    /// <summary>Units finished so far (counter).</summary>
    public int Trained { get; set; }
    /// <summary>"" or VillageRules.TextWaiting while the population limit holds the queue.</summary>
    public string Status { get; set; } = "";

    public TrainingState Clone() => new() { Queued = Queued, Progress = Progress, Trained = Trained, Status = Status };
}

/// <summary>Stockpile and population of one team (save file and network form).</summary>
public sealed class VillageTeamData
{
    public int Team { get; set; }
    public Dictionary<string, int> Items { get; set; } = new();
    /// <summary>Living worker units (reported by the authority).</summary>
    public int Workers { get; set; }
    /// <summary>Population limit (reported by the authority).</summary>
    public int Capacity { get; set; }
    /// <summary>0.31: soldiers among <see cref="Workers"/> (they take a population place too; reported by the authority).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int Soldiers { get; set; }
    /// <summary>0.12 job board: priority per job category key (JobRules.Keys; 0.13: 0..5, see JobScale); null = all off.</summary>
    public Dictionary<string, int> Jobs { get; set; }
    /// <summary>0.13: scale of <see cref="Jobs"/> (JobRules.PriorityScale); 0 = a 0.12 save (0..3), migrated by VillageStore.ReplaceAll.</summary>
    public int JobScale { get; set; }
    /// <summary>0.13: the start water was given (new village, or once to an old 0.12 village without water; GameAuthority.EnsureStartWater).</summary>
    public bool StartWater { get; set; }
    /// <summary>0.17: worker intelligence level and if-then rules of the team (Intelligence.cs); null in older saves.</summary>
    public WorkerRulesData Rules { get; set; }

    public VillageTeamData Clone() => new()
    {
        Team = Team,
        Items = new Dictionary<string, int>(Items ?? new Dictionary<string, int>()),
        Workers = Workers,
        Capacity = Capacity,
        Soldiers = Soldiers, // 0.31
        Jobs = Jobs == null ? null : new Dictionary<string, int>(Jobs),
        JobScale = JobScale,
        StartWater = StartWater,
        Rules = Rules?.Clone(), // 0.17
    };
}

/// <summary>
/// The shared stockpiles of all teams: the authority's state on a host/server (saved as
/// entities/village.json), the mirror on a client. Main thread only.
/// </summary>
public sealed class VillageStore
{
    public const string FileName = "village.json";
    /// <summary>2 = 0.15 (food as items; version 1 files get their Nahrung migrated on load).</summary>
    const int FileVersion = 2;

    readonly Dictionary<int, VillageTeamData> _teams = new();
    static readonly IReadOnlyDictionary<string, int> Empty = new Dictionary<string, int>();

    /// <summary>Raised with the team after any change (items or population).</summary>
    public event Action<int> Changed;

    /// <summary>The last Load found a file (false = new village: start stock and town centre).</summary>
    public bool FromFile { get; private set; }
    public string LastError { get; private set; }

    public IReadOnlyCollection<VillageTeamData> Teams => _teams.Values;

    VillageTeamData Team(int team)
    {
        if (!_teams.TryGetValue(team, out var t)) _teams[team] = t = new VillageTeamData { Team = team };
        return t;
    }

    /// <summary>Count of a stockpile key; 0.15: VillageRules.Food = the Nahrung points of all food items (plus the change entry).</summary>
    public int Count(int team, string key) =>
        key == VillageRules.Food ? FoodPoints(team) : RawCount(team, key);

    /// <summary>0.15: the stored entry itself (for VillageRules.Food only the change of payments).</summary>
    public int RawCount(int team, string key) =>
        key != null && _teams.TryGetValue(team, out var t) && t.Items.TryGetValue(key, out int n) ? n : 0;

    /// <summary>0.15: Nahrung points of a team: every food item times its food value, plus the change entry.</summary>
    public int FoodPoints(int team)
    {
        if (!_teams.TryGetValue(team, out var t)) return 0;
        long sum = 0;
        foreach (var kv in t.Items)
        {
            if (kv.Value <= 0) continue;
            if (kv.Key == VillageRules.Food) sum += kv.Value;
            else
            {
                int v = VillageRules.FoodValue(kv.Key);
                if (v > 0) sum += (long)kv.Value * v;
            }
        }
        return (int)Math.Min(sum, int.MaxValue);
    }

    /// <summary>All stockpile entries of a team (read only view; empty if none).</summary>
    public IReadOnlyDictionary<string, int> Of(int team) => _teams.TryGetValue(team, out var t) ? t.Items : Empty;

    public (int Workers, int Capacity) Population(int team) => _teams.TryGetValue(team, out var t) ? (t.Workers, t.Capacity) : (0, 0);

    /// <summary>0.31: soldiers among the population of a team (the top bar shows workers and soldiers apart).</summary>
    public int Soldiers(int team) => _teams.TryGetValue(team, out var t) ? Math.Clamp(t.Soldiers, 0, t.Workers) : 0;

    /// <summary>0.31: sets the soldiers of a team (authority, mirror); true when it changed.</summary>
    public bool SetSoldiers(int team, int soldiers, bool raise = true)
    {
        var t = Team(team);
        if (t.Soldiers == soldiers) return false;
        t.Soldiers = soldiers;
        if (raise) Changed?.Invoke(team);
        return true;
    }

    /// <summary>Adds to an entry; 0.15: VillageRules.Food (Nahrung points) arrives as bread and apples, the rest as change.</summary>
    public void Add(int team, string key, int count)
    {
        if (string.IsNullOrEmpty(key) || count <= 0) return;
        var t = Team(team);
        if (key == VillageRules.Food) AddFoodPoints(t, count, roundUp: false);
        else t.Items[key] = t.Items.GetValueOrDefault(key) + count;
        Changed?.Invoke(team);
    }

    /// <summary>0.15: Nahrung points as items (VillageRules.FoodChangeItems, best first); the remainder as change, or (roundUp) one more of the last item.</summary>
    static void AddFoodPoints(VillageTeamData t, int points, bool roundUp)
    {
        int rest = points;
        string last = null;
        foreach (var item in VillageRules.FoodChangeItems)
        {
            int v = VillageRules.FoodValue(item);
            if (v <= 0) continue;
            last = item;
            int n = rest / v;
            if (n <= 0) continue;
            t.Items[item] = t.Items.GetValueOrDefault(item) + n;
            rest -= n * v;
        }
        if (rest <= 0) return;
        if (roundUp && last != null) t.Items[last] = t.Items.GetValueOrDefault(last) + 1;
        else t.Items[VillageRules.Food] = t.Items.GetValueOrDefault(VillageRules.Food) + rest;
    }

    /// <summary>
    /// 0.32: adds Nahrung points as bread, then apples (VillageRules.FoodChangeItems), each only as far as
    /// <paramref name="room"/> (free items of that food) allows; a remainder smaller than an apple goes into the
    /// change entry. Returns the points added (refunds and grants never lift a food item above its cap).
    /// </summary>
    public int AddFoodCapped(int team, int points, Func<string, int> room)
    {
        if (points <= 0) return 0;
        var t = Team(team);
        int rest = points, smallest = int.MaxValue;
        foreach (var item in VillageRules.FoodChangeItems)
        {
            int v = VillageRules.FoodValue(item);
            if (v <= 0) continue;
            smallest = Math.Min(smallest, v);
            int n = Math.Min(rest / v, Math.Max(0, room?.Invoke(item) ?? int.MaxValue));
            if (n <= 0) continue;
            t.Items[item] = t.Items.GetValueOrDefault(item) + n;
            rest -= n * v;
        }
        if (rest > 0 && rest < smallest)
        {
            t.Items[VillageRules.Food] = t.Items.GetValueOrDefault(VillageRules.Food) + rest;
            rest = 0;
        }
        int added = points - rest;
        if (added > 0) Changed?.Invoke(team);
        return added;
    }

    /// <summary>
    /// 0.15: takes Nahrung points from the food items: the change entry first, then from the food with the
    /// most points in stock (keeps the variety); an item worth more than the rest leaves its change in the
    /// change entry. Returns the points taken (at most what the team has).
    /// </summary>
    int TakeFoodPoints(int team, int points)
    {
        int take = Math.Min(FoodPoints(team), Math.Max(0, points));
        if (take <= 0) return 0;
        var t = Team(team);
        int rest = take;
        int change = t.Items.GetValueOrDefault(VillageRules.Food);
        int use = Math.Min(change, rest);
        change -= use;
        rest -= use;
        while (rest > 0)
        {
            string best = null;
            long bestPoints = 0;
            int bestValue = 0;
            foreach (var kv in t.Items)
            {
                int v = kv.Key == VillageRules.Food ? 0 : VillageRules.FoodValue(kv.Key);
                if (v <= 0 || kv.Value <= 0) continue;
                long pts = (long)kv.Value * v;
                if (pts > bestPoints || (pts == bestPoints && string.CompareOrdinal(kv.Key, best) < 0))
                    (best, bestPoints, bestValue) = (kv.Key, pts, v);
            }
            if (best == null) break;
            int have = t.Items[best];
            int n = Math.Min(have, Math.Max(1, rest / bestValue));
            if (have - n > 0) t.Items[best] = have - n;
            else t.Items.Remove(best);
            int got = n * bestValue;
            if (got >= rest)
            {
                change += got - rest;
                rest = 0;
            }
            else rest -= got;
        }
        if (change > 0) t.Items[VillageRules.Food] = change;
        else t.Items.Remove(VillageRules.Food);
        return take - rest;
    }

    /// <summary>Takes up to <paramref name="count"/>; returns how many were taken (0.15: VillageRules.Food in Nahrung points from the food items).</summary>
    public int Take(int team, string key, int count)
    {
        if (key == VillageRules.Food)
        {
            int got = TakeFoodPoints(team, count);
            if (got > 0) Changed?.Invoke(team);
            return got;
        }
        int have = RawCount(team, key);
        int take = Math.Min(have, Math.Max(0, count));
        if (take <= 0) return 0;
        var t = Team(team);
        if (have - take > 0) t.Items[key] = have - take;
        else t.Items.Remove(key);
        Changed?.Invoke(team);
        return take;
    }

    /// <summary>Sets an entry to an absolute value (mirror side; 0 removes it).</summary>
    public void Set(int team, string key, int value, bool raise = true)
    {
        if (string.IsNullOrEmpty(key)) return;
        var t = Team(team);
        if (value > 0) t.Items[key] = value;
        else t.Items.Remove(key);
        if (raise) Changed?.Invoke(team);
    }

    public void SetPopulation(int team, int workers, int capacity, bool raise = true)
    {
        var t = Team(team);
        if (t.Workers == workers && t.Capacity == capacity) return;
        t.Workers = workers;
        t.Capacity = capacity;
        if (raise) Changed?.Invoke(team);
    }

    public void Raise(int team) => Changed?.Invoke(team);

    /// <summary>0.12: job priorities of a team (category key → 0..3), null if never set.</summary>
    public IReadOnlyDictionary<string, int> JobsOf(int team) => _teams.TryGetValue(team, out var t) ? t.Jobs : null;

    /// <summary>0.12: replaces the job priorities of a team (authority after a JobPriorityCommand, mirror after a JobConfigEvent).</summary>
    public void SetJobs(int team, IReadOnlyDictionary<string, int> jobs, bool raise = true)
    {
        Team(team).Jobs = jobs == null ? null : new Dictionary<string, int>(jobs);
        Team(team).JobScale = JobRules.PriorityScale; // 0.13
        if (raise) Changed?.Invoke(team);
    }

    /// <summary>0.17: worker intelligence and rules of a team (null = never set: level 2, no rules).</summary>
    public WorkerRulesData RulesOf(int team) => _teams.TryGetValue(team, out var t) ? t.Rules : null;

    /// <summary>0.17: replaces the rules of a team (authority after a change, mirror after a WorkerRulesEvent).</summary>
    public void SetRules(int team, WorkerRulesData rules, bool raise = true)
    {
        Team(team).Rules = rules?.Clone();
        if (raise) Changed?.Invoke(team);
    }

    /// <summary>0.13: true once the team got its start water (see VillageTeamData.StartWater).</summary>
    public bool StartWaterGiven(int team) => _teams.TryGetValue(team, out var t) && t.StartWater;

    /// <summary>0.13: remembers that the team got its start water (saved with the village).</summary>
    public void MarkStartWater(int team) => Team(team).StartWater = true;

    public List<VillageTeamData> ToData() => _teams.Values.OrderBy(t => t.Team).Select(t => t.Clone()).ToList();

    /// <summary>Replaces everything (snapshot on join, load) and raises Changed for every team.</summary>
    public void ReplaceAll(IEnumerable<VillageTeamData> teams)
    {
        var old = _teams.Keys.ToList();
        _teams.Clear();
        foreach (var t in teams ?? Enumerable.Empty<VillageTeamData>())
        {
            if (t == null || t.Team <= 0) continue;
            var c = t.Clone();
            if (c.Jobs != null && c.JobScale < JobRules.PriorityScale) c.Jobs = JobRules.MigrateFrom012(c.Jobs); // 0.13: Aus/Niedrig/Normal/Hoch keep their names
            c.JobScale = JobRules.PriorityScale;
            foreach (var key in c.Items.Where(kv => kv.Value <= 0 || string.IsNullOrEmpty(kv.Key)).Select(kv => kv.Key).ToList()) c.Items.Remove(key);
            _teams[c.Team] = c;
        }
        foreach (var team in old.Union(_teams.Keys).ToList()) Changed?.Invoke(team);
    }

    sealed class FileDto
    {
        public int Version { get; set; }
        public List<VillageTeamData> Teams { get; set; } = new();
    }

    /// <summary>Loads entities/village.json (missing file = empty village, FromFile false; unreadable = empty, LastError).</summary>
    public void Load(string entitiesFolder)
    {
        _teams.Clear();
        FromFile = false;
        LastError = null;
        if (string.IsNullOrEmpty(entitiesFolder)) return;
        string path = Path.Combine(entitiesFolder, FileName);
        if (!File.Exists(path)) return;
        FromFile = true;
        try
        {
            var file = JsonSerializer.Deserialize<FileDto>(GameJson.StripBom(File.ReadAllText(path)), GameJson.Read)
                       ?? throw new InvalidDataException("empty document");
            if (file.Version > FileVersion) throw new InvalidDataException($"version {file.Version} is newer than {FileVersion}");
            ReplaceAll(file.Teams);
            if (file.Version < 2) MigrateFood();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException)
        {
            _teams.Clear();
            LastError = $"{FileName}: unreadable, skipped ({e.Message})";
        }
    }

    /// <summary>
    /// 0.15: a 0.14 village kept its food as one Nahrung number; it becomes real items (bread, then apples,
    /// rounded up to a whole apple) so the player can take it out and the workers can eat it.
    /// </summary>
    void MigrateFood()
    {
        foreach (var t in _teams.Values)
        {
            int old = t.Items.GetValueOrDefault(VillageRules.Food);
            if (old <= 0) continue;
            t.Items.Remove(VillageRules.Food);
            AddFoodPoints(t, old, roundUp: true);
        }
    }

    /// <summary>0.20 async save: entities/village.json serialised now (main thread; small), written by the <see cref="SaveWriter"/>.</summary>
    public SaveFile CaptureSave(string entitiesFolder)
    {
        if (string.IsNullOrEmpty(entitiesFolder)) throw new ArgumentException("no entities folder given");
        var file = new FileDto { Version = FileVersion, Teams = ToData() };
        int count = file.Teams.Count;
        string json = JsonSerializer.Serialize(file, GameJson.WriteIndented);
        return new SaveFile(Path.Combine(entitiesFolder, FileName), GameJson.Utf8(json),
            tmp =>
            {
                var back = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(tmp), GameJson.Read);
                if (back == null || back.Version != FileVersion || (back.Teams?.Count ?? 0) != count)
                    throw new InvalidDataException("validation of the written village file failed");
            });
    }

    /// <summary>Writes entities/village.json now (temp file → validate → replace); problems go to LastError.</summary>
    public void Save(string entitiesFolder)
    {
        LastError = null;
        try
        {
            var f = CaptureSave(entitiesFolder);
            f.WriteNow();
            f.Written?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException or ArgumentException)
        {
            LastError = $"{FileName}: not saved ({e.Message})";
        }
    }
}
