using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Shared contract of the multiplayer layer (roadmap stages 12–16, see docs/MULTIPLAYER.md);
// handcrafting (stage 18) and hunger/thirst (stage 19) added in protocol version 2; buildings,
// stations and storage (stages 20–22) in protocol version 3.
// Everything in src/Net/*.cs (not in subfolders) must stay free of Godot types: these files
// are also compiled into tools/CoreTests. Godot-dependent network code lives in src/Net/Transport/.
//
// Flow in one sentence: the game never changes shared state directly; it sends a GameCommand
// through IGameActions, the authority (GameAuthority, in-process for single player and host)
// applies the rules and answers with GameEvents, which every client mirrors.

/// <summary>Constants of the network protocol.</summary>
public static class NetConst
{
    public const int DefaultPort = 7777;
    /// <summary>Raised whenever a message changes incompatibly; client and server must match.</summary>
    public const int ProtocolVersion = 38; // 0.53: squads for caves
    public const int MaxPlayers = 8;
    /// <summary>Movement updates per second (client to server and server to clients).</summary>
    public const int StateRate = 20;
    /// <summary>Net id of the server peer; in single player and on a host this is also the local player.</summary>
    public const int HostNetId = 1;
    /// <summary>Number of distinct player colours (<see cref="PlayerInfo.ColorIndex"/> is 0..ColorCount-1).</summary>
    public const int ColorCount = 8;
}

/// <summary>
/// Tunic colour of a player by <see cref="PlayerInfo.ColorIndex"/> (sRGB 0..1), used for the
/// figure and for the colour swatch in the player list. Index 0 is the single-player red.
/// </summary>
public static class PlayerPalette
{
    static readonly (float R, float G, float B)[] Colors =
    {
        (0.68f, 0.20f, 0.15f), // red (single-player look)
        (0.18f, 0.38f, 0.70f), // blue
        (0.20f, 0.55f, 0.25f), // green
        (0.80f, 0.60f, 0.12f), // ochre
        (0.50f, 0.25f, 0.62f), // purple
        (0.12f, 0.58f, 0.60f), // teal
        (0.85f, 0.42f, 0.55f), // pink
        (0.35f, 0.35f, 0.38f), // slate
    };

    public static (float R, float G, float B) Rgb(int index) => Colors[((index % Colors.Length) + Colors.Length) % Colors.Length];
}

/// <summary>A connected player as everybody sees it.</summary>
/// <param name="NetId">Session id of the connection (1 = host's own player).</param>
/// <param name="PlayerId">Stable id from the player's settings (GUID text); names the player file on the server.</param>
/// <param name="Name">Display name (1–24 characters).</param>
/// <param name="ColorIndex">0..NetConst.ColorCount-1, unique among connected players where possible.</param>
/// <param name="Skin">Look of the figure (<see cref="HeroSkin"/> code, cleaned by the server); null = the usual gnome. Optional, so older versions simply show that one.</param>
public sealed record PlayerInfo(int NetId, string PlayerId, string Name, int ColorIndex, string Skin = null);

/// <summary>
/// Movement and animation state of a player character, sent about <see cref="NetConst.StateRate"/>
/// times a second. Positions are world coordinates.
/// </summary>
/// <param name="Facing">Rotation around the vertical axis in radians (0 = north, -Z).</param>
/// <param name="Speed">Speed over ground in m/s (drives the walk animation).</param>
/// <param name="Tool">Tool class shown in the hand ("axe", "pickaxe") or null.</param>
/// <param name="WorkPhase">0..1 swing phase while working, -1 when not working.</param>
/// <param name="Seq">Increasing sequence number of the sender (older updates are dropped).</param>
/// <param name="Level">Level the figure stands on (stage 11; Elevation carries the height).</param>
/// <param name="Airborne">Jumping or falling (0.10; drives the jump pose, Elevation carries the height).</param>
public readonly record struct MoveState(
    double X, double Z, float Elevation, float Facing, float Speed,
    bool Swimming, string Tool, float WorkPhase, uint Seq, int Level = 0, bool Airborne = false);

// ---------------------------------------------------------------- commands (client to authority)

/// <summary>A request of one player to change shared state. The authority validates every command.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$c")]
[JsonDerivedType(typeof(StrikeNodeCommand), "strike")]
[JsonDerivedType(typeof(TakePileCommand), "take")]
[JsonDerivedType(typeof(DropSlotCommand), "drop")]
[JsonDerivedType(typeof(MoveSlotCommand), "move")]
[JsonDerivedType(typeof(SplitSlotCommand), "split")]
[JsonDerivedType(typeof(SortInventoryCommand), "sort")]
[JsonDerivedType(typeof(CraftCommand), "craft")]
[JsonDerivedType(typeof(CancelCraftCommand), "craft-")]
[JsonDerivedType(typeof(ConsumeSlotCommand), "eat")]
[JsonDerivedType(typeof(DrinkCommand), "drink")]
[JsonDerivedType(typeof(PlaceBuildingCommand), "build")]
[JsonDerivedType(typeof(RemoveBuildingCommand), "unbuild")]
[JsonDerivedType(typeof(RemoveBuildingsCommand), "unbuildmany")] // 0.49
[JsonDerivedType(typeof(RuinCommand), "ruin-do")]
[JsonDerivedType(typeof(StorageTransferCommand), "store")]
[JsonDerivedType(typeof(StorageBulkCommand), "store-bulk")]
[JsonDerivedType(typeof(MachineTransferCommand), "machine")]
[JsonDerivedType(typeof(MachineRecipeCommand), "machine-recipe")]
[JsonDerivedType(typeof(StationCraftCommand), "st-craft")]
[JsonDerivedType(typeof(StationCancelCommand), "st-cancel")]
[JsonDerivedType(typeof(StationTakeCommand), "st-take")]
[JsonDerivedType(typeof(UnitOrderCommand), "unit-order")]
[JsonDerivedType(typeof(DebugSpawnWorkersCommand), "unit-spawn")]
[JsonDerivedType(typeof(VillageDepositCommand), "v-deposit")]
[JsonDerivedType(typeof(TrainUnitCommand), "v-train")]
[JsonDerivedType(typeof(HeroBuildCommand), "v-build")]
[JsonDerivedType(typeof(ResearchCommand), "research")]
[JsonDerivedType(typeof(CancelResearchCommand), "research-")]
[JsonDerivedType(typeof(DebugGrantCommand), "debug-grant")]
[JsonDerivedType(typeof(JobPriorityCommand), "job-prio")]
[JsonDerivedType(typeof(DebugFoodCommand), "food-debug")]
[JsonDerivedType(typeof(DebugWearCommand), "debug-wear")]
[JsonDerivedType(typeof(WorkerFoodCommand), "worker-food")]
[JsonDerivedType(typeof(DebugHungerCommand), "debug-hunger")]
[JsonDerivedType(typeof(DebugMineCommand), "mine-debug")]
[JsonDerivedType(typeof(VillageWithdrawCommand), "v-withdraw")]
[JsonDerivedType(typeof(TownDrinkCommand), "v-drink")]
[JsonDerivedType(typeof(DebugVitalsCommand), "vitals-debug")]
[JsonDerivedType(typeof(PlantSaplingCommand), "plant")]
[JsonDerivedType(typeof(SetWorkAreaCommand), "work-area")]
[JsonDerivedType(typeof(SetWorkRadiusCommand), "work-radius")] // 0.38 work area radius (GameAuthority.Forestry.cs)
[JsonDerivedType(typeof(DebugForestCommand), "forest-debug")]
[JsonDerivedType(typeof(PullSaplingCommand), "sapling-pull")] // 0.34 pulling saplings (GameAuthority.Forestry.cs)
[JsonDerivedType(typeof(HeroWorkCommand), "hero-work")]
[JsonDerivedType(typeof(HerdCommand), "herd")]
[JsonDerivedType(typeof(DebugHerdCommand), "herd-debug")]
[JsonDerivedType(typeof(PlaceRampCommand), "ramp")]
[JsonDerivedType(typeof(LevelGroundCommand), "level-ground")] // 0.37 "Planieren" (GameAuthority.Terrain.cs)
[JsonDerivedType(typeof(HitEnemyCommand), "hit")] // 0.14 combat
[JsonDerivedType(typeof(AlarmCommand), "alarm")]
[JsonDerivedType(typeof(DebugSpawnEnemyCommand), "enemy-debug")]
[JsonDerivedType(typeof(PlaceWallCommand), "wall")] // 0.14 defence
[JsonDerivedType(typeof(DebugDamageBuildingCommand), "bld-damage")]
[JsonDerivedType(typeof(DebugRaidCommand), "raid-debug")]
[JsonDerivedType(typeof(DebugHeroItemsCommand), "hero-items-debug")] // 0.15 research costs
[JsonDerivedType(typeof(UpgradeBuildingCommand), "upgrade")] // 0.15 building upgrades
[JsonDerivedType(typeof(DebugUpgradeCommand), "upgrade-debug")]
[JsonDerivedType(typeof(CollectiveUpgradeCommand), "upgrade-many")] // 0.40 town centre tab "Ausbauten"
[JsonDerivedType(typeof(BuildingSettingsCommand), "bld-settings")] // 0.36 priority, switched-off products (GameAuthority.Economy36.cs)
[JsonDerivedType(typeof(SetCrewCommand), "crew")] // 0.31 watchtower window: crew limit, "Hinauswerfen"
[JsonDerivedType(typeof(SetGeneratorCommand), "generator")] // 0.32 generator window: "Aktiviert" / "Deaktiviert"
[JsonDerivedType(typeof(CaveCommand), "cave")] // 0.16 caves
[JsonDerivedType(typeof(DebugCaveCommand), "cave-debug")]
[JsonDerivedType(typeof(CaveRaidCommand), "cave-raid")] // 0.53 soldiers clear caves (GameAuthority.CaveRaids53.cs)
[JsonDerivedType(typeof(SocketRuneCommand), "rune")] // 0.16 runes
[JsonDerivedType(typeof(UnsocketRuneCommand), "rune-")]
[JsonDerivedType(typeof(DebugRuneCommand), "rune-debug")]
[JsonDerivedType(typeof(LearnSkillCommand), "skill")] // 0.16 hero progression
[JsonDerivedType(typeof(ResetSkillsCommand), "skill-reset")]
[JsonDerivedType(typeof(EquipCommand), "equip")]
[JsonDerivedType(typeof(UnequipCommand), "equip-")]
[JsonDerivedType(typeof(UseAbilityCommand), "ability")]
[JsonDerivedType(typeof(HeroDodgeCommand), "dodge")] // 0.49
[JsonDerivedType(typeof(HeroOrderCommand), "hero-order")] // 0.45
[JsonDerivedType(typeof(DebugHeroXpCommand), "xp-debug")]
[JsonDerivedType(typeof(FactionCommand), "faction")] // 0.17 NPC factions
[JsonDerivedType(typeof(DebugFactionCommand), "faction-debug")]
[JsonDerivedType(typeof(EventChoiceCommand), "event-choice")] // 0.17 events
[JsonDerivedType(typeof(DebugEventCommand), "event-debug")]
[JsonDerivedType(typeof(NightRestCommand), "night-rest")] // 0.51
[JsonDerivedType(typeof(SetWorkerRulesCommand), "worker-rules")] // 0.17 worker intelligence
[JsonDerivedType(typeof(DebugScriptCommand), "script-debug")] // 0.18 script mods
[JsonDerivedType(typeof(ChatCommand), "chat")] // 0.19 chat and admin commands (ChatDesk.cs)
[JsonDerivedType(typeof(ChatClickCommand), "chat-click")] // 0.31 rich chat: click on a "run as server" part
[JsonDerivedType(typeof(DebugSeasonCommand), "season-debug")] // 0.19 seasons and weather level 2
[JsonDerivedType(typeof(DiplomacyCommand), "diplomacy")] // 0.19 player factions and diplomacy
[JsonDerivedType(typeof(TradeCommand), "team-trade")]
[JsonDerivedType(typeof(HitBuildingCommand), "hit-building")]
[JsonDerivedType(typeof(DebugInterestCommand), "interest-debug")] // 0.20 interest management (tests)
[JsonDerivedType(typeof(TransportCommand), "transport")] // carriers
[JsonDerivedType(typeof(WorkerMindCommand), "worker-mind")] // 0.30 worker intelligence levels 0-2
[JsonDerivedType(typeof(TrainTroopsCommand), "troop-train")] // 0.30 military (GameAuthority.Military.cs)
[JsonDerivedType(typeof(TroopCommand), "troop")]
[JsonDerivedType(typeof(DebugTroopsCommand), "troop-debug")]
[JsonDerivedType(typeof(WaypointCommand), "waypoint")] // 0.32 map waypoints (GameAuthority.Waypoints.cs)
[JsonDerivedType(typeof(DebugTechCommand), "tech-debug")] // 0.34 research perks (tests; GameAuthority.ResearchPerks.cs)
[JsonDerivedType(typeof(StockHistoryCommand), "stock-history")] // 0.36 store history (GameAuthority.StockHistory.cs)
[JsonDerivedType(typeof(DebugConquestCommand), "conquest-debug")] // 0.34 camp and settlement sieges (GameAuthority.Conquest.cs)
[JsonDerivedType(typeof(UnequipGearCommand), "gear-")] // 0.34 hero weapon and tool slots (GameAuthority.Gear.cs)
[JsonDerivedType(typeof(DebugGearCommand), "gear-debug")]
[JsonDerivedType(typeof(WorkerGiveCommand), "worker-give")] // 0.36 items into a worker's slots (GameAuthority.Occupants.cs)
[JsonDerivedType(typeof(KickOutCommand), "kick-out")] // 0.36 "Rausholen": a worker out of a building (GameAuthority.Occupants.cs)
[JsonDerivedType(typeof(DebugOccupantCommand), "occupant-debug")] // 0.36 tests: a worker asleep inside a building
[JsonDerivedType(typeof(PortalCommand), "portal")] // 0.37 portals: travel, bind the Heimportal (PortalNetwork.cs)
[JsonDerivedType(typeof(CameraFocusCommand), "camera")] // 0.37 camera point: near simulation and unit interest around the camera (GameAuthority.CameraFocus.cs)
[JsonDerivedType(typeof(MarkNodesCommand), "marks")] // 0.39 clearing marks of the demolish tool (GameAuthority.ClearMarks.cs)
[JsonDerivedType(typeof(ShipTradeCommand), "ship-trade")] // 0.52 trading ships (GameAuthority.ShipTrade.cs)
[JsonDerivedType(typeof(BoatCommand), "boat")] // 0.40 ships: sail, steer, board, get off, build (GameAuthority.Ships.cs)
[JsonDerivedType(typeof(PingCommand), "ping")] // 0.42 signals to the own clan (GameAuthority.Pings.cs)
public abstract record GameCommand;
/// <summary>
/// 0.37: where the player's camera looks (ground point of the rig focus, free camera included; GameAuthority.CameraFocus.cs).
/// Far = zoomed out beyond CameraFocusRules.MaxZoomDistance (no camera point). Sent at most twice a second when it moved.
/// </summary>
public sealed record CameraFocusCommand(double X, double Z, bool Far = false) : GameCommand;

