using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks;

// A world saved with another version of the terrain generator gets the new ground when its owner loads it
// (GameAuthority.NewGround.cs); the player reads one short notice when the game is ready.
public partial class Main
{
    /// <summary>The world loaded last got new ground (its report), or null.</summary>
    public GameAuthority.NewGroundReport NewGround { get; private set; }
    bool _newGroundNotice;

    /// <summary>From InitVillage, after InitTerrain.</summary>
    void AdoptTerrain(GameAuthority authority, SaveInfo save)
    {
        NewGround = null;
        _newGroundNotice = false;
        if (save?.Meta == null || save.Meta.GeneratorVersion == WorldGenerator.Version) return;
        LoadStep("Setze das Dorf auf das neue Gelände …", 0.7f);
        NewGround = authority.AdoptNewGround();
        _newGroundNotice = true;
        GD.Print($"[terrain] world '{save.Meta.Name}': generator {save.Meta.GeneratorVersion} -> {WorldGenerator.Version}: {NewGround}");
        save.Meta.GeneratorVersion = WorldGenerator.Version;
    }

    /// <summary>The hero of such a world stands beside a cliff or the water, not in it.</summary>
    void MoveHeroToNewGround(PlayerState player, GameAuthority authority)
    {
        if (NewGround == null || player?.PlayerX is not double x || player.PlayerZ is not double z) return;
        if (authority.NewGroundSpot(x, z, VillageRules.DefaultTeam) is not { } spot) return;
        player.PlayerX = spot.X;
        player.PlayerZ = spot.Z;
    }

    /// <summary>Once after such a load; not in test runs with pictures unless <paramref name="always"/>.</summary>
    void ShowNewGroundNotice(bool always = false)
    {
        if (!_newGroundNotice || !always && _args.Has("shots")) return;
        _newGroundNotice = false;
        _overlay.ShowNotice("Neues Gelände", "Diese Version erzeugt die Landschaft neu. Gebäude und Arbeiter stehen an ihrem alten Platz auf dem neuen Boden; "
            + "Rampen, eingeebnete Flächen, gefällte Bäume und abgebaute Felsen sind zurückgesetzt.", System.Array.Empty<(string, System.Collections.Generic.IReadOnlyList<string>)>());
        if (_world != null) _world.InputEnabled = false;
    }
}
