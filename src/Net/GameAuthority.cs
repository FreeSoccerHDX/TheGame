using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

/// <summary>
/// The rules of shared state: validates commands of every player against the world (reach,
/// tools, strike rate, inventory space) and applies them to WorldChanges, PileStore and the
/// players' inventories, then reports the results as GameEvents through <see cref="Sink"/>.
/// Runs in the process that owns the world: single player, host, dedicated server. Godot-free.
/// Single player and the host's own player use exactly the same path as remote players
/// (LocalActions → Handle → sink → LocalActions.Deliver, all synchronous).
/// Handcrafting lives in GameAuthority.Crafting.cs, hunger and thirst in GameAuthority.Vitals.cs,
/// building in GameAuthority.Building.cs, stations and storage in GameAuthority.Stations.cs.
/// </summary>
public sealed partial class GameAuthority
{
    /// <summary>Radius of the player figure (PlayerCharacter.Radius) in the reach test.</summary>
    public const double PlayerRadius = 0.3;
    /// <summary>Extra gathering reach (metres) beyond the client's own test, for movement latency.</summary>
    public const double ReachSlack = 1.0;
    /// <summary>Extra pickup reach (metres) beyond <see cref="Balancing.PickupRadius"/>, for movement latency.</summary>
    public const double PickupSlack = 1.0;
    /// <summary>A dropped slot lands at most this far from the player, otherwise at the player.</summary>
    public const double MaxDropDistance = 3.0;
    /// <summary>
    /// A strike counts only if at least this share of the work cycle passed since the player's
    /// previous accepted strike (WorldChanges.Now). Faster strikes are ignored without an event,
    /// the work goes on (network jitter must not stop gathering).
    /// </summary>
    public const double MinStrikeInterval = 0.75;

    public const string TextInventoryFullDropped = "Inventar voll – liegt am Boden";
    public const string TextInventoryFull = "Inventar voll";
    public const string TextTooFar = "Zu weit entfernt";
    public const string TextInWater = "Im Wasser nicht möglich";
    /// <summary>Water surface height; ground below it is water (same as PlayerCharacter).</summary>
    public const float WaterLevel = 0f;

    sealed class Player
    {
        public Inventory Inventory;
        public PlayerVitals Vitals;
        public CraftQueue Crafting;
        public double X, Z;
        public bool Swimming;
        /// <summary>0.40: stands on a deck (tells over a stone gate, WayIndex.StaysUp).</summary>
        public bool Up;
        public double LastStrike = double.NegativeInfinity;
    }

    readonly Dictionary<int, Player> _players = new();

    public WorldChanges Changes { get; }
    public PileStore Piles { get; }
    public INodeLookup Nodes { get; }
    /// <summary>Where events go (LocalSink in single player, the network server when open).</summary>
    public IEventSink Sink { get; set; }
    // 0.40: GroundAt (with the decks of piers) is in GameAuthority.Piers.cs
    /// <summary>Placed buildings (the session's store on a host; set by the owner of the world).</summary>
    public BuildingStore Buildings { get; set; } = new();

