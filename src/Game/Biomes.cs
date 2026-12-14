using System;

namespace Gnomeworks.Game;

// The biomes: the one source of truth for what a region is and what it does. Godot-free (tools/CoreTests).
//   BiomeMap (BiomeMap.cs)      which biome lies at (x, z)
//   BiomeRules (this file)      growth, water, weather zone, map colour, sounds, names
//   Vegetation (Vegetation.cs)  trees, bushes, rocks and trails of each biome

/// <summary>Region type of the land. Water, beaches and mountains are shapes of the ground inside a biome.</summary>
public enum Biome : byte { Grassland = 0, Forest = 1, Jungle = 2, Savanna = 3, Desert = 4, Snow = 5 }

/// <summary>Plants of the 4 m tree grid. The value is also the decoration layer (TileBuilder; 2 = rocks, 3 = stumps).</summary>
public enum TreeKind : byte
{
    Conifer = 0, Broadleaf = 1,
    /// <summary>Savanna: a flat umbrella crown on a forked trunk.</summary>
    Umbrella = 4,
    Jungle = 5, Palm = 6, JungleBush = 7, Fern = 8, Cactus = 9, DryShrub = 10,
    /// <summary>Conifer of the snow land with snow on its branches.</summary>
    SnowConifer = 11,
}

/// <summary>What a plant is: its resource (data/resources.json) and its size at scale 1 (metres).</summary>
public sealed record TreeKindInfo(TreeKind Kind, string Resource, float TrunkRadius, float CrownRadius, float Height, bool Bush = false, bool Conifer = false);

public static class TreeKinds
{
    /// <summary>Decoration layers of plants, rocks and stumps.</summary>
    public const int LayerCount = 12, RockLayer = 2, StumpLayer = 3;

    public static readonly TreeKindInfo[] All =
    {
        new(TreeKind.Conifer, ResourceDatabase.ConiferTree, 0.26f, 1.6f, 6.6f, Conifer: true),
        new(TreeKind.Broadleaf, ResourceDatabase.BroadleafTree, 0.30f, 1.75f, 5.9f),
        new(TreeKind.Umbrella, "resource.tree.savanna", 0.28f, 2.6f, 5.6f),
        new(TreeKind.Jungle, "resource.tree.jungle", 0.34f, 2.1f, 8.2f),
        new(TreeKind.Palm, "resource.tree.palm", 0.22f, 1.6f, 6.6f),
        new(TreeKind.JungleBush, "resource.bush.jungle", 0.30f, 1.2f, 1.7f, Bush: true),
        new(TreeKind.Fern, "resource.bush.fern", 0.22f, 1.1f, 1.2f, Bush: true),
        new(TreeKind.Cactus, "resource.bush.cactus", 0.28f, 0.8f, 2.9f, Bush: true),
        new(TreeKind.DryShrub, "resource.bush.dry", 0.18f, 0.8f, 1.0f, Bush: true),
        new(TreeKind.SnowConifer, ResourceDatabase.ConiferTree, 0.26f, 1.6f, 6.6f, Conifer: true),
    };

    static readonly TreeKindInfo[] ByValue = Index();

    static TreeKindInfo[] Index()
    {
        var a = new TreeKindInfo[LayerCount];
        Array.Fill(a, All[1]);
        foreach (var i in All) a[(int)i.Kind] = i;
        return a;
    }

    public static TreeKindInfo Of(TreeKind k) => ByValue[Math.Min((int)k, LayerCount - 1)];
    /// <summary>True if the number names a plant layer (not rocks or stumps).</summary>
    public static bool IsPlantLayer(int layer) => layer >= 0 && layer < LayerCount && layer != RockLayer && layer != StumpLayer;
    /// <summary>A kind that can be planted (saved worlds are checked with it).</summary>
    public static bool Plantable(TreeKind k) => IsPlantLayer((int)k) && !Of(k).Bush;
    /// <summary>The node is a bush (no tree: woodcutters leave it alone, it yields sticks).</summary>
    public static bool IsBush(ResourceDef def) => def != null && def.Id.StartsWith("resource.bush.", StringComparison.Ordinal);
}

