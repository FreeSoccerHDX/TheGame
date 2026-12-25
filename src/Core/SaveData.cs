using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Gnomeworks.Core;

/// <summary>metadata.json – identity and versions of a save (concept chapter 17).</summary>
public sealed class WorldMetadata
{
    public string Name { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public DateTime LastPlayedUtc { get; set; }
    public double PlayTimeSeconds { get; set; }
    /// <summary>Format of the save (Game.WorldFormat), set when the world is created; missing = 0 = too old.</summary>
    public int SchemaVersion { get; set; }
    public string GameVersion { get; set; } = "0.52.0";
    public int GeneratorVersion { get; set; } = World.WorldGenerator.Version;
    public int ModifierContractVersion { get; set; } = 1;
    /// <summary>World clock: in-game hours since day 1, 00:00 (stage 29); null = day 1, 08:00.</summary>
    public double? WorldHours { get; set; }
    /// <summary>0.19: season key when saved ("spring" .. "winter"; information for the world list, the clock decides on load).</summary>
    public string Season { get; set; }
}

/// <summary>world_config.json – settings chosen when the world was created (group "Welt").</summary>
public sealed class WorldConfig
{
    public int Seed { get; set; }
    public string SeedText { get; set; } = "";
    /// <summary>World width (X) in cells; 1 cell = 1 m.</summary>
    public int Width { get; set; } = 25000;
    /// <summary>World depth (Z) in cells. Separate from width (K36).</summary>
    public int Height { get; set; } = 25000;
    public int ChunkSize { get; set; } = 32;
    public float WaterLevel { get; set; } = 0f;
    /// <summary>Hunger and thirst (0.11, chosen in "Neue Welt", default off there); missing = on.</summary>
    public bool NeedsEnabled { get; set; } = true;
    /// <summary>0.14 world option "Gegner": off/peaceful/normal/strong (EnemyModes); null = peaceful.</summary>
    public string Enemies { get; set; }
    /// <summary>0.18 world option "Ereignisse": off/rare/normal/often (EventIntensities); null = normal.</summary>
    public string Events { get; set; }
    /// <summary>0.19 world option "Jahreszeiten": world days of one season; null = 3 (SeasonRules.DefaultSeasonDays).</summary>
    public int? SeasonDays { get; set; }
    /// <summary>World option "Arbeiter": the workers' level at the start (0..2, Game.IntelligenceRules).</summary>
    public int WorkerStart { get; set; }
    /// <summary>World option "Kartentyp": a key of Game.MapTypes (missing = continent).</summary>
    public string MapType { get; set; }
    /// <summary>World option "Landbrücken" of the map types with several continents.</summary>
    public bool LandBridges { get; set; } = true;
    /// <summary>0.19 server setting: damage between player factions at war (null/false = off; --pvp=on overrides).</summary>
    public bool? Pvp { get; set; }
    /// <summary>0.49 "Diese Welt beim Laden wieder für Mitspieler öffnen" (host dialog).</summary>
    public bool OpenForPlayers { get; set; }
    /// <summary>0.44 world option "Spieltempo": pause, 1×–3× for a single player or a host alone (Game.GameSpeedRules); default on.</summary>
    public bool GameSpeed { get; set; } = true;
    /// <summary>0.44 world option "Feierabend": the workers sleep at night, except at wells and the guards (Game.NightRestRules); default on.</summary>
    public bool NightRest { get; set; } = true;
    /// <summary>0.45 world option "Bevölkerung": most residents of a colony (Game.PopulationRules; the ages cap it lower until the last one).</summary>
    public int PopulationLimit { get; set; } = Gnomeworks.Game.PopulationRules.DefaultWorldLimit;
    /// <summary>0.46 world option "Vorkommen" (DepositRules: 0 = Klein, 1 = Normal, 2 = Groß, 3 = Unendlich).</summary>
    public int OreDeposits { get; set; } = Gnomeworks.Game.DepositRules.DefaultOption;
    /// <summary>0.47 world option "KI-Dörfer": difficulty of AI villages from abandoned clans (Game.AiVillageRules: 0 Leicht, 1 Mittel, 2 Schwer); missing = Mittel.</summary>
    public int AiVillages { get; set; } = Gnomeworks.Game.AiVillageRules.DefaultDifficulty;

    /// <summary>0.49 world option "Erbe der Weltenuhr": the first clans of players start with a big stock (Game.WonderRules.LegacyStock); default off.</summary>
    public bool WonderLegacy { get; set; }

    /// <summary>0.40: the terrain generator of this world (the one place that turns the settings into terrain).</summary>
    public World.WorldGenerator NewGenerator() => new(Seed, Width, Height, Game.MapTypes.Parse(MapType), LandBridges);
}

/// <summary>mod_manifest.json – active mods (empty in the prototype).</summary>
public sealed class ModManifest
{
    public List<string> Mods { get; set; } = new();
}

/// <summary>
/// players/local.json – character and camera state of the local player. Guests of a host or
/// dedicated server are stored the same way as players/&lt;PlayerId&gt;.json (position, facing, inventory).
/// </summary>
public sealed class PlayerState
{
    /// <summary>Camera focus (world coordinates); stands in for a missing PlayerX/Z.</summary>
    public double FocusX { get; set; }
    public double FocusZ { get; set; }
    public float Yaw { get; set; } = 0.6f;
    public float Pitch { get; set; } = 55f;
    public float Distance { get; set; } = 85f;

    /// <summary>Character position (world coordinates); null = the camera focus.</summary>
    public double? PlayerX { get; set; }
    public double? PlayerZ { get; set; }
    /// <summary>Character rotation around the vertical axis in radians (0 = north).</summary>
    public float Facing { get; set; }

    /// <summary>Inventory slots (concept 6.7); null = a new character, who gets the start kit.</summary>
    public List<Game.SlotData> Inventory { get; set; }

    /// <summary>0.34: the hero's weapon and tool slots (GearRules); null = a new character: filled from the bag.</summary>
    public List<Game.SlotData> Gear { get; set; }

    /// <summary>Food and water (stage 19); null = full.</summary>
    public Game.PlayerVitals Vitals { get; set; }

    /// <summary>Start of a new world: character at (x, z), camera close behind it.</summary>
    public static PlayerState At(double x, double z) => new()
    {
        FocusX = x,
        FocusZ = z,
        PlayerX = x,
        PlayerZ = z,
        Pitch = 52f,
        Distance = 24f,
        Facing = 0.6f + MathF.PI,
    };
}

/// <summary>A save as found on disk.</summary>
public sealed class SaveInfo
{
    [JsonIgnore] public string FolderPath { get; init; } = "";
    public string FolderName => System.IO.Path.GetFileName(FolderPath);
    public WorldMetadata Meta { get; init; } = new();
    public WorldConfig Config { get; init; } = new();
    /// <summary>The files that describe the world are damaged; this is what the newest backup says (loading asks whether to use the backup).</summary>
    public bool Recovered { get; init; }
    /// <summary>0.49: the world is damaged and no backup describes it: why (a German sentence). It stays in the list, so nobody thinks it was deleted.</summary>
    public string Unreadable { get; init; }
    /// <summary>0.45: why this world cannot be loaded (another save format, Game.WorldFormat; 0.49: damaged), null = it can.</summary>
    public string FormatProblem => Unreadable ?? Game.WorldFormat.Problem(Meta.SchemaVersion, Meta.Name, Meta.GameVersion);
}
