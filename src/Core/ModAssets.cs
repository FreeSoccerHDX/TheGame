using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.Core;

/// <summary>
/// Asset packs of the active mods at runtime (roadmap stage 45). The files are user files, not Godot
/// imports: images via Image.LoadFromFile, sounds via AudioStreamOggVorbis/AudioStreamWav.LoadFromFile,
/// models via GltfDocument. Lookups follow the mod load order (<see cref="AssetTable"/>); a missing or
/// broken file logs a German warning and the next pack or the game's own asset is used. Results are
/// cached; nothing here throws for a bad file. Main thread only.
/// </summary>
public static class ModAssets
{
    /// <summary>Test mods shipped with the tools (tools/testmods_assets); the tour step "assetpacks" switches them on for itself.</summary>
    public const string TestModsFolder = "res://tools/testmods_assets";

    static List<string> _warnings = new();
    static readonly HashSet<string> Warned = new(StringComparer.Ordinal);
    static readonly Dictionary<string, Texture2D> Textures = new(StringComparer.Ordinal);
    static readonly Dictionary<string, Image> Images = new(StringComparer.Ordinal);
    static readonly Dictionary<string, Node3D> ModelTemplates = new(StringComparer.Ordinal);
    static readonly Dictionary<string, AudioStream> Streams = new(StringComparer.Ordinal);
    static readonly Dictionary<string, StandardMaterial3D> Materials = new(StringComparer.Ordinal);

    static AssetTable Table
    {
        get
        {
            _ = ModLoader.Mods; // loads the mods (and with them the packs) on first use
            return AssetPackRegistry.Table;
        }
    }

    /// <summary>0.49: another object after the packs changed (models made before may look different now).</summary>
    public static object Version => Table;

    /// <summary>Number of active asset packs.</summary>
    public static int Count => Table.Packs.Count;

