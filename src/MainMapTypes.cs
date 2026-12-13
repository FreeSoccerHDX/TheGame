using System;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;

namespace ModularSandbox;

// 0.40 map types on the dedicated server: --map=<type> or "mapType" of server.json for a world the server creates.
public partial class Main
{
    /// <summary>Sets the map type of a new server world; an unknown name is reported and gives a continent, a world too small for the type grows to its minimum.</summary>
    static void ServerMapType(WorldConfig config, string text)
    {
        if (!MapTypes.TryParse(text, out var map))
            GD.PushWarning($"[server] unknown map type '{text}', creating a continent (known: {MapTypes.Keys})");
        config.MapType = MapTypes.Key(map);
        int min = MapTypes.MinSize(map);
        if (config.Width >= min && config.Height >= min) return;
        config.Width = Math.Max(config.Width, min);
        config.Height = Math.Max(config.Height, min);
        GD.Print($"[server] map type {config.MapType} needs at least {min} x {min} m: the world gets {config.Width} x {config.Height}");
    }
}
