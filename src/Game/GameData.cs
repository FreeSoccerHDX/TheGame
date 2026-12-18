using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace Gnomeworks.Game;

// CONTRACT. Owner: game-core agent. Godot-dependent loader for the data files and icons.

/// <summary>
/// Loads res://data/items.json, resources.json, balancing.json and recipes.json (read with FileAccess, no
/// import needed) and item icons from res://assets/icons/ (Image.LoadFromFile on the
/// globalized path, so new PNGs work without a Godot import step). Main thread only.
/// </summary>
public static class GameData
{
    public const string DataFolder = "res://data/";
    public const string IconFolder = "res://assets/icons/";
    const string PlaceholderIcon = "placeholder.png";
    const int GeneratedIconSize = 64;

    static readonly Dictionary<string, Texture2D> IconCache = new(StringComparer.Ordinal);
    static Texture2D _placeholder;

    public static bool Loaded { get; private set; }

    /// <summary>Loads all data files once; logs and keeps defaults when a file is missing or broken.</summary>
    public static void LoadAll()
    {
        if (Loaded) return;
        Loaded = true;

        LoadFile("items.json", json =>
        {
            ItemDatabase.LoadFromJson(json);
            ReportWarnings("items.json", ItemDatabase.Warnings);
        });
        LoadFile("resources.json", json =>
        {
            ResourceDatabase.LoadFromJson(json);
            ReportWarnings("resources.json", ResourceDatabase.Warnings);
        });
        LoadFile("balancing.json", json => Balancing.Current = Balancing.FromJson(json));
        LoadFile("recipes.json", json =>
        {
            RecipeDatabase.LoadFromJson(json);
            ReportWarnings("recipes.json", RecipeDatabase.Warnings);
        });

        LoadFile("buildings.json", json =>
        {
            BuildingDatabase.LoadFromJson(json);
            ReportWarnings("buildings.json", BuildingDatabase.Warnings);
        });
        LoadFile("entities.json", json =>
        {
            EntityDatabase.LoadFromJson(json);
            ReportWarnings("entities.json", EntityDatabase.Warnings);
        });
        LoadFile("ages.json", TechDatabase.LoadAgesFromJson); // 0.12: research and ages (Tech.cs)
        LoadFile("enemies.json", EnemyDatabase.LoadFromJson); // 0.14: enemies and combat (Combat.cs)
        LoadFile("troops.json", json =>
        {
            TroopDatabase.LoadFromJson(json); // 0.44: troop kinds (Troops44.cs)
            ReportWarnings("troops.json", TroopDatabase.Warnings);
        });
        LoadFile("caves.json", CaveDatabase.LoadFromJson); // 0.16: caves, room generator, bosses (Caves.cs)
        LoadFile(OnboardDatabase.FileName, json =>
        {
            OnboardDatabase.LoadFromJson(json); // 0.44: task list and first-time tips (Onboarding44.cs)
            ReportWarnings(OnboardDatabase.FileName, OnboardDatabase.Warnings);
        });
        LoadFile("factions.json", FactionDatabase.LoadFromJson); // 0.17: NPC factions and settlements (Factions.cs)
        LoadFile("events.json", json =>
        {
            EventDatabase.LoadFromJson(json); // 0.17: events and chains (WorldEvents.cs)
            ReportWarnings("events.json", EventDatabase.Warnings);
            ReportWarnings("events.json", EventDatabase.CheckReferences());
        });
        LoadFile("techs.json", json =>
        {
            TechDatabase.LoadTechsFromJson(json);
            ReportWarnings("ages.json/techs.json", TechDatabase.Warnings);
        });
        LoadFile("attributes.json", AttributeDatabase.LoadFromJson); // 0.16: attribute schema (Attributes.cs)
        LoadFile("runes.json", json =>
        {
            RuneDatabase.LoadFromJson(json); // 0.16: runes (Runes.cs)
            ReportWarnings("runes.json", RuneDatabase.Warnings);
        });
        LoadFile("equipment.json", json =>
        {
            EquipmentDatabase.LoadFromJson(json); // 0.16: hero equipment (Equipment.cs)
            ReportWarnings("equipment.json", EquipmentDatabase.Warnings);
        });
        LoadFile("skills.json", json =>
        {
            SkillDatabase.LoadFromJson(json); // 0.16: levels, skill trees, abilities (HeroSkills.cs)
            ReportWarnings("skills.json", SkillDatabase.Warnings);
        });
        LoadFile("wiki.json", json => // 0.42: help wiki, after buildings, items and recipes (Wiki.cs)
        {
            WikiDatabase.LoadFromJson(json);
            ReportWarnings("wiki.json", WikiDatabase.Warnings);
        });
        CheckReferences();
        GD.Print($"[data] {ItemDatabase.All.Count} items, {ResourceDatabase.All.Count} resources, " +
                 $"{RecipeDatabase.All.Count} recipes, {Balancing.Current.InventorySlots} slots, mode {Balancing.Current.ResourceMode}");
    }

    /// <summary>0.18: loads every data file again (the mod manager switched the active mods for a world or a join).</summary>
    public static void Reload()
    {
        Loaded = false;
        ClearIconCache();
        LoadAll();
    }

