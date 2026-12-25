using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Gnomeworks.Game;

// Buildings (roadmap stages 20–22). CONTRACT (stub). Owner: building agent (stage 20).
// Keep every member below with its meaning; add what you need. Godot-free.

/// <summary>One item of a building's cost.</summary>
public sealed class BuildCost
{
    public string Item { get; set; }
    public int Amount { get; set; }
}

/// <summary>A building type from data/buildings.json.</summary>
public sealed class BuildingDef
{
    /// <summary>Stable id, e.g. "building.workbench".</summary>
    public string Id { get; set; }
    public string Name { get; set; }
    public string Description { get; set; }
    /// <summary>Menu group ("Lager", "Produktion", …).</summary>
    public string Category { get; set; }
    /// <summary>Footprint in grid cells (1 cell = 1 m) at rotation 0: SizeX along +X, SizeZ along +Z.</summary>
    public int SizeX { get; set; } = 1;
    public int SizeZ { get; set; } = 1;
    /// <summary>Height in metres (selection, simple collision).</summary>
    public float Height { get; set; } = 1f;
    /// <summary>
    /// Walk-over height in metres (0.10): above 0 the figure steps onto this low building and walks
    /// across it instead of being blocked (no shipped building uses it since the belts were removed in
    /// 0.12; mods may); 0 = it blocks like its Height.
    /// </summary>
    public float StepHeight { get; set; }
    public List<BuildCost> Cost { get; set; } = new();
    /// <summary>Icon file in res://assets/icons/ (build menu).</summary>
    public string Icon { get; set; }
    /// <summary>Model id for the 3D model registry (BuildingModels); null = Id.</summary>
    public string Model { get; set; }
    /// <summary>Crafting station this building provides ("workbench", "campfire"), or null.</summary>
    public string Station { get; set; }
    /// <summary>Storage slots (chest), 0 = no storage.</summary>
    public int StorageSlots { get; set; }
    /// <summary>Most of one product a workplace holds before its output is full (0 = TransportRules.DefaultOutputCap).</summary>
    public int OutputCap { get; set; }
    /// <summary>Light radius in metres (campfire), 0 = none.</summary>
    public float LightRadius { get; set; }
    /// <summary>Power drawn while working, in kW (stage 24); 0 = needs no power.</summary>
    public float PowerUse { get; set; }
    /// <summary>0.46: works only while its network covers its full <see cref="PowerUse"/> (PowerNeedRules); false = power only makes it faster.</summary>
    public bool RequiresPower { get; set; }
    /// <summary>Power produced, in kW (generators, stage 24); 0 = none.</summary>
    public float PowerOutput { get; set; }
    /// <summary>Power pole reach in metres (stage 24): connects to poles, generators and consumers this close; 0 = no pole.</summary>
    public float PowerRange { get; set; }
    /// <summary>0.33: reach of a pole to generators and consumers when it is shorter than <see cref="PowerRange"/> (Hochspannungsmast: 20 m to poles, 8 m to buildings); 0 = PowerRange.</summary>
    public float PowerLocalRange { get; set; }
    /// <summary>Level role (stage 11): "platform" (walkable floor on level ≥ 1), "connector" (stairs between levels) or null.</summary>
    public string Role { get; set; }
    /// <summary>Levels this type may be placed on (null = every level of LevelRules.Min..Max).</summary>
    public List<int> Levels { get; set; }
    /// <summary>Connector only: the level the stairs lead to from their own level.</summary>
    public int? ConnectsTo { get; set; }
    /// <summary>Machine kind (stage 23, "furnace", "saw"): runs the recipes with this station automatically; null = no machine.</summary>
    public string Machine { get; set; }
    /// <summary>Machine slot counts (stage 23).</summary>
    public int MachineInputSlots { get; set; } = 2;
    public int MachineFuelSlots { get; set; } = 1;
    public int MachineOutputSlots { get; set; } = 2;
    /// <summary>Machine work speed: a unit takes recipe Duration / MachineSpeed seconds (stage 23).</summary>
    public float MachineSpeed { get; set; } = 1f;
    /// <summary>Fuel the machine burns (stage 23); empty = needs no fuel.</summary>
    public List<FuelValue> Fuel { get; set; }
    /// <summary>Village (0.11): seconds of work a construction site needs; null = from the cost (VillageRules.BuildSeconds).</summary>
    public float? BuildSeconds { get; set; }
    /// <summary>Village (0.11): population limit this building adds when finished (town centre, house).</summary>
    public int Population { get; set; }
    /// <summary>0.45: levels and needs of a house (Housing45.cs; null = a plain house or none).</summary>
    public HousingDef Housing { get; set; }
    /// <summary>Village (0.11): workers deliver here into the team's stockpile (town centre, storehouse).</summary>
    public bool DropOff { get; set; }
    /// <summary>Village (0.11): unit this building trains ("worker"), null = none.</summary>
    public string Trains { get; set; }
    /// <summary>Village (0.11): cost of one trained unit, taken from the stockpile (keys like VillageRules.Food).</summary>
    public List<BuildCost> TrainCost { get; set; }
    /// <summary>Village (0.11): seconds to train one unit.</summary>
    public float TrainSeconds { get; set; } = 12f;
    /// <summary>Research (0.12): age id the team must have reached to place it; null = the first age (Tech.cs).</summary>
    public string Age { get; set; }
    /// <summary>Research (0.12): tech ids the team must have researched to place it; null = none.</summary>
    public List<string> Requires { get; set; }
    /// <summary>Jobs (0.12): workers this building employs when finished (0 = none; GameAuthority.Jobs.cs).</summary>
    public int WorkerSlots { get; set; }
    /// <summary>Jobs (0.12): items carriers bring into the building's storage (amount = the stock it wants); other stored items are outputs.</summary>
    public List<BuildCost> Inputs { get; set; }
    /// <summary>Jobs (0.12): per-item storage capacity this finished building adds to its team (town centre, storehouse).</summary>
    public int StorageCap { get; set; }
    /// <summary>Jobs (0.12): Nahrung points of storage capacity this finished building adds (food is stored as points).</summary>
    public int FoodStorageCap { get; set; }
    /// <summary>
    /// 0.32: storage capacity this finished building adds for each food item (bread, apples, …), in items; food
    /// no longer shares one Nahrung capacity. Unset: 30 % of <see cref="StorageCap"/> (see EffectiveFoodItemCap).
    /// </summary>
    public int? FoodItemCap { get; set; }
    /// <summary>0.32: <see cref="FoodItemCap"/>, else 30 % of <see cref="StorageCap"/>.</summary>
    public int EffectiveFoodItemCap => Math.Max(0, FoodItemCap ?? StorageCap * 3 / 10);
    /// <summary>0.13: units of the water stock (VillageRules.Water) this finished building adds.</summary>
    public int WaterStorageCap { get; set; }
    /// <summary>Jobs (0.12): job category of the workplace ("wood", "stone", "food"); null = "food".</summary>
    public string JobCategory { get; set; }
    /// <summary>Mine (0.13): what the workers inside mine and where it may stand (src/Game/Mine.cs); null = no mine.</summary>
    public MineDef Mine { get; set; }
    /// <summary>0.14: hit points (0 = from the footprint, DefenseRules.MaxHealth).</summary>
    public float Health { get; set; }
    /// <summary>0.45: most buildings of this type a clan may have (0 = no limit; CastleRules.LimitProblem).</summary>
    public int MaxPerClan { get; set; }
    /// <summary>0.46: a wonder built in sections (src/Game/Wonder46.cs); null = none.</summary>
    public WonderDef Wonder { get; set; }
    /// <summary>0.14: wall, gate or tower (src/Game/Defense.cs); null = no defence building.</summary>
    public DefenseDef Defense { get; set; }
    /// <summary>0.37: path, wall walk, stone stairs, ramp or levelling tool (src/Game/Ways.cs); null = none.</summary>
    public WayDef Way { get; set; }
    /// <summary>0.40: retired type: not offered any more (not in BuildingDatabase.All); placing it gives this type instead (BuildingDatabase.Resolve).</summary>
    public string ReplacedBy { get; set; }
    /// <summary>0.44: build menu group ("Wohnhaus", "Mauer", …): variants of one tab share one card with a drop-down (BuildMenuGroups); null = own card.</summary>
    public string Group { get; set; }
}

