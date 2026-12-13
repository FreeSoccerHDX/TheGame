using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ModularSandbox.Core;

/// <summary>metadata.json – identity and versions of a save (concept chapter 17).</summary>
public sealed class WorldMetadata
{
    public string Name { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public DateTime LastPlayedUtc { get; set; }
    public double PlayTimeSeconds { get; set; }
    public int SchemaVersion { get; set; } = SaveSystem.SchemaVersion;
    public string GameVersion { get; set; } = "0.40.0";
    public int GeneratorVersion { get; set; } = World.WorldGenerator.Version;
    public int ModifierContractVersion { get; set; } = 1;
    /// <summary>World clock: in-game hours since day 1, 00:00 (stage 29); null in older saves = a new day at 08:00.</summary>
    public double? WorldHours { get; set; }
    /// <summary>0.19: season key when saved ("spring" .. "winter"; information for the world list, the clock decides on load).</summary>
    public string Season { get; set; }
    /// <summary>0.37: building size version of the world (BuildingSizeRules.Version; 37, 0.39: 39 – also marks older buildings as paid at the old wood price); missing in older saves = 0 = converted once on load.</summary>
    public int BuildingSizes { get; set; }
    /// <summary>0.40: one stone wall (StoneWallRules.Version); missing in older saves = 0 = its walls are converted once on load.</summary>
    public int StoneWalls { get; set; }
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
    public bool WrapAround { get; set; }
    /// <summary>The world edge is ocean (K48).</summary>
    public string EdgeRule { get; set; } = "ocean";
    public float BiomeScale { get; set; } = 1f;
    public float WaterLevel { get; set; } = 0f;
    /// <summary>Hunger and thirst (0.11, chosen in "Neue Welt", default off there); missing in older saves = on.</summary>
    public bool NeedsEnabled { get; set; } = true;
    /// <summary>0.14 world option "Gegner": off/peaceful/normal/strong (EnemyModes); missing in older saves = null = peaceful.</summary>
    public string Enemies { get; set; }
    /// <summary>0.18 world option "Ereignisse": off/rare/normal/often (EventIntensities); missing in older saves = null = normal.</summary>
    public string Events { get; set; }
    /// <summary>0.19 world option "Jahreszeiten": world days of one season; missing in older saves = null = 3 (SeasonRules.DefaultSeasonDays).</summary>
    public int? SeasonDays { get; set; }
    /// <summary>0.30 world option "Arbeiter-Intelligenz": the workers' level at the start (0..2); missing in older saves = null = 2.</summary>
    public int? WorkerStart { get; set; }
    /// <summary>0.40 world option "Kartentyp": continent/inland_sea/islands (Game.MapTypes); missing in older saves = null = continent.</summary>
    public string MapType { get; set; }
    /// <summary>0.19 server setting: damage between player factions at war (null/false = off; --pvp=on overrides).</summary>
    public bool? Pvp { get; set; }

    /// <summary>0.40: the terrain generator of this world (the one place that turns the settings into terrain).</summary>
    public World.WorldGenerator NewGenerator() => new(Seed, Width, Height, Game.MapTypes.Parse(MapType));
}

/// <summary>mod_manifest.json – active mods (empty in the prototype).</summary>
public sealed class ModManifest
{
    public List<string> Mods { get; set; } = new();
    public bool NativePluginsAllowed { get; set; }
}

/// <summary>
/// players/local.json – character and camera state of the local player. Guests of a host or
/// dedicated server are stored the same way as players/&lt;PlayerId&gt;.json (position, facing, inventory).
/// </summary>
public sealed class PlayerState
{
    /// <summary>Camera focus (world coordinates). Saves from 0.1 only have this.</summary>
    public double FocusX { get; set; }
    public double FocusZ { get; set; }
    public float Yaw { get; set; } = 0.6f;
    public float Pitch { get; set; } = 55f;
    public float Distance { get; set; } = 85f;

    /// <summary>Character position (world coordinates); null in saves from 0.1.</summary>
    public double? PlayerX { get; set; }
    public double? PlayerZ { get; set; }
    /// <summary>Character rotation around the vertical axis in radians (0 = north).</summary>
    public float Facing { get; set; }

    /// <summary>Inventory slots (concept 6.7); null in saves before 0.3, which then get the start kit.</summary>
    public List<Game.SlotData> Inventory { get; set; }

    /// <summary>0.34: the hero's weapon and tool slots (GearRules); null in older saves = axe and pickaxe move in from the inventory.</summary>
    public List<Game.SlotData> Gear { get; set; }

    /// <summary>Food and water (stage 19); null in saves before 0.6 = full.</summary>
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
    public bool Recovered { get; init; }
}