/// <summary>One tool swing hit the node (sent at the strike moment of the animation).</summary>
public sealed record StrikeNodeCommand(ResourceId Node) : GameCommand;
/// <summary>Move what fits from a pile into the player's inventory (pile must be within pickup reach).</summary>
public sealed record TakePileCommand(long PileId) : GameCommand;
/// <summary>Drop a whole inventory slot as a pile at (X, Z) (near the player).</summary>
public sealed record DropSlotCommand(int Slot, double X, double Z) : GameCommand;
/// <summary>Inventory drag and drop: move, merge or swap (Inventory.MoveOrMerge).</summary>
public sealed record MoveSlotCommand(int From, int To) : GameCommand;
/// <summary>Split a stack in half (Inventory.Split).</summary>
public sealed record SplitSlotCommand(int Slot) : GameCommand;
/// <summary>Sort the inventory (Inventory.Sort).</summary>
public sealed record SortInventoryCommand() : GameCommand;
/// <summary>
/// Queue <paramref name="Count"/> units of a recipe (stage 18). The authority checks the recipe and
/// the queue limits; the ingredients are taken from the inventory when each unit is finished.
/// </summary>
public sealed record CraftCommand(string RecipeId, int Count) : GameCommand;
/// <summary>Cancel job <paramref name="Index"/> of the own crafting queue (0 = the running one); -1 = all.</summary>
public sealed record CancelCraftCommand(int Index) : GameCommand;
/// <summary>Eat or drink one item of an inventory slot (an item with a food or water value; stage 19).</summary>
public sealed record ConsumeSlotCommand(int Slot) : GameCommand;
/// <summary>Drink from the water at (X, Z): must be water and within reach of the player (stage 19).</summary>
public sealed record DrinkCommand(double X, double Z) : GameCommand;
/// <summary>
/// Place a building (stage 20): footprint origin cell (X, Z) and quarter turns (see Building). The
/// authority checks reach, ground, overlaps and the cost, takes the cost from the inventory and
/// broadcasts BuildingUpsertEvent.
/// </summary>
public sealed record PlaceBuildingCommand(string Def, int X, int Z, int Rotation, int Level = 0) : GameCommand;
/// <summary>
/// Tear a building down (refund into the inventory, rest and storage content as a pile). 0.34: a finished building is torn
/// down over time (Building.Demolish, DemolishRules): the command starts it, Cancel = true stops it; Timed = null uses the
/// authority's default (GameAuthority.TimedDemolish: on in the game, off for the scripted cleanups of test runs).
/// </summary>
/// <summary>Rebuilds a ruin at half the price (Rebuild) or clears it away; Id 0 = every ruin of the own team (GameAuthority.Ruins.cs).</summary>
public sealed record RuinCommand(long Id, bool Rebuild) : GameCommand;
public sealed record RemoveBuildingCommand(long Id, bool Cancel = false, bool? Timed = null) : GameCommand;