/// <summary>All building types (loaded by GameData from data/buildings.json).</summary>
public static class BuildingDatabase
{
    static readonly Dictionary<string, BuildingDef> ById = new();
    static List<BuildingDef> _all = new();

    public static IReadOnlyList<BuildingDef> All => _all;
    public static IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// Replaces all definitions with those of the JSON text: {"buildings": [...]} or a bare array
    /// (camelCase, comments and trailing commas allowed). Malformed JSON throws <see cref="JsonException"/>
    /// and keeps the old definitions; bad entries are skipped or corrected and listed in <see cref="Warnings"/>.
    /// Cost items are checked against the ItemDatabase when it holds items. A later entry with the same id wins.
    /// </summary>
    public static void LoadFromJson(string json)
    {
        var warnings = new List<string>();
        var defs = GameJson.ReadList<BuildingDef>(json, "buildings", warnings);
        LevelRules.LoadFromJson(json, warnings);
        var byId = new Dictionary<string, BuildingDef>(StringComparer.Ordinal);
        var order = new List<BuildingDef>();
        bool checkItems = ItemDatabase.All.Count > 0;
        foreach (var def in defs)
        {
            if (string.IsNullOrWhiteSpace(def.Id))
            {
                warnings.Add("building without id skipped");
                continue;
            }
            if (!Normalize(def, checkItems, warnings)) continue;
            if (byId.TryGetValue(def.Id, out var old))
            {
                warnings.Add($"{def.Id}: defined twice, the later entry wins");
                order[order.IndexOf(old)] = def;
            }
            else order.Add(def);
            byId[def.Id] = def;
        }
        ById.Clear();
        foreach (var (id, def) in byId) ById[id] = def;
        foreach (var def in order.ToList())
        {
            if (string.IsNullOrEmpty(def.ReplacedBy)) continue;
            if (byId.TryGetValue(def.ReplacedBy, out var to) && to != def && string.IsNullOrEmpty(to.ReplacedBy)) order.Remove(def); // 0.40: known by id only
            else
            {
                warnings.Add($"{def.Id}: replacedBy \"{def.ReplacedBy}\" is unknown or itself replaced, ignored");
                def.ReplacedBy = null;
            }
        }
        _all = order;
        Warnings = warnings.AsReadOnly();
    }