    public GameAuthority(WorldChanges changes, PileStore piles, INodeLookup nodes)
    {
        Changes = changes;
        Piles = piles;
        Nodes = nodes;
        InitPileMerging(); // 0.40 (GameAuthority.Piles40.cs)
        RegisterFoodWorkplaces(); // 0.12: food and forestry buildings (GameAuthority.Food.cs)
        RegisterMineWorkplaces(); // 0.13: mines (GameAuthority.Mine.cs)
        RegisterWorkplace(VillageRules.Well, (a, u, b, dt) => a.WellWork(u, b, dt)); // 0.13: well (GameAuthority.TownCentre.cs)
        RegisterHerdWorkplaces(); // 0.14: pasture, chicken coop (GameAuthority.Herds.cs)
        RegisterWorkplace(DefenseRules.Watchtower, (a, u, b, dt) => a.TowerWork(u, b, dt)); // 0.14: watchtower (GameAuthority.Defense.cs)
        RegisterWorkplace(DefenseRules.StoneTower, (a, u, b, dt) => a.TowerWork(u, b, dt)); // 0.31: stone tower
        RegisterWorkplace(CastleRules.Castle, (a, u, b, dt) => a.TowerWork(u, b, dt)); // 0.45: the Burg
        RegisterLateMilitary(); // 0.46: Kanonenturm, Teslaturm (GameAuthority.LateMilitary46.cs)
        RegisterSawmillWorkplace(); // 0.15: sawmill (GameAuthority.Upgrades.cs)
        RegisterIndustryWorkplaces(); // 0.16: steam engine (GameAuthority.Industry.cs)
        RegisterWeaponSmith(); // 0.34: Waffenschmiede; 0.38: the smith works inside (GameAuthority.Weapons.cs)
        RegisterWoodcutters(); // GameAuthority.Woodcutters.cs
        RegisterDrones46(); // 0.46: Drohnenhafen (GameAuthority.Drones46.cs)
        RegisterSmelting(); // 0.39: Schmelze, Köhlerei (GameAuthority.Smelting.cs)
        RegisterShips(); // 0.40: harbour, ships (GameAuthority.Harbour.cs, GameAuthority.Ships.cs)
    }

    // ---------------------------------------------------------------- players

    /// <summary>
    /// A player enters the world with this inventory, food/water and crafting queue (the objects
    /// are used, not copied; null = an empty inventory with Balancing.InventorySlots, full vitals,
    /// an empty queue) at (x, z). Replaces an entry with the same id.
    /// </summary>
    public void AddPlayer(int netId, Inventory inventory, double x, double z, PlayerVitals vitals = null, CraftQueue crafting = null)
    {
        if (_players.ContainsKey(netId)) RemovePlayer(netId);
        var p = new Player
        {
            Inventory = inventory ?? new Inventory(Balancing.Current.InventorySlots),
            Vitals = vitals ?? new PlayerVitals(),
            Crafting = crafting ?? new CraftQueue(),
            X = x,
            Z = z,
        };
        _players[netId] = p;
        if (!p.Inventory.GearKnown) p.Inventory.AutoEquip(); // a new hero: axe and pickaxe go into the gear slots
        PlayerAddedCrafting(netId, p);
        PlayerAddedVitals(netId, p);
    }

    public void RemovePlayer(int netId)
    {
        if (!_players.TryGetValue(netId, out var p)) return;
        PlayerRemovedBoats(netId); // 0.40: a hero aboard keeps his seat (GameAuthority.Ships.cs)
        EndInterest(netId); // 0.20 (GameAuthority.Interest.cs)
        PlayerRemovedCrafting(netId, p);
        PlayerRemovedVitals(netId, p);
        _players.Remove(netId);
        ForgetDodge49(netId); // 0.49
        PlayerRemovedDiplomacy(netId); // 0.19: open trade offers end
    }

    /// <summary>The player's inventory as the authority keeps it, or null.</summary>
    public Inventory InventoryOf(int netId) => _players.TryGetValue(netId, out var p) ? p.Inventory : null;

    /// <summary>The player's food and water as the authority keeps them, or null.</summary>
    public PlayerVitals VitalsOf(int netId) => _players.TryGetValue(netId, out var p) ? p.Vitals : null;

    /// <summary>The player's crafting queue as the authority keeps it, or null.</summary>
    public CraftQueue CraftingOf(int netId) => _players.TryGetValue(netId, out var p) ? p.Crafting : null;

    /// <summary>Latest accepted position of a player; false for unknown players.</summary>
    public bool TryGetPosition(int netId, out double x, out double z)
    {
        bool known = _players.TryGetValue(netId, out var p);
        x = known ? p.X : 0;
        z = known ? p.Z : 0;
        return known;
    }

    /// <summary>Latest accepted position of a player (from movement updates; reach checks use it).</summary>
    public void UpdatePosition(int netId, double x, double z, bool swimming)
    {
        if (!_players.TryGetValue(netId, out var p) || !double.IsFinite(x) || !double.IsFinite(z)) return;
        if (HeroAboard(netId)) return; // 0.40: the ship moves him (GameAuthority.Ships.cs)
        p.X = x;
        p.Z = z;
        p.Swimming = swimming;
        if (Ways is { AnyGate: true } ways) p.Up = ways.StaysUp(x, z, p.Up); // 0.40
    }

