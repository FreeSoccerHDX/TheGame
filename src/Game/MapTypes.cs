using System;
using System.Linq;

namespace ModularSandbox.Game;

// 0.40 map types ("Kartentyp" in "Neue Welt"): the large-scale shape of a world. The type is part of the world
// (world_config.json "mapType", WorldInfo.MapType for clients, server.json "mapType" / --map for a new server world);
// a missing or unknown key is the continent, so every older world keeps its terrain. The shapes themselves are in
// src/World/WorldGeneratorMaps.cs.

/// <summary>0.40: large-scale shape of a world.</summary>
public enum MapType
{
    /// <summary>Land with lakes, surrounded by ocean (every world before 0.40).</summary>
    Continent = 0,
    /// <summary>A large sea in the middle with small and big islands, land all around it.</summary>
    InlandSea = 1,
    /// <summary>Many islands of different sizes in an ocean.</summary>
    Islands = 2,
}

/// <summary>0.40: keys (saves, network, server), German names and descriptions of the map types.</summary>
public static class MapTypes
{
    public static readonly MapType[] All = { MapType.Continent, MapType.InlandSea, MapType.Islands };

    /// <summary>Smallest side (m) of a world of this type: the sea ring, the land ring and the inner sea need room.</summary>
    public static int MinSize(MapType t) => t == MapType.Continent ? 0 : 4096;

    public static string Key(MapType t) => t switch { MapType.InlandSea => "inland_sea", MapType.Islands => "islands", _ => "continent" };

    public static string Label(MapType t) => t switch { MapType.InlandSea => "Mittelmeer", MapType.Islands => "Inselwelt", _ => "Kontinent" };

    public static string Description(MapType t) => t switch
    {
        MapType.InlandSea => "Ein großes Meer in der Mitte, ringsum Land. Im Meer liegen kleine und große Inseln. Du startest an der Küste.",
        MapType.Islands => "Viele kleine und große Inseln im Ozean. Du startest auf einer großen Insel mit Platz für ein Dorf.",
        _ => "Große Landmassen mit Seen, außen herum Ozean. Viel Platz für weite Wege zu Fuß.",
    };

    /// <summary>The type of a key or German name; null, empty and unknown = continent (saves and servers before 0.40).</summary>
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

    /// <summary>The keys for a message ("continent, inland_sea, islands").</summary>
    public static string Keys => string.Join(", ", All.Select(Key));
}