    /// <summary>0.40: the type that is built for an id: the replacement of a retired type, else the type itself (null = unknown).</summary>
    public static BuildingDef Resolve(string id) => Get(id) is { } def ? string.IsNullOrEmpty(def.ReplacedBy) ? def : Get(def.ReplacedBy) : null;

    static bool Normalize(BuildingDef def, bool checkItems, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(def.Name))
        {
            warnings.Add($"{def.Id}: no name, using the id");
            def.Name = def.Id;
        }
        if (def.SizeX < 1 || def.SizeX > BuildRules.MaxSize || def.SizeZ < 1 || def.SizeZ > BuildRules.MaxSize)
        {
            warnings.Add($"{def.Id}: size {def.SizeX}×{def.SizeZ} out of 1..{BuildRules.MaxSize}, clamped");
            def.SizeX = Math.Clamp(def.SizeX, 1, BuildRules.MaxSize);
            def.SizeZ = Math.Clamp(def.SizeZ, 1, BuildRules.MaxSize);
        }
        if (!(def.Height > 0f) || !float.IsFinite(def.Height))
        {
            warnings.Add($"{def.Id}: height {def.Height} invalid, using 1");
            def.Height = 1f;
        }
        if (!(def.StepHeight >= 0f) || def.StepHeight > WalkRules.StepUp)
        {
            warnings.Add($"{def.Id}: stepHeight {def.StepHeight} out of 0..{WalkRules.StepUp}, clamped");
            def.StepHeight = float.IsFinite(def.StepHeight) ? Math.Clamp(def.StepHeight, 0f, WalkRules.StepUp) : 0f;
        }
        if (def.StorageSlots < 0 || def.StorageSlots > 64)
        {
            warnings.Add($"{def.Id}: storageSlots {def.StorageSlots} out of 0..64, clamped");
            def.StorageSlots = Math.Clamp(def.StorageSlots, 0, 64);
        }
        if (!(def.LightRadius >= 0f) || !float.IsFinite(def.LightRadius)) def.LightRadius = 0f;
        if (def.RequiresPower && !(def.PowerUse > 0f)) // 0.46
        {
            warnings.Add($"{def.Id}: requiresPower without powerUse, ignored");
            def.RequiresPower = false;
        }
        var cost = new List<BuildCost>();
        foreach (var c in def.Cost ?? new List<BuildCost>())
        {
            if (c == null || string.IsNullOrWhiteSpace(c.Item) || c.Amount <= 0)
            {
                warnings.Add($"{def.Id}.cost: entry without item or amount skipped");
                continue;
            }
            if (checkItems && ItemDatabase.Get(c.Item) == null)
            {
                warnings.Add($"{def.Id}.cost: unknown item \"{c.Item}\" – building skipped");
                return false;
            }
            var same = cost.FirstOrDefault(x => x.Item == c.Item);
            if (same != null) same.Amount += c.Amount;
            else cost.Add(new BuildCost { Item = c.Item, Amount = c.Amount });
        }
        def.Cost = cost;
        WonderRules.Normalize(def, warnings); // 0.46
        if (string.IsNullOrWhiteSpace(def.Station)) def.Station = null;
        if (string.IsNullOrWhiteSpace(def.Age)) def.Age = null; // 0.12: research gating (Tech.cs)
        if (string.IsNullOrWhiteSpace(def.Role)) def.Role = null;
        if (def.Role != null && def.Role != LevelRules.RolePlatform && def.Role != LevelRules.RoleConnector)
        {
            warnings.Add($"{def.Id}: unknown role \"{def.Role}\" ignored");
            def.Role = null;
        }
        if (def.Role == LevelRules.RoleConnector && def.ConnectsTo == null) def.ConnectsTo = 1;
        if (def.Way != null && def.Way.Kind is not (WayRules.KindPath or WayRules.KindWalkway or WayRules.KindPassage or WayRules.KindStairs or WayRules.KindRamp or WayRules.KindLevel or PierRules.Kind))
        {
            warnings.Add($"{def.Id}: unknown way kind \"{def.Way.Kind}\" ignored"); // 0.37 (src/Game/Ways.cs)
            def.Way = null;
        }
        return true;
    }

    public static BuildingDef Get(string id) => id != null && ById.TryGetValue(id, out var d) ? d : null;
}