    // ---------------------------------------------------------------- commands

    /// <summary>Validates and applies one command of a player. Commands of unknown players are ignored.</summary>
    public void Handle(int netId, GameCommand command)
    {
        if (command == null || !_players.TryGetValue(netId, out var p)) return;
        HandleAs(netId, p, command);
    }

    /// <summary>0.47: the command pipeline for <paramref name="p"/> (a player, or the actor of an AI village: GameAuthority.AiVillage47.cs).</summary>
    void HandleAs(int netId, Player p, GameCommand command)
    {
        if (HandleAdmin(netId, command)) return; // 0.19 chat and admin commands (GameAuthority.Admin.cs)
        if (HandleCameraFocus(netId, p, command)) return; // 0.37 camera point (GameAuthority.CameraFocus.cs)
        if (HeroIsDown(netId) && command is TakePileCommand or StrikeNodeCommand or HeroBuildCommand or HitEnemyCommand
                or PlaceBuildingCommand or PlaceWallCommand or PlaceRampCommand or LevelGroundCommand)
        {
            if (command is PlaceBuildingCommand or PlaceWallCommand or PlaceRampCommand or LevelGroundCommand) BuildRejected(netId, SiteRules.TextHeroDown); // 0.49: never without an answer
            return; // 0.14: a defeated hero lies still (GameAuthority.HeroDown.cs)
        }
        if (WreckedRefused(netId, command)) return; // 0.36: buildings below 20 % cannot be used (GameAuthority.Wrecked.cs)
        if (HandleDiplomacy(netId, p, command)) return; // 0.19 player factions, ownership, trade, PvP (GameAuthority.Diplomacy.cs)
        if (HandleWaypoints(netId, p, command)) return; // 0.32 map waypoints (GameAuthority.Waypoints.cs)
        if (HandlePings(netId, command)) return; // 0.42 signals to the own clan (GameAuthority.Pings.cs)
        if (HandleClearMarks(netId, command)) return; // 0.39 marked trees and rocks (GameAuthority.ClearMarks.cs)
        if (HandleBoats(netId, p, command)) return; // 0.40 ships (GameAuthority.Ships.cs)
        if (HandlePortals(netId, p, command)) return; // 0.37 portals: travel, Heimportal, no portal near enemies (GameAuthority.Portals.cs)
        if (HandleFactions(netId, p, command)) return; // 0.17 NPC factions; no building inside settlements (GameAuthority.Factions.cs)
        if (HandleConquest(netId, p, command)) return; // 0.34 camp and settlement sieges: test commands (GameAuthority.Conquest.cs)
        if (HandleForestry(netId, p, command)) return; // 0.13 planting, work areas (GameAuthority.Forestry.cs)
        if (HandleHerds(netId, p, command)) return; // 0.14 animal husbandry (GameAuthority.Herds.cs)
        if (HandleTerrain(netId, p, command)) return; // 0.14 ramps (GameAuthority.Terrain.cs)
        if (HandleTransport(netId, command)) return; // carriers (GameAuthority.Transport.cs)
        if (HandleIntelligence(netId, p, command)) return; // 0.17 worker intelligence rules (GameAuthority.Intelligence.cs); before Combat (all-clear)
        if (HandleDodge49(netId, p, command)) return; // 0.49 dodge roll (GameAuthority.Dodge49.cs)
        if (HandleCombat(netId, p, command)) return; // 0.14 combat (GameAuthority.Combat.cs)
        if (HandleRuins(netId, p, command)) return; // destroyed buildings (GameAuthority.Ruins.cs)
        if (HandleDefense(netId, p, command)) return; // 0.14 defence (GameAuthority.Defense.cs)
        if (HandleMilitary(netId, p, command)) return; // 0.30 military: training, troop orders (GameAuthority.Military.cs)
        if (HandleWorkerFood(netId, p, command)) return; // 0.15 worker food slot (GameAuthority.WorkerFood.cs)
        if (HandleOccupants(netId, p, command)) return; // 0.36 items into a worker, "Rausholen" (GameAuthority.Occupants.cs)
        if (HandleUpgrades(netId, p, command)) return; // 0.15 building upgrades (GameAuthority.Upgrades.cs)
        if (HandleTowers(netId, p, command)) return; // 0.31 crew limit, "Hinauswerfen" (GameAuthority.Towers.cs)
        if (HandleCaves(netId, p, command)) return; // 0.16 caves (GameAuthority.Caves.cs)
        if (HandleRunes(netId, p, command)) return; // 0.16 runes (GameAuthority.Runes.cs)
        if (HandleGear(netId, p, command)) return; // 0.34 weapon and tool slots (GameAuthority.Gear.cs); before the equipment
        if (HandleHeroSkills(netId, p, command)) return; // 0.16 skills, equipment, abilities (GameAuthority.HeroSkills.cs)
        if (HandleWorldEvents(netId, p, command)) return; // 0.17 events and chains (GameAuthority.WorldEvents.cs)
        if (HandleScripts(command)) return; // 0.18 script mods: test commands (GameAuthority.Scripts.cs)
        if (HandleSeasons(netId, p, command)) return; // 0.19 seasons and weather: test commands (GameAuthority.Seasons.cs)
        if (HandleInterestDebug(netId, p, command)) return; // 0.20 interest management: test commands (GameAuthority.Interest.cs)
        if (HandleResearchPerks(netId, command)) return; // 0.34 research perks: test command (GameAuthority.ResearchPerks.cs)
        if (HandleStockHistory(netId, command)) return; // 0.36 store history (GameAuthority.StockHistory.cs)
        switch (command)
        {
            case DebugFoodCommand c: // 0.12 tests (GameAuthority.Food.cs)
                DebugFood(c);
                break;
            case DebugMineCommand c: // 0.13 tests (GameAuthority.Mine.cs)
                if (AllowDebugCommands) DebugMineAdvance(c.BuildingId, c.Advance);
                break;
            case StrikeNodeCommand c:
                Strike(netId, p, c.Node);
                break;
            case TakePileCommand c:
                TakePile(netId, p, c.PileId);
                break;
            case DropSlotCommand c:
                DropSlot(netId, p, c);
                break;
            case MoveSlotCommand c:
                p.Inventory.MoveOrMerge(c.From, c.To);
                SyncInventory(netId, p);
                break;
            case SplitSlotCommand c:
                p.Inventory.Split(c.Slot);
                SyncInventory(netId, p);
                break;
            case SortInventoryCommand:
                p.Inventory.Sort();
                SyncInventory(netId, p);
                break;
            default:
                if (!HandleCrafting(netId, p, command) && !HandleVitals(netId, p, command) && !HandleBuilding(netId, p, command))
                    if (!HandleStations(netId, p, command) && !HandleMachines(netId, p, command) && !HandlePower(netId, p, command))
                        if (!HandleVillage(netId, p, command)) // 0.11 village (GameAuthority.Village.cs)
                            if (!HandleTech(netId, command)) HandleUnits(netId, command); // 0.12 research (GameAuthority.Tech.cs)
                break;
        }
    }

