using System;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

/// <summary>The biome below buildings, saplings and units (rules: src/Game/Biomes.cs).</summary>
public sealed partial class GameAuthority
{
    /// <summary>Biome at a point of the world (the generator's BiomeMap); null = grassland everywhere.</summary>
    public Func<double, double, Biome> BiomeAt { get; set; }

    Biome BiomeHere(double x, double z) => BiomeAt?.Invoke(x, z) ?? Biome.Grassland;
}
