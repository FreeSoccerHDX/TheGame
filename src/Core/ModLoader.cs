using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.Core;

/// <summary>
/// Finds the data mods (roadmap stage 5) once per process: bundled ones in res://mods/&lt;id&gt;/ and
/// the player's in user://mods/&lt;id&gt;/ (%APPDATA%\Gnomeworks\mods; --mods=DIR replaces that
/// folder, e.g. for tests). GameData passes every data file through <see cref="Merge"/>. Rules
/// (order, override, hash) are in <see cref="ModRules"/>. Main thread only.
/// </summary>
public static partial class ModLoader
{
    public const string BundledFolder = "res://mods";
    public const string UserFolderDefault = "user://mods";

    static List<LoadedMod> _mods;
    static readonly List<string> _warnings = new();
    static readonly List<ModDescriptor> _disabled = new();

    /// <summary>Active mods ordered by id (loads on first use).</summary>
    public static IReadOnlyList<LoadedMod> Mods
    {
        get
        {
            EnsureLoaded();
            return _mods;
        }
    }

    public static IReadOnlyList<string> Warnings => _warnings;
    public static IReadOnlyList<ModDescriptor> Disabled => _disabled;
    /// <summary>The user mods folder in use (absolute).</summary>
    public static string UserFolder { get; private set; }
    /// <summary>0.42: the dedicated server's mods folder (Server/mods, ServerDataDir); set before the first load, --mods wins.</summary>
    public static string UserFolderOverride { get; set; }

    /// <summary>German summary for the menu and debug window.</summary>
    public static string Summary => ModRules.Summary(Mods);

    /// <summary>The data file <paramref name="fileName"/> with the mods' entries merged in.</summary>
    public static string Merge(string fileName, string json)
    {
        EnsureLoaded();
        if (_mods.Count == 0) return json;
        int before = _warnings.Count;
        string merged = ModRules.Merge(fileName, json, _mods, _warnings);
        for (int i = before; i < _warnings.Count; i++) GD.PushWarning($"[mods] {_warnings[i]}");
        return merged;
    }

    static void EnsureLoaded()
    {
        if (_mods != null) return;
        var args = new CmdArgs(OS.GetCmdlineUserArgs());
        string user = args.Get("mods") ?? UserFolderOverride;
        UserFolder = string.IsNullOrWhiteSpace(user) ? ProjectSettings.GlobalizePath(UserFolderDefault) : Path.GetFullPath(user);
        var sources = new List<ModSource>();
        Scan(ProjectSettings.GlobalizePath(BundledFolder), "res", sources);
        Scan(UserFolder, "user", sources);
        foreach (var extra in ModAssets.ExtraFolders(args)) Scan(extra, "test", sources); // stage 45: --mods-extra, tools/testmods_assets in the tour
        LoadInitial(sources, args); // 0.18: dependencies, load order, profile and data check (ModLoader.Manager.cs); keeps the sources for ScriptSourcesOf
        ModAssets.Init(_mods, _warnings); // stage 45: asset packs in load order
    }

    /// <summary>
    /// 0.49: the example mods come with the source package only. Player builds up to 0.48 had them in their program folder,
    /// where an update leaves them: they are not loaded, else such a player could not join a server without them.
    /// </summary>
    public static readonly string[] ExampleMods = { "example", "script_example", "script_runaway" };

#if !GW_PLAYER
    /// <summary>0.49: tours and tools/mp_test.ps1 (environment GW_TEST_MODS=1, servers too) check data mods with the example mod.</summary>
    static bool ExampleForTests => System.Environment.GetEnvironmentVariable("GW_TEST_MODS") == "1" || new CmdArgs(OS.GetCmdlineUserArgs()).Has("shots");
#endif

    static void Scan(string root, string origin, List<ModSource> into)
    {
        try
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
            foreach (var dir in Directory.GetDirectories(root).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                string manifest = Path.Combine(dir, "mod.json");
                if (!File.Exists(manifest)) continue;
#if GW_PLAYER
                if (origin == "res" && ExampleMods.Contains(Path.GetFileName(dir))) continue; // left behind by an update from before 0.49
#endif
                var src = new ModSource { Folder = dir, Origin = origin, ManifestJson = File.ReadAllText(manifest) };
#if !GW_PLAYER
                if (origin == "res" && Path.GetFileName(dir) == "example" && ExampleForTests) src.EnabledOverride = true;
#endif
                string data = Path.Combine(dir, "data");
                if (Directory.Exists(data))
                {
                    foreach (var f in Directory.GetFiles(data, "*.json")) src.DataFiles[Path.GetFileName(f)] = File.ReadAllText(f);
                }
                string scripts = Path.Combine(dir, "scripts"); // 0.18 script mods
                if (Directory.Exists(scripts))
                {
                    foreach (var f in Directory.GetFiles(scripts, "*.lua")) src.ScriptFiles[Path.GetFileName(f)] = File.ReadAllText(f);
                }
                string icons = Path.Combine(dir, "icons");
                if (Directory.Exists(icons))
                {
                    foreach (var f in Directory.GetFiles(icons, "*.png")) src.IconFiles.Add(Path.GetFileName(f));
                }
                into.Add(src);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _warnings.Add($"{root}: cannot be read ({e.Message})");
        }
    }

    // ---------------------------------------------------------------- 0.18 script mods

    // _sources (all scanned mods) is declared in ModLoader.Manager.cs.

    /// <summary>The scripts of the active mods in load order (mods by id, files by manifest or name).</summary>
    public static List<ScriptSource> ActiveScripts()
    {
        EnsureLoaded();
        var list = new List<ScriptSource>();
        foreach (var m in _mods)
        {
            int before = _warnings.Count;
            list.AddRange(ScriptRules.SourcesOf(m.Manifest, m.Source, _warnings));
            for (int i = before; i < _warnings.Count; i++) GD.PushWarning($"[mods] {_warnings[i]}");
        }
        return list;
    }

    /// <summary>Tests: the scripts of a mod by id, also when it is switched off (the user folder wins, as for active mods).</summary>
    public static List<ScriptSource> ScriptSourcesOf(string modId)
    {
        EnsureLoaded();
        foreach (var src in _sources.OrderBy(s => s.Origin == "user" ? 0 : 1))
        {
            var m = ModRules.ParseManifest(src.ManifestJson, src.Folder, new List<string>());
            if (m != null && string.Equals(m.Id, modId, StringComparison.OrdinalIgnoreCase)) return ScriptRules.SourcesOf(m, src);
        }
#if !GW_PLAYER
        // 0.49: scripts only for tests (tools/testmods_scripts), e.g. the endless loop.
        var extra = new List<ModSource>();
        Scan(ProjectSettings.GlobalizePath("res://tools/testmods_scripts"), "test", extra);
        foreach (var src in extra.Where(s => Path.GetFileName(s.Folder) == modId))
            if (ModRules.ParseManifest(src.ManifestJson, src.Folder, new List<string>()) is { } m) return ScriptRules.SourcesOf(m, src);
#endif
        return new List<ScriptSource>();
    }
}