/// <summary>What the biomes do. Every factor and text of a biome is here and nowhere else.</summary>
public static class BiomeRules
{
    public const int Count = 6;
    public static readonly Biome[] All = { Biome.Grassland, Biome.Forest, Biome.Jungle, Biome.Savanna, Biome.Desert, Biome.Snow };

    /// <summary>Height (m) of the ice on frozen water: just above the water, below every "dry land" limit (no building, no planting).</summary>
    public const float IceLevel = 0.08f;
    /// <summary>Deeper water (m) never freezes: rivers (up to 4 m), small lakes and the coast do, the seas between lands stay open.</summary>
    public const float IceMaxDepth = 4.2f;

    public static string Name(Biome b) => b switch
    {
        Biome.Forest => "Wald",
        Biome.Jungle => "Dschungel",
        Biome.Savanna => "Savanne",
        Biome.Desert => "Wüste",
        Biome.Snow => "Schneeland",
        _ => "Grasland",
    };

    /// <summary>One line about the biome: entering it, map legend.</summary>
    public static string Hint(Biome b) => b switch
    {
        Biome.Forest => "Viel Holz, Bäume wachsen schnell",
        Biome.Jungle => "Sehr dicht, Bäume wachsen sehr schnell",
        Biome.Savanna => "Trocken: Bäume wachsen sehr langsam",
        Biome.Desert => "Keine Bäume, Brunnen geben kaum Wasser",
        Biome.Snow => "Immer Winter: Wasser ist gefroren, Felder wachsen nicht",
        _ => "Guter Boden für Felder, viele Felsen",
    };

    // ---------------------------------------------------------------- growth

    /// <summary>
    /// Growth speed of a planted tree or wild sapling (1 = FoodRules.SaplingGrowSeconds, 0 = cannot be planted).
    /// <paramref name="conifer"/>: the sapling's kind.
    /// </summary>
    public static double TreeGrowth(Biome b, bool conifer) => b switch
    {
        Biome.Forest => 1.25,
        Biome.Jungle => conifer ? 0.5 : 1.5,
        Biome.Savanna => 0.25,
        Biome.Desert => 0.0,
        Biome.Snow => conifer ? 0.4 : 0.15,
        _ => 1.0,
    };

    /// <summary>The tree a sapling becomes here: the region's own shape.</summary>
    public static TreeKind Planted(Biome b, bool conifer) => b switch
    {
        Biome.Savanna when !conifer => TreeKind.Umbrella,
        Biome.Jungle when !conifer => TreeKind.Jungle,
        Biome.Snow when conifer => TreeKind.SnowConifer,
        _ => conifer ? TreeKind.Conifer : TreeKind.Broadleaf,
    };

    /// <summary>Growth speed of crops from the ground alone (times the season, see <see cref="CropGrowth"/>).</summary>
    public static double SoilGrowth(Biome b) => b switch
    {
        Biome.Forest => 0.9,
        Biome.Jungle => 1.1,
        Biome.Savanna => 0.5,
        Biome.Desert => 0.15,
        Biome.Snow => 0.0,
        _ => 1.0,
    };

    /// <summary>Growth speed of crops here in a season; hot regions know no winter.</summary>
    public static double CropGrowth(Biome b, int season) =>
        SoilGrowth(b) * (b is Biome.Jungle or Biome.Savanna or Biome.Desert ? 1.0 : SeasonRules.CropGrowth(season));

    /// <summary>Output of a well (1 = VillageRules.WellWaterPerSecond).</summary>
    public static double WellOutput(Biome b) => b == Biome.Desert ? 0.1 : 1.0;

    public const string TextNoTrees = "In der Wüste wachsen keine Bäume";
    public const string TextIce = "Auf Eis kann nicht gebaut werden";

    static string Percent(double f) => $"{(int)Math.Round(f * 100)} %";