/// <summary>
/// 0.49: tears many buildings down at once (a wall, a path; at most DemolishManyRules.Max), each by the rules of
/// <see cref="RemoveBuildingCommand"/>. <paramref name="Undo"/>: only takes back sites nobody has worked on yet.
/// <paramref name="Cancel"/>: stops their running tear-downs.
/// </summary>
public sealed record RemoveBuildingsCommand(List<long> Ids, bool Undo = false, bool? Timed = null, bool Cancel = false) : GameCommand;
/// <summary>
/// Move items between the own inventory and a storage building in reach (stage 22). IntoStorage:
/// from inventory slot FromSlot to storage slot ToSlot (-1 = anywhere it fits); otherwise from storage
/// slot FromSlot to inventory slot ToSlot (-1 = anywhere). Count 0 = the whole stack.
/// </summary>
public sealed record StorageTransferCommand(long BuildingId, bool IntoStorage, int FromSlot, int ToSlot, int Count) : GameCommand;
/// <summary>0.49: what a <see cref="StorageBulkCommand"/> does.</summary>
public enum StorageBulk { TakeAll = 0, PutSame = 1, PutAll = 2, Sort = 3 }
/// <summary>
/// 0.49: a whole storage building in reach at once: take everything, put in what lies there already, put in everything
/// (KeepOwn: provisions, weapons and the best tools stay with the hero, HeroKeepRules) or sort it (GameAuthority.Storage49.cs).
/// </summary>
public sealed record StorageBulkCommand(long BuildingId, StorageBulk Action, bool KeepOwn = true) : GameCommand;
/// <summary>
/// Move items between the own inventory and a machine in reach (stage 23). Group: MachineSlots
/// (0 input, 1 fuel, 2 output). IntoMachine: inventory slot FromSlot to group slot ToSlot (-1 = anywhere;
/// never into Output); otherwise group slot FromSlot to inventory slot ToSlot. Count 0 = the whole stack.
/// </summary>
public sealed record MachineTransferCommand(long BuildingId, int Group, bool IntoMachine, int FromSlot, int ToSlot, int Count) : GameCommand;
/// <summary>Choose the recipe of a machine in reach (null/empty = automatic).</summary>
public sealed record MachineRecipeCommand(long BuildingId, string RecipeId) : GameCommand;
/// <summary>
/// Order <paramref name="Count"/> units of a recipe at a crafting station in reach (workbench, campfire;
/// GameAuthority.StationCrafting.cs). The ingredients of all units move from the inventory into the
/// station at once (fewer units if the inventory holds less); the station works by itself.
/// </summary>
public sealed record StationCraftCommand(long BuildingId, string RecipeId, int Count) : GameCommand;
/// <summary>Cancel order <paramref name="Index"/> of a station in reach (0 = the running one), -1 = all; the held ingredients go to the canceller.</summary>
public sealed record StationCancelCommand(long BuildingId, int Index) : GameCommand;
/// <summary>Take from output slot FromSlot of a station in reach into inventory slot ToSlot (-1 = anywhere); Count 0 = the whole stack.</summary>
public sealed record StationTakeCommand(long BuildingId, int FromSlot, int ToSlot, int Count) : GameCommand;
/// <summary>
/// Order for own worker units (0.11, GameAuthority.Units.cs): Move to (X, Z), Gather the Node, Build
/// the construction site / Haul the pile with id Target, Idle = stop. Units of other teams are ignored.
/// 0.49: Queue = behind the current order (Shift), Hold (with Idle) = "Stopp": workers wait a minute for the player.
/// </summary>
public sealed record UnitOrderCommand(List<long> Units, UnitOrder Order, double X, double Z, ResourceId? Node = null, long Target = 0, bool Queue = false, bool Hold = false) : GameCommand;
/// <summary>Test and debug only (accepted when GameAuthority.AllowDebugCommands): spawns workers of the sender's team near (X, Z).</summary>
public sealed record DebugSpawnWorkersCommand(int Count, double X, double Z) : GameCommand;
/// <summary>
/// Test and debug only (0.12, GameAuthority.Food.cs, accepted when AllowDebugCommands): employs a test
/// worker at a food building (stand-in for the job system) and moves its growth timers Advance seconds ahead.
/// </summary>
public sealed record DebugFoodCommand(long BuildingId, double Advance) : GameCommand;
/// <summary>Test and debug only (0.13, GameAuthority.Mine.cs, accepted when AllowDebugCommands): the workers inside a mine mine Advance seconds ahead.</summary>
public sealed record DebugMineCommand(long BuildingId, double Advance) : GameCommand;
/// Village (0.11, GameAuthority.Village.cs): put inventory items into the team's stockpile at a drop-off
/// building in reach (town centre, storehouse). Item null/empty = every resource and food item ("Alles einlagern").
/// 0.32: Slot &gt;= 0 = only this inventory slot (Shift+click: the whole stack, Count 0; Ctrl+click: Count 1).
/// </summary>
public sealed record VillageDepositCommand(long BuildingId, string Item = null, int Slot = -1, int Count = 0, bool KeepOwn = false) : GameCommand; // 0.49 KeepOwn: with everything (no Item, no Slot) provisions and weapons stay with the hero (HeroKeepRules)
/// <summary>Village (0.11): queue Count units at a training building in reach (cost from the stockpile); Count &lt; 0 cancels that many (refund).</summary>
public sealed record TrainUnitCommand(long BuildingId, int Count) : GameCommand;
/// <summary>Village (0.11): the hero works one cycle (VillageRules.HeroWorkPerCycle) on a construction site in reach.</summary>
public sealed record HeroBuildCommand(long BuildingId) : GameCommand;
/// <summary>
/// Research (0.12, GameAuthority.Tech.cs): queue a tech or the advance into an age (Id = tech or age id)
/// in a building of the sender's team (BuildingId 0 = the least busy finished building of the right type).
/// The cost is taken from the team's stockpile at once.
/// </summary>
public sealed record ResearchCommand(string Id, long BuildingId = 0) : GameCommand;
/// <summary>Research (0.12): remove a queued tech or age advance of the sender's team; its cost goes back to the stockpile.</summary>
public sealed record CancelResearchCommand(string Id) : GameCommand;
/// <summary>Test and debug only (accepted when GameAuthority.AllowDebugCommands): puts Count of a stockpile key into the sender's team stockpile (0.18: Count &lt; 0 takes up to -Count of a real item out).</summary>
public sealed record DebugGrantCommand(string Item, int Count) : GameCommand;
/// <summary>Job board (0.12, GameAuthority.Jobs.cs): priority 0..3 (Aus..Hoch) of a job category (JobRules.Keys) for the sender's team.</summary>
public sealed record JobPriorityCommand(string Category, int Priority) : GameCommand;
/// <summary>
/// Test and debug only (0.13, GameAuthority.Tools.cs, accepted when AllowDebugCommands): UnitId &gt; 0 puts
/// Item (null = nothing) with Wear into tool slot Slot of an own worker; UnitId 0 sets the wear of the
/// sender's best tool of Item's class (a new Item is added first if the hero has none).
/// </summary>
public sealed record DebugWearCommand(long UnitId, int Slot, string Item, int Wear) : GameCommand;
/// <summary>
/// 0.15 worker food (GameAuthority.WorkerFood.cs): Count &gt; 0 puts that many of Item from the hero's inventory into
/// the worker's food slot, Count &lt; 0 takes that many out of the slot into the inventory (own worker in reach).
/// </summary>
public sealed record WorkerFoodCommand(long UnitId, string Item, int Count) : GameCommand;
/// <summary>Test and debug only (0.15, accepted when AllowDebugCommands): sets the hunger of a worker (UnitId 0 = every worker of the team).</summary>
public sealed record DebugHungerCommand(long UnitId, float Hunger) : GameCommand;
/// <summary>
/// Village (0.13, GameAuthority.TownCentre.cs): take Count of a real item (not Nahrung) out of the team's stockpile
/// into the own inventory at a drop-off building in reach (town centre, storehouse); as much as fits.
/// </summary>
public sealed record VillageWithdrawCommand(long BuildingId, string Item, int Count) : GameCommand;
/// <summary>
/// Village (0.13): start drinking at a finished town centre in reach (water rises over a few seconds,
/// VillageRules.DrinkPerSecond, paid from the team's water stock VillageRules.Water); Stop = stop drinking.
/// Refused while hunger and thirst are off or the water stock is empty.
/// </summary>
public sealed record TownDrinkCommand(long BuildingId, bool Stop = false) : GameCommand;
/// <summary>Test and debug only (0.13, accepted when GameAuthority.AllowDebugCommands): sets the sender's food and water; 0.40: and health (above 0).</summary>
public sealed record DebugVitalsCommand(float Food, float Water, float Health = 0) : GameCommand;
/// <summary>Forestry (0.13, GameAuthority.Forestry.cs): plant the sapling of inventory slot Slot at (X, Z) or the nearest free spot (NaN = where the player stands).</summary>
public sealed record PlantSaplingCommand(int Slot, double X, double Z) : GameCommand;
/// <summary>Forestry (0.13): move the work area of an own forester, hunter or gatherer to centre (X, Z) (clamped to its radius around the house); Reset = back to the house.</summary>
public sealed record SetWorkAreaCommand(long BuildingId, double X, double Z, bool Reset = false) : GameCommand;
/// <summary>0.38: the radius (m) of the work area of an own forester, hunter, gatherer or Holzfällerhütte (whole metres, ForestryRules.MinAreaRadius to the level's maximum).</summary>
public sealed record SetWorkRadiusCommand(long BuildingId, double Radius) : GameCommand;
/// <summary>Test and debug only (0.13, accepted when AllowDebugCommands): saplings and stumps age Advance seconds; GiveCount saplings GiveItem go into the sender's inventory.</summary>
public sealed record DebugForestCommand(double Advance, string GiveItem = null, int GiveCount = 0, bool Sprout = false) : GameCommand; // 0.34 Sprout: saplings lying on the ground near the sender take root now (tests)
/// <summary>0.34: the hero pulls the growing sapling of tree cell Node out of the ground (in reach; a forester's sapling of another clan needs "Benutzen") and gets it as an item.</summary>
public sealed record PullSaplingCommand(ResourceId Node) : GameCommand;
/// <summary>
/// 0.13: the hero works at a finished production building in reach (HeroWorkRules.CanWork: field, mill, fisher,
/// hunter, gatherer, well) like one more worker while he stays next to it; Stop = stop working (GameAuthority.HeroWork.cs).
/// </summary>
public sealed record HeroWorkCommand(long BuildingId, bool Stop = false) : GameCommand;
/// <summary>
/// 0.14 animal husbandry (GameAuthority.Herds.cs): at an own pasture or chicken coop, Slaughter (not null) switches
/// "Überschuss schlachten"; Buy = one more animal for HerdKind.BuyCost Nahrung from the team's stockpile (up to the capacity).
/// </summary>
public sealed record HerdCommand(long BuildingId, bool? Slaughter = null, bool Buy = false) : GameCommand;
/// <summary>Test and debug only (0.14, accepted when AllowDebugCommands): SetCount ≥ 0 sets the herd size, Advance runs the herd that many seconds as tended.</summary>
public sealed record DebugHerdCommand(long BuildingId, double Advance, int SetCount = -1) : GameCommand;
/// 0.14: dig a ramp between two points (either order; the lower one becomes the bottom). Becomes a construction
/// site; when it is finished the ground in the corridor follows the ramp (GameAuthority.Terrain.cs).
/// </summary>
public sealed record PlaceRampCommand(double X0, double Z0, double X1, double Z1, string Def = null) : GameCommand; // 0.37: Def = the ramp type (null = earth ramp, "building.stone_ramp")

/// <summary>
/// 0.37 "Planieren": the cell rectangle spanned by two points becomes one height (Mode: LevelToolRules.Mode 0 flatten,
/// 1 raise, 2 lower) once its construction site is worked off (GameAuthority.Terrain.cs).
/// </summary>
public sealed record LevelGroundCommand(double X0, double Z0, double X1, double Z1, int Mode) : GameCommand;

/// <summary>0.14: one swing of the hero hit the enemy unit (sent at the strike of the swing; the authority checks reach and rate).</summary>
public sealed record HitEnemyCommand(long UnitId) : GameCommand;

/// <summary>0.14: town centre "Alarm" (On) sends every worker of the team to the town centre; "Entwarnung" (off) sends them back to work.</summary>
public sealed record AlarmCommand(bool On) : GameCommand;

/// <summary>0.14 tests: spawns enemies of a kind ("wolf", "bandit") at a position (only with AllowDebugCommands);
/// Count 0 removes the enemies of that kind within DebugClearRadius of the position instead, a negative Count those within -Count metres.</summary>
public sealed record DebugSpawnEnemyCommand(string Kind, double X, double Z, int Count) : GameCommand;

/// <summary>0.14: a wall line (palisade) dragged from cell (X0, Z0) to (X1, Z1): one segment per cell, each paid and placed on its own (GameAuthority.Defense.cs).</summary>
/// <remarks>0.38: Width (paths only, 1–4 cells; PathLines.Cells): optional, so 0.37 clients and servers still talk (missing = 1).</remarks>
public sealed record PlaceWallCommand(string Def, int X0, int Z0, int X1, int Z1, int Width = 1) : GameCommand;

/// <summary>0.14 tests: takes Amount hit points from a building (negative = repairs for free; only with AllowDebugCommands).</summary>
public sealed record DebugDamageBuildingCommand(long BuildingId, float Amount) : GameCommand;

/// <summary>0.14 tests: Count bandits at (X, Z) that raid the nearest town centre right away (only with AllowDebugCommands).</summary>
public sealed record DebugRaidCommand(double X, double Z, int Count) : GameCommand;
/// <summary>Test and debug only (0.15, accepted when AllowDebugCommands): Count &gt; 0 puts that many Item into the sender's inventory, Count &lt; 0 removes them.</summary>
public sealed record DebugHeroItemsCommand(string Item, int Count) : GameCommand;
/// <summary>
/// 0.15 building upgrades (GameAuthority.Upgrades.cs): start the upgrade of an own finished work building to the
/// next level (raw wood and stone from the team's stockpile; workers or the hero then build it), or Cancel a running one (refund).
/// 0.36: the materials are reserved (taken from the free stock) and carried to the building; Kind = StoreRules.KindCapacity /
/// KindSpeed upgrades a store's "Lagerplatz" / "Lade-/Entladezeit" instead of its level (null = level); 0.40: FocusRules.Kind a mine's "Fokus".
/// </summary>
public sealed record UpgradeBuildingCommand(long BuildingId, bool Cancel = false, string Kind = null) : GameCommand;
/// <summary>
/// 0.36 (GameAuthority.Economy36.cs): settings of an own building: Priority (0 niedrig, 1 normal, 2 hoch; null = unchanged)
/// and switching one product/input off or on (Toggle = item id from BuildingToggleRules.Toggles, Off = switched off).
/// </summary>
public sealed record BuildingSettingsCommand(long BuildingId, int? Priority = null, string Toggle = null, bool Off = false,
    string Fuel = null, int FuelMove = 0, int? WoodReserve = null, string Product = null /* 0.46: what a Fabrik makes (GameAuthority.Factory46.cs) */) : GameCommand; // 0.39: fuel order and wood reserve (GameAuthority.Smelting.cs)
