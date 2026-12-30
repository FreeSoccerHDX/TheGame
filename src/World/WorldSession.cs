using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

/// <summary>
/// Game state of a loaded world besides the terrain: resource changes, item piles and the
/// local player's inventory. Created by the game flow (Main) from a save and handed to the
/// <see cref="WorldView"/>; saved back by Main.
/// </summary>
public sealed class WorldSession
{
    public WorldChanges Changes { get; }
    public PileStore Piles { get; }
    public Inventory Inventory { get; }
    /// <summary>Food and water of the local player (the authority's object on a host, the mirror's on a client).</summary>
    public PlayerVitals Vitals { get; set; } = new();
    /// <summary>Crafting queue of the local player (the authority's object on a host, the mirror's on a client).</summary>
    public CraftQueue Crafting { get; set; } = new();
    /// <summary>Placed buildings (authority's store on a host, the mirror's on a client).</summary>
    public BuildingStore Buildings { get; set; } = new();
    /// <summary>Placed entities (stage 5; authority's store, or the copy from the snapshot on a client).</summary>
    public EntityStore Entities { get; set; } = new();
    /// <summary>World statistics (authority side only; null on a client).</summary>
    public WorldStats Stats { get; set; }
    /// <summary>How the local player changes shared state (LocalActions or ClientMirror); set by Main.</summary>
    public IGameActions Actions { get; set; }
    /// <summary>World time and weather (stage 29): the authority's clock on a host, the mirror's on a client.</summary>
    public WorldClock Clock { get; set; } = new();
    /// <summary>Worker units (0.11): the authority's store on a host, the mirror's on a client.</summary>
    public UnitStore Units { get; set; } = new();
    /// <summary>Village stockpiles and population (0.11): the authority's store on a host, the mirror's on a client.</summary>
    public VillageStore Village { get; set; } = new();
    /// <summary>Research state, ages (0.12): the authority's store on a host, the mirror's on a client.</summary>
    public TechStore Tech { get; set; } = new();
    /// <summary>Terrain edits, ramps (0.14): the authority's store on a host, the mirror's on a client; also WorldGenerator.Edits.</summary>
    public TerrainEditStore Terrain { get; set; } = new();
    /// <summary>Cave states (0.16): the authority's store on a host (entities/caves.json), the mirror's on a client.</summary>
    public CaveStore Caves { get; set; } = new();
    /// <summary>NPC factions (0.17): the authority's store on a host (entities/factions.json), the mirror's on a client.</summary>
    public FactionStore Factions { get; set; } = new();
    /// <summary>0.16: rune slots of the local hero (the mirror's on a client; on a host kept in step by Main.BindRunes).</summary>
    public HeroRunes Runes { get; set; } = new();
    /// <summary>0.16: experience, skills, equipment and cooldowns of the local hero (the mirror's on a client; on a host kept in step by Main.BindHeroSkills).</summary>
    public HeroProgress Progress { get; set; } = new();
    /// <summary>0.16: saved hero state of every player (authority side, entities/heroes.json; null on a client).</summary>
    public HeroStore Heroes { get; set; }
    /// <summary>0.17: event log, questions and buffs (the authority's store on a host, entities/worldevents.json; the mirror's on a client).</summary>
    public WorldEventStore WorldEvents { get; set; } = new();
    /// <summary>0.19: player factions and diplomacy (the authority's store on a host, entities/teams.json; the mirror's on a client).</summary>
    public TeamStore Teams { get; set; } = new();
    /// <summary>0.32: all waypoints of the world (authority side only: host, dedicated server; entities/waypoints.json). Null on a client.</summary>
    public WaypointStore Waypoints { get; set; }
    /// <summary>0.39: marked trees and rocks of every clan (authority side only; entities/clearmarks.json). Null on a client.</summary>
    public ClearMarkStore ClearMarks { get; set; }
    /// <summary>0.45: the explored chunks of every clan (authority side only; entities/oremap.json). Null on a client.</summary>
    public OreExplored OreExplored { get; set; }
    /// <summary>0.49: the caves the own clan has found, as the server told it (every game; CaveFindsEvent).</summary>
    public CaveKnown CavesKnown { get; } = new();
    /// <summary>0.53: the clan's squads in caves and the chests they brought out (CaveRaidsEvent).</summary>
    public CaveRaidsKnown CaveRaids { get; } = new();
    /// <summary>0.46: what was dug out of the deposits (entities/oredug.json; authority only).</summary>
    public OreDug OreDug { get; set; }
    /// <summary>0.40: boats (the authority's store on a host, entities/boats.json; the mirror's on a client).</summary>
    public BoatStore Boats { get; set; } = new();
    /// <summary>Hunger and thirst are on in this world (0.11 world setting).</summary>
    public bool NeedsEnabled { get; set; } = true;
    /// <summary>0.51: the world setting "Feierabend" (a clan's own choice: WorkerRulesData.NightRest).</summary>
    public bool NightRest { get; set; } = true;

    public WorldSession(WorldChanges changes, PileStore piles, Inventory inventory)
    {
        Changes = changes;
        Piles = piles;
        Inventory = inventory;
    }
}