/// <summary>
/// A placed building. Grid position: the footprint covers the cells [X, X + w) × [Z, Z + d) where
/// (w, d) = (SizeX, SizeZ) for Rotation 0 and 2 and (SizeZ, SizeX) for 1 and 3. Rotation counts
/// quarter turns clockwise seen from above (0..3).
/// </summary>
public sealed class Building
{
    public long Id { get; set; }
    public string Def { get; set; }
    public int X { get; set; }
    public int Z { get; set; }
    public int Rotation { get; set; }
    /// <summary>PlayerId of the builder (for later ownership rules).</summary>
    public string Owner { get; set; }
    /// <summary>Content of a storage building (StorageSlots entries), null otherwise.</summary>
    public List<SlotData> Storage { get; set; }
    /// <summary>Level (stage 11): 0 = ground, 1 = on platforms.</summary>
    public int Level { get; set; }
    /// <summary>Machine state (stage 23), null for other buildings (created on first use).</summary>
    public MachineState Machine { get; set; }
    /// <summary>Power satisfaction 0..1 of a consumer or generator (stage 24, set by the authority; 1 = fully powered/working, 0 until computed).</summary>
    public float Power { get; set; }
    /// <summary>Order queue and output of a crafting station (workbench, campfire; 0.10), null for other buildings (created on first use).</summary>
    public StationState Crafting { get; set; }
    /// <summary>Village (0.11): seconds of work done while this is a construction site; null = finished.</summary>
    public float? Construction { get; set; }
    /// <summary>Village (0.11): team of the builder; 0 = VillageRules.DefaultTeam.</summary>
    public int Team { get; set; }
    /// <summary>Village (0.11): training queue of a town centre, null for other buildings (created on first use).</summary>
    public TrainingState Training { get; set; }
    /// <summary>Food and forestry (0.12): field growth, mill work, fish/game stock, saplings; null for other buildings.</summary>
    public FoodState Food { get; set; }
    /// <summary>0.14: hit points lost (0 = unhurt); see DefenseRules.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public float Damage { get; set; }
    /// <summary>0.14: archers in a watchtower (set by the authority, shown on the tower).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int Garrison { get; set; }
    /// <summary>0.15: upgrade steps done (0 = level 1); see UpgradeRules (src/Game/Upgrades.cs).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int Tier { get; set; }
    /// <summary>0.15: seconds of work done on the running upgrade to the next level; null = no upgrade running.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public float? Upgrade { get; set; }
    /// <summary>0.30 military: training queue and rally point of a Kaserne or Schießstand (MilitaryRules); null for other buildings.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TroopQueue Troops { get; set; }
    /// <summary>0.40: ships ordered at a harbour (HarbourRules, src/Game/Ships.cs); null for other buildings.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ShipyardState Ships { get; set; }
    /// <summary>0.31: crew limit of a work building or watchtower (places the job board fills; null = every place). See TowerRules.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? Crew { get; set; }
    /// <summary>0.32: the fuel item burning in a generator right now (lit from the storage, can not be taken back); null = cold. See GeneratorRules.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string BurnItem { get; set; }
    /// <summary>0.32: seconds of running left on <see cref="BurnItem"/> (runs down only while the network draws power).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public float BurnLeft { get; set; }
    /// <summary>0.32: a generator switched off by the player ("Deaktiviert"): keeps its fuel, burns nothing, delivers nothing.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Off { get; set; }
    /// <summary>0.46: a building with required power wants to work right now (set by the server's power balance): its demand counts, and it warns when it has no power.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool PowerDraw { get; set; }

    /// <summary>0.34: seconds of tear-down work done (DemolishRules, src/Game/Demolish.cs); null = not being torn down.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public float? Demolish { get; set; }

    /// <summary>0.36: job board priority of this building (0 niedrig, 1 normal = default, 2 hoch); BuildingPriorityRules (src/Game/Economy36.cs).</summary>
    public int Priority { get; set; } = 1;

    /// <summary>0.36: item/recipe ids switched off in this building (forester sapling kinds, smith weapons); null = none.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public HashSet<string> Disabled { get; set; }

    /// <summary>Capacity level of a store (town centre, Lager; +50 % each).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int StoreLevel { get; set; }

    /// <summary>0.36: "Lade-/Entladezeit" level of a Lager (0..2).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int SpeedLevel { get; set; }

    /// <summary>0.36: kind of the running upgrade: null = level (0.15), "store" = Lagerplatz, "speed" = Lade-/Entladezeit (StoreRules).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string UpgradeKind { get; set; }

    /// <summary>0.36: materials of the running upgrade not yet on site (null = all there).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, int> UpgradeMissing { get; set; }

    /// <summary>0.36: of <see cref="UpgradeMissing"/>, the part still reserved in the store (carriers fetch it).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, int> UpgradeWait { get; set; }
    /// <summary>0.36: the ore vein a mine taps, fixed when it was placed (VeinRules.At); null = not fixed.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public VeinKind? Ore { get; set; }
    /// <summary>0.36: the share (0..VeinRules.MaxShare) of <see cref="Ore"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double OreShare { get; set; }
    /// <summary>0.46: percent of the ore left in the area of a mine or drill (null = full or endless; GameAuthority.Drill46.cs).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? OreLeft { get; set; }
    /// <summary>0.46: a drill turns right now (its workers are at it).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Drilling { get; set; }

    /// <summary>0.46: the drones of a Drohnenhafen (one per pad) and goods other ports handed over (src/Game/Drones46.cs).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<Drone> Drones { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<DroneParcel> Parcels { get; set; }

    /// <summary>0.37: the bound "Heimportal" of a portal (building id; 0 = none); PortalRules.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long PortalHome { get; set; }
    /// <summary>0.42: the name the players gave a portal (PortalRules.CleanName); null = none ("Portal bei x / z").</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string PortalName { get; set; }

    /// <summary>0.39: the player's fuel order of a Schmelze (item ids); null = default order. See SmeltRules.OrderOf.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<string> FuelOrder { get; set; }
    /// <summary>0.39: "Mindestbestand Holz" of a Schmelze or Köhlerei; null = SmeltRules.DefaultReserve.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? WoodReserve { get; set; }
    /// <summary>0.46: the product a Fabrik makes (item id); null = the first series. See FactoryRules.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string Product { get; set; }
    /// <summary>Rebuilt from a ruin for half the price (and gives back no more than that).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Rebuilt { get; set; }
    /// <summary>0.40: "Fokus" level of a mine (0..3): each doubles its ore share (FocusRules).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int FocusLevel { get; set; }
    /// <summary>0.40: place in the line of the collective upgrades ("Ausbauten"): the paid upgrade waits for free workers; 0 = it does not wait (CollectiveRules).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long UpgradeQueue { get; set; }
    /// <summary>0.46: beaten down, record of the finished wonder (src/Game/Wonder46.cs); null for other buildings.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WonderState Wonder { get; set; }
    /// <summary>0.49: trees and rocks the workers clear before this site is built (src/Game/SiteRules49.cs); null = nothing in the way.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<SiteNode> Clear { get; set; }
    /// <summary>0.49: what the builder paid out of his backpack for this site (item, count): cancelling gives it back there; null once it is finished.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, int> FromPack { get; set; }

