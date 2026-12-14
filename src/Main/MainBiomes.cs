using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks;

/// <summary>Biomes for the player: a short text when the hero enters another region, the ground line of building windows.</summary>
public partial class Main
{
    Biome? _heroBiome;
    double _biomeTimer;
    /// <summary>Last text about an entered biome (tests).</summary>
    string _biomeText = "";

    /// <summary>A game started (BindVillage).</summary>
    void BindBiomes()
    {
        _heroBiome = null;
        _biomeTimer = 0;
        var gen = _world?.Generator;
        GroundSection.BiomeAt = gen == null ? null : gen.Biomes.At;
    }

    /// <summary>Names the biome once the hero has been in it for a moment (walking along a border says nothing).</summary>
    void TickBiomes(double delta)
    {
        var p = _world?.Player;
        var gen = _world?.Generator;
        if (p == null || gen == null || p.InCave) return;
        var now = gen.Biomes.At(p.WorldX, p.WorldZ);
        if (_heroBiome == null) _heroBiome = now; // the start says nothing
        if (now == _heroBiome)
        {
            _biomeTimer = 0;
            return;
        }
        _biomeTimer += delta;
        if (_biomeTimer < 1.5) return;
        _heroBiome = now;
        _biomeTimer = 0;
        _biomeText = $"{BiomeRules.Name(now)} – {BiomeRules.Hint(now)}";
        _hud?.Toast(_biomeText);
    }
}