/// <summary>
/// 0.40 (GameAuthority.CollectiveUpgrades.cs, research "Bauplanung"): upgrades many buildings of the sender's team, paid at
/// once out of the stockpile or refused as a whole; they are built one after the other. CancelQueued = the ones that still
/// wait are cancelled instead (refund).
/// </summary>
public sealed record CollectiveUpgradeCommand(List<UpgradeOrder> Orders, bool CancelQueued = false) : GameCommand;
/// <summary>0.31 (GameAuthority.Towers.cs): crew limit of an own work building or watchtower (places the job board fills, clamped to its places); Release = a worker employed there that leaves at once (0 = none; extras beyond the limit leave too).</summary>
public sealed record SetCrewCommand(long BuildingId, int Crew, long Release = 0) : GameCommand;
/// <summary>0.32 (GameAuthority.Power.cs): switches a fuel generator of the sender's team on or off (off keeps its fuel, burns nothing, delivers nothing).</summary>
public sealed record SetGeneratorCommand(long BuildingId, bool On) : GameCommand;
/// <summary>0.15 tests: adds Work seconds to a running upgrade (needs AllowDebugCommands).</summary>
public sealed record DebugUpgradeCommand(long BuildingId, double Work) : GameCommand;
/// <summary>0.16: enter a cave at its entrance, leave it at the exit, or open the chest in the boss room (GameAuthority.Caves.cs).</summary>
public sealed record CaveCommand(int Cave, CaveAction Action) : GameCommand;
/// <summary>0.16 tests (needs AllowDebugCommands): Op "kill" (all monsters but the boss die), "boss-low" (boss at 5 % health),
/// "reset" (untouched cave), "respawn-due" (cleared long ago), "teleport" (sender to the entrance outside); 0.40: "slam",
/// "sweep" (the boss starts this special attack at once when a hero is near).</summary>
public sealed record DebugCaveCommand(int Cave, string Op) : GameCommand;
/// <summary>0.53 a squad of soldiers for a cave: "odds" (answer: CaveRaidOddsEvent), "start", and "open" for the hero at a chest they brought out.</summary>
public sealed record CaveRaidCommand(string Op, int Cave = -1, List<long> Units = null, int Chest = 0) : GameCommand;
/// <summary>
/// 0.16 runes (GameAuthority.Runes.cs): put one rune from inventory slot InventorySlot into rune slot RuneSlot
/// (-1 = the first free one); a rune already there goes back into the inventory. The authority checks the item.
/// </summary>
public sealed record SocketRuneCommand(int InventorySlot, int RuneSlot = -1) : GameCommand;
/// <summary>0.16: take the rune out of rune slot RuneSlot back into the inventory.</summary>
public sealed record UnsocketRuneCommand(int RuneSlot) : GameCommand;
/// <summary>0.16 tests: gives the sender a rune (Item null = a loot roll of Tier); needs AllowDebugCommands.</summary>
public sealed record DebugRuneCommand(string Item, int Tier = 1) : GameCommand;
/// <summary>0.16 skill trees (GameAuthority.HeroSkills.cs): learn a node; the authority checks points, level and requirements.</summary>
public sealed record LearnSkillCommand(string Node) : GameCommand;
/// <summary>0.16: forget every learned node (costs SkillData.ResetCost from the team's stockpile).</summary>
public sealed record ResetSkillsCommand : GameCommand;
/// <summary>0.16 equipment: wear the item of inventory slot InventorySlot (its slot comes from data/equipment.json; a worn item goes back).</summary>
public sealed record EquipCommand(int InventorySlot) : GameCommand;
/// <summary>0.16: take the item of equipment slot Slot off, back into the inventory.</summary>
public sealed record UnequipCommand(int Slot) : GameCommand;
/// <summary>0.16 abilities: use an unlocked ability (Kampfschrei, Wirbelschlag); the authority checks the cooldown.</summary>
public sealed record UseAbilityCommand(string Ability) : GameCommand;
/// <summary>0.49: roll aside in the direction (Dx, Dz); the authority checks the pause between two rolls (GameAuthority.Dodge49.cs).</summary>
public sealed record HeroDodgeCommand(double Dx, double Dz) : GameCommand;
/// <summary>0.45: the hero calls an order ("rally", "charge", "hold") to the soldiers of his clan near him.</summary>
public sealed record HeroOrderCommand(string Order) : GameCommand;
/// <summary>0.16 tests: gives the sender experience (negative: back to 0 and no skills); needs AllowDebugCommands.</summary>
public sealed record DebugHeroXpCommand(int Amount) : GameCommand;
/// <summary>0.17 events: answer the team's open question (event log entry, answer index); the first answer counts (GameAuthority.WorldEvents.cs).</summary>
public sealed record EventChoiceCommand(long Entry, int Option) : GameCommand;
/// <summary>0.17 tests: "fire" the event Id now (follow-ups included), "due" (scheduled follow-ups are due now), "reset" the event state, "random-on"/"random-off" (needs debug commands).</summary>
public sealed record DebugEventCommand(string Id, string Op = "fire") : GameCommand;
/// <summary>0.17: replaces the if-then rules of the own team (GameAuthority.Intelligence.cs; adding rules needs intelligence level 3).</summary>
public sealed record SetWorkerRulesCommand(List<WorkerRule> Rules) : GameCommand;
/// <summary>0.51: switches the evening rest ("Feierabend") of the sender's clan on or off (ClanRight.Manage); answered with WorkerRulesEvent to everybody.</summary>
public sealed record NightRestCommand(bool On) : GameCommand;
/// <summary>0.30: holds own workers at a level (Cap 0..2) or lets them act on the team's level (Cap -1); Unit.Mind (GameAuthority.WorkerMind.cs).</summary>
public sealed record WorkerMindCommand(List<long> Units, int Cap) : GameCommand;
/// <summary>
/// Carriers (GameAuthority.Transport.cs). Op Send: Units (none = the nearest free worker) carry for the building Target;
/// Role: Units become carriers (Value 1) or do other work again (0); Count: the village keeps Value carriers (-1 = decides itself).
/// </summary>
public sealed record TransportCommand(string Op, long Target = 0, List<long> Units = null, int Value = 0) : GameCommand
{
    public const string Send = "send", Role = "role", Count = "count";
}
/// <summary>0.18 tests: "load" the scripts of Mod (ModScripts.Catalogue, also switched-off mods), "unload" them, or queue "hook" Hook now (needs debug commands).</summary>
public sealed record DebugScriptCommand(string Op, string Mod = null, string Hook = null) : GameCommand;
/// <summary>0.19: a chat line; text starting with '/' is an admin command (checked by the authority, ChatDesk.cs).</summary>
/// <remarks>0.49: <paramref name="Clan"/> = a plain line only for the own clan.</remarks>
public sealed record ChatCommand(string Text, bool Clan = false) : GameCommand;
/// <summary>0.31: click on a rich chat part with ChatClick.RunAsServer; the token was issued by the server for this player.</summary>
public sealed record ChatClickCommand(string Token) : GameCommand;
/// <summary>
/// 0.19 tests (needs debug commands, GameAuthority.Seasons.cs): Op "season" jumps to the first day of Season (0 spring .. 3
/// winter; keeps the time of day), "weather" forces Weather (null = schedule), "hours" sets the world clock to Hours,
/// "lightning" strikes a tree near the sender now, "gameplay" switches the weather's gameplay effects (Value 1 on, 0 off).
/// The clock goes to everybody at once (TimeEvent).
/// </summary>
public sealed record DebugSeasonCommand(string Op, int Season = 0, WeatherKind? Weather = null, double Hours = 0, double Value = 0) : GameCommand;
/// <summary>
/// 0.20 tests (needs AllowDebugCommands; GameAuthority.Interest.cs): Op "teleport" (the sender's hero to (X, Z), FactionTravelEvent),
/// "pile" (Count stone on a new pile at (X, Z)), "take" (piles within 3 m of (X, Z) vanish), "fell" (the nearest standing node within
/// 40 m of (X, Z) is used up; NoticeEvent "Testknoten &lt;id&gt;" to the sender), "reset" (node Node is untouched again).
/// </summary>
public sealed record DebugInterestCommand(string Op, double X, double Z, int Count = 0, ResourceId? Node = null) : GameCommand;
/// <summary>0.34 tests (needs AllowDebugCommands; GameAuthority.ResearchPerks.cs): the sender's team gets (Researched) or loses tech Id at once.</summary>
public sealed record DebugTechCommand(string Id, bool Researched = true) : GameCommand;

// ---------------------------------------------------------------- events (authority to clients)

/// <summary>What a node change should look and sound like for viewers.</summary>
public enum NodeFx : byte
{
    None = 0,
    /// <summary>A tool hit: shake, chips, sound.</summary>
    Strike = 1,
    /// <summary>Last hit on a tree: it falls.</summary>
    Felled = 2,
    /// <summary>Last hit on a rock: it crumbles away.</summary>
    Depleted = 3,
}

