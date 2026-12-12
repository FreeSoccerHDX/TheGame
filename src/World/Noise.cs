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

#if CORE_TESTS
    /// <summary>0.38: evaluations of <see cref="Noise"/> / <see cref="NoiseD"/> on this thread (CoreTests build only):
    /// a load-independent cost measure for the terrain cost test.</summary>
    [ThreadStatic] public static long Evaluations, EvaluationsD;
#endif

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
#if CORE_TESTS
        Evaluations++;
#endif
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

    static readonly double[] GradX = { 1, -1, 1, -1, 1.41421356, -1.41421356, 0, 0 };
    static readonly double[] GradZ = { 1, 1, -1, -1, 0, 0, 1.41421356, -1.41421356 };

    /// <summary>0.35: <see cref="Noise"/> with its partial derivatives (d/dx, d/dz) for the terrain levels.</summary>
    public double NoiseD(double x, double z, out double dx, out double dz)
    {
#if CORE_TESTS
        EvaluationsD++;
#endif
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
        double du = 30 * xf * xf * (xf - 1) * (xf - 1);
        double dv = 30 * zf * zf * (zf - 1) * (zf - 1);
        int a = _p[xi] + zi;
        int b = _p[xi + 1] + zi;
        int h00 = _p[a] & 7, h10 = _p[b] & 7, h01 = _p[a + 1] & 7, h11 = _p[b + 1] & 7;
        double n00 = GradX[h00] * xf + GradZ[h00] * zf;
        double n10 = GradX[h10] * (xf - 1) + GradZ[h10] * zf;
        double n01 = GradX[h01] * xf + GradZ[h01] * (zf - 1);
        double n11 = GradX[h11] * (xf - 1) + GradZ[h11] * (zf - 1);
        double nx0 = n00 + u * (n10 - n00);
        double nx1 = n01 + u * (n11 - n01);
        double ax0 = GradX[h00] + u * (GradX[h10] - GradX[h00]) + du * (n10 - n00);
        double ax1 = GradX[h01] + u * (GradX[h11] - GradX[h01]) + du * (n11 - n01);
        double az0 = GradZ[h00] + u * (GradZ[h10] - GradZ[h00]);
        double az1 = GradZ[h01] + u * (GradZ[h11] - GradZ[h01]);
        dx = ax0 + v * (ax1 - ax0);
        dz = az0 + v * (az1 - az0) + dv * (nx1 - nx0);
        return nx0 + v * (nx1 - nx0);
    }

    /// <summary>0.35: <see cref="Fbm"/> with its partial derivatives (with respect to x and z as passed in).</summary>
    public double FbmD(double x, double z, int octaves, out double dx, out double dz)
    {
        double sum = 0, amp = 1, norm = 0, freq = 1, sx = 0, sz = 0;
        for (int i = 0; i < octaves; i++)
        {
            sum += NoiseD(x * freq + i * 31.7, z * freq - i * 17.3, out double nx, out double nz) * amp;
            sx += nx * amp * freq;
            sz += nz * amp * freq;
            norm += amp;
            amp *= 0.5;
            freq *= 2.0;
        }
        dx = sx / norm;
        dz = sz / norm;
        return sum / norm;
    }

    /// <summary>
    /// 0.35: ridged multifractal like <see cref="Ridged"/>, with its partial derivatives; the octave weight saturates
    /// smoothly instead of being clamped, so the gradient has no jumps (the terrain levels measure distances with it).
    /// </summary>
    public double RidgedD(double x, double z, int octaves, out double dx, out double dz)
    {
        double sum = 0, amp = 0.5, norm = 0, freq = 1, weight = 1, wx = 0, wz = 0, sx = 0, sz = 0;
        for (int i = 0; i < octaves; i++)
        {
            double raw = NoiseD(x * freq + i * 19.1, z * freq + i * 7.7, out double nx, out double nz);
            double sign = raw < 0 ? -1 : 1;
            double n = 1.0 - Math.Abs(raw);
            double ndx = -sign * nx * freq, ndz = -sign * nz * freq;
            double n2 = n * n, n2x = 2 * n * ndx, n2z = 2 * n * ndz;
            double n3 = n2 * weight, n3x = n2x * weight + n2 * wx, n3z = n2z * weight + n2 * wz;
            sum += n3 * amp;
            sx += n3x * amp;
            sz += n3z * amp;
            norm += amp;
            // Soft saturation of 2·n at 1 (C1): linear below 0.75, a quadratic shoulder up to 1.25, then 1.
            double y = n3 * 2.0, k;
            if (y < 0.75) { weight = y; k = 1; }
            else if (y < 1.25) { weight = y - (y - 0.75) * (y - 0.75); k = 1 - 2 * (y - 0.75); }
            else { weight = 1; k = 0; }
            wx = 2.0 * n3x * k;
            wz = 2.0 * n3z * k;
            amp *= 0.5;
            freq *= 2.0;
        }
        dx = sx / norm;
        dz = sz / norm;
        return sum / norm;
    }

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
