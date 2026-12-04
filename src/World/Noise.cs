using System;

namespace ModularSandbox.World;

/// <summary>SplitMix64: small, fast, deterministic RNG (independent of the .NET version).</summary>
public struct SplitMix64
{
    ulong _state;

    public SplitMix64(ulong seed) => _state = seed;

    public ulong Next()
    {
        ulong z = _state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    public double NextDouble() => (Next() >> 11) * (1.0 / (1UL << 53));

    public static ulong Mix(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>Position hash for deterministic placement (same input, same output, any thread).</summary>
    public static ulong Hash(long seed, long x, long z, long salt)
    {
        unchecked
        {
            ulong h = (ulong)seed * 0x9E3779B97F4A7C15UL;
            h ^= Mix((ulong)x * 0xC2B2AE3D27D4EB4FUL + 0x165667B19E3779F9UL);
            h ^= Mix((ulong)z * 0xD6E8FEB86659FD93UL + 0x27D4EB2F165667C5UL);
            h ^= Mix((ulong)salt * 0x94D049BB133111EBUL + 0x9E3779B97F4A7C15UL);
            return Mix(h);
        }
    }

    /// <summary>One of four 16-bit uniform values in [0, 1] taken from a hash.</summary>
    public static double Unit(ulong hash, int slot) => ((hash >> (slot * 16)) & 0xFFFF) / 65535.0;
}

/// <summary>Seeded 2D gradient noise (Perlin) with fBm and ridged variants. Output roughly in [-1, 1].</summary>
public sealed class Perlin2D
{
    readonly int[] _p = new int[512];
    readonly double _ox;
    readonly double _oz;

    public Perlin2D(ulong seed)
    {
        var rng = new SplitMix64(seed);
        for (int i = 0; i < 256; i++) _p[i] = i;
        for (int i = 255; i > 0; i--)
        {
            int j = (int)(rng.Next() % (ulong)(i + 1));
            (_p[i], _p[j]) = (_p[j], _p[i]);
        }
        for (int i = 0; i < 256; i++) _p[256 + i] = _p[i];
        _ox = rng.NextDouble() * 256.0;
        _oz = rng.NextDouble() * 256.0;
    }

    public double Noise(double x, double z)
    {
        x += _ox;
        z += _oz;
        double fx = Math.Floor(x);
        double fz = Math.Floor(z);
        int xi = (int)((long)fx & 255);
        int zi = (int)((long)fz & 255);
        double xf = x - fx;
        double zf = z - fz;
        double u = xf * xf * xf * (xf * (xf * 6 - 15) + 10);
        double v = zf * zf * zf * (zf * (zf * 6 - 15) + 10);
        int a = _p[xi] + zi;
        int b = _p[xi + 1] + zi;
        double n00 = Grad(_p[a], xf, zf);
        double n10 = Grad(_p[b], xf - 1, zf);
        double n01 = Grad(_p[a + 1], xf, zf - 1);
        double n11 = Grad(_p[b + 1], xf - 1, zf - 1);
        double nx0 = n00 + u * (n10 - n00);
        double nx1 = n01 + u * (n11 - n01);
        return nx0 + v * (nx1 - nx0);
    }

    static double Grad(int hash, double x, double z) => (hash & 7) switch
    {
        0 => x + z,
        1 => -x + z,
        2 => x - z,
        3 => -x - z,
        4 => x * 1.41421356,
        5 => -x * 1.41421356,
        6 => z * 1.41421356,
        _ => -z * 1.41421356,
    };

    /// <summary>Fractal Brownian motion, normalised by the amplitude sum.</summary>
    public double Fbm(double x, double z, int octaves, double lacunarity = 2.0, double gain = 0.5)
    {
        double sum = 0, amp = 1, norm = 0, freq = 1;
        for (int i = 0; i < octaves; i++)
        {
            sum += Noise(x * freq + i * 31.7, z * freq - i * 17.3) * amp;
            norm += amp;
            amp *= gain;
            freq *= lacunarity;
        }
        return sum / norm;
    }

    /// <summary>Ridged multifractal in [0, 1]: sharp crests for mountain ranges.</summary>
    public double Ridged(double x, double z, int octaves)
    {
        double sum = 0, amp = 0.5, norm = 0, freq = 1, weight = 1;
        for (int i = 0; i < octaves; i++)
        {
            double n = 1.0 - Math.Abs(Noise(x * freq + i * 19.1, z * freq + i * 7.7));
            n *= n;
            n *= weight;
            weight = Math.Clamp(n * 2.0, 0.0, 1.0);
            sum += n * amp;
            norm += amp;
            amp *= 0.5;
            freq *= 2.0;
        }
        return sum / norm;
    }
}
