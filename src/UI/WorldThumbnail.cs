using System;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.World;

namespace ModularSandbox.UI;

/// <summary>
/// Small map of a saved world around the hero (0.13 world list): 2 × 2 map chunks at 8 m per
/// pixel (2 km square), rendered off the main thread with the map's own renderer
/// (<see cref="MapTerrain"/>), the hero as a white dot. About 0.1–0.3 s per world.
/// </summary>
public static class WorldThumbnail
{
    const int Lod = 3, Chunks = 2, Px = MapTerrain.ChunkPx * Chunks;

    /// <summary>The picture, or null if it failed or was cancelled.</summary>
    public static async Task<ImageTexture> RenderAsync(SaveInfo save, CancellationToken token)
    {
        var player = SaveSystem.LoadPlayer(save);
        var c = save.Config;
        byte[] rgb;
        int mx, mz;
        try
        {
            (rgb, mx, mz) = await Task.Run(() => Render(c, player, token), token);
        }
        catch (Exception e) when (e is OperationCanceledException or TaskCanceledException)
        {
            return null;
        }
        catch (Exception e)
        {
            GD.PushWarning($"[menu] thumbnail of {save.FolderName} failed: {e.Message}");
            return null;
        }
        if (rgb == null || token.IsCancellationRequested) return null;
        var img = Image.CreateFromData(Px, Px, false, Image.Format.Rgb8, rgb);
        // Hero: white dot with a dark ring.
        for (int dz = -5; dz <= 5; dz++)
            for (int dx = -5; dx <= 5; dx++)
            {
                int x = mx + dx, z = mz + dz, d2 = dx * dx + dz * dz;
                if (x < 0 || z < 0 || x >= Px || z >= Px || d2 > 25) continue;
                img.SetPixel(x, z, d2 <= 10 ? Colors.White : new Color(0.05f, 0.08f, 0.1f));
            }
        return ImageTexture.CreateFromImage(img);
    }

    static (byte[] Rgb, int X, int Z) Render(WorldConfig c, PlayerState player, CancellationToken token)
    {
        var gen = new WorldGenerator(c.Seed, c.Width, c.Height);
        double x, z;
        if (player != null)
        {
            x = player.PlayerX ?? player.FocusX;
            z = player.PlayerZ ?? player.FocusZ;
        }
        else (x, z) = gen.FindSpawn();
        double chunkM = MapTerrain.ChunkPx * (double)(1 << Lod);
        int cx0 = (int)Math.Floor(x / chunkM - 0.5), cz0 = (int)Math.Floor(z / chunkM - 0.5);
        var rgb = new byte[Px * Px * 3];
        for (int j = 0; j < Chunks; j++)
            for (int i = 0; i < Chunks; i++)
            {
                var (biome, res, _) = MapTerrain.Render(gen, Lod, cx0 + i, cz0 + j, token);
                if (biome == null) return (null, 0, 0);
                int n = MapTerrain.ChunkPx;
                for (int py = 0; py < n; py++)
                    for (int px = 0; px < n; px++)
                    {
                        int s = py * n + px;
                        int d = ((j * n + py) * Px + i * n + px) * 3;
                        float a = res[s * 4 + 3] / 255f;
                        for (int k = 0; k < 3; k++)
                            rgb[d + k] = (byte)Math.Clamp((int)(biome[s * 3 + k] * (1 - a) + res[s * 4 + k] * a + 0.5f), 0, 255);
                    }
            }
        double mpp = 1 << Lod;
        return (rgb, (int)((x - cx0 * chunkM) / mpp), (int)((z - cz0 * chunkM) / mpp));
    }
}
