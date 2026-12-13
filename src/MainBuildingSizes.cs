using System;
using System.Linq;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox;

// 0.37 bigger buildings: a world saved before 0.37 is converted once when its owner loads it (single player, host,
// dedicated server; src/Game/BuildingSizes.cs, GameAuthority.BuildingSizes.cs): backup first, then the conversion,
// then a notice once the game runs. metadata.json stores "buildingSizes": 37 afterwards.
// 0.39: the version is 39 now. A world of 0.37/0.38 (37) only gets the two new sizes (Kriegsakademie, Holzfällerhütte), an
// older one everything in one step; every building of both is marked as paid at the old wood price (BuildPrices39.cs).
// 0.40: version 40, the portal (6×3).
public partial class Main
{
    /// <summary>The report of the size conversion of the world loaded last (tests), or null.</summary>
    public BuildingSizeReport SizeConversion { get; private set; }

    /// <summary>Authority side (from InitVillage, after the 0.35 terrain conversion): gives the buildings of an older world today's sizes once.</summary>
    void ConvertOldBuildingSizes(GameAuthority authority, SaveInfo save)
    {
        SizeConversion = null;
        if (save?.Meta == null || save.Meta.BuildingSizes >= BuildingSizeRules.Version) return;
        int from = save.Meta.BuildingSizes;
        if (BuildingSizeRules.PaidOldPrices(from)) BuildPriceRules.MarkOldPrices(authority.Buildings?.All); // 0.40: a world of 0.39 already paid the new prices
        bool any = authority.Buildings?.All.Any(b => BuildingSizeRules.Grew(b, BuildingDatabase.Get(b.Def), out _, from)) == true;
        if (!any)
        {
            save.Meta.BuildingSizes = BuildingSizeRules.Version; // nothing to convert (no village yet)
            return;
        }
        string backup = null;
        LoadStep("Sicherung vor dem Gebäude-Umbau …", 0.8f); // 0.39 (MainLoading.cs)
        try
        {
            SaveSystem.WaitForWrites("sizes");
            var (b, _) = WorldBackups.Create(save.FolderPath, BuildingSizeRules.BackupReasonFor(from), GameSettings.Current.BackupsKept);
            backup = b.FileName;
        }
        catch (Exception e)
        {
            GD.PushWarning($"[sizes] backup before the new building sizes failed: {e.Message}");
        }
        LoadStep("Stelle Gebäudegrößen um …", 0.85f); // 0.39
        var report = authority.ConvertBuildingSizes(from);
        save.Meta.BuildingSizes = BuildingSizeRules.Version;
        SizeConversion = report;
        _upgradeNotice.Add(BuildingSizeRules.Section(report, backup, from)); // 0.38: one dialog with the terrain part (MainTerrainMigration.cs)
        GD.Print($"[sizes] world '{save.Meta.Name}' converted from building sizes {from} to {BuildingSizeRules.Version}: {report}; backup {backup ?? "none"}");
    }

    /// <summary>Single player: the hero of an older world who now stands inside a grown building steps out beside it.</summary>
    void MoveHeroOutOfBuildings(PlayerState player, GameAuthority authority)
    {
        if (SizeConversion == null || player?.PlayerX is not double x || player.PlayerZ is not double z) return;
        if (authority?.OutOfBuildings(x, z) is not { } spot) return;
        player.PlayerX = spot.X;
        player.PlayerZ = spot.Z;
        GD.Print(FormattableString.Invariant($"[sizes] hero moved out of a grown building: ({x:0.0}, {z:0.0}) -> ({spot.X:0.0}, {spot.Z:0.0})"));
    }

    /// <summary>The game is ready: 0.38 the size part is in the one combined notice (ShowUpgradeNotice).</summary>
    void ShowSizeNotice() => ShowUpgradeNotice();
}
