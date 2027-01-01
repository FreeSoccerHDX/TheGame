using Godot;

namespace Gnomeworks.World;

/// <summary>Shared materials: terrain (Texture2DArray of the 8 ground textures) and water.</summary>
public static class TerrainMaterials
{
    // Order must match the material constants in WorldGenerator.
    static readonly string[] GroundFiles =
    {
        "ground_00_gras", "ground_01_waldboden", "ground_02_trockengras", "ground_03_sand",
        "ground_04_fels", "ground_05_schnee", "ground_06_erde", "ground_07_dschungel",
    };

    const string TextureDir = "res://assets/textures/";
    const int TextureSize = 512;

    static ShaderMaterial _terrain;
    static ShaderMaterial _water;

    public static ShaderMaterial Terrain => _terrain ??= CreateTerrain();
    public static ShaderMaterial Water => _water ??= CreateWater();

    static ShaderMaterial CreateTerrain()
    {
        SeasonLook.EnsureGlobals(); // 0.19: the terrain shader reads the season's tint and snow
        var images = new Godot.Collections.Array<Image>();
        foreach (var name in GroundFiles) images.Add(LoadImage(TextureDir + name + ".png"));
        var array = new Texture2DArray();
        var err = array.CreateFromImages(images);
        System.GC.KeepAlive(images); // the engine only gets a raw pointer (MeshSurfaces.cs)
        if (err != Error.Ok) GD.PushError($"[terrain] Texture2DArray failed: {err}");

        var mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/terrain.gdshader") };
        mat.SetShaderParameter("ground_tex", array);
        mat.SetShaderParameter("macro_noise", ImageTexture.CreateFromImage(LoadImage(TextureDir + "noise.png")));
        return mat;
    }

    static ShaderMaterial CreateWater()
    {
        var mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/water.gdshader") };
        mat.SetShaderParameter("normal_tex", ImageTexture.CreateFromImage(LoadImage(TextureDir + "water_normal.png")));
        return mat;
    }

    /// <summary>Loads an imported texture as an uncompressed RGBA8 image with mipmaps.</summary>
    static Image LoadImage(string path)
    {
        Image img = Gnomeworks.Core.ModAssets.GameImage(path) // stage 45: asset packs first
            ?? (ResourceLoader.Exists(path) ? GD.Load<Texture2D>(path)?.GetImage() : null);
        if (img == null)
        {
            // Not imported yet (fresh checkout without the editor): read the PNG directly.
            string file = ProjectSettings.GlobalizePath(path);
            if (System.IO.File.Exists(file)) img = Image.LoadFromFile(file);
        }
        if (img == null)
        {
            GD.PushError($"[terrain] missing texture {path}");
            img = Image.CreateEmpty(TextureSize, TextureSize, false, Image.Format.Rgba8);
            img.Fill(new Color(1f, 0f, 1f));
        }
        if (img.IsCompressed()) img.Decompress();
        if (img.GetFormat() != Image.Format.Rgba8) img.Convert(Image.Format.Rgba8);
        if (!img.HasMipmaps()) img.GenerateMipmaps();
        return img;
    }
}