    /// <summary>
    /// 0.37: length of one simulation tick. The owner of the world (Main: single player, host, dedicated server) calls
    /// <see cref="Tick"/> with exactly this step from an accumulator (at most a few ticks per frame), so the rules never
    /// see the frame rate and lag only slows the game down instead of changing its outcome. Same as the unit step.
    /// </summary>
    public const double TickSeconds = 1.0 / TickRate;
    /// <summary>0.37: simulation ticks per second (the unit simulation's fixed rate).</summary>
    public const int TickRate = 30;
    /// <summary>0.37: ticks run since this authority was made (monotonic; events carry it in GameEvent.Tick).</summary>
    public long SimTick { get; private set; }
    /// <summary>0.37: simulated seconds since this authority was made (sum of the ticks' steps).</summary>
    public double SimSeconds { get; private set; }

    /// <summary>
    /// Advances the time-driven rules (crafting progress, hunger and thirst) by <paramref name="dt"/>
    /// seconds. Called every frame by the owner of the world while the game runs (not while a
    /// single-player game is paused).
    /// </summary>
    public void Tick(double dt)
    {
        if (!(dt > 0) || !double.IsFinite(dt)) return;
        SimTick++; // 0.37: fixed-step simulation (Main calls Tick with TickSeconds); events of this tick carry it
        SimSeconds += dt;
        GameEvent.CurrentTick = SimTick;
        var prof = Profiler.BeginTick(); // 0.15 profiler: one lap per system (src/Game/Profiler.cs)
        TickCrafting(dt); prof.Lap("crafting");
        TickVitals(dt); prof.Lap("vitals");
        TickStations(dt); prof.Lap("stations");
        TickClock(dt); prof.Lap("clock");
        TickPower(dt); prof.Lap("power");
        TickMachines(dt); prof.Lap("machines");
        TickVillage(dt); prof.Lap("village"); // 0.11: training queues, population
        TickTech(dt); prof.Lap("tech"); // 0.12: research queues and age advances
        FlushDirtyBuildings(dt); prof.Lap("dirty_buildings");
        TickUnits(dt); prof.Lap("units"); // 0.11: worker units
        TickFood(dt); prof.Lap("food"); // 0.12: field growth, saplings, mill (GameAuthority.Food.cs)
        TickEconomy36(dt); prof.Lap("economy"); // 0.36: old store levels, lost upgrade materials (GameAuthority.Economy36.cs)
        TickWonders(dt); // 0.46 (GameAuthority.Wonder46.cs)
        TickForestry(dt); prof.Lap("forestry"); // 0.13: planted saplings grow, stumps vanish (GameAuthority.Forestry.cs)
        TickHerds(dt); prof.Lap("herds"); // 0.14: herds grow, wool and eggs (GameAuthority.Herds.cs)
        TickTerrain(dt); prof.Lap("terrain"); // 0.14: finished ramp sites change the ground (GameAuthority.Terrain.cs)
        TickCombat(dt); prof.Lap("combat"); // 0.14: enemy spawns, worker regeneration (GameAuthority.Combat.cs)
        TickDefense(dt); prof.Lap("defense"); // 0.14: towers shoot, garrisons (GameAuthority.Defense.cs)
        TickMilitary(dt); prof.Lap("military"); // 0.30: troop training, upkeep, ranks (GameAuthority.Military.cs)
        TickHeroPiles49(dt); // 0.49: where a defeated hero's goods lie (GameAuthority.HeroDeath49.cs)
        TickHeroDown(dt); prof.Lap("hero_down"); // 0.14: defeated heroes lie down, then stand again (GameAuthority.HeroDown.cs)
        TickPlayerHealth(dt); prof.Lap("player_health"); // 0.14: heroes' health to everybody (GameAuthority.PlayerHealth.cs)
        TickUpgrades(dt); prof.Lap("upgrades"); // 0.15: sawmill blade state (GameAuthority.Upgrades.cs)
        TickWeapons(dt); prof.Lap("weapons"); // 0.34: Waffenschmiede fire state (GameAuthority.Weapons.cs)
        TickCaves(dt); prof.Lap("caves"); // 0.16: cave instances wake and sleep, boss slams (GameAuthority.Caves.cs)
        TickHeroSkills(dt); prof.Lap("hero_skills"); // 0.16: hero progress, work auras (GameAuthority.HeroSkills.cs)
        TickFactions(dt); prof.Lap("factions");
        TickAiVillages47(dt); prof.Lap("ai_villages"); // 0.47: abandoned clans become AI villages (GameAuthority.AiVillage47.cs) // 0.17: NPC factions, S3 strategy tick, raids (GameAuthority.Factions.cs)
        TickConquest(dt); prof.Lap("conquest"); // 0.34: camps and settlements mend (GameAuthority.Conquest.cs)
        TickWorldEvents(dt); prof.Lap("world_events"); // 0.17: events, chains, questions, buffs (GameAuthority.WorldEvents.cs)
        TickTransport(dt); prof.Lap("transport"); // carriers, buildings that stand still (GameAuthority.Transport.cs)
        TickIntelligence(dt); prof.Lap("intelligence"); // 0.17: worker intelligence level and rules (GameAuthority.Intelligence.cs)
        TickStockHistory(dt); prof.Lap("stock_history"); // 0.36: store history samples (GameAuthority.StockHistory.cs)
        TickScripts(dt); prof.Lap("scripts"); // 0.18: script mods, queued hooks, on_tick, on_day_start (GameAuthority.Scripts.cs)
        TickSeasons(dt); prof.Lap("seasons"); // 0.19: crops by season, lightning (GameAuthority.Seasons.cs)
        TickPortals(dt); prof.Lap("portals"); // 0.37: units step through portals (GameAuthority.Portals.cs)
        TickWaypoints(dt); prof.Lap("waypoints"); // 0.32: built waypoints, per-player sending by sharing rule (GameAuthority.Waypoints.cs)
        TickClearMarks(dt); TickSiteClearing(dt); prof.Lap("clearmarks"); // 0.39: marked trees and rocks (GameAuthority.ClearMarks.cs)
        TickBoats(dt); prof.Lap("boats"); // 0.40: boats, routes over the water, boarding (GameAuthority.Boats.cs, .Ships.cs)
        TickPileMerging(dt); prof.Lap("piles"); // 0.40: piles close together become one (GameAuthority.Piles40.cs)
        TickFishing(dt); prof.Lap("fishing"); // 0.40: the fishers' boats (GameAuthority.Fishing.cs)
        TickDrones46(dt); prof.Lap("drones"); // 0.46: drones of the Drohnenhäfen (GameAuthority.Drones46.cs)
        TickDrill46(dt); // 0.46: running drills, refresh of the deposits (GameAuthority.Drill46.cs)
        TickCaveFinds49(dt); prof.Lap("cavefinds"); // 0.49: caves the clans found (GameAuthority.CaveFinds49.cs)
        TickOreMap45(dt); prof.Lap("oremap"); // 0.45: explored ore deposits per clan (GameAuthority.OreMap45.cs)
        TickInterest(dt); prof.Lap("interest"); // 0.20: interest areas of the guests follow their heroes (GameAuthority.Interest.cs)
        prof.End();
    }