    /// <summary>Footprint of this building (needs its definition; unknown definition = 1×1).</summary>
    public Footprint GetFootprint(BuildingDef def = null)
    {
        def ??= BuildingDatabase.Get(Def);
        return Footprint.Of(def?.SizeX ?? 1, def?.SizeZ ?? 1, X, Z, Rotation);
    }

    public Building Clone() => new()
    {
        Id = Id,
        Def = Def,
        X = X,
        Z = Z,
        Rotation = Rotation,
        Owner = Owner,
        Level = Level,
        Power = Power,
        Storage = Storage?.Select(s => new SlotData { Slot = s.Slot, Item = s.Item, Count = s.Count, Wear = s.Wear }).ToList(),
        Machine = Machine?.Clone(),
        Crafting = Crafting?.Clone(),
        Construction = Construction,
        Team = Team,
        Training = Training?.Clone(),
        Food = Food?.Clone(),
        Damage = Damage, // 0.14
        Garrison = Garrison,
        Tier = Tier, // 0.15
        Upgrade = Upgrade,
        Troops = Troops?.Clone(), // 0.30
        Ships = Ships?.Clone(), // 0.40
        Crew = Crew, // 0.31
        BurnItem = BurnItem, // 0.32 generators
        BurnLeft = BurnLeft,
        PowerDraw = PowerDraw, // 0.46
        Off = Off,
        Demolish = Demolish, // 0.34
        Priority = Priority, // 0.36
        Disabled = Disabled == null ? null : new HashSet<string>(Disabled, StringComparer.Ordinal),
        StoreLevel = StoreLevel,
        SpeedLevel = SpeedLevel,
        UpgradeKind = UpgradeKind,
        UpgradeMissing = UpgradeMissing == null ? null : new Dictionary<string, int>(UpgradeMissing, StringComparer.Ordinal),
        UpgradeWait = UpgradeWait == null ? null : new Dictionary<string, int>(UpgradeWait, StringComparer.Ordinal),
        Ore = Ore, // 0.36
        OreShare = OreShare,
        OreLeft = OreLeft,
        Drilling = Drilling,
        Drones = Drones?.ConvertAll(d => d.Clone()),
        Parcels = Parcels?.ConvertAll(p => p.Clone()),
        PortalHome = PortalHome, // 0.37
        PortalName = PortalName, // 0.42
        FuelOrder = FuelOrder == null ? null : new List<string>(FuelOrder), // 0.39
        WoodReserve = WoodReserve,
        Product = Product, // 0.46
        Rebuilt = Rebuilt,
        FocusLevel = FocusLevel, // 0.40
        UpgradeQueue = UpgradeQueue,
        Wonder = Wonder?.Clone(), // 0.46
        Clear = Clear?.ConvertAll(c => c.Clone()), // 0.49
        FromPack = FromPack == null ? null : new Dictionary<string, int>(FromPack, StringComparer.Ordinal),
    };
}

/// <summary>
/// The placed buildings of a world (authority's state on a host/server, mirror on a client).
/// Saved as entities/buildings.json. Main thread only.
/// </summary>
public sealed class BuildingStore
{
    public const string FileName = "buildings.json";
    /// <summary>What enemies left of destroyed buildings (src/Game/Ruins.cs).</summary>
    public RuinStore Ruins { get; } = new();

    readonly Dictionary<long, Building> _byId = new();
    long _nextId = 1;

    public event Action<Building> Added;
    public event Action<Building> Removed;
    public event Action<Building> Changed;

    public IReadOnlyCollection<Building> All => _byId.Values;
    public long NextId => _nextId;
    /// <summary>0.37: counts adds, replacements and removals (caches such as WayIndex compare it).</summary>
    public long Version => _version;

    public Building Get(long id) => _byId.TryGetValue(id, out var b) ? b : null;

    // ---- 0.19 spatial index (roadmap stage 47): buildings by the 64 m cell of their footprint centre, rebuilt
    // lazily after any change (buildings never move in place). FreeSpot and other searches around a point
    // looked at every building (3 000 buildings: ~200 000 footprints per spawned worker).

    const double NearCell = 64;
    readonly Dictionary<(long, long), List<Building>> _cells = new();
    long _version = 1, _indexed, _layout = 1;
    double _maxReach;

    /// <summary>0.40: counts only what matters for free ground: adds, removals and replacements that move, turn or retype a building (PlacementCache).</summary>
    public long LayoutVersion => _layout;

    /// <summary>0.40: a new building joins a current index at once (a wall line of 40 segments rebuilt the whole index 40 times).</summary>
    void IndexNew(Building b)
    {
        _layout++;
        bool current = _indexed == _version;
        _version++;
        if (!current) return;
        IndexOne(b);
        _indexed = _version;
    }