    /// <summary>
    /// Extra mod folders: --mods-extra=DIR[,DIR]. (The tour step "assetpacks" adds tools/testmods_assets itself
    /// with ModLoader.AddTestFolder and switches it off again, so other steps never see the example pack.)
    /// </summary>
    public static List<string> ExtraFolders(CmdArgs args)
    {
        var list = new List<string>();
        foreach (var d in (args.Get("mods-extra") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            list.Add(Path.GetFullPath(d));
        return list;
    }

    /// <summary>Builds the packs of the loaded mods (called by <see cref="ModLoader"/> after resolving them).</summary>
    internal static void Init(IReadOnlyList<LoadedMod> mods, List<string> warnings)
    {
        _warnings = warnings ?? new List<string>();
        var packs = new List<AssetPack>();
        foreach (var m in mods ?? Array.Empty<LoadedMod>())
        {
            string folder = m.Source?.Folder;
            var rel = new List<string>();
            try
            {
                string root = string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, AssetRules.Folder);
                if (root != null && Directory.Exists(root))
                    rel.AddRange(Directory.GetFiles(root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                _warnings.Add($"{m.Id}: Asset-Ordner kann nicht gelesen werden ({e.Message})");
            }
            int before = _warnings.Count;
            var pack = AssetRules.Build(m.Id, m.Manifest.Name, m.Manifest.Version, folder, m.Source?.ManifestJson, rel, File.ReadAllBytes, _warnings, f => new FileInfo(f).Length);
            for (int i = before; i < _warnings.Count; i++) GD.PushWarning($"[mods] {_warnings[i]}");
            if (pack != null) packs.Add(pack);
        }
        AssetPackRegistry.Table = new AssetTable(packs);
        AssetPackRegistry.Active = packs.Select(p => p.Ref).ToList();
        GD.Print($"[mods] assets: {packs.Count} packs ({AssetRules.ListText(AssetPackRegistry.Active)})");
    }

    static void Warn(string text)
    {
        if (!Warned.Add(text)) return;
        _warnings.Add(text);
        GD.PushWarning($"[mods] {text}");
    }

    static bool Valid(string file)
    {
        try
        {
            using var f = File.OpenRead(file);
            var head = new byte[16];
            int n = f.Read(head, 0, head.Length);
            return AssetRules.LooksValid(file, head.Take(n).ToArray());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Frees the cached model templates and drops the cached textures and sounds (at exit: no leaks).</summary>
    public static void Release()
    {
        foreach (var t in ModelTemplates.Values)
            if (GodotObject.IsInstanceValid(t)) t.Free();
        ModelTemplates.Clear();
        Textures.Clear();
        Images.Clear();
        Streams.Clear();
        Materials.Clear();
    }

    // ---------------------------------------------------------------- images and icons

    static Image LoadImage(string file)
    {
        if (Images.TryGetValue(file, out var cached)) return cached;
        Image img = null;
        if (Valid(file))
        {
            var loaded = Image.LoadFromFile(file);
            if (loaded != null && !loaded.IsEmpty()) img = loaded;
        }
        if (img != null) Images[file] = img;
        return img;
    }

    static Texture2D LoadTexture(string file)
    {
        if (Textures.TryGetValue(file, out var cached) && GodotObject.IsInstanceValid(cached)) return cached;
        var img = LoadImage(file);
        var tex = img != null ? ImageTexture.CreateFromImage(img) : null;
        if (tex != null) Textures[file] = tex;
        return tex;
    }

    /// <summary>A pack's icon for an item or building (id map, then icons/&lt;file&gt;); null = use the game's.</summary>
    public static Texture2D Icon(string id, string iconFile)
    {
        if (Table.IsEmpty) return null;
        return AssetRules.FirstLoaded(Table.Icon(id, iconFile), LoadTexture, Warn, $"Icon {id ?? iconFile}");
    }

    /// <summary>A pack's replacement of a game image (e.g. res://assets/textures/ground_00_gras.png); null = use the game's.</summary>
    public static Image GameImage(string resPath)
    {
        if (Table.IsEmpty) return null;
        var img = AssetRules.FirstLoaded(Table.ForPath(resPath), LoadImage, Warn, $"Textur {Path.GetFileName(resPath)}");
        return img != null ? (Image)img.Duplicate() : null;
    }

    // ---------------------------------------------------------------- sounds and music

    static AudioStream LoadStream(string file)
    {
        if (Streams.TryGetValue(file, out var cached)) return cached;
        AudioStream s = null;
        if (Valid(file))
        {
            if (file.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase))
            {
                var ogg = AudioStreamOggVorbis.LoadFromFile(file);
                if (ogg != null && ogg.GetLength() > 0) s = ogg;
            }
            else
            {
                var options = new Godot.Collections.Dictionary();
                var wav = AudioStreamWav.LoadFromFile(file, options);
                GC.KeepAlive(options); // the engine only gets a raw pointer (MeshSurfaces.cs)
                if (wav != null && wav.GetLength() > 0) s = wav;
                else s = AudioManager.ParseWav(File.ReadAllBytes(file));
            }
        }
        if (s != null) Streams[file] = s;
        return s;
    }

    /// <summary>
    /// The sound set of a sound id from the latest pack that has a loadable one (a set replaces the
    /// game's whole set); null = use the game's sounds.
    /// </summary>
    public static AudioStream[] Sounds(string soundId)
    {
        if (Table.IsEmpty) return null;
        foreach (var (_, files) in Table.Sounds(soundId))
        {
            var list = new List<AudioStream>();
            foreach (var f in files)
            {
                var s = AssetRules.FirstLoaded(new[] { f }, LoadStream, Warn, $"Sound {soundId}");
                if (s != null) list.Add(s);
            }
            if (list.Count > 0) return list.ToArray();
        }
        return null;
    }

    /// <summary>A pack's replacement of a game sound file (music, ambience); null = use the game's.</summary>
    public static AudioStream GameSound(string resPath)
    {
        if (Table.IsEmpty) return null;
        return AssetRules.FirstLoaded(Table.ForPath(resPath), LoadStream, Warn, $"Sound {Path.GetFileName(resPath)}");
    }

    // ---------------------------------------------------------------- models

    static Node3D LoadModel(string file)
    {
        if (ModelTemplates.TryGetValue(file, out var cached) && GodotObject.IsInstanceValid(cached)) return cached;
        if (!Valid(file)) return null;
        var doc = new GltfDocument();
        var state = new GltfState();
        var err = doc.AppendFromFile(file, state);
        if (err != Error.Ok) return null;
        var scene = doc.GenerateScene(state);
        if (scene is not Node3D root)
        {
            scene?.Free();
            return null;
        }
        if (!root.FindChildren("*", nameof(MeshInstance3D), true, false).Any())
        {
            root.Free();
            return null;
        }
        ModelTemplates[file] = root;
        return root;
    }

    /// <summary>
    /// A pack's model of a building (by its "model" value or id); a new instance (not in the tree)
    /// named "Model", or null = use the game's model (procedural or the plain box).
    /// </summary>
    public static Node3D BuildingModel(BuildingDef def)
    {
        if (def == null || Table.IsEmpty) return null;
        var template = AssetRules.FirstLoaded(Table.Model(def.Model, def.Id), LoadModel, Warn, $"Modell {def.Id}");
        if (template == null) return null;
        var copy = (Node3D)template.Duplicate();
        copy.Name = "Model";
        copy.SetMeta("mod_asset", true);
        return copy;
    }

    /// <summary>Lays a pack's texture for the building over every mesh of <paramref name="model"/> (no-op without one).</summary>
    public static void ApplyBuildingTexture(BuildingDef def, Node3D model)
    {
        if (def == null || model == null || Table.IsEmpty) return;
        var candidates = Table.BuildingTexture(def.Id);
        if (candidates.Count == 0) return;
        var tex = AssetRules.FirstLoaded(candidates, LoadTexture, Warn, $"Textur {def.Id}");
        if (tex == null) return;
        string key = candidates.First(c => Textures.TryGetValue(c.File, out var t) && t == tex).File;
        if (!Materials.TryGetValue(key, out var mat))
        {
            mat = new StandardMaterial3D { AlbedoTexture = tex, Uv1Triplanar = true, Uv1Scale = new Vector3(0.5f, 0.5f, 0.5f), Roughness = 0.9f };
            Materials[key] = mat;
        }
        foreach (var mesh in model.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
        {
            if (mesh.MaterialOverride is ShaderMaterial) continue; // flames, glow: keep
            mesh.MaterialOverride = mat;
        }
    }
}
