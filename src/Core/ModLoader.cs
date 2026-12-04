using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.Core;

/// <summary>
/// Finds the data mods (roadmap stage 5) once per process: bundled ones in res://mods/&lt;id&gt;/ and
/// the player's in user://mods/&lt;id&gt;/ (%APPDATA%\ModularSandbox\mods; --mods=DIR replaces that
/// folder, e.g. for tests). GameData passes every data file through <see cref="Merge"/>. Rules
/// (order, override, hash) are in <see cref="ModRules"/>. Main thread only.
/// </summary>
public static class ModLoader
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
        string user = args.Get("mods");
        UserFolder = string.IsNullOrWhiteSpace(user) ? ProjectSettings.GlobalizePath(UserFolderDefault) : Path.GetFullPath(user);
        var sources = new List<ModSource>();
        Scan(ProjectSettings.GlobalizePath(BundledFolder), "res", sources);
        Scan(UserFolder, "user", sources);
        _mods = ModRules.Resolve(sources, _warnings, _disabled);
        ModRegistry.Active = _mods.Select(m => m.Ref).ToList();
        foreach (var w in _warnings) GD.PushWarning($"[mods] {w}");
        GD.Print($"[mods] {_mods.Count} active ({ModRules.ListText(ModRegistry.Active)}), {_disabled.Count} disabled; user folder {UserFolder}");
    }

    static void Scan(string root, string origin, List<ModSource> into)
    {
        try
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
            foreach (var dir in Directory.GetDirectories(root).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                string manifest = Path.Combine(dir, "mod.json");
                if (!File.Exists(manifest)) continue;
                var src = new ModSource { Folder = dir, Origin = origin, ManifestJson = File.ReadAllText(manifest) };
                string data = Path.Combine(dir, "data");
                if (Directory.Exists(data))
                {
                    foreach (var f in Directory.GetFiles(data, "*.json")) src.DataFiles[Path.GetFileName(f)] = File.ReadAllText(f);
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
}
