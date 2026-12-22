using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

// Many units (0.12, docs/PERFORMANCE.md). Godot-free numbers and the compact position format
// shared by the authority (GameAuthority.UnitSim.cs) and the clients (ClientMirror).

/// <summary>Distances of the unit simulation level of detail, the network interest area and the view.</summary>
public static class UnitLod
{
    /// <summary>A unit within this distance of any player runs the full simulation (paths, separation, every tick).</summary>
    public const double ActiveRadius = 200;
    /// <summary>A fully simulated unit falls back to the coarse simulation beyond this distance of every player (hysteresis).</summary>
    public const double CoarseRadius = 230;
    /// <summary>A client receives positions and state changes of units within this distance of its player.</summary>
    public const double InterestRadius = 190;
    /// <summary>
    /// 0.47.1: a client also receives peaceful units (no wolves, bandits) up to here around its hero and its camera, state and
    /// position once a second: as far as the graphics presets draw gnomes (400 m), so guests see what the host sees.
    /// </summary>
    public const double FarInterestRadius = 400;
    /// <summary>Within this distance positions go out with every sync (5 a second), farther ones once a second.</summary>
    public const double FastSyncRadius = 64;
    /// <summary>Seconds between two coarse steps of a far unit.</summary>
    public const double CoarseInterval = 1.0;
    /// <summary>Coarse walking covers this share of the straight distance per second of walking (detours, slopes).</summary>
    public const double CoarseSpeedFactor = 0.85;
    /// <summary>Units are drawn within this distance of the camera (beyond: nothing).</summary>
    public const float DrawRadius = 180f;
}

/// <summary>
/// Compact binary form of unit positions (UnitPosesEvent): version byte, count, then per pose the id
/// (zig-zag delta to the previous id), X and Z in centimetres (zig-zag delta to the previous pose),
/// facing (1/256 turn), velocity (sbyte, 1/20 m/s) and activity. About 10 bytes per pose instead of ~110 in JSON.
/// </summary>
public static class UnitPoseCodec
{
    const byte Version = 1;

    public static byte[] Encode(IReadOnlyList<UnitPose> poses)
    {
        var buf = new List<byte>(8 + (poses?.Count ?? 0) * 12) { Version };
        int n = poses?.Count ?? 0;
        WriteVar(buf, (ulong)n);
        long prevId = 0, prevX = 0, prevZ = 0;
        for (int i = 0; i < n; i++)
        {
            var p = poses[i];
            long x = (long)Math.Round(p.X * 100), z = (long)Math.Round(p.Z * 100);
            WriteVar(buf, Zig(p.Id - prevId));
            WriteVar(buf, Zig(x - prevX));
            WriteVar(buf, Zig(z - prevZ));
            prevId = p.Id;
            prevX = x;
            prevZ = z;
            float turn = p.Facing / MathF.Tau;
            buf.Add((byte)((int)MathF.Round((turn - MathF.Floor(turn)) * 256f) & 0xFF));
            buf.Add((byte)Speed(p.VX));
            buf.Add((byte)Speed(p.VZ));
            buf.Add((byte)p.Activity);
        }
        return buf.ToArray();
    }

    /// <summary>Decodes a buffer of <see cref="Encode"/>; damaged or unknown data gives what could be read (never throws).</summary>
    public static List<UnitPose> Decode(byte[] data)
    {
        var list = new List<UnitPose>();
        if (data == null || data.Length < 2 || data[0] != Version) return list;
        int at = 1;
        if (!ReadVar(data, ref at, out ulong count)) return list;
        long id = 0, x = 0, z = 0;
        for (ulong i = 0; i < count && i < 1_000_000; i++)
        {
            if (!ReadVar(data, ref at, out ulong did) || !ReadVar(data, ref at, out ulong dx) || !ReadVar(data, ref at, out ulong dz) || at + 4 > data.Length) break;
            id += Unzig(did);
            x += Unzig(dx);
            z += Unzig(dz);
            float facing = data[at] / 256f * MathF.Tau;
            if (facing > MathF.PI) facing -= MathF.Tau;
            float vx = (sbyte)data[at + 1] / 20f, vz = (sbyte)data[at + 2] / 20f;
            var act = (UnitActivity)data[at + 3];
            at += 4;
            list.Add(new UnitPose(id, x / 100.0, z / 100.0, facing, vx, vz, act));
        }
        return list;
    }

    static sbyte Speed(float v) => float.IsFinite(v) ? (sbyte)Math.Clamp((int)MathF.Round(v * 20f), -127, 127) : (sbyte)0;

    static ulong Zig(long v) => (ulong)((v << 1) ^ (v >> 63));
    static long Unzig(ulong v) => (long)(v >> 1) ^ -(long)(v & 1);

    static void WriteVar(List<byte> buf, ulong v)
    {
        while (v >= 0x80)
        {
            buf.Add((byte)(v | 0x80));
            v >>= 7;
        }
        buf.Add((byte)v);
    }

    static bool ReadVar(byte[] data, ref int at, out ulong v)
    {
        v = 0;
        for (int shift = 0; shift < 64; shift += 7)
        {
            if (at >= data.Length) return false;
            byte b = data[at++];
            v |= (ulong)(b & 0x7F) << shift;
            if (b < 0x80) return true;
        }
        return false;
    }
}