    static string SpeedWord(double f) => f switch
    {
        <= 0 => "gar nicht",
        < 0.35 => "sehr langsam",
        < 0.8 => "langsam",
        < 1.2 => "normal",
        < 1.4 => "schnell",
        _ => "sehr schnell",
    };

    /// <summary>"Boden: Savanne – Bäume wachsen sehr langsam (25 %)".</summary>
    public static string TreeLine(Biome b)
    {
        double leaf = TreeGrowth(b, false), needle = TreeGrowth(b, true);
        if (Math.Max(leaf, needle) <= 0) return $"Boden: {Name(b)} – hier wachsen keine Bäume";
        return Math.Abs(leaf - needle) < 1e-9
            ? $"Boden: {Name(b)} – Bäume wachsen {SpeedWord(leaf)} ({Percent(leaf)})"
            : $"Boden: {Name(b)} – Laubbäume {Percent(leaf)}, Nadelbäume {Percent(needle)} Wachstum";
    }

    /// <summary>"Boden: Savanne – Getreide wächst langsam (50 %)".</summary>
    public static string CropLine(Biome b)
    {
        double f = SoilGrowth(b);
        return f <= 0 ? $"Boden: {Name(b)} – hier wächst kein Getreide" : $"Boden: {Name(b)} – Getreide wächst {SpeedWord(f)} ({Percent(f)})";
    }

    /// <summary>"Boden: Wüste – der Brunnen gibt nur 10 % Wasser".</summary>
    public static string WellLine(Biome b)
    {
        double f = WellOutput(b);
        return f < 1 ? $"Boden: {Name(b)} – der Brunnen gibt nur {Percent(f)} Wasser" : $"Boden: {Name(b)} – der Brunnen gibt volles Wasser";
    }

    /// <summary>
    /// What the ground means for a building (build preview, building window), or null if the biome does not matter to it.
    /// <paramref name="bad"/>: worth a warning colour.
    /// </summary>
    public static string BuildingLine(string def, Biome b, out bool bad)
    {
        bad = false;
        switch (def)
        {
            case FoodRules.Forester:
                bad = Math.Max(TreeGrowth(b, false), TreeGrowth(b, true)) < 0.8;
                return TreeLine(b);
            case FoodRules.Field:
                bad = SoilGrowth(b) < 0.8;
                return CropLine(b);
            case VillageRules.Well:
                bad = WellOutput(b) < 1;
                return WellLine(b);
            default:
                return null;
        }
    }

    // ---------------------------------------------------------------- weather, wildlife, map

    public static WeatherZone Zone(Biome b) => b switch
    {
        Biome.Jungle => WeatherZone.Wet,
        Biome.Savanna => WeatherZone.Dry,
        Biome.Desert => WeatherZone.Desert,
        Biome.Snow => WeatherZone.Cold,
        _ => WeatherZone.Temperate,
    };

    /// <summary>Snow on the ground of a weather zone (0..1): always in the snow land, never in hot regions, else by the season.</summary>
    public static double SnowCover(WeatherZone zone, double season) => zone switch
    {
        WeatherZone.Cold => 1.0,
        WeatherZone.Dry or WeatherZone.Wet or WeatherZone.Desert => 0.0,
        _ => season,
    };

    /// <summary>Wolves live in the cold and temperate regions.</summary>
    public static bool Wolves(Biome b) => b is Biome.Forest or Biome.Grassland or Biome.Snow;
    /// <summary>Trees a wolf pack needs around it (times the normal number): the snow land is open.</summary>
    public static double WolfCoverFactor(Biome b) => b == Biome.Snow ? 0.25 : 1.0;

    /// <summary>Map colour (0..1).</summary>
    public static (float R, float G, float B) MapColor(Biome b) => b switch
    {
        Biome.Forest => (0.20f, 0.41f, 0.19f),
        Biome.Jungle => (0.05f, 0.31f, 0.21f),
        Biome.Savanna => (0.80f, 0.66f, 0.28f),
        Biome.Desert => (0.94f, 0.82f, 0.56f),
        Biome.Snow => (0.93f, 0.95f, 0.98f),
        _ => (0.49f, 0.66f, 0.29f),
    };
}