    void IndexOne(Building b)
    {
        var f = b.GetFootprint();
        _maxReach = Math.Max(_maxReach, Math.Sqrt(f.W * f.W + f.D * f.D) * 0.5);
        var key = ((long)Math.Floor(f.CenterX / NearCell), (long)Math.Floor(f.CenterZ / NearCell));
        if (!_cells.TryGetValue(key, out var list)) _cells[key] = list = new List<Building>(4);
        list.Add(b);
    }

    void IndexIfChanged()
    {
        if (_indexed == _version) return;
        _indexed = _version;
        foreach (var list in _cells.Values) list.Clear();
        _maxReach = 0;
        foreach (var b in _byId.Values) IndexOne(b);
        if (_cells.Count > 4 * _byId.Count + 64)
            foreach (var k in _cells.Where(kv => kv.Value.Count == 0).Select(kv => kv.Key).ToList()) _cells.Remove(k);
    }

    /// <summary>
    /// 0.19: adds every building whose footprint may come within <paramref name="radius"/> of (x, z) to
    /// <paramref name="into"/> (a superset: check the footprint distance yourself). Cleared first.
    /// </summary>
    public void Near(double x, double z, double radius, List<Building> into)
    {
        into.Clear();
        if (_byId.Count == 0 || !double.IsFinite(x) || !double.IsFinite(z)) return;
        IndexIfChanged();
        double r = Math.Max(0, radius) + _maxReach;
        long x0 = (long)Math.Floor((x - r) / NearCell), x1 = (long)Math.Floor((x + r) / NearCell);
        long z0 = (long)Math.Floor((z - r) / NearCell), z1 = (long)Math.Floor((z + r) / NearCell);
        if ((x1 - x0 + 1) * (z1 - z0 + 1) > _cells.Count)
        {
            into.AddRange(_byId.Values); // a huge radius: everything
            return;
        }
        for (long gz = z0; gz <= z1; gz++)
        for (long gx = x0; gx <= x1; gx++)
            if (_cells.TryGetValue((gx, gz), out var list)) into.AddRange(list);
    }

    /// <summary>0.19: buildings whose footprint may come within <paramref name="radius"/> of (x, z) (a superset, see the list overload).</summary>
    public List<Building> Near(double x, double z, double radius)
    {
        var list = new List<Building>();
        Near(x, z, radius, list);
        return list;
    }

    /// <summary>
    /// 0.51: the buildings whose footprint lies at most <paramref name="gap"/> m beside <paramref name="f"/> on both axes, in the
    /// order of Near. Near hands out whole 64 m squares: most of a village for every cell of a wall line.
    /// </summary>
    public List<Building> Close(Footprint f, double gap)
    {
        var list = new List<Building>();
        if (_byId.Count == 0) return list;
        IndexIfChanged();
        double half = Math.Max(f.W, f.D) * 0.5 + gap + _maxReach;
        long x0 = (long)Math.Floor((f.CenterX - half) / NearCell), x1 = (long)Math.Floor((f.CenterX + half) / NearCell);
        long z0 = (long)Math.Floor((f.CenterZ - half) / NearCell), z1 = (long)Math.Floor((f.CenterZ + half) / NearCell);
        for (long gz = z0; gz <= z1; gz++)
        for (long gx = x0; gx <= x1; gx++)
        {
            if (!_cells.TryGetValue((gx, gz), out var cell)) continue;
            foreach (var b in cell)
            {
                var o = b.GetFootprint();
                if (o.X0 - f.X1 <= gap && f.X0 - o.X1 <= gap && o.Z0 - f.Z1 <= gap && f.Z0 - o.Z1 <= gap) list.Add(b);
            }
        }
        return list;
    }

    /// <summary>Adds a new building with the next id (authority side) and raises Added.</summary>
    public Building Add(Building building)
    {
        building.Id = _nextId++;
        _byId[building.Id] = building;
        IndexNew(building); // 0.19: spatial index (Near)
        Added?.Invoke(building);
        return building;
    }

    /// <summary>Adds or replaces a building with its own id (mirror side, or after a content change) and raises Added or Changed.</summary>
    public Building Upsert(Building building)
    {
        bool existed = _byId.TryGetValue(building.Id, out var old);
        _byId[building.Id] = building;
        if (!existed) IndexNew(building);
        else
        {
            _version++; // 0.19: spatial index (Near)
            if (old.Def != building.Def || old.X != building.X || old.Z != building.Z || old.Rotation != building.Rotation || old.Level != building.Level) _layout++;
        }
        _nextId = Math.Max(_nextId, building.Id + 1);
        if (existed) Changed?.Invoke(building);
        else Added?.Invoke(building);
        return building;
    }

    /// <summary>Turns a placed building in place (a tower's door) and raises Changed.</summary>
    public void Turn(Building b, int rotation)
    {
        if (b == null || b.Rotation == rotation) return;
        b.Rotation = rotation;
        _version++;
        _layout++;
        Changed?.Invoke(b);
    }

    public bool Remove(long id)
    {
        if (!_byId.Remove(id, out var b)) return false;
        _version++; // 0.19: spatial index (Near)
        _layout++;
        Removed?.Invoke(b);
        return true;
    }

    /// <summary>Replaces everything (snapshot on join); raises Removed/Added for the differences.</summary>
    public void ReplaceAll(IEnumerable<Building> buildings)
    {
        foreach (var id in _byId.Keys.ToList()) Remove(id);
        foreach (var b in buildings ?? Enumerable.Empty<Building>()) Upsert(b);
    }

