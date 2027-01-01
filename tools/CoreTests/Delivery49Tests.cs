using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.CoreTests;

/// <summary>0.49 delivery: what an update does to the worlds, tidying up after it, bug report, licences, release scripts, docs.</summary>
public static class Delivery49Tests
{
    static string Root => Path.GetDirectoryName(Program.DataFolder);
    static string Read(params string[] path) => File.ReadAllText(Path.Combine(path.Prepend(Root).ToArray()));

    public static void Register(Action<string, Action> add)
    {
        add("delivery49: the world format is read from release notes and source", Formats);
        add("delivery49: the warning before an update names worlds and versions", Warning);
        add("delivery49: the quiet check runs once per day", CheckDue);
        add("delivery49: leftovers of an update go after the first start, one backup stays", CleanUp);
        add("delivery49: the update window swaps the program files all or none", SwapFiles);
        add("delivery49: meshes get their arrays only through MeshSurfaces (safe beside the garbage collector)", MeshArraysKeptAlive);
        add("delivery49: the version in the Windows settings follows the update", ShownVersion);
        add("delivery49: the bug report hides user folder, addresses and ids", Report);
        add("delivery49: player builds ignore the test switches only", Switches);
        add("delivery49: licence files, exe copyright, packages", Licences);
        add("delivery49: the release notes template gives the updater the world format", ReleaseNotes);
        add("delivery49: the first mod of docs/MODDING.md works", FirstMod);
        add("delivery49: links and pictures of README and docs exist", Links);
        add("delivery49: stone slab and stone bench belong to the game", StoneBench);
    }

    static void Formats()
    {
        Assert.Equal(3, UpdateRules.FormatInNotes("# Neu\r\n\r\n- Weltformat: 3\r\n- mehr") ?? 0, "list line, CRLF");
        Assert.Equal(12, UpdateRules.FormatInNotes("**Weltformat:** 12") ?? 0, "bold");
        Assert.True(UpdateRules.FormatInNotes("Das Weltformat: 3 ist neu") == null, "only at the start of a line");
        Assert.True(UpdateRules.FormatInNotes(null) == null && UpdateRules.FormatInNotes("Weltformat: neu") == null, "none");
        Assert.Equal(WorldFormat.Current, UpdateRules.FormatInSource(Read("src", "Game", "WorldFormat45.cs")) ?? 0, "source of this version");
    }

    static void Warning()
    {
        int now = WorldFormat.Current;
        Assert.False(UpdateRules.BreaksWorlds(now, 4), "same format");
        Assert.False(UpdateRules.BreaksWorlds(null, 4), "unknown format");
        Assert.False(UpdateRules.BreaksWorlds(now + 1, 0), "no worlds that load now");
        Assert.True(UpdateRules.BreaksWorlds(now + 1, 1) && UpdateRules.BreaksWorlds(now - 1, 1), "other format, also an older one");
        Assert.True(UpdateRules.WarningTitle(1, "0.50.0").StartsWith("Deine Welt läuft"), "one world");
        Assert.True(UpdateRules.WarningTitle(3, "0.50.0").Contains("3 Welten laufen"), "several worlds");
        foreach (int n in new[] { 1, 3 })
        {
            string t = UpdateRules.WarningText(n, "0.49.0", "0.50.0");
            Assert.True(t.Contains("nur mit Version 0.49.0") && t.Contains("In 0.50.0"), "both versions: " + t);
        }
        Assert.False(UpdateRules.WorldsText(now + 1).Contains("laufen danach weiter"), "no false promise");
        Assert.True(UpdateRules.WorldsText(now).Contains("laufen danach weiter"), "same format");
    }

