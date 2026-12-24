using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.Core;

/// <summary>
/// 0.18 (roadmap stage 44) mod manager side of the loader: the default profile (which mods are on,
/// in which order; "&lt;settings&gt;.mods.json" next to the settings file), the selection of each world
/// (mods.json in the world folder), resolving with dependencies/versions/conflicts/cycles
/// (<see cref="ModResolver"/>) and the data check. When a world (or a join) needs other mods than
/// the ones loaded, the game data is loaded again with the new set. Main thread only.
/// </summary>
public static partial class ModLoader
{
    static List<ModSource> _sources = new();
    static readonly List<ModSource> _testSources = new();
    static ModSelection _profile = new();
    static ModResolution _resolution = new();
    static Dictionary<string, string> _baseData;

    /// <summary>The resolution of the loaded mods (every installed mod with status and messages).</summary>
    public static ModResolution Resolution
    {
        get
        {
            EnsureLoaded();
            return _resolution;
        }
    }

    /// <summary>The default profile (new worlds, worlds without own selection, joining a server).</summary>
    public static ModSelection Profile
    {
        get
        {
            EnsureLoaded();
            return _profile;
        }
    }

    /// <summary>File of the default profile.</summary>
    public static string ProfilePath { get; private set; }

    /// <summary>What the loaded mods belong to: "Standard" or "Welt „…“".</summary>
    public static string ActiveScope { get; private set; } = "Standard";

    /// <summary>Raised after the loaded mod set changed (game data reloaded).</summary>
    public static event Action Changed;

    /// <summary>How often the game data was loaded again for another mod set (tests).</summary>
    public static int Reloads { get; private set; }

    /// <summary>Every installed mod with a valid mod.json (also switched-off ones), for the join check.</summary>
    public static IReadOnlyList<ModRef> InstalledRefs => Resolution.Entries.Where(e => e.Manifest != null).Select(e => e.Ref).ToList();

    static void LoadInitial(List<ModSource> sources, CmdArgs args)
    {
        _sources = sources;
        string settings = GameSettings.FilePath ?? ProjectSettings.GlobalizePath("user://settings.json");
        ProfilePath = Path.Combine(Path.GetDirectoryName(settings) ?? ".", Path.GetFileNameWithoutExtension(settings) + ".mods.json");
        _profile = ReadSelection(ProfilePath) ?? new ModSelection();
        _mods = new List<LoadedMod>();
        Use(Preview(_profile));
        GD.Print($"[mods] {_mods.Count} active ({ModRules.ListText(ModRegistry.Active)}), {_disabled.Count} disabled; user folder {UserFolder}");
        if (_mods.Count > 1) GD.Print($"[mods] load order: {_resolution.OrderText}");
    }

    /// <summary>Resolves a selection without loading anything (the mod manager shows this live).</summary>
    public static ModResolution Preview(ModSelection selection)
    {
        if (_mods == null) EnsureLoaded();
        try
        {
            return ModResolver.Resolve(_sources.Concat(_testSources), selection, SaveSystem.GameVersion(), BaseData());
        }
        catch (Exception e)
        {
            // Never let a strange mod stop the game: report and load no mods.
            GD.PushWarning($"[mods] resolver failed: {e}");
            var r = new ModResolution();
            return r;
        }
    }