    /// <summary>Problem of the last Load or Save (null = fine).</summary>
    public string LastError { get; private set; }

    const int FileVersion = 1;
    bool _fileUnreadable;

    sealed class FileDto
    {
        public int Version { get; set; }
        public long NextId { get; set; }
        public List<Building> Buildings { get; set; } = new();
    }

    /// <summary>
    /// Loads entities/buildings.json from the folder (missing file = none). Replaces the content
    /// without events (views read <see cref="All"/> when they start). A newer or corrupt file is
    /// skipped (LastError set) and copied to "*.unreadable" before the next Save overwrites it.
    /// </summary>
    public void Load(string entitiesFolder)
    {
        _version++; // 0.19: spatial index (Near); the content changes below
        _layout++;
        _byId.Clear();
        _nextId = 1;
        _fileUnreadable = false;
        LastError = null;
        if (string.IsNullOrEmpty(entitiesFolder)) return;
        string path = Path.Combine(entitiesFolder, FileName);
        if (!File.Exists(path)) return;
        try
        {
            var file = JsonSerializer.Deserialize<FileDto>(GameJson.StripBom(File.ReadAllText(path)), GameJson.Read)
                       ?? throw new InvalidDataException("empty document");
            if (file.Version > FileVersion)
            {
                _fileUnreadable = true;
                LastError = $"{FileName}: version {file.Version} is newer than {FileVersion}, skipped";
                return;
            }
            if (file.Version < 1) throw new InvalidDataException($"invalid version {file.Version}");
            long maxId = 0;
            var needId = new List<Building>();
            foreach (var b in file.Buildings ?? new List<Building>())
            {
                if (b == null || string.IsNullOrEmpty(b.Def)) continue;
                b.Rotation = BuildAngle.Normalize(b.Rotation, BuildingDatabase.Get(b.Def)); // 0.36: gates keep their 45° turns (4..7)
                b.Storage = b.Storage?.Where(e => e != null).ToList();
                if (b.Id <= 0 || _byId.ContainsKey(b.Id)) needId.Add(b);
                else
                {
                    _byId[b.Id] = b;
                    maxId = Math.Max(maxId, b.Id);
                }
            }
            _nextId = Math.Max(Math.Max(file.NextId, maxId + 1), 1);
            foreach (var b in needId)
            {
                b.Id = _nextId++;
                _byId[b.Id] = b;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException)
        {
            _byId.Clear();
            _nextId = 1;
            _fileUnreadable = true;
            LastError = $"{FileName}: unreadable, skipped ({e.Message})";
        }
    }

    /// <summary>
    /// 0.20 async save: entities/buildings.json, serialised now on the main thread (no copy: the nested states'
    /// Clone() methods do not carry every field, e.g. slot wear in machines); the write runs on the <see cref="SaveWriter"/>.
    /// </summary>
    public SaveFile CaptureSave(string entitiesFolder)
    {
        if (string.IsNullOrEmpty(entitiesFolder)) throw new ArgumentException("no entities folder given");
        var file = new FileDto { Version = FileVersion, NextId = _nextId, Buildings = _byId.Values.OrderBy(b => b.Id).ToList() };
        long nextId = file.NextId;
        int count = file.Buildings.Count;
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(file, GameJson.WriteIndented);
        return new SaveFile(Path.Combine(entitiesFolder, FileName), bytes,
            tmp =>
            {
                var back = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(tmp), GameJson.Read);
                if (back == null || back.Version != FileVersion || back.NextId != nextId || (back.Buildings?.Count ?? 0) != count)
                    throw new InvalidDataException("validation of the written building file failed");
            })
        {
            KeepUnreadable = _fileUnreadable,
            Written = () => _fileUnreadable = false,
        };
    }

