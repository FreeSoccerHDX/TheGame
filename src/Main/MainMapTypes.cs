using System;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks;

// Map types on the dedicated server: --map=<type> / --land-bridges=on|off or "mapType" / "landBridges" of server.json for a
// world the server creates.
public partial class Main
{
    /// <summary>Sets the map type of a new server world; an unknown name is reported and gives a continent, a world too small for the type grows to its minimum.</summary>
    static void ServerMapType(WorldConfig config, string text, string bridges, bool bridgesDefault)
    {
        if (!MapTypes.TryParse(text, out var map))
            GD.PushWarning($"[server] unknown map type '{text}', creating a continent (known: {MapTypes.Keys})");
        config.MapType = MapTypes.Key(map);
        config.LandBridges = bridges?.Trim().ToLowerInvariant() switch { null or "" => bridgesDefault, "0" or "off" or "false" or "no" => false, _ => true };
        int min = MapTypes.MinSize(map);
        if (config.Width >= min && config.Height >= min) return;
        config.Width = Math.Max(config.Width, min);
        config.Height = Math.Max(config.Height, min);
        GD.Print($"[server] map type {config.MapType} needs at least {min} x {min} m: the world gets {config.Width} x {config.Height}");
    }
}
