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
    /// <summary>
    /// 0.38: the parts of the notice of this load's conversions (0.35 terrain, 0.37 sizes, …), shown as ONE dialog when
    /// the game is ready (WorldUpgradeNotice; empty = none).
    /// </summary>
    readonly System.Collections.Generic.List<UpgradeNoticeSection> _upgradeNotice = new();

    /// <summary>The report of the conversion of the world loaded last (tests), or null.</summary>
    public TerrainMigrationReport TerrainConversion { get; private set; }

    /// <summary>Authority side (from InitVillage, after InitTerrain): converts a world saved before 0.35 once.</summary>
    void ConvertOldTerrain(GameAuthority authority, SaveInfo save)
    {
        _upgradeNotice.Clear(); // the first conversion step of a load (InitVillage) starts a new notice
        TerrainConversion = null;
        if (save?.Meta == null || save.Meta.GeneratorVersion >= WorldGenerator.Version) return;
        int old = save.Meta.GeneratorVersion;
        string backup = null;
        LoadStep("Sicherung vor dem Gelände-Umbau …", 0.65f); // 0.39 (MainLoading.cs)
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
        LoadStep("Stelle altes Gelände um …", 0.7f); // 0.39
        var report = authority.ConvertTerrain035();
        save.Meta.GeneratorVersion = WorldGenerator.Version;
        TerrainConversion = report;
        _upgradeNotice.Add(TerrainMigrationRules.Section(report, backup));
        GD.Print($"[terrain] world '{save.Meta.Name}' converted from generator {old} to {WorldGenerator.Version}: {report}; backup {backup ?? "none"}");
    }

    /// <summary>Single player: the hero of an older world who now stands on a cliff or in the water steps beside it.</summary>
    void MoveHeroAfterConversion(PlayerState player, GameAuthority authority)
    {
        if (TerrainConversion == null || player?.PlayerX is not double x || player.PlayerZ is not double z || authority?.GroundAt == null) return;
        bool InBuilding(double px, double pz) => authority.Buildings.Near(px, pz, 6).Exists(b => b.Level == 0 && b.GetFootprint().DistanceTo(px, pz) < PlayerCharacter.Radius);
        if (TerrainMigrationRules.SafeSpot(authority.GroundAt, x, z, InBuilding, 40, solid: (px, pz) => authority.InMineFill(px, pz, PlayerCharacter.Radius)) is not { } spot) return;
        player.PlayerX = spot.X; // the view starts there and reports it to the authority with its first move
        player.PlayerZ = spot.Z;
        GD.Print(FormattableString.Invariant($"[terrain] hero moved off the cliff: ({x:0.0}, {z:0.0}) -> ({spot.X:0.0}, {spot.Z:0.0})"));
    }

    /// <summary>The game is ready: the notice of all conversions of this load, once (0.38: one combined dialog).</summary>
    void ShowTerrainNotice() => ShowUpgradeNotice();

    void ShowUpgradeNotice()
    {
        if (_upgradeNotice.Count == 0 || _args.Has("shots") && !_args.Has("terrain-notice")) return;
        ShowUpgradeNotice(_upgradeNotice);
        if (_world != null) _world.InputEnabled = false;
        _upgradeNotice.Clear();
    }

    /// <summary>0.38: the combined notice for these sections (also the tour).</summary>
    void ShowUpgradeNotice(System.Collections.Generic.IReadOnlyList<UpgradeNoticeSection> sections)
    {
        _overlay.ShowNotice(WorldUpgradeNotice.Title, WorldUpgradeNotice.Summary(sections), WorldUpgradeNotice.DetailBlocks(sections));
    }
}
