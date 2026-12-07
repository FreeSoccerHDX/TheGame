using System;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.35 terrain levels: a world saved with an older generator is converted once when its owner loads it
// (single player, host, dedicated server; src/Game/TerrainMigration.cs, GameAuthority.TerrainMigration.cs):
// backup first, then the conversion, then a notice once the game runs. The save stores generator version 3.
public partial class Main
{
    /// <summary>Notice of the last conversion, shown when the game is ready (null = none).</summary>
    string _terrainNotice;

    /// <summary>The report of the conversion of the world loaded last (tests), or null.</summary>
    public TerrainMigrationReport TerrainConversion { get; private set; }

    /// <summary>Authority side (from InitVillage, after InitTerrain): converts a world saved before 0.35 once.</summary>
    void ConvertOldTerrain(GameAuthority authority, SaveInfo save)
    {
        _terrainNotice = null;
        TerrainConversion = null;
        if (save?.Meta == null || save.Meta.GeneratorVersion >= WorldGenerator.Version) return;
        int old = save.Meta.GeneratorVersion;
        string backup = null;
        try
        {
            SaveSystem.WaitForWrites("terrain");
            var (b, _) = WorldBackups.Create(save.FolderPath, TerrainMigrationRules.BackupReason, GameSettings.Current.BackupsKept);
            backup = b.FileName;
        }
        catch (Exception e)
        {
            GD.PushWarning($"[terrain] backup before the 0.35 terrain failed: {e.Message}");
        }
        var report = authority.ConvertTerrain035();
        save.Meta.GeneratorVersion = WorldGenerator.Version;
        TerrainConversion = report;
        _terrainNotice = TerrainMigrationRules.NoticeText(report, backup);
        GD.Print($"[terrain] world '{save.Meta.Name}' converted from generator {old} to {WorldGenerator.Version}: {report}; backup {backup ?? "none"}");
    }

    /// <summary>Single player: the hero of an older world who now stands on a cliff or in the water steps beside it.</summary>
    void MoveHeroAfterConversion(PlayerState player, GameAuthority authority)
    {
        if (TerrainConversion == null || player?.PlayerX is not double x || player.PlayerZ is not double z || authority?.GroundAt == null) return;
        bool InBuilding(double px, double pz) => authority.Buildings.Near(px, pz, 6).Exists(b => b.Level == 0 && b.GetFootprint().DistanceTo(px, pz) < PlayerCharacter.Radius);
        if (TerrainMigrationRules.SafeSpot(authority.GroundAt, x, z, InBuilding, 40) is not { } spot) return;
        player.PlayerX = spot.X; // the view starts there and reports it to the authority with its first move
        player.PlayerZ = spot.Z;
        GD.Print(FormattableString.Invariant($"[terrain] hero moved off the cliff: ({x:0.0}, {z:0.0}) -> ({spot.X:0.0}, {spot.Z:0.0})"));
    }

    /// <summary>The game is ready: the conversion notice, once.</summary>
    void ShowTerrainNotice()
    {
        if (_terrainNotice == null || _args.Has("shots") && !_args.Has("terrain-notice")) return;
        _overlay.ShowInfo(TerrainMigrationRules.NoticeTitle, _terrainNotice);
        if (_world != null) _world.InputEnabled = false;
        _terrainNotice = null;
    }
}