    /// <summary>
    /// Everything a joining client needs to mirror the shared world state (copies, safe to serialise later).
    /// 0.20: with an interest <paramref name="area"/> (GameAuthority.Interest.cs) node states, piles and units only
    /// from those regions; buildings and all global data always whole.
    /// </summary>
    public WorldSnapshot Snapshot(HashSet<RegionKey> area = null)
    {
        using var prof = Profiler.Scope("snapshot"); // 0.15 profiler
        var snapshot = new WorldSnapshot { Now = Changes.Now, Tick = SimTick }; // 0.37: and the simulation tick
        AddAreaNodes(snapshot.Nodes, area); // 0.20: all, or the interest area (GameAuthority.Interest.cs)
        foreach (var pile in Piles.All)
            if (area == null || area.Contains(NetInterest.RegionOf(pile.X, pile.Z))) snapshot.Piles.Add(pile.Clone());
        foreach (var b in Buildings.All) snapshot.Buildings.Add(b.Clone());
        AddEntitiesAndMods(snapshot);
        snapshot.Clock = Clock.ToSync();
        snapshot.Ruins = Buildings?.Ruins.ToData();
        AddUnits(snapshot, area); // 0.11; 0.20: only the interest area
        snapshot.Interest = area?.OrderBy(r => r.Z).ThenBy(r => r.X).ToList(); // 0.20
        AddVillage(snapshot); // 0.11: stockpiles, needs setting
        snapshot.Tech = Tech?.ToData(); // 0.12: research state
        snapshot.Terrain = Terrain?.ToData(); // 0.14: ramps
        snapshot.Caves = CaveStates?.ToData(); // 0.16: caves
        AddHeroes(snapshot); // 0.16: rune slots (GameAuthority.Runes.cs)
        AddHeroProgress(snapshot); // 0.16: experience, skills, equipment (GameAuthority.HeroSkills.cs)
        snapshot.Factions = FactionStates?.ToData(); // 0.17: NPC factions (GameAuthority.Factions.cs)
        snapshot.Camps = FactionStates?.Camps.Select(c => c.Clone()).ToList(); // 0.34: bandit camps (GameAuthority.Conquest.cs)
        AddWorldEvents(snapshot); // 0.17: event log and buffs (GameAuthority.WorldEvents.cs)
        AddDiplomacy(snapshot); // 0.19: player factions (GameAuthority.Diplomacy.cs)
        return snapshot;
    }