/// <summary>A result of the rules. Sent to everybody or only to the player concerned (see each type).</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$e")]
[JsonDerivedType(typeof(NodeChangedEvent), "node")]
[JsonDerivedType(typeof(PileUpsertEvent), "pile")]
[JsonDerivedType(typeof(PileRemovedEvent), "pile-")]
[JsonDerivedType(typeof(InventorySyncEvent), "inv")]
[JsonDerivedType(typeof(ItemsGainedEvent), "gain")]
[JsonDerivedType(typeof(NoticeEvent), "notice")]
[JsonDerivedType(typeof(HeroGearEvent), "hero-gear")]
[JsonDerivedType(typeof(CostPaidEvent), "paid")]
[JsonDerivedType(typeof(WorkStoppedEvent), "stop")]
[JsonDerivedType(typeof(CraftQueueEvent), "craftq")]
[JsonDerivedType(typeof(VitalsEvent), "vitals")]
[JsonDerivedType(typeof(BuildingUpsertEvent), "bld")]
[JsonDerivedType(typeof(BuildingRemovedEvent), "bld-")]
[JsonDerivedType(typeof(TimeEvent), "time")]
[JsonDerivedType(typeof(UnitUpsertEvent), "unit")]
[JsonDerivedType(typeof(UnitRemovedEvent), "unit-")]
[JsonDerivedType(typeof(UnitMovesEvent), "unit-moves")]
[JsonDerivedType(typeof(UnitPosesEvent), "unit-poses")]
[JsonDerivedType(typeof(VillageEvent), "village")]
[JsonDerivedType(typeof(TechEvent), "tech")]
[JsonDerivedType(typeof(JobConfigEvent), "jobs")]
[JsonDerivedType(typeof(TownDrinkEvent), "v-drink")]
[JsonDerivedType(typeof(HeroWorkEvent), "hero-work")]
[JsonDerivedType(typeof(TerrainEditEvent), "terrain")]
[JsonDerivedType(typeof(CombatHitEvent), "hit")] // 0.14 combat
[JsonDerivedType(typeof(HeroRespawnEvent), "respawn")]
[JsonDerivedType(typeof(ArrowEvent), "arrow")] // 0.14 defence
[JsonDerivedType(typeof(BuildingHitEvent), "bld-hit")]
[JsonDerivedType(typeof(PlayerHealthEvent), "p-health")] // 0.14 health bars over the heroes
[JsonDerivedType(typeof(HeroDownEvent), "hero-down")] // 0.14 hero death animation
[JsonDerivedType(typeof(CaveStateEvent), "cave")] // 0.16 caves
[JsonDerivedType(typeof(CaveTravelEvent), "cave-travel")]
[JsonDerivedType(typeof(CaveMapEvent), "cave-map")] // 0.34 cave minimap (GameAuthority.CaveMaps.cs)
[JsonDerivedType(typeof(BossSlamEvent), "boss-slam")]
[JsonDerivedType(typeof(HeroRunesEvent), "hero-runes")] // 0.16 runes
[JsonDerivedType(typeof(HeroProgressEvent), "hero-progress")] // 0.16 hero progression
[JsonDerivedType(typeof(HeroAbilityEvent), "hero-ability")]
[JsonDerivedType(typeof(HeroOrderEvent), "hero-order")] // 0.45
[JsonDerivedType(typeof(FactionStateEvent), "faction")] // 0.17 NPC factions
[JsonDerivedType(typeof(FactionTravelEvent), "faction-travel")]
[JsonDerivedType(typeof(WorldEventEvent), "world-event")] // 0.17 events
[JsonDerivedType(typeof(LightningEvent), "lightning")] // 0.19 weather level 2
[JsonDerivedType(typeof(WorkerRulesEvent), "worker-rules")] // 0.17 worker intelligence
[JsonDerivedType(typeof(StockHistoryEvent), "stock-history")] // 0.36 store history (GameAuthority.StockHistory.cs)
[JsonDerivedType(typeof(ChatEvent), "chat")] // 0.19 chat and admin replies
[JsonDerivedType(typeof(AdminStateEvent), "admins")]
[JsonDerivedType(typeof(JoinRequestsEvent), "join-requests")] // 0.49 (ServerStatus49.cs)
[JsonDerivedType(typeof(ClanCountEvent), "clan-count")] // 0.49
[JsonDerivedType(typeof(CommandListEvent), "commands")] // 0.31 command registry and permissions (ChatDesk.Commands.cs)
[JsonDerivedType(typeof(TeamsEvent), "teams")] // 0.19 player factions and diplomacy
[JsonDerivedType(typeof(InterestEvent), "interest")] // 0.20 interest management (NetInterest.cs)
[JsonDerivedType(typeof(StoneThrowEvent), "stone-throw")] // 0.45 Katapult
[JsonDerivedType(typeof(TeslaFlashEvent), "tesla-flash")] // 0.46 Teslaturm
[JsonDerivedType(typeof(TroopArrowEvent), "troop-arrow")] // 0.30 military
[JsonDerivedType(typeof(WaypointsEvent), "waypoints")] // 0.32 map waypoints
[JsonDerivedType(typeof(UnitStrikeEvent), "unit-strike")] // 0.32 combat timing: an enemy starts an attack
[JsonDerivedType(typeof(RaidWarningEvent), "raid-warning")]
[JsonDerivedType(typeof(HeroDodgeEvent), "hero-dodge")] // 0.49
[JsonDerivedType(typeof(HeroPileEvent), "hero-pile")]
[JsonDerivedType(typeof(ThreatEvent), "threat")] // 0.44 threat line of the town centre window (GameAuthority.Threat44.cs)
[JsonDerivedType(typeof(DronesEvent), "drones")] // 0.46 drones that started a new flight or task (DroneFleet.cs)
[JsonDerivedType(typeof(OreSeenEvent), "ore-seen")] // 0.46 the clan's explored area, only what is new (GameAuthority.Drill46.cs)
[JsonDerivedType(typeof(CaveRaidOddsEvent), "cave-raid-odds")] // 0.53
[JsonDerivedType(typeof(CaveRaidsEvent), "cave-raids")] // 0.53 squads of the clan and chests
[JsonDerivedType(typeof(CaveFindsEvent), "cave-finds")] // 0.49 the caves the clan has found (GameAuthority.CaveFinds49.cs)
[JsonDerivedType(typeof(OreMapEvent), "ore-map")] // 0.45 rare ore deposits the clan has explored (GameAuthority.OreMap45.cs)
[JsonDerivedType(typeof(RuinEvent), "ruin")]
[JsonDerivedType(typeof(CampsEvent), "camps")] // 0.34 bandit camps (GameAuthority.Conquest.cs)
[JsonDerivedType(typeof(SiegeHitEvent), "siege-hit")] // 0.34 blows on camps and settlement buildings
[JsonDerivedType(typeof(BuildingsPlacedEvent), "bld-line")] // 0.36 a whole drawn wall/fence line in one event
[JsonDerivedType(typeof(PortalTravelEvent), "portal-travel")] // 0.37 someone stepped through a portal (PortalNetwork.cs)
[JsonDerivedType(typeof(PortalGateEvent), "portal-gate")] // 0.40 a hero's journey warms up, ends or is refused (PortalNetwork.Gate.cs)
[JsonDerivedType(typeof(ClearMarksEvent), "marks")] // 0.39 clearing marks, to the clan only (GameAuthority.ClearMarks.cs)
[JsonDerivedType(typeof(PingEvent), "ping")] // 0.42 a signal, to the sender's clan (GameAuthority.Pings.cs)
[JsonDerivedType(typeof(CaveGateEvent), "cave-gate")] // 0.42 standing in a cave mouth or exit (GameAuthority.CaveGate.cs)
[JsonDerivedType(typeof(ShipReachEvent), "ship-reach")] // 0.52 settlements a ship can trade with (GameAuthority.ShipTrade.cs)
[JsonDerivedType(typeof(BoatUpsertEvent), "boat")] // 0.40 boats (BoatFleet.cs)
[JsonDerivedType(typeof(BoatRemovedEvent), "boat-")]
[JsonDerivedType(typeof(BoatPosesEvent), "boat-poses")]
[JsonDerivedType(typeof(BoatHeroEvent), "boat-hero")]
[JsonDerivedType(typeof(OrderNoteEvent), "order-note")]
public abstract record GameEvent
{
    /// <summary>
    /// 0.37: simulation tick of the authority while it made this event (GameAuthority.SimTick; set when the event is
    /// made, sent along). Tests measure timings (wind-up, flight, lying down) in ticks, never in frames or wall time.
    /// </summary>
    public long Tick { get; init; } = CurrentTick;

    /// <summary>0.37: the tick new events get (GameAuthority.Tick sets it; one simulation per process thread).</summary>
    [ThreadStatic] public static long CurrentTick;
}

/// <summary>
/// To everybody: the stored state of a node changed. <paramref name="State"/> null = no stored
/// change any more (untouched node). <paramref name="FromX"/>/<paramref name="FromZ"/> = where
/// the hitting player stood (direction of shake and fall).
/// </summary>
public sealed record NodeChangedEvent(ResourceId Node, ResourceState State, int ByNetId, NodeFx Fx, double FromX, double FromZ) : GameEvent;
/// <summary>To everybody: a pile appeared or its content changed. <paramref name="DroppedByNetId"/> = player who dropped it on purpose (0 otherwise); that player does not pick it up automatically until they stepped away.</summary>
public sealed record PileUpsertEvent(ItemPile Pile, int DroppedByNetId) : GameEvent;
/// <summary>To everybody: a pile is gone.</summary>
public sealed record PileRemovedEvent(long PileId) : GameEvent;
/// <summary>To the owner: the complete inventory after a change.</summary>
/// <remarks>0.34: Gear = the hero's weapon and tool slots (GearRules; null = unchanged).</remarks>
public sealed record InventorySyncEvent(List<SlotData> Slots, List<SlotData> Gear = null) : GameEvent;
/// <summary>To the owner: items went into the inventory. <paramref name="From"/> = gathered node, null = picked up from a pile.</summary>
public sealed record ItemsGainedEvent(string Item, int Count, ResourceId? From) : GameEvent;
/// <summary>To the owner: a short message ("Inventar voll – liegt am Boden"); Warning = shown as warning.</summary>
/// <remarks>0.49: Topic = the kind of warning (WarningRules.Kind…) this belongs to: it goes to the warning column with its place instead of the feed (HudLayout49.cs).</remarks>
public sealed record NoticeEvent(string Text, bool Warning, string Topic = null, double? X = null, double? Z = null) : GameEvent;
/// <summary>To the owner: he put on, took off or broke a piece of gear (its sound; not sent on joining or loading).</summary>
public sealed record HeroGearEvent(GearChange Change, string Item) : GameEvent;
/// <summary>To the player who placed something: what it cost and how much of it came from the stockpile and from his backpack.</summary>
public sealed record CostPaidEvent(List<PayPart> Parts) : GameEvent;
/// <summary>To the player who gave an order: why it cannot be done (or what the worker waits for), shown at (X, Z) in the world.</summary>
public sealed record OrderNoteEvent(double X, double Z, string Text, bool Warning = true) : GameEvent;
/// <summary>To the owner: the authority refused or ended work on a node (out of reach, no tool, gone); the client stops gathering it.</summary>
public sealed record WorkStoppedEvent(ResourceId Node, string Reason) : GameEvent;
/// <summary>To the owner: the complete crafting queue after a change (queued, unit finished, cancelled).</summary>
public sealed record CraftQueueEvent(List<CraftJob> Jobs) : GameEvent;
/// <summary>To the owner: food, water and health (0..PlayerVitals.Max), sent throttled and right after eating or drinking.</summary>
/// <param name="MealSeconds">0.40: seconds the last meal still heals (0 = none).</param>
/// <param name="MealRegen">0.40: extra health per second while it does.</param>
public sealed record VitalsEvent(float Food, float Water, float Health, float MealSeconds = 0f, float MealRegen = 0f) : GameEvent;
/// <summary>To everybody: a building was placed or its content changed (copy, includes Storage). <paramref name="ByNetId"/> = player who caused it (0 = none).</summary>
public sealed record BuildingUpsertEvent(Building Building, int ByNetId) : GameEvent;
/// <summary>
/// 0.36 (playtest: "ein Holzzaun spielt für jeden Block Sound ab und laggt, so viele einzelne Pakete"): every segment a
/// drawn wall or fence line (PlaceWallCommand) placed, in ONE event instead of one BuildingUpsertEvent per segment;
/// the placing client plays one sound for the line. Mirrors apply it like that many upserts.
/// </summary>
public sealed record BuildingsPlacedEvent(List<Building> Buildings, int ByNetId) : GameEvent;
/// <summary>To everybody: a building is gone (torn down by <paramref name="ByNetId"/>).</summary>
/// <summary>A ruin came about (Fresh: it burns), or with Ruin null it is gone.</summary>
public sealed record RuinEvent(long Id, Ruin Ruin, bool Fresh = false) : GameEvent;
public sealed record BuildingRemovedEvent(long Id, int ByNetId) : GameEvent;
/// <summary>To everybody, every GameAuthority.TimeSyncInterval seconds: world time and weather (stage 29).</summary>
public sealed record TimeEvent(WorldClockSync Clock) : GameEvent;
/// <summary>To everybody: a unit appeared or its order, load or target changed (copy).</summary>
public sealed record UnitUpsertEvent(Unit Unit) : GameEvent;
/// <summary>To everybody: a unit is gone.</summary>
public sealed record UnitRemovedEvent(long Id) : GameEvent;
/// <summary>To everybody, about GameAuthority.UnitSyncInterval: positions of the units that moved (clients interpolate).</summary>
public sealed record UnitMovesEvent(List<UnitPose> Poses) : GameEvent;
/// <summary>To one player, about GameAuthority.UnitSyncInterval (0.12): positions of the units in its interest area that moved, packed with UnitPoseCodec.</summary>
public sealed record UnitPosesEvent(byte[] Data) : GameEvent;
/// <summary>
/// To everybody (0.11): the stockpile of a team changed. <paramref name="Items"/> holds only the changed
/// entries with their new absolute counts (0 = gone); Workers/Capacity = population and its limit.
/// </summary>
public sealed record VillageEvent(int Team, Dictionary<string, int> Items, int Workers, int Capacity) : GameEvent
{
    /// <summary>0.31: soldiers among <see cref="Workers"/>.</summary>
    public int Soldiers { get; init; }
}
/// <summary>To everybody (0.12): the research state of a team changed (age, researched techs, queue with progress; whole team state).</summary>
public sealed record TechEvent(TechTeamData Team) : GameEvent;
/// <summary>To everybody (0.12): the job priorities of a team (category key → 0..3).</summary>
public sealed record JobConfigEvent(int Team, Dictionary<string, int> Priorities) : GameEvent;
/// <summary>
/// To the owner (0.13): drinking at the town centre started (Active, with the water value now and the rise per
/// second) or ended (not Active: full, stopped, or walked away).
/// </summary>
public sealed record TownDrinkEvent(long BuildingId, bool Active, float Water, float PerSecond) : GameEvent;
/// <summary>
/// To everybody (0.13): player NetId works at a building (Working) or stopped; Busy = the work goes on right now
/// (false: waiting, e.g. the grain grows or the storage is full). Sent on start, stop and when Busy changes only.
/// </summary>
public sealed record HeroWorkEvent(int NetId, long BuildingId, bool Working, bool Busy) : GameEvent;
/// <summary>
/// To everybody (0.14): a terrain edit was planned, finished (Edit.Done) or dropped (<paramref name="Removed"/>);
/// <paramref name="ByNetId"/> = player who ordered it (0 = none).
/// </summary>
public sealed record TerrainEditEvent(TerrainEdit Edit, bool Removed, int ByNetId) : GameEvent;