    /// <summary>
    /// Makes <paramref name="selection"/> the loaded set. Loads the game data again when the active
    /// mods (ids, content, order) change; true in that case.
    /// </summary>
    public static bool Apply(ModSelection selection, string scope)
    {
        EnsureLoaded();
        var r = Preview(selection);
        ActiveScope = scope;
        if (Same(r.Active, _mods))
        {
            _resolution = r;
            return false;
        }
        Use(r);
        ModAssets.Release(); // stage 45: asset packs follow the new mod set
        ModAssets.Init(_mods, _warnings);
        GD.Print($"[mods] {scope}: {_mods.Count} active ({ModRules.ListText(ModRegistry.Active)}), order {_resolution.OrderText}; game data reloaded");
        GameData.Reload();
        Reloads++;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Before a world starts: its own selection (mods.json) or the default profile.</summary>
    public static bool ApplyForWorld(SaveInfo save)
    {
        if (save == null) return false;
        return Apply(WorldSelection(save) ?? Profile, $"Welt „{save.Meta?.Name}“");
    }

    /// <summary>Before joining a server and in the main menu: the default profile.</summary>
    public static bool ApplyProfile() => Apply(Profile, "Standard");

    public static void SaveProfile(ModSelection selection)
    {
        _profile = selection?.Clone() ?? new ModSelection();
        _profile.NewModsEnabled = true;
        WriteSelection(ProfilePath, _profile);
    }

    /// <summary>The world's own selection, null when it has none (then the profile counts).</summary>
    public static ModSelection WorldSelection(SaveInfo save) =>
        save == null || string.IsNullOrEmpty(save.FolderPath) ? null : ReadSelection(Path.Combine(save.FolderPath, ModSelection.FileName));

    /// <summary>
    /// Stores a selection for a world: every installed mod listed on or off, so mods installed later
    /// stay off in this world until the player switches them on.
    /// </summary>
    public static void SaveWorldSelection(SaveInfo save, ModSelection selection)
    {
        if (save == null || string.IsNullOrEmpty(save.FolderPath)) return;
        WriteSelection(Path.Combine(save.FolderPath, ModSelection.FileName), ForWorld(selection));
    }

    /// <summary>A selection with every installed mod listed in display order (for a world).</summary>
    public static ModSelection ForWorld(ModSelection selection)
    {
        var r = Preview(selection ?? Profile);
        var s = new ModSelection { NewModsEnabled = false };
        foreach (var e in r.Entries.Where(e => e.Manifest != null && e.Source?.Origin != "test")) s.Mods.Add(new ModChoice { Id = e.Id, Enabled = e.Enabled });
        return s;
    }

    /// <summary>Opens the player's mods folder in the file manager (created if missing). Null or the German reason it failed.</summary>
    public static string OpenUserFolder()
    {
        EnsureLoaded();
        try
        {
            Directory.CreateDirectory(UserFolder);
            var err = OS.ShellOpen(UserFolder);
            return err == Error.Ok ? null : $"Ordner konnte nicht geöffnet werden ({err}): {UserFolder}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return $"Ordner konnte nicht angelegt werden: {e.Message}";
        }
    }

    /// <summary>Tests: mods of an extra folder (origin "test") join the installed list for previews.</summary>
    public static int AddTestFolder(string root)
    {
        EnsureLoaded();
        var found = new List<ModSource>();
        Scan(root, "test", found);
        _testSources.AddRange(found);
        return found.Count;
    }

    public static void ClearTestFolders() => _testSources.Clear();

    // ---------------------------------------------------------------- internals

    static void Use(ModResolution r)
    {
        _resolution = r;
        _mods = r.Active;
        _disabled.Clear();
        _disabled.AddRange(r.Entries.Where(e => e.Status == ModStatus.Disabled && e.Manifest != null).Select(e => e.Manifest));
        _warnings.Clear();
        foreach (var m in r.Messages.Where(m => m.Severity != ModSeverity.Info))
        {
            _warnings.Add(m.ToString());
            GD.PushWarning($"[mods] {m}");
        }
        ModRegistry.Active = _mods.Select(m => m.Ref).ToList();
    }

    static bool Same(IReadOnlyList<LoadedMod> a, IReadOnlyList<LoadedMod> b)
    {
        if (a == null || b == null || a.Count != b.Count) return a == null && b == null;
        for (int i = 0; i < a.Count; i++)
        {
            if (!string.Equals(a[i].Id, b[i].Id, StringComparison.OrdinalIgnoreCase) || a[i].Hash != b[i].Hash) return false;
        }
        return true;
    }

    /// <summary>The game's own moddable data files (for the data check), read once.</summary>
    static Dictionary<string, string> BaseData()
    {
        if (_baseData != null) return _baseData;
        _baseData = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in ModRules.DataFiles)
        {
            string path = GameData.DataFolder + f;
            if (!Godot.FileAccess.FileExists(path)) continue;
            string text = Godot.FileAccess.GetFileAsString(path);
            if (!string.IsNullOrEmpty(text)) _baseData[f] = text;
        }
        return _baseData;
    }

    static ModSelection ReadSelection(string path)
    {
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            var s = ModSelection.FromJson(File.ReadAllText(path));
            if (s == null) GD.PushWarning($"[mods] {path} is not a valid mod selection, ignored");
            return s;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            GD.PushWarning($"[mods] {path} cannot be read: {e.Message}");
            return null;
        }
    }

    static void WriteSelection(string path, ModSelection s)
    {
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, s.ToJson());
            SaveWriter.Commit(tmp, path); // retries while something else reads the old file
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            GD.PushWarning($"[mods] {path} cannot be written: {e.Message}");
        }
    }
}