    /// <summary>0.16: an icon file of assets/icons by name (abilities; cached), or a placeholder.</summary>
    public static Texture2D IconFile(string fileName)
    {
        string key = "file:" + (fileName ?? "");
        if (IconCache.TryGetValue(key, out var cached) && IsAlive(cached)) return cached;
        var texture = (string.IsNullOrWhiteSpace(fileName) ? null : Gnomeworks.Core.ModAssets.Icon(null, fileName) ?? LoadIcon(fileName)) ?? Placeholder(); // stage 45: asset packs first
        IconCache[key] = texture;
        return texture;
    }

    /// <summary>Icon of an item (cached). Unknown item or missing file: a generated placeholder texture.</summary>
    public static Texture2D Icon(string itemId)
    {
        string key = itemId ?? "";
        if (IconCache.TryGetValue(key, out var cached) && IsAlive(cached)) return cached;

        var def = ItemDatabase.Get(itemId);
        var texture = Gnomeworks.Core.ModAssets.Icon(key, def?.Icon) // stage 45: asset packs first (id, then icons/<file>)
            ?? (def != null && !string.IsNullOrWhiteSpace(def.Icon) ? LoadIcon(def.Icon) : null)
            ?? (key == VillageRules.Water ? LoadIcon("water.png") : null) // 0.13: the village water stock has no item
            ?? Placeholder();
        IconCache[key] = texture;
        return texture;
    }

    /// <summary>Forgets cached icons (e.g. after new PNGs were generated while the game runs).</summary>
    public static void ClearIconCache()
    {
        IconCache.Clear();
        _placeholder = null;
    }

    static void LoadFile(string name, Action<string> apply)
    {
        string path = DataFolder + name;
        try
        {
            if (!FileAccess.FileExists(path))
            {
                GD.PushError($"[data] {path} is missing, using defaults");
                return;
            }
            string json = FileAccess.GetFileAsString(path);
            if (string.IsNullOrEmpty(json))
            {
                var err = FileAccess.GetOpenError();
                GD.PushError($"[data] {path} could not be read ({err}), using defaults");
                return;
            }
            apply(Gnomeworks.Core.ModLoader.Merge(name, json));
        }
        catch (JsonException e)
        {
            GD.PushError($"[data] {path} is not valid JSON, using defaults: {e.Message}");
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or ArgumentException)
        {
            GD.PushError($"[data] {path} could not be loaded, using defaults: {e.Message}");
        }
    }

    static void ReportWarnings(string file, IReadOnlyList<string> warnings)
    {
        foreach (var w in warnings) GD.PushError($"[data] {file}: {w}");
    }

    /// <summary>Drops, the start kit and recipes must name known items; problems are logged, the game keeps going.</summary>
    static void CheckReferences()
    {
        foreach (var r in ResourceDatabase.All)
        {
            foreach (var d in r.PerUnit) CheckItem($"resources.json {r.Id}.perUnit", d.Item);
            foreach (var d in r.OnDepleted) CheckItem($"resources.json {r.Id}.onDepleted", d.Item);
        }
        foreach (var s in Balancing.Current.StartKit) CheckItem("balancing.json startKit", s.Item);
        foreach (var problem in RecipeDatabase.CheckReferences()) GD.PushError($"[data] recipes.json {problem}");
    }

    static void CheckItem(string where, string itemId)
    {
        if (ItemDatabase.Get(itemId) == null) GD.PushError($"[data] {where}: unknown item \"{itemId}\"");
    }

    /// <summary>
    /// Raw PNG via the globalized path first (works without a Godot import step); otherwise the
    /// imported texture through ResourceLoader (exported builds contain only imported textures).
    /// </summary>
    static Texture2D LoadIcon(string fileName)
    {
        string path = System.IO.Path.IsPathRooted(fileName) ? fileName : IconFolder + fileName; // mods: absolute path
        try
        {
            string global = ProjectSettings.GlobalizePath(path);
            if (System.IO.File.Exists(global))
            {
                var image = Image.LoadFromFile(global);
                if (image != null && !image.IsEmpty()) return ImageTexture.CreateFromImage(image);
            }
            return ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : null;
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            GD.PushWarning($"[data] icon {fileName} could not be loaded: {e.Message}");
            return null;
        }
    }

    /// <summary>placeholder.png from the icon folder, else a generated two-tone texture.</summary>
    static Texture2D Placeholder()
    {
        if (IsAlive(_placeholder)) return _placeholder;
        _placeholder = LoadIcon(PlaceholderIcon) ?? GeneratePlaceholder();
        return _placeholder;
    }

    /// <summary>Two-tone square: dark frame, lighter diagonal half (works without any file).</summary>
    static Texture2D GeneratePlaceholder()
    {
        const int n = GeneratedIconSize;
        var image = Image.CreateEmpty(n, n, false, Image.Format.Rgba8);
        var dark = new Color(0.22f, 0.20f, 0.18f, 1f);
        var light = new Color(0.62f, 0.56f, 0.46f, 1f);
        image.Fill(dark);
        const int border = 6;
        for (int y = border; y < n - border; y++)
        {
            for (int x = border; x < n - border; x++)
            {
                image.SetPixel(x, y, x + y < n ? light : light.Darkened(0.25f));
            }
        }
        return ImageTexture.CreateFromImage(image);
    }

    static bool IsAlive(GodotObject o) => o != null && GodotObject.IsInstanceValid(o);
}