/// <summary>
/// 0.14: a hit in a fight (to players near it): the target (unit id, or 0 and TargetNet = a player), the attacker (unit id,
/// or 0 and ByNet = a player), damage and whether the target died (a unit is removed right after, a player respawns).
/// </summary>
public sealed record CombatHitEvent(long Target, int TargetNet, long By, int ByNet, float Amount, bool Killed, double X, double Z) : GameEvent;

/// <summary>0.14: the receiving player was defeated and stands again at (X, Z) (next to the town centre).</summary>
public sealed record HeroRespawnEvent(double X, double Z) : GameEvent;

/// <summary>0.14: a watchtower shot an arrow at the enemy unit Target standing at (ToX, ToZ) (to players near the tower; far towers send none).</summary>
public sealed record ArrowEvent(long Tower, long Target, double ToX, double ToZ) : GameEvent;

/// <summary>0.14: an enemy (By, a unit id) hit a building (to players near it); Destroyed = it fell and is removed right after.</summary>
public sealed record BuildingHitEvent(long Building, long By, float Amount, bool Destroyed, double X, double Z) : GameEvent;

/// <summary>0.14: the health of player NetId changed (to everybody, on change only, at most 4 times a second): the bar over the head.</summary>
public sealed record PlayerHealthEvent(int NetId, float Health) : GameEvent;

/// <summary>
/// 0.14: hero NetId was defeated and lies at (X, Z) (Down; to everybody: death animation, sound, input blocked for
/// the owner), or stands again at the town centre at (X, Z) (not Down; the others show him there without sliding).
/// </summary>
public sealed record HeroDownEvent(int NetId, bool Down, double X, double Z, string By = "", bool Lost = false) : GameEvent;

/// <summary>0.16: to everybody: the state of a cave changed (visited, cleared, chest, killed monsters).</summary>
public sealed record CaveStateEvent(CaveState State) : GameEvent;

/// <summary>0.16: to the player: the authority moved the hero into a cave (Inside) or out to its entrance, now at (X, Z).</summary>
public sealed record CaveTravelEvent(int Cave, bool Inside, double X, double Z) : GameEvent;

/// <summary>0.34: the cells of a cave this player has explored (CaveMapRules bits, base64); only to that player.</summary>
public sealed record CaveMapEvent(int Cave, string Cells) : GameEvent;

/// <summary>
/// 0.16: to the players in the cave: the boss (unit) starts a special attack at (X, Z) that lands after Seconds. 0.40:
/// Kind = BossAttack (0 = ground slam, a circle of Radius; 1 = club sweep, a sector of Arc degrees towards Facing);
/// exactly this area is drawn and hurts (BossAttackRules.InArea).
/// </summary>
public sealed record BossSlamEvent(long Unit, double X, double Z, float Radius, float Seconds, int Kind = 0, float Facing = 0f, float Arc = 360f) : GameEvent;
/// <summary>
/// 0.32, to the players near: enemy <paramref name="Unit"/> starts an attack whose hit lands <paramref name="Windup"/>
/// seconds later (the damage comes then as a CombatHitEvent); the clients play the swing so that it hits then.
/// </summary>
public sealed record UnitStrikeEvent(long Unit, float Windup) : GameEvent;

/// <summary>Stored state of one node, for snapshots.</summary>
public sealed record NodeStateEntry(ResourceId Node, ResourceState State);

/// <summary>
/// 0.16, to the owner: the hero's rune slots (null = empty) and the attribute totals the server computed with them
/// (the client computes the same for its window; the totals let tests compare).
/// </summary>
public sealed record HeroRunesEvent(int NetId, List<string> Runes, Dictionary<string, double> Totals) : GameEvent;

/// <summary>0.16: rune slots of one connected hero in the snapshot.</summary>
public sealed record HeroRunesEntry(int NetId, List<string> Runes);

/// <summary>
/// 0.16 hero progression, to the owner: experience, learned skills, worn equipment, ability cooldowns and the attribute
/// totals the server computed with them (the client computes the same for its window; tests compare).
/// </summary>
public sealed record HeroProgressEvent(int NetId, HeroProgressData Progress, Dictionary<string, double> Totals) : GameEvent;

/// <summary>0.16: progress of one connected hero in the snapshot.</summary>
public sealed record HeroProgressEntry(int NetId, HeroProgressData Progress);

/// <summary>0.16, to everybody: a hero used an ability at (X, Z) (Hits: enemies hit by Wirbelschlag, workers cheered by Kampfschrei).</summary>
public sealed record HeroAbilityEvent(int NetId, string Ability, double X, double Z, int Hits) : GameEvent;
/// <summary>0.45, to the hero's clan: he called an order at (X, Z); Troops soldiers heard it, it works for Seconds.</summary>
public sealed record HeroOrderEvent(int NetId, string Order, double X, double Z, int Troops, double Seconds) : GameEvent;
/// <summary>0.17: intelligence level, rules and active rules of a team (after a change; the snapshot has them in VillageTeamData.Rules).</summary>
public sealed record WorkerRulesEvent(int Team, WorkerRulesData Rules) : GameEvent;
/// <summary>0.36: the samples of one ware of the team's stockpile in a window (oldest first, every Interval seconds; to the asking player only).</summary>
public sealed record StockHistoryEvent(int Team, string Item, int Minutes, int Interval, List<int> Values) : GameEvent;

/// <summary>0.19 kinds of chat lines: a player's message, a reply to the sender, a refusal, a server message (/say, console), the message of the day.</summary>
/// <remarks>0.49: Clan = only to the own clan, Whisper = to one player (the sender sees it with the name of the receiver).</remarks>
public enum ChatKind : byte { Player = 0, System = 1, Error = 2, Server = 3, Motd = 4, Clan = 5, Whisper = 6 }

/// <summary>0.19: a chat line (FromNetId 0 = the server); replies to commands go only to the sender.</summary>
/// <remarks>0.31: <paramref name="Parts"/> = rich line (colours, hover, click actions; ChatComponents.cs); Text is its plain text.</remarks>
public sealed record ChatEvent(int FromNetId, string Name, string Text, ChatKind Kind = ChatKind.Player, List<ChatPart> Parts = null) : GameEvent;

/// <summary>0.19: net ids of the connected players with admin rights (sent on every join, /op and /deop; the Tab list shows kick/ban to admins).</summary>
public sealed record AdminStateEvent(List<int> Admins) : GameEvent;

/// <summary>0.49, to everybody who may let players in (/allow): who waits at the door now (net id of the connection, name).</summary>
public sealed record JoinRequestsEvent(List<JoinRequestInfo> Waiting) : GameEvent;
public sealed record JoinRequestInfo(int NetId, string Name);

/// <summary>0.49, answer to DiplomacyCommand "count": what the asking player's clan owns.</summary>
public sealed record ClanCountEvent(int Buildings, int Workers, int Soldiers, int Goods) : GameEvent;

/// <summary>
/// 0.31, to one player (join, rights or commands changed): the commands it may use, its own permission patterns
/// (checking order), its groups, and server-side completer values (groups, permission nodes, bans; only when allowed).
/// </summary>
public sealed record CommandListEvent(List<CommandInfo> Commands, List<string> Permissions, List<string> Groups,
    Dictionary<string, List<string>> Values) : GameEvent;

/// <summary>
/// To the attacked team: a raid from (X, Z) arrives in Seconds, seen in the direction Wind, of the rough size Size. 0.49: under
/// way (Seconds 0, Total above 0): Left of Total attackers around (X, Z), Leaving = they go home; Seconds 0 and Total 0 = over
/// or called off. From = the team of an attacking village with its name (0 = the raid of bandits or a settlement).
/// </summary>
public sealed record RaidWarningEvent(double Seconds, double X, double Z, string Wind, string Size, int Left = 0, int Total = 0, bool Leaving = false,
    int From = 0, string Village = "") : GameEvent;

/// <summary>0.49: a hero rolls aside in the direction (Dx, Dz); Avoided (only to him) = the roll saved him from a hit (GameAuthority.Dodge49.cs).</summary>
public sealed record HeroDodgeEvent(int NetId, double Dx, double Dz, bool Avoided = false) : GameEvent;

/// <summary>0.49: to its owner: goods he left behind when he was defeated lie at (X, Z), or no longer (GameAuthority.HeroDeath49.cs).</summary>
public sealed record HeroPileEvent(bool Lies, double X, double Z) : GameEvent;

/// <summary>0.44: to every player of a clan when it changes: the clan's "Bedrohung: mittel (Bewohner)" line (GameAuthority.Threat44.cs).</summary>
public sealed record ThreatEvent(string Text) : GameEvent;
/// <summary>
/// 0.49: to a player: all caves his clan has found and the one its map hints at with a "?" (-1 = none). Reset = the first list
/// after joining or changing clan; otherwise the caves that are new in it were found just now (GameAuthority.CaveFinds49.cs).
/// </summary>
public sealed record CaveFindsEvent(bool Reset, List<int> Found, int Hint) : GameEvent;
/// <summary>0.53 to the player who asked: the chance (0..1) of these soldiers in a cave, how many come back on average after a victory and a defeat, the monsters there, and why nobody can go (null = go).</summary>
public sealed record CaveRaidOddsEvent(int Cave, int Count, double Chance, double BackWon, double BackLost, int Foes, string Problem) : GameEvent;
/// <summary>0.53 to one player: the squads of his clan and all chests out of caves.</summary>
public sealed record CaveRaidsEvent(List<CaveRaidInfo> Raids, List<CaveChestInfo> Chests) : GameEvent;
/// <summary>0.45: to a player when his clan's explored area grew (or he joined / changed clan): all rare ore deposits the clan may see (GameAuthority.OreMap45.cs).</summary>
public sealed record OreMapEvent(List<OreSpot> Spots) : GameEvent;
/// <summary>0.46: to a player: chunks his clan has explored since the last one (runs, OreExplored.Pack); Reset = forget the ones before (GameAuthority.Drill46.cs).</summary>
public sealed record OreSeenEvent(bool Reset, List<string> Chunks) : GameEvent;