    static void CheckDue()
    {
        var noon = new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Local).ToUniversalTime();
        Assert.True(UpdateRules.CheckDue(null, noon), "never checked");
        Assert.False(UpdateRules.CheckDue(noon.AddHours(-2), noon), "today");
        Assert.True(UpdateRules.CheckDue(noon.AddHours(-13), noon), "yesterday evening");
        Assert.True(UpdateRules.CheckDue(noon.AddDays(2), noon), "clock was set back");
    }

    static void CleanUp()
    {
        string dir = Program.NewTempFolder("update49");
        string File_(string name, string text = "x")
        {
            string path = Path.Combine(dir, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
            return path;
        }
        File_("download/Gnomeworks-0.50.0-windows.zip");
        File_("staging/Gnomeworks/Gnomeworks.exe");
        File_("apply_update.ps1", "param()\r\n$NewVersion = '0.50.0'\r\n");
        string old = File_("backup_0.48.0.zip"), latest = File_("backup_0.49.0.zip"), own = File_("notiz.txt"), log = File_("update.log");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-9));
        Assert.False(UpdateRules.CleanUp(dir, "0.49.0"), "the old version still runs: the update is only prepared");
        Assert.True(Directory.Exists(Path.Combine(dir, "staging")) && File.Exists(old), "nothing deleted");
        Assert.True(UpdateRules.CleanUp(dir, "0.50.0"), "the new version runs");
        Assert.False(Directory.Exists(Path.Combine(dir, "staging")) || Directory.Exists(Path.Combine(dir, "download")) || File.Exists(Path.Combine(dir, "apply_update.ps1")), "leftovers gone");
        Assert.True(!File.Exists(old) && File.Exists(latest) && File.Exists(own) && File.Exists(log), "newest backup, log and unknown files stay");
        Assert.False(UpdateRules.CleanUp(dir, "0.50.0"), "second start: nothing to do");
        Assert.Equal("0.50.0", UpdateRules.VersionOfHelper("#!/bin/sh\nNEW_VERSION='0.50.0'\n"), "Linux helper");
        // The helpers of the updater really name the version that way.
        string updater = Read("src", "Core", "Updater.cs"), window = Read("src", "Core", "Updater.Window.cs");
        Assert.True(Regex.IsMatch(updater, @"\$NewVersion\s*= \{Ps\(") && window.Contains("NEW_VERSION='{"), "helper scripts");
    }

    /// <summary>A direct call lets the garbage collector move or free the arrays while the engine reads them: a rare crash nobody can trace.</summary>
    static void MeshArraysKeptAlive()
    {
        foreach (string file in Directory.GetFiles(Path.Combine(Root, "src"), "*.cs", SearchOption.AllDirectories))
            Assert.True(Path.GetFileName(file) == "MeshSurfaces.cs" || !File.ReadAllText(file).Contains(".AddSurfaceFromArrays("),
                $"{Path.GetFileName(file)}: use AddTriangles (MeshSurfaces.cs)");
    }

    /// <summary>The update window swaps the program files: all of them, or none when one is in use.</summary>
    static void SwapFiles()
    {
        string dir = Program.NewTempFolder("updateswap");
        string P(string name) => Path.Combine(dir, name);
        void Put(string name, string text) => File.WriteAllText(P(name), text);
        Put("a", "old a");
        Put("b", "old b");
        foreach (string n in new[] { "a", "b", "c" }) Put(n + ".gw-new", "new " + n);
        var all = new[] { P("a"), P("c"), P("b") };
        using (new FileStream(P("b"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            bool refused = FileSwap.Run(all) != null;
            if (OperatingSystem.IsWindows())
            {
                Assert.True(refused, "a file in use stops it");
                Assert.True(File.ReadAllText(P("a")) == "old a" && !File.Exists(P("c")), "everything is back");
                Assert.Equal(2, Directory.GetFiles(dir).Length, "no half copies left");
            }
        }
        foreach (string n in new[] { "a", "b", "c" }) Put(n + ".gw-new", "new " + n);
        Assert.True(FileSwap.Run(all) == null, "nothing in the way");
        Assert.True(File.ReadAllText(P("a")) == "new a" && File.ReadAllText(P("b")) == "new b" && File.ReadAllText(P("c")) == "new c", "all new");
        Assert.Equal(3, Directory.GetFiles(dir).Length, "no old files left");
    }

    static void ShownVersion()
    {
        string dir = Program.NewTempFolder("install49");
        var key = new Dictionary<string, string> { ["InstallLocation"] = dir + Path.DirectorySeparatorChar, ["DisplayVersion"] = "0.48.0" };
        bool Run(string folder, string version) => UpdateRules.ShowVersion(folder, version, k => key.GetValueOrDefault(k), (k, v) => key[k] = v);
        Assert.False(Run(Path.Combine(dir, "andere Kopie"), "0.49.0"), "another copy");
        Assert.Equal("0.48.0", key["DisplayVersion"], "unchanged");
        Assert.True(Run(dir, "0.49.0"), "installed copy");
        Assert.Equal("0.49.0", key["DisplayVersion"], "new version");
        Assert.False(Run(dir, "0.49.0"), "already right");
        key.Clear();
        Assert.False(Run(dir, "0.49.0"), "not installed");
    }

    static void Report()
    {
        const string home = @"C:\Users\Erika";
        var s = new SessionInfo { Version = "0.49.0", Os = "Windows 11", Gpu = "Testkarte", Window = "1280×720", UiScale = 1.25, Scene = "Spiel" };
        s.Actions.Add(@"12:00 Welt C:/Users/Erika/AppData/x geladen");
        var log = new List<string> { "[net] join 192.168.178.20:7777 from [2001:db8::1]:5000", "listen 127.0.0.1", @"path D:\Users\Max\x", "/home/anna/.local", "id 0123456789abcdef0123456789ABCDEF", "Version 4.7.2.1 is fine? 10.0.26300.1" };
        string t = BugReport.Text(s, "Seed 5", log, new DateTime(2026, 12, 23, 14, 5, 0), home);
        foreach (string secret in new[] { "Erika", "Max", "anna", "192.168", "2001:db8", "0123456789" }) Assert.False(t.Contains(secret), secret + " is in the report:\n" + t);
        foreach (string part in new[] { "Version: 0.49.0", "23.12.2026 14:05", "Welt: Seed 5", "UI-Größe 1,25", "127.0.0.1", "10.0.26300.1", "[Adresse]:7777", "[Kennung]" }) Assert.True(t.Contains(part), part + " is missing:\n" + t);
        Assert.False(BugReport.IssueUrl.Contains("body=") || BugReport.IssueUrl.Contains("title="), "the address carries no content");
        Assert.True(File.Exists(Path.Combine(Root, ".github", "ISSUE_TEMPLATE", "fehler.yml")) && BugReport.IssueUrl.EndsWith("template=fehler.yml"), "form");
    }

    static void Switches()
    {
        foreach (string s in new[] { "shots", "mp-test", "debug-commands", "bench-city", "simulate-crash" }) Assert.True(TestSwitches.Contains(s), s);
        foreach (string s in new[] { "server", "join", "host", "saves", "settings", "mods", "world", "self-check", "update-auto", null }) Assert.False(TestSwitches.Contains(s), s ?? "null");
    }

    static void Licences()
    {
        string licence = Read("LICENSE.txt"), other = Read("THIRD_PARTY.txt"), presets = Read("export_presets.cfg"), iss = Read("tools", "installer", "gnomeworks.iss");
        Assert.True(licence.Contains("FreeSoccerHDX") && licence.Contains("Mods") && !licence.Contains('@'), "owner by the GitHub name, no address");
        Assert.True(other.Contains("Godot Engine") && other.Contains("Permission is hereby granted") && other.Contains(".NET"), "third party");
        Assert.True(presets.Contains("application/copyright=\"Copyright 2026 FreeSoccerHDX\""), "copyright of the exe");
        Assert.Equal(2, Regex.Matches(presets, "include_filter=\"[^\"]*LICENSE\\.txt, THIRD_PARTY\\.txt\"").Count, "both presets pack the texts for \"Über das Spiel\"");
        Assert.Equal(2, Regex.Matches(presets, "exclude_filter=\"[^\"]*src/Tour/\\*").Count, "both presets leave the tour out");
        Assert.True(iss.Contains("DeleteWorlds") && iss.Contains("MB_DEFBUTTON2, IDNO"), "the uninstaller asks, default: keep");
    }

    static void ReleaseNotes()
    {
        string head = Read("tools", "dist", "release_notes.md").Replace("@VERSION@", "0.49.0").Replace("@FORMAT@", "3").Replace("@TEXT@", "- Neues");
        Assert.Equal(3, UpdateRules.FormatInNotes(head) ?? 0, "format line");
        Assert.False(head.Contains('@'), "no placeholder left");
        Assert.True(head.Contains("Gnomeworks-0.49.0-windows-setup.exe") && head.Contains("Gnomeworks-0.49.0-linux-install.sh") && head.Contains("Sprache: Deutsch") && head.Contains("Trotzdem ausführen"), "what to download, language, SmartScreen");
        string script = Read("tools", "build_release.ps1");
        Assert.True(script.Contains("GW_PLAYER_BUILD") && script.Contains("worldformat=$worldFormat") && script.Contains("release_notes.md"), "build script");
        string version = Regex.Match(Read("project.godot"), "config/version=\"([^\"]+)\"").Groups[1].Value;
        Assert.True(Regex.IsMatch(Read("docs", "CHANGELOG.md"), "(?m)^## " + Regex.Escape(version) + "\\b"), "docs/CHANGELOG.md has a section for " + version);
    }

    /// <summary>The JSON blocks of "Deine erste Mod in 5 Minuten" are a mod without errors or warnings.</summary>
    static void FirstMod()
    {
        string doc = Read("docs", "MODDING.md").Replace("\r\n", "\n");
        int from = doc.IndexOf("## Deine erste Mod", StringComparison.Ordinal);
        string part = doc[from..doc.IndexOf("\n## ", from + 5, StringComparison.Ordinal)];
        var blocks = Regex.Matches(part, "(?s)```json\n(.*?)```").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(3, blocks.Count, "mod.json, buildings.json, recipes.json");
        var src = new ModSource { Folder = "mods/meine_erste_mod", Origin = "user", ManifestJson = blocks[0] };
        src.DataFiles["buildings.json"] = blocks[1];
        src.DataFiles["recipes.json"] = blocks[2];
        var warnings = new List<string>();
        var mods = ModRules.Resolve(new[] { src }, warnings);
        Assert.Equal("meine_erste_mod", mods.Single().Id, "mod loads");
        string Merged(string file) => ModRules.Merge(file, Read("data", file), mods, warnings);
        string buildings = Merged("buildings.json"), recipes = Merged("recipes.json");
        Assert.True(warnings.Count == 0, "warnings: " + string.Join("; ", warnings));
        Assert.True(buildings.Contains("building.mein_ortsschild") && recipes.Contains("recipe.mein_feuerstein"), "entries added");
        foreach (string id in Regex.Matches(blocks[1] + blocks[2], "\"(item\\.[a-z_]+)\"").Select(m => m.Groups[1].Value)) Assert.True(ItemDatabase.Get(id) != null, id + " exists");
        Assert.True(buildings.Contains("\"building.deco_signpost\"") && File.Exists(Path.Combine(Root, "assets", "icons", "deco_signpost.png")), "model and icon exist");
        foreach (string file in ModRules.DataFiles) Assert.True(doc.Contains("data/" + file), "docs name data/" + file);
    }

    static void Links()
    {
        foreach (string file in new[] { "README.md", "docs/MODDING.md", "docs/CHANGELOG.md", "docs/ENTWICKLUNG.md", "docs/TESTING.md" })
        {
            string text = Read(file.Split('/')), folder = Path.GetDirectoryName(Path.Combine(Root, file));
            foreach (string link in Regex.Matches(text, @"\]\(([^)#\s]+)(?:#[^)]*)?\)|src=""([^""]+)""").Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value))
            {
                if (link.StartsWith("http", StringComparison.Ordinal)) continue;
                string path = Path.Combine(folder, link);
                Assert.True(File.Exists(path) || Directory.Exists(path), $"{file}: {link} does not exist");
            }
        }
        Assert.True(Read("README.md").Split('\n').Length < 110, "the README stays short (two screens)");
    }

    static void StoneBench()
    {
        Assert.True(ItemDatabase.Get("item.stone_slab") != null, "item");
        foreach (string icon in new[] { "stone_slab.png", "stone_bench.png" }) Assert.True(File.Exists(Path.Combine(Root, "assets", "icons", icon)), icon);
        string buildings = Read("data", "buildings.json");
        Assert.True(buildings.Contains("\"building.stone_bench\"") && Read("data", "recipes.json").Contains("\"recipe.stone_slab\""), "building and recipe");
        string example = Read("mods", "example", "mod.json");
        Assert.True(Regex.IsMatch(example, "\"enabled\"\\s*:\\s*false"), "the example mod is off");
    }
}