    /// <summary>Writes entities/buildings.json now (temp file → validate → replace); problems go to LastError.</summary>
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

/// <summary>
/// The cells a building covers: [X0, X0 + W) × [Z0, Z0 + D) in world metres (1 cell = 1 m).
/// W/D are SizeX/SizeZ, swapped for rotations 1 and 3.
/// </summary>
public readonly record struct Footprint(int X0, int Z0, int W, int D)
{
    public static Footprint Of(int sizeX, int sizeZ, int x, int z, int rotation)
    {
        if (BuildAngle.Diagonal(rotation))
        {
            // 0.36: a building turned by 45° (gates) covers the square around its diagonal.
            int n = Math.Max(1, sizeX + sizeZ - 1);
            return new Footprint(x, z, n, n);
        }
        bool swap = (((rotation % 4) + 4) % 4) % 2 == 1;
        return new Footprint(x, z, swap ? sizeZ : sizeX, swap ? sizeX : sizeZ);
    }

    public static Footprint Of(BuildingDef def, int x, int z, int rotation) => Of(def?.SizeX ?? 1, def?.SizeZ ?? 1, x, z, rotation);

    public int X1 => X0 + W;
    public int Z1 => Z0 + D;
    public double CenterX => X0 + W * 0.5;
    public double CenterZ => Z0 + D * 0.5;

    /// <summary>Every covered cell (its lower corner).</summary>
    public IEnumerable<(int X, int Z)> Cells()
    {
        for (int z = Z0; z < Z1; z++)
        for (int x = X0; x < X1; x++)
            yield return (x, z);
    }

    public bool Overlaps(Footprint o) => X0 < o.X1 && o.X0 < X1 && Z0 < o.Z1 && o.Z0 < Z1;

    public bool Contains(double x, double z) => x >= X0 && x <= X1 && z >= Z0 && z <= Z1;

    /// <summary>Distance from (x, z) to the rectangle (0 inside).</summary>
    public double DistanceTo(double x, double z)
    {
        double dx = Math.Max(Math.Max(X0 - x, 0), x - X1);
        double dz = Math.Max(Math.Max(Z0 - z, 0), z - Z1);
        return Math.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>The origin cell that centres a footprint of this size on (x, z), snapped to the 1 m grid.</summary>
    public static (int X, int Z) OriginFor(BuildingDef def, int rotation, double x, double z)
    {
        var f = Of(def, 0, 0, rotation);
        return ((int)Math.Round(x - f.W * 0.5), (int)Math.Round(z - f.D * 0.5));
    }
}

/// <summary>Shared numbers of the building rules (authority and the client's preview use the same).</summary>
public static class BuildRules
{
    /// <summary>Largest footprint side in cells.</summary>
    public const int MaxSize = 8;
    /// <summary>Highest allowed difference of the ground heights at the footprint corners (metres).</summary>
    public const float MaxSlope = 0.8f;
    /// <summary>The ground at every cell centre must lie this much above the water level.</summary>
    public const float LandMargin = 0.1f;
    /// <summary>Extra clearance (metres) around resource nodes and players.</summary>
    public const double Clearance = 0.1;

    public const string TextTooFar = SiteRules.TextTooFar; // 0.49
    public const string TextNoRoom = "Hier ist kein Platz";
    public const string TextTooSteep = "Zu steil";
    public const string TextWater = "Nicht im Wasser";
    public const string TextMissing = PayRules.TextMissing; // 0.39: "Es fehlt: 2 Bretter (0 im Lager, 1 im Inventar)"

    /// <summary>
    /// "2 Bretter, 1 Stein" of what the inventory (plus the village stockpile <paramref name="stock"/>,
    /// 0.11) lacks for the cost (empty = nothing missing).
    /// </summary>
    public static string MissingText(BuildingDef def, Inventory inv, IReadOnlyDictionary<string, int> stock = null)
    {
        return PayRules.MissingList(def?.Cost, Purse(inv, stock));
    }

    /// <summary>0.39: stockpile view and backpack as the places of the shared payment rules (PayRules).</summary>
    public static PaySource Purse(Inventory inv, IReadOnlyDictionary<string, int> stock) =>
        new(item => VillageRules.CountIn(stock, item), item => PayRules.PackCount(inv, item)); // 0.15: Nahrung = the points of the food items

    public static bool CanAfford(BuildingDef def, Inventory inv, IReadOnlyDictionary<string, int> stock = null) =>
        def != null && PayRules.CanPay(def.Cost, Purse(inv, stock));

    /// <summary>Inventory plus stockpile count of an item (0.11: costs are paid from the stockpile first).</summary>
    public static int Have(string item, Inventory inv, IReadOnlyDictionary<string, int> stock = null) =>
        Purse(inv, stock).Have(item);
}

/// <summary>
/// 0.36 building angles. Rotation 0..3 = quarter turns clockwise seen from above (as before); gates may also stand
/// at 45°: rotation 4..7 = 45°, 135°, 225°, 315°. A diagonal gate covers the square around its diagonal
/// (<see cref="Footprint.Of(int, int, int, int, int)"/>), its model runs corner to corner and joins diagonal walls.
/// </summary>
public static class BuildAngle
{
    /// <summary>True for the 45° turns (rotation 4..7).</summary>
    public static bool Diagonal(int rotation) => rotation >= 4 && rotation <= 7;

    /// <summary>Building types that may stand at 45°: gates (they go into diagonal wall lines).</summary>
    public static bool AllowsDiagonal(BuildingDef def) => DefenseRules.IsGate(def);

    /// <summary>A rotation the building type may have.</summary>
    public static bool Valid(BuildingDef def, int rotation) => rotation is >= 0 and <= 3 || (Diagonal(rotation) && AllowsDiagonal(def));

    /// <summary>Angle in degrees clockwise from above (0, 45, 90, … 315).</summary>
    public static int Degrees(int rotation) => Diagonal(rotation) ? (rotation - 4) * 90 + 45 : ((rotation % 4) + 4) % 4 * 90;

    /// <summary>The rotation for an angle (multiples of 45°).</summary>
    public static int FromDegrees(int degrees)
    {
        int d = ((degrees % 360) + 360) % 360 / 45 * 45;
        return d % 90 == 0 ? d / 90 : 4 + (d - 45) / 90;
    }

    /// <summary>The next turn of the build preview: 45° steps where allowed, else quarter turns.</summary>
    public static int Next(int rotation, bool diagonal) =>
        diagonal ? FromDegrees(Degrees(rotation) + 45) : (Diagonal(rotation) ? rotation - 4 : (((rotation % 4) + 4) % 4 + 1) % 4);

    /// <summary>A saved or sent rotation made valid for the building type (other types lose a 45° turn).</summary>
    public static int Normalize(int rotation, BuildingDef def)
    {
        if (Diagonal(rotation)) return def == null || AllowsDiagonal(def) ? rotation : rotation - 4;
        return ((rotation % 4) + 4) % 4;
    }
}