/// <summary>0.17 NPC factions (GameAuthority.Factions.cs): Visit = the hero arrived at settlement Faction (first contact of
/// the team); Trade = one trade of offer Offer from the team's stockpile. The authority checks reach, stance, stock and room.</summary>
public sealed record FactionCommand(int Faction, FactionAction Action, int Offer = -1, int Count = 1) : GameCommand; // 0.49 Count: how many times to trade
/// <summary>0.17 tests (needs AllowDebugCommands): Op "relation" (set the relation of the sender's team to Value), "tick"
/// (Value S3 ticks at once), "raid" (a raid on the sender's town centre now), "teleport" (sender next to the hall; Faction -1 =
/// back to the town centre), "reset" (new state for the settlement).</summary>
public sealed record DebugFactionCommand(int Faction, string Op, double Value = 0) : GameCommand;
/// <summary>0.17, to everybody: a faction's state changed (relation, trade, level, goal).</summary>
public sealed record FactionStateEvent(FactionState State) : GameEvent;
/// <summary>0.17 tests, to the owner: the authority moved the hero to (X, Z) (DebugFactionCommand "teleport").</summary>
public sealed record FactionTravelEvent(double X, double Z) : GameEvent;
/// <summary>0.34 tests (needs AllowDebugCommands; GameAuthority.Conquest.cs): Op "camp" (a bandit camp with Value bandits at
/// (X, Z)), "camp-damage" (camp Id loses Value health), "weaken" (settlement Id: every building but the one nearest (X, Z)
/// broken, that one at Value health), "reset" (settlement Id whole again and no longer subjugated by the sender's team),
/// "clear-camps" (every camp and its bandits gone).</summary>
public sealed record DebugConquestCommand(string Op, double X = 0, double Z = 0, int Id = -1, double Value = 0) : GameCommand;
/// <summary>0.34, to everybody: bandit camps that appeared or changed state (destroyed, mended); Replace = the whole list.</summary>
public sealed record CampsEvent(List<BanditCamp> Camps, bool Replace = false) : GameEvent;
/// <summary>0.34, to the players whose interest area holds (X, Z): a blow on camp Id (Index -1) or on building Index of
/// settlement Id; Left/Max = its health now, Broken = it fell (camp destroyed / building broken).</summary>
public sealed record SiegeHitEvent(int Id, int Index, float Left, float Max, double X, double Z, bool Broken) : GameEvent;
/// <summary>0.17, to everybody: an event happened or its question was answered (Entry; null = only the buffs changed), the active worker buffs (null = unchanged) and the event clock (times of entries and buffs).</summary>
public sealed record WorldEventEvent(EventEntry Entry, List<EventBuff> Buffs, double Clock = 0) : GameEvent;
/// <summary>0.19, to everybody: lightning struck at (X, Z) during a thunderstorm (flash and thunder; the hit tree comes as NodeChangedEvent).</summary>
public sealed record LightningEvent(double X, double Z) : GameEvent;

/// <summary>0.19 player factions (GameAuthority.Diplomacy.cs): Op "found" (Name), "invite" (Player = net id), "join" / "decline-invite"
/// (Team), "leave", and towards Team: "alliance" (propose or accept), "peace", "war", "accept", "decline".
/// 0.30 clans: "join" with Travel = the hero moves to the clan's town centre; "request" (Team: ask to join), "accept-request" /
/// "decline-request" (Target = player id), "kick" (Target), "leader" (Target: hand over), "setting" (Name "all-on"/"all-off"),
/// "travel" (to the own clan's town centre). Target = stable player id (also for members who are offline).</summary>
public sealed record DiplomacyCommand(string Op, int Team = 0, int Player = 0, string Name = null, string Target = null, bool Travel = false) : GameCommand;
/// <summary>0.19 trade between players of different teams: Op "offer" (To = net id, Give from the own stockpile, Want from
/// the other's), "accept" / "decline" (receiver, Id), "cancel" (sender, Id). Accepting moves all goods or none.
/// 0.30: any member of the receiving clan may accept/decline, any member of the sending clan may cancel.</summary>
public sealed record TradeCommand(string Op, long Id = 0, int To = 0, List<ItemStack> Give = null, List<ItemStack> Want = null) : GameCommand;
/// <summary>0.19 PvP: one hero blow on a building of another team (needs war and the server setting PvP).</summary>
public sealed record HitBuildingCommand(long BuildingId) : GameCommand;
/// <summary>0.19, to everybody: the player factions, stances, open proposals and trade offers changed.</summary>
public sealed record TeamsEvent(TeamsData Data) : GameEvent;
/// <summary>
/// 0.20, to one guest: regions that came into its interest area (<paramref name="Enter"/>) with everything in them
/// (stored node states, piles, buildings, units; what the client had there and is missing here is gone) and
/// regions that left it (<paramref name="Leave"/>: the client forgets piles and units there; node states and
/// buildings stay). See NetInterest.cs.
/// </summary>
public sealed record InterestEvent(List<RegionKey> Enter, List<RegionKey> Leave, List<NodeStateEntry> Nodes, List<ItemPile> Piles,
    List<Building> Buildings, List<Unit> Units) : GameEvent;

/// <summary>Shared world state a joining client needs (resource changes, piles, game time).</summary>
public sealed class WorldSnapshot
{
    /// <summary>Game time of the world (WorldChanges.Now) when the snapshot was taken.</summary>
    public double Now { get; set; }
    /// <summary>0.37: simulation tick of the authority when the snapshot was taken (GameAuthority.SimTick).</summary>
    public long Tick { get; set; }
    public List<NodeStateEntry> Nodes { get; set; } = new();
    public List<ItemPile> Piles { get; set; } = new();
    public List<Building> Buildings { get; set; } = new();
    /// <summary>Ruins of destroyed buildings (BuildingStore.Ruins).</summary>
    public List<Ruin> Ruins { get; set; }
    /// <summary>Placed entities (stage 5).</summary>
    public List<Entity> Entities { get; set; } = new();
    /// <summary>Active data mods of the server (stage 5); the client refuses to join on a mismatch.</summary>
    public List<ModRef> Mods { get; set; }
    /// <summary>0.18: asset packs of the server's mods (version, content hash); null = none.</summary>
    public List<AssetPackRef> AssetPacks { get; set; }
    /// <summary>World time and weather (stage 29).</summary>
    public WorldClockSync Clock { get; set; }
    /// <summary>Worker units (0.11).</summary>
    public List<Unit> Units { get; set; } = new();
    /// <summary>Village stockpiles and population of every team (0.11).</summary>
    public List<VillageTeamData> Village { get; set; }
    /// <summary>Hunger and thirst are on in this world (0.11 world setting); null = on.</summary>
    public bool? NeedsEnabled { get; set; }
    /// <summary>0.51 world setting "Feierabend": holds for every clan that chose nothing itself (WorkerRulesData.NightRest); null = on.</summary>
    public bool? NightRest { get; set; }
    /// <summary>Research state of every team (0.12): age, researched techs, queues.</summary>
    public List<TechTeamData> Tech { get; set; }
    /// <summary>Terrain edits (0.14: ramps, planned and finished).</summary>
    public List<TerrainEdit> Terrain { get; set; }
    /// <summary>Cave states (0.16).</summary>
    public List<CaveState> Caves { get; set; }
    /// <summary>0.16: rune slots of the connected heroes.</summary>
    public List<HeroRunesEntry> Heroes { get; set; }
    /// <summary>0.16: experience, skills and equipment of the connected heroes.</summary>
    public List<HeroProgressEntry> HeroProgress { get; set; }
    /// <summary>0.17: NPC factions (relations, levels, trades).</summary>
    public List<FactionState> Factions { get; set; }
    /// <summary>0.34: bandit camps (health, destroyed).</summary>
    public List<BanditCamp> Camps { get; set; }
    /// <summary>0.17: event log and active event buffs.</summary>
    public WorldEventsData WorldEvents { get; set; }
    /// <summary>0.19: player factions, stances, trade offers, PvP setting; null = everybody team 1.</summary>
    public TeamsData Teams { get; set; }
    /// <summary>
    /// 0.20: the guest's interest area when the snapshot was taken (NetInterest.cs): Nodes, Piles and Units hold only
    /// what lies in these regions, the rest comes with InterestEvents. Null = everything (host-local).
    /// </summary>
    public List<RegionKey> Interest { get; set; }
}

// ---------------------------------------------------------------- seams

/// <summary>
/// How the game (player character, inventory window, Main) changes shared state. Single player
/// and host: <c>LocalActions</c> (calls the authority in-process, events arrive synchronously).
/// Client: <c>ClientMirror</c> (sends over the network, events arrive later).
/// </summary>
public interface IGameActions
{
    /// <summary>Net id of the local player (NetConst.HostNetId in single player and on a host).</summary>
    int LocalNetId { get; }
    /// <summary>True when the rules run in this process (single player, host).</summary>
    bool IsAuthority { get; }
    void Send(GameCommand command);
    /// <summary>Every event this player receives: broadcasts and its own.</summary>
    event Action<GameEvent> EventReceived;
}

/// <summary>Where the authority delivers events. Implemented by LocalSink (single player) and the network server.</summary>
public interface IEventSink
{
    void Send(int netId, GameEvent e);
    void Broadcast(GameEvent e);
}

/// <summary>Facts about a resource node the rules need (from the world generator; no Godot types).</summary>
/// <param name="Ground">Terrain height at the node (floating texts, sounds).</param>
/// <param name="ReachRadius">Radius of trunk or rock for the reach test.</param>
public readonly record struct NodeFacts(ResourceDef Def, double X, double Z, float Ground, int MaxUnits, float RegenPerHour, float ReachRadius);

/// <summary>Resolves a node id to its facts; false if there is no such node in the generated world.</summary>
public interface INodeLookup
{
    bool TryGet(ResourceId id, out NodeFacts facts);

    /// <summary>Nodes (present or depleted; check WorldChanges) whose position lies within <paramref name="radius"/> of (x, z) plus their reach radius. Default: none (test fakes).</summary>
    IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Array.Empty<(ResourceId, NodeFacts)>();
}

/// <summary>Who is connected (for the player list and name tags). Implemented by the network layer.</summary>
public interface IPlayerDirectory
{
    int LocalNetId { get; }
    /// <summary>All connected players including the local one, ordered by join time.</summary>
    IReadOnlyList<PlayerInfo> Players { get; }
    /// <summary>Round trip time in ms, or -1 if unknown (always 0 for the local player on a host).</summary>
    int PingMs(int netId);
    event Action Changed;
}

/// <summary>"Beitreten" in the multiplayer dialog.</summary>
public sealed record JoinRequest(string Address, int Port, string PlayerName, string Password = null);

// ---------------------------------------------------------------- 0.30 military (src/Game/Military.cs, GameAuthority.Military.cs)

