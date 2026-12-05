using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox;

// Enemies and combat in the game flow (0.14): the world option "Gegner" goes to the authority when a world
// opens. Old worlds without the option (world_config.json from 0.13 or earlier) count as "Friedlich":
// only shy wolves appear, so an existing colony is never raided by surprise after the update.
// The test modes (--shots, --mp-test, --village-sites-only) spawn nothing on their own; the combat tour
// and MP steps place enemies with DebugSpawnEnemyCommand.
public partial class Main
{
    void InitCombat(GameAuthority authority, SaveInfo save, bool testSites)
    {
        authority.EnemyMode = EnemyModes.Parse(save.Config.Enemies);
        authority.EnemySpawning = !testSites && !_args.Has("no-enemies");
        GD.Print($"[combat] enemies {EnemyModes.Key(authority.EnemyMode)}{(save.Config.Enemies == null ? " (old world: peaceful)" : "")}; "
            + $"spawning {(authority.EnemySpawning ? "on" : "off (test)")}");
    }
}
