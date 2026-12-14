using System;
using System.Linq;

namespace Gnomeworks.Game;

// Map types ("Kartentyp" in "Neue Welt"): the large-scale shape of a world. The type is part of the world
// (world_config.json "mapType", WorldInfo.MapType for clients, server.json "mapType" / --map for a new server world).
// The shapes themselves are in src/World/WorldGeneratorMaps.cs.

/// <summary>Large-scale shape of a world.</summary>
public enum MapType
{
    /// <summary>Land with lakes, surrounded by ocean.</summary>
    Continent,
    /// <summary>A large open sea in the middle, land all around it.</summary>
    InlandSea,
    /// <summary>Several big islands, each with room for a village and more.</summary>
    BigIslands,
    /// <summary>Many small islands; the start island has room for a village.</summary>
    SmallIslands,
    /// <summary>Land full of brooks and rivers that join on their way to the sea.</summary>
    Rivers,
    /// <summary>Long mountain ridges, broad valleys between them and high plateaus above.</summary>
    MountainValleys,
    /// <summary>Two large land masses with a sea between them.</summary>
    TwoContinents,
    /// <summary>Four large land masses with seas between them.</summary>
    FourContinents,
}

/// <summary>Keys (saves, network, server), German names and descriptions of the map types.</summary>
public static class MapTypes
{
    public static readonly MapType[] All = Enum.GetValues<MapType>();

    /// <summary>Smallest side (m) of a world of this type: the sea at the edge and the shape itself need room.</summary>
    public static int MinSize(MapType t) => t switch
    {
        MapType.Continent => 2048,
        MapType.BigIslands or MapType.MountainValleys or MapType.TwoContinents => 6000,
        MapType.FourContinents => 8000,
        _ => 4096,
    };

    /// <summary>Does the world option "Landbrücken" matter for this type?</summary>
    public static bool HasLandBridges(MapType t) => t is MapType.TwoContinents or MapType.FourContinents;

    public static string Key(MapType t) => t switch
    {
        MapType.InlandSea => "inland_sea",
        MapType.BigIslands => "big_islands",
        MapType.SmallIslands => "small_islands",
        MapType.Rivers => "rivers",
        MapType.MountainValleys => "mountain_valleys",
        MapType.TwoContinents => "two_continents",
        MapType.FourContinents => "four_continents",
        _ => "continent",
    };

    public static string Label(MapType t) => t switch
    {
        MapType.InlandSea => "Mittelmeer",
        MapType.BigIslands => "Große Inseln",
        MapType.SmallIslands => "Kleine Inseln",
        MapType.Rivers => "Flussland",
        MapType.MountainValleys => "Gebirgstäler",
        MapType.TwoContinents => "Zwei Kontinente",
        MapType.FourContinents => "Vier Kontinente",
        _ => "Kontinent",
    };

    /// <summary>One sentence for the dialog.</summary>
    public static string Description(MapType t) => t switch
    {
        MapType.InlandSea => "Ein großes, offenes Meer in der Mitte und ringsum Land – du startest an seiner Küste.",
        MapType.BigIslands => "Mehrere große Inseln im Ozean, jede mit Platz für ein Dorf und mehr.",
        MapType.SmallIslands => "Viele kleine Inseln im Ozean – nur deine Startinsel ist groß genug für ein ganzes Dorf.",
        MapType.Rivers => "Bäche und breite Ströme fließen von den Bergen ins Meer; hinüber kommst du durch Bäche, an Furten oder auf Stegen.",
        MapType.MountainValleys => "Lange Bergketten, dazwischen breite Täler und hohe Plateaus zum Bauen, verbunden durch Pässe und Rampen.",
        MapType.TwoContinents => "Zwei große Landmassen, getrennt durch ein breites Meer.",
        MapType.FourContinents => "Vier große Landmassen mit viel Meer dazwischen.",
        _ => "Eine große Landmasse mit Seen und Gebirgen, außen herum Ozean.",
    };

    /// <summary>The type of a key or German name; null, empty and unknown = continent.</summary>
    public static MapType Parse(string text) => TryParse(text, out var t) ? t : MapType.Continent;

    /// <summary>False for an unknown text (server switches report it); empty is the continent.</summary>
    public static bool TryParse(string text, out MapType type)
    {
        type = MapType.Continent;
        string s = (text ?? "").Trim();
        if (s.Length == 0) return true;
        foreach (var t in All)
            if (string.Equals(s, Key(t), StringComparison.OrdinalIgnoreCase) || string.Equals(s, Label(t), StringComparison.OrdinalIgnoreCase))
            {
                type = t;
                return true;
            }
        return false;
    }

    /// <summary>The keys for a message ("continent, inland_sea, …").</summary>
    public static string Keys => string.Join(", ", All.Select(Key));
}