/// <summary>Queue <paramref name="Count"/> soldiers of <paramref name="Kind"/> at a Kaserne or Schießstand in reach (paid from the team's stockpile); a negative count cancels that many of the kind (null = any) from the end, with a refund.</summary>
public sealed record TrainTroopsCommand(long BuildingId, string Kind, int Count) : GameCommand;
/// <summary>
/// An order for soldiers of the own team: Op "patrol" (0.34: a loop through Points = flat x,z pairs; without Points between
/// where each stands and (X, Z)), "hold" (Value 0: hold the position here, 1: let go – 0.34 a flag apart from the stance),
/// "stance" (Value: TroopStance 0 Angreifen, 1 Verteidigen, 3 Fliehen, 4 Standhaft), "stop" (guard where they stand),
/// "rally" (Target = a troop building: new soldiers walk to (X, Z); Units may be empty), 0.34 "garrison" (Target = an own
/// tower: the Bogenschützen among Units climb in; empty Units = the nearest idle archers fill its free places).
/// Moving and attacking use UnitOrderCommand.
/// </summary>
public sealed record TroopCommand(List<long> Units, string Op, double X = 0, double Z = 0, long Target = 0, int Value = 0, List<double> Points = null) : GameCommand;
/// <summary>Tests only (AllowDebugCommands): Op "spawn" (Count soldiers of Kind at (X, Z) for the sender's team), "advance" (Value seconds of training at Building), "upkeep" (pay now), "xp" (Value experience to the unit Building), "clear" (remove the team's soldiers and queues), "building" (a finished troop building Kind at (X, Z)), 0.34 "tower" (a finished watchtower, Kind = its def or null, at (X, Z)).</summary>
public sealed record DebugTroopsCommand(string Op, string Kind = null, double X = 0, double Z = 0, int Count = 0, long Building = 0, double Value = 0) : GameCommand;
/// <summary>0.45: a Katapult threw a stone that lands at (ToX, ToZ) after Flight seconds (to the players near either end; the authority applies the damage then).</summary>
public sealed record StoneThrowEvent(long Unit, double FromX, double FromZ, double ToX, double ToZ, double Flight) : GameEvent;
/// <summary>0.46: the flash of a Teslaturm hit these units one after the other (to the players near it; the damage is applied at once).</summary>
public sealed record TeslaFlashEvent(long Tower, List<long> Units) : GameEvent;
/// <summary>An archer shot an arrow from (FromX, FromZ) at a unit (to the players near it; the damage is applied at once like a tower's).</summary>
/// <param name="Bolt">0.52: shot with the hero's crossbow (look and sound only).</param>
public sealed record TroopArrowEvent(long Unit, long Target, double FromX, double FromZ, double ToX, double ToZ, bool Bolt = false) : GameEvent;

// ---------------------------------------------------------------- 0.32 map waypoints (src/Game/Waypoints.cs, GameAuthority.Waypoints.cs)

/// <summary>
/// A waypoint of the sender: Op "add" (a new one at (X, Z) without a building), "edit" (Id: Name, Icon, Share, Color;
/// null / -1 = unchanged), "remove" (Id; only waypoints set on the map – a built one goes with its marker building),
/// "sync" (the client's view is new: the server sends everything it may see again, Full).
/// </summary>
public sealed record WaypointCommand(string Op, long Id = 0, double X = 0, double Z = 0, string Name = null, string Icon = null, int Share = -1, int Color = -1) : GameCommand;
/// <summary>The waypoints this player may see changed (only to that player): Full = replace everything (join).</summary>
public sealed record WaypointsEvent(bool Full, List<Waypoint> Upserts, List<long> Removed) : GameEvent;
/// <summary>
/// 0.34 hero gear (GameAuthority.Gear.cs): take the item of gear slot Slot (GearRules: 0 Waffe, 1 Axt, 2 Spitzhacke,
/// 3 Werkzeug) back into the bag. Putting an item in is EquipCommand with its bag slot (the gear slot follows from the item).
/// </summary>
public sealed record UnequipGearCommand(int Slot) : GameCommand;
/// <summary>0.34 tests: puts Item (null = empty) with Wear into gear slot Slot of the sender; needs AllowDebugCommands.</summary>
public sealed record DebugGearCommand(int Slot, string Item, int Wear = 0) : GameCommand;
/// <summary>
/// 0.36 (GameAuthority.Occupants.cs): puts items of inventory slot Slot into an own worker in hand reach – food into his
/// food slot (same kind, up to its room), a tool into the tool slot of its class (his old tool comes back). Count ≤ 0 = as
/// many as fit. Only what fits moves; the rest stays.
/// </summary>
public sealed record WorkerGiveCommand(long UnitId, int Slot, int Count = 0) : GameCommand;
/// <summary>0.36 "Rausholen" (GameAuthority.Occupants.cs): an own worker inside building BuildingId comes out and waits for the player's order.</summary>
public sealed record KickOutCommand(long BuildingId, long UnitId) : GameCommand;
/// <summary>Test and debug only (0.36, accepted when AllowDebugCommands): an own worker lies asleep inside building BuildingId (Unit.Home, hidden).</summary>
public sealed record DebugOccupantCommand(long UnitId, long BuildingId) : GameCommand;
/// <summary>0.36 store history: asks for the samples of Item (stock key) over the last Minutes (5, 10 or 60); needs the research "Lagerbuch".</summary>
public sealed record StockHistoryCommand(string Item, int Minutes) : GameCommand;
/// <summary>
/// 0.37 portals (PortalNetwork.cs): Op "travel" = the sender's hero steps through portal BuildingId to portal Target
/// (in reach, own or clan portals, Target within range or the bound Heimportal; the fee comes from the portal team's store);
/// Op "bind" = Target becomes the Heimportal of BuildingId (0 = none). Tests (AllowDebugCommands): "debug-finish" finishes the
/// portal site BuildingId, "debug-place" puts a finished portal of the sender's team at cell (X, Z) if it may stand there;
/// 0.38: "debug-raider" spawns a raider of NPC faction Target next to portal BuildingId, "debug-reload" puts the units
/// through a save and a load (walkers forgotten, rebuilt from Unit.PortalTrip).
/// 0.42: Op "name" = Name becomes the name of portal BuildingId (PortalRules.CleanName; empty = none).
/// </summary>
public sealed record PortalCommand(string Op, long BuildingId, long Target = 0, int X = 0, int Z = 0, string Name = null) : GameCommand; // 0.42: Name for "name"
/// <summary>
/// 0.37 to everybody: hero NetId (0 = a unit) or unit UnitId went through portal From to portal To and stands at (X, Z) now.
/// The traveller's own client moves its figure there; every client shows the flash at both portals.
/// 0.40: Facing = the way the hero looks (radians, 0 = −Z): out of the target's gate; null = unchanged (units).
/// </summary>
public sealed record PortalTravelEvent(int NetId, long UnitId, long From, long To, double X, double Z, double? Facing = null) : GameEvent;
/// <summary>
/// 0.40 a hero's journey (PortalNetwork.Gate.cs): Op "start" = NetId's trip from portal From to portal To warms up for
/// Seconds (everybody: light and sound at both), "cancel" = it ended without a trip (everybody), "closed" = he stepped into
/// the gate of From but there is no journey (only to him; a notice says why, his client opens the window).
/// </summary>
public sealed record PortalGateEvent(string Op, int NetId, long From, long To, double Seconds = 0) : GameEvent;
/// <summary>
/// 0.39 clearing marks (GameAuthority.ClearMarks.cs): Op "mark" / "unmark" = the sender's clan (un)marks trees and rocks for
/// its workers (at most ClearMarkRules.MaxPerRect at once), "clear" = all marks of the clan go, "sync" = send me all again.
/// </summary>
public sealed record MarkNodesCommand(string Op, List<ResourceId> Nodes = null) : GameCommand
{
    public const string Mark = "mark", Unmark = "unmark", Clear = "clear", Sync = "sync";
}
/// <summary>0.39 to the members of a clan: its marked nodes (Full = Added replaces everything the client has).</summary>
public sealed record ClearMarksEvent(bool Full, List<ResourceId> Added, List<ResourceId> Removed) : GameEvent;
/// <summary>
/// 0.42 signals (GameAuthority.Pings.cs): the sender marks (X, Z) with a signal of Kind (PingKind 0..5). Refused (a notice)
/// beyond PingRules.BurstMax signals within PingRules.BurstSeconds.
/// </summary>
public sealed record PingCommand(int Kind, double X, double Z) : GameCommand;
/// <summary>0.42 to every player of the sender's clan (the sender too): player NetId (Name) set a signal of Kind at (X, Z).</summary>
public sealed record PingEvent(int NetId, string Name, int Kind, double X, double Z) : GameEvent;
/// <summary>
/// 0.42 to one hero (GameAuthority.CaveGate.cs): Op "start" = he stands in the mouth (Action Enter) or the exit (Leave) of
/// cave Cave; after Seconds (Elapsed of them already passed) he goes through. "cancel" = he moved or left before.
/// </summary>
public sealed record CaveGateEvent(string Op, int Cave, CaveAction Action, double Seconds, double Elapsed = 0) : GameEvent;
/// <summary>
/// 0.40 ships (GameAuthority.Ships.cs). Op "sail" = the ships Boats go to (X, Z); "stop"; "steer" = the sender's hero aboard
/// Boat holds the helm towards (X, Z) (a direction of length 0 to 1, sent again while the keys are held); "board" = the
/// units Units (and the sender's hero with Hero) go aboard Boat; "off" = everybody (Units empty) or these units and, with
/// Hero, the sender's hero get off; "build" / "cancel" = a ship of Kind in the harbour Building (Index = place in the queue);
/// "scrap" = break up an empty ship. Debug ops (AllowDebugCommands) start with "debug-".
/// </summary>
public sealed record BoatCommand(string Op, long Boat = 0, double X = 0, double Z = 0, List<long> Boats = null, List<long> Units = null,
    bool Hero = false, long Building = 0, string Kind = null, int Index = 0) : GameCommand;
/// <summary>
/// 0.52 trading ships (GameAuthority.ShipTrade.cs). Op "reach" = which settlements can Boat trade with (answer ShipReachEvent);
/// "start" = swap offer Offer of settlement Faction Count times per trip, Repeat = a standing route; "unload" = bring the
/// cargo to the harbour; "end" = stop the trip, the cargo stays aboard.
/// </summary>
public sealed record ShipTradeCommand(string Op, long Boat, int Faction = -1, int Offer = 0, int Count = 1, bool Repeat = false) : GameCommand;
/// <summary>0.52 to the player who asked: the settlements as Boat reaches them from Harbour (0 = no harbour); Searching = ask again.</summary>
public sealed record ShipReachEvent(long Boat, long Harbour, bool Searching, List<ShipReach> Sites) : GameEvent;
/// <summary>0.40: a boat the player knows (own clan everywhere, others near): new or changed, with everybody aboard.</summary>
public sealed record BoatUpsertEvent(Boat Boat) : GameEvent;
/// <summary>0.40: a boat is gone (Sunk: it went down) or out of the player's view.</summary>
public sealed record BoatRemovedEvent(long Id, bool Sunk) : GameEvent;
/// <summary>0.40: positions of moving boats.</summary>
public sealed record BoatPosesEvent(List<BoatPose> Poses) : GameEvent;
/// <summary>0.40 to the hero's own client: hero NetId went aboard Boat, or (Boat 0) stands on land at (X, Z) again.</summary>
public sealed record BoatHeroEvent(int NetId, long Boat, double X, double Z) : GameEvent;
/// <summary>0.46: drones of a port (by pad) that started something new, and the goods waiting in it. Far: they fly through the areas of other players.</summary>
public sealed record DronesEvent(long Port, Dictionary<int, Drone> Drones, List<DroneParcel> Parcels, bool Far) : GameEvent;
