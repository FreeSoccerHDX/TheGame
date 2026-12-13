using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox;

// 0.40 one stone wall: the walls of an older world are converted once when its owner loads it (src/Game/StoneWalls40.cs;
// single player, host, dedicated server). metadata.json stores "stoneWalls": 40 afterwards.
public partial class Main
{
    /// <summary>The stone wall conversion of the world loaded last (tests).</summary>
    public StoneWallRules.Report WallConversion { get; private set; }

    void ConvertOldStoneWalls(GameAuthority authority, SaveInfo save)
    {
        WallConversion = default;
        if (save?.Meta == null) return;
        int from = save.Meta.StoneWalls;
        WallConversion = StoneWallRules.Convert(authority.Buildings, from);
        save.Meta.StoneWalls = StoneWallRules.Version;
        if (WallConversion.Walls + WallConversion.Walks > 0)
            GD.Print($"[walls] world '{save.Meta.Name}': {WallConversion.Walls} stone walls and {WallConversion.Walks} wall walks are the one walkable stone wall now (from version {from})");
    }
}