    // ---------------------------------------------------------------- rules shared with the client

    /// <summary>Seconds of one work cycle (one strike) on a node with this tool.</summary>
    public static float StrikeCycle(ResourceDef def, ItemDef tool) =>
        Math.Max(0.2f, (def?.SecondsPerUnit ?? 1f) / Math.Max(0.1f, tool?.ToolPower ?? 1f));

    /// <summary>German name of a tool class ("Axt", "Spitzhacke").</summary>
    public static string ToolName(string toolClass) => toolClass switch
    {
        "axe" => "Axt",
        "pickaxe" => "Spitzhacke",
        _ => toolClass ?? "",
    };

    /// <summary>"Benötigt eine Axt".</summary>
    public static string NeedsToolText(string toolClass) => $"Benötigt eine {ToolName(toolClass)}";

    /// <summary>
    /// The drops of one strike: PerUnit for every unit taken plus OnDepleted when the node is used
    /// up, from the deterministic sequence of (seed, node, game time, units before the strike).
    /// </summary>
    public static List<ItemStack> StrikeDrops(int seed, ResourceId id, ResourceDef def, double now, double unitsBefore, int taken, bool depleted)
    {
        var drops = new List<ItemStack>();
        if (def == null || taken <= 0) return drops;
        int step = unchecked((int)Math.Floor(now * 8.0) * 64 + (int)unitsBefore);
        var rng = ResourceRules.RngFor(seed, id, step);
        for (int i = 0; i < taken; i++) ResourceRules.RollDrops(def.PerUnit, rng, drops);
        if (depleted) ResourceRules.RollDrops(def.OnDepleted, rng, drops);
        return drops;
    }

