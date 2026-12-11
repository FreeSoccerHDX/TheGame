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
public partial class Main
{
    /// <summary>Notice of the last size conversion, shown when the game is ready (null = none).</summary>
    string _sizeNotice;

    /// <summary>The report of the size conversion of the world loaded last (tests), or null.</summary>
    public BuildingSizeReport SizeConversion { get; private set; }

    /// <summary>Authority side (from InitVillage, after the 0.35 terrain conversion): gives the buildings of an older world their 0.37 size once.</summary>
    void ConvertOldBuildingSizes(GameAuthority authority, SaveInfo save)
    {
        _sizeNotice = null;
        SizeConversion = null;
        if (save?.Meta == null || save.Meta.BuildingSizes >= BuildingSizeRules.Version) return;
        bool any = authority.Buildings?.All.Any(b => BuildingSizeRules.Grew(b, BuildingDatabase.Get(b.Def), out _)) == true;
        if (!any)
        {
            save.Meta.BuildingSizes = BuildingSizeRules.Version; // nothing to convert (no village yet)
            return;
        }
        string backup = null;
        try
        {
            SaveSystem.WaitForWrites("sizes");
            var (b, _) = WorldBackups.Create(save.FolderPath, BuildingSizeRules.BackupReason, GameSettings.Current.BackupsKept);
            backup = b.FileName;
        }
        catch (Exception e)
        {
            GD.PushWarning($"[sizes] backup before the 0.37 building sizes failed: {e.Message}");
        }
        var report = authority.ConvertBuildingSizes037();
        save.Meta.BuildingSizes = BuildingSizeRules.Version;
        SizeConversion = report;
        string text = BuildingSizeRules.NoticeText(report, backup);
        // One dialog: after a 0.35 terrain conversion of the same load the size text follows the terrain text.
        if (_terrainNotice != null) _terrainNotice += "\n\n" + BuildingSizeRules.NoticeTitle + ":\n" + text;
        else _sizeNotice = text;
        GD.Print($"[sizes] world '{save.Meta.Name}' converted to the 0.37 building sizes: {report}; backup {backup ?? "none"}");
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

    /// <summary>The game is ready: the size notice, once.</summary>
    void ShowSizeNotice()
    {
        if (_sizeNotice == null || _args.Has("shots") && !_args.Has("terrain-notice")) return;
        _overlay.ShowInfo(BuildingSizeRules.NoticeTitle, _sizeNotice);
        if (_world != null) _world.InputEnabled = false;
        _sizeNotice = null;
    }
}
