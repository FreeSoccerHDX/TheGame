using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.42 (playtest: "the map renders too often and keeps no long or session-wide cache"): the finished terrain chunks of
/// the map (<see cref="MapTerrain"/>) on disk, one folder per world look (generator version, seed, size, map type, land
/// bridges, render version, game version) in "MapCache" next to the save folder. A chunk is read back instead of being
/// rendered again – in the next session, after loading the world again, or when the in-memory cache dropped it. Chunks
/// that a terrain edit (ramp, path, levelling) reaches are never stored: they always come fresh from the generator.
/// Files are written to a temporary name and moved into place, so a reader never sees half a file. Read and written on
/// the map's background threads. Old folders are pruned (at most <see cref="KeepWorlds"/>, none older than 60 days).
/// </summary>
public sealed class MapTileCache
{
    /// <summary>Bump when MapTerrain.Render draws differently: older files are not read any more.</summary>
    public const int RenderVersion = 2; // 0.49: ore colours from VeinRules.MapMinShare only
    public const int KeepWorlds = 12;
    const uint Magic = 0x434D5747; // "GWMC"

    /// <summary>Folder of this world's chunks (null = no disk cache, e.g. no save folder yet).</summary>
    public string Dir { get; }

    int _hits, _misses, _writes, _failures;
    public int Hits => _hits;
    public int Misses => _misses;
    public int Writes => _writes;
    public int Failures => _failures;

    static bool _pruned;

    MapTileCache(string dir) => Dir = dir;

    /// <summary>Key of a world's map look (main thread: reads the game version).</summary>
    public static string KeyOf(WorldGenerator gen) =>
        $"g{WorldGenerator.Version}_s{gen.Seed}_{gen.Width}x{gen.Depth}_{gen.Map}_{(gen.LandBridges ? 1 : 0)}_r{RenderVersion}_v{Core.SaveSystem.GameVersion()}";

    /// <summary>The disk cache of a world, or one that keeps nothing when there is no save folder.</summary>
    public static MapTileCache For(WorldGenerator gen)
    {
        string root = Root();
        if (root == null) return new MapTileCache(null);
        string dir = Path.Combine(root, Safe(KeyOf(gen)));
        try
        {
            Directory.CreateDirectory(dir);
            Directory.SetLastWriteTimeUtc(dir, DateTime.UtcNow); // pruning keeps the worlds played last
            if (!_pruned)
            {
                _pruned = true;
                Prune(root, dir);
            }
            return new MapTileCache(dir);
        }
        catch (Exception e)
        {
            Godot.GD.PushWarning($"[map] no disk cache in {dir}: {e.Message}");
            return new MapTileCache(null);
        }
    }

    /// <summary>"MapCache" next to the save folder (user://MapCache in a normal game, beside --saves in tests).</summary>
    public static string Root()
    {
        string saves = Core.SaveSystem.Root;
        if (string.IsNullOrEmpty(saves)) return null;
        string parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(saves));
        return string.IsNullOrEmpty(parent) ? null : Path.Combine(parent, "MapCache");
    }

    static string Safe(string key) => string.Concat(key.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.' ? c : '-'));

    static void Prune(string root, string keep)
    {
        try
        {
            var dirs = new DirectoryInfo(root).GetDirectories().OrderByDescending(d => d.LastWriteTimeUtc).ToList();
            int kept = 0;
            foreach (var d in dirs)
            {
                bool mine = string.Equals(d.FullName.TrimEnd('\\', '/'), keep.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
                if (mine || (kept < KeepWorlds - 1 && d.LastWriteTimeUtc > DateTime.UtcNow.AddDays(-60)))
                {
                    if (!mine) kept++;
                    continue;
                }
                d.Delete(true);
            }
        }
        catch (Exception e)
        {
            Godot.GD.PushWarning($"[map] cache pruning failed: {e.Message}");
        }
    }

    string FileOf(int lod, int x, int z) => Path.Combine(Dir, $"{lod}_{x}_{z}.bin");

    /// <summary>A stored chunk (background thread); false = not there or unreadable (then it is rendered).</summary>
    public bool TryLoad(int lod, int x, int z, int px, out byte[] biome, out byte[] res, out byte[] ore)
    {
        biome = res = ore = null;
        if (Dir == null) return false;
        string file = FileOf(lod, x, z);
        try
        {
            if (!File.Exists(file))
            {
                System.Threading.Interlocked.Increment(ref _misses);
                return false;
            }
            using var fs = File.OpenRead(file);
            using var br = new BinaryReader(fs);
            if (br.ReadUInt32() != Magic || br.ReadInt32() != px) throw new InvalidDataException("header");
            using var z0 = new DeflateStream(fs, CompressionMode.Decompress);
            biome = ReadAll(z0, px * px * 3);
            res = ReadAll(z0, px * px * 4);
            ore = ReadAll(z0, px * px * 4);
            System.Threading.Interlocked.Increment(ref _hits);
            return true;
        }
        catch (Exception)
        {
            System.Threading.Interlocked.Increment(ref _failures);
            biome = res = ore = null;
            try { File.Delete(file); } catch (Exception) { }
            return false;
        }
    }

    static byte[] ReadAll(Stream s, int n)
    {
        var buf = new byte[n];
        int at = 0;
        while (at < n)
        {
            int got = s.Read(buf, at, n - at);
            if (got <= 0) throw new EndOfStreamException();
            at += got;
        }
        return buf;
    }

    /// <summary>Stores a rendered chunk (background thread); failures only cost the next render.</summary>
    public void Store(int lod, int x, int z, int px, byte[] biome, byte[] res, byte[] ore)
    {
        if (Dir == null || biome == null || res == null || ore == null) return;
        string file = FileOf(lod, x, z);
        string tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var fs = File.Create(tmp))
            {
                using var bw = new BinaryWriter(fs, System.Text.Encoding.UTF8, leaveOpen: true);
                bw.Write(Magic);
                bw.Write(px);
                bw.Flush();
                using var z0 = new DeflateStream(fs, CompressionLevel.Fastest, leaveOpen: true);
                z0.Write(biome);
                z0.Write(res);
                z0.Write(ore);
            }
            File.Move(tmp, file, overwrite: true);
            System.Threading.Interlocked.Increment(ref _writes);
        }
        catch (Exception)
        {
            System.Threading.Interlocked.Increment(ref _failures);
            try { File.Delete(tmp); } catch (Exception) { }
        }
    }
}