    // ---------------------------------------------------------------- strike

    void Strike(int netId, Player p, ResourceId id)
    {
        if (!Nodes.TryGet(id, out var node) || node.Def == null || Changes.IsDepleted(id))
        {
            Stop(netId, id, ""); // gone (e.g. felled by somebody else): stop quietly
            return;
        }
        if (p.Swimming)
        {
            Stop(netId, id, TextInWater);
            return;
        }
        double reach = PlayerRadius + node.ReachRadius + Balancing.Current.GatherReach + ReachSlack;
        if (Distance(p, node.X, node.Z) > reach)
        {
            Stop(netId, id, TextTooFar);
            return;
        }
        var tool = HeroGearTool(netId, p, node.Def.ToolClass); // 0.34: only the tool in the gear slot works (GameAuthority.Gear.cs)
        if (tool == null)
        {
            Stop(netId, id, NeedsToolText(node.Def.ToolClass));
            return;
        }
        double now = Changes.Now;
        if (now >= p.LastStrike && now - p.LastStrike < MinStrikeInterval * StrikeCycle(node.Def, tool) / HeroFactor(netId, HeroStats.GatherSpeed)) return; // 0.16: "Abbautempo"

        double before = Changes.UnitsLeft(id, node.MaxUnits, node.RegenPerHour);
        int taken = Changes.Harvest(id, node.MaxUnits, node.RegenPerHour, 1);
        if (taken <= 0)
        {
            Stop(netId, id, "");
            return;
        }
        p.LastStrike = now;
        bool depleted = Changes.IsDepleted(id);
        var drops = StrikeDrops(Changes.Seed, id, node.Def, now, before, taken, depleted);

        Changes.TryGet(id, out var state);
        var fx = !depleted ? NodeFx.Strike : id.Kind == ResourceKind.Tree ? NodeFx.Felled : NodeFx.Depleted;
        Sink?.Broadcast(new NodeChangedEvent(id, state, netId, fx, p.X, p.Z));
        if (depleted) Events?.Publish(new NodeDepleted(netId, id, node.Def.Id, id.Kind == ResourceKind.Tree));
        bool worn = WearHeroGear(netId, p, p.Inventory.GearSlotOf(node.Def.ToolClass)); // 0.13 wear; 0.34 the gear slot (GameAuthority.Gear.cs)
        if (!Give(netId, p, drops, id, node) && worn) SyncInventory(netId, p);
    }

    /// <summary>Puts drops into the inventory; what does not fit goes onto a pile between node and player. True when the inventory was synced.</summary>
    bool Give(int netId, Player p, List<ItemStack> drops, ResourceId id, NodeFacts node)
    {
        var gained = new List<ItemStack>();
        var overflow = new List<ItemStack>();
        foreach (var stack in drops)
        {
            int rest = p.Inventory.Add(stack.Item, stack.Count);
            int got = stack.Count - rest;
            if (got > 0) gained.Add(new ItemStack(stack.Item, got));
            if (rest > 0) overflow.Add(new ItemStack(stack.Item, rest));
        }
        if (gained.Count > 0)
        {
            SyncInventory(netId, p);
            foreach (var g in gained) Sink?.Send(netId, new ItemsGainedEvent(g.Item, g.Count, id));
            PublishGained(netId, gained, "gather");
        }
        if (overflow.Count == 0) return gained.Count > 0;

        double dx = p.X - node.X, dz = p.Z - node.Z;
        double d = Math.Max(1e-3, Math.Sqrt(dx * dx + dz * dz));
        double off = node.ReachRadius + 0.35;
        var pile = Piles.Drop(node.X + dx / d * off, node.Z + dz / d * off, overflow);
        if (pile != null) Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
        Sink?.Send(netId, new NoticeEvent(TextInventoryFullDropped, true));
        return gained.Count > 0;
    }

    void Stop(int netId, ResourceId id, string reason) => Sink?.Send(netId, new WorkStoppedEvent(id, reason ?? ""));

    // ---------------------------------------------------------------- piles

    void TakePile(int netId, Player p, long pileId)
    {
        var pile = Piles.Get(pileId);
        if (pile == null)
        {
            Sink?.Send(netId, new PileRemovedEvent(pileId)); // the sender's mirror is out of date
            return;
        }
        // Out of reach or swimming: ignored without a message (auto pickup simply tries again).
        if (p.Swimming || Distance(p, pile.X, pile.Z) > Balancing.Current.PickupRadius + PickupSlack) return;

        var moved = Piles.TakeInto(pile, p.Inventory);
        int total = 0;
        foreach (var m in moved) total += m.Count;
        if (total == 0)
        {
            Sink?.Send(netId, new NoticeEvent(TextInventoryFull, true));
            return;
        }
        if (Piles.Get(pileId) == null) Sink?.Broadcast(new PileRemovedEvent(pileId));
        else Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
        SyncInventory(netId, p);
        foreach (var m in moved)
        {
            if (!m.IsEmpty) Sink?.Send(netId, new ItemsGainedEvent(m.Item, m.Count, null));
        }
    }

    void DropSlot(int netId, Player p, DropSlotCommand c)
    {
        if (p.Inventory[c.Slot].IsEmpty) return;
        double x = c.X, z = c.Z;
        if (!double.IsFinite(x) || !double.IsFinite(z) || Distance(p, x, z) > MaxDropDistance)
        {
            x = p.X;
            z = p.Z;
        }
        var stack = p.Inventory.TakeSlot(c.Slot);
        var pile = Piles.Drop(x, z, new[] { stack });
        if (pile != null) Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), netId));
        SyncInventory(netId, p);
    }

    // ---------------------------------------------------------------- helpers

    void SyncInventory(int netId, Player p)
    {
        AutoEquipGear(netId, p); // 0.34: a new tool or weapon fills an empty gear slot (GameAuthority.Gear.cs)
        Sink?.Send(netId, new InventorySyncEvent(p.Inventory.ToData(), p.Inventory.GearToData()));
    }

    static double Distance(Player p, double x, double z)
    {
        double dx = p.X - x, dz = p.Z - z;
        return Math.Sqrt(dx * dx + dz * dz);
    }
}
