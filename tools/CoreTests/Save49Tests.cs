using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.CoreTests;

/// <summary>0.49: a failed or partial save is never reported as saved, rolling copies hold the whole world, damaged worlds have a reason.</summary>
public static class Save49Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("0.49 save: a real write failure replaces nothing, says why in German, and the regions are saved by the next try", WriteFailure);
        add("0.49 save: a replacement that stops halfway is no success and marks the folder as mixed", HalfReplaced);
        add("0.49 save: a part that cannot be captured makes the save incomplete; a newer capture of that part heals it", Partial);
        add("0.49 save: German reasons for disk problems", Reasons);
        add("0.49 backups: a rolling copy holds every file of the state before the save, is offered as a backup, three stay", Rolling);
        add("0.49 backups: a state that is backed up already gets no second copy", RollingSkipped);
        add("0.49 world list: every kind of damage has a reason, foreign folders are no worlds", Damaged);
        add("0.49 save: every region is captured for a save into an empty folder", AllRegions);
        add("0.49 profiler: every measured section has a German name", ProfilerNames);
    }

    static string World(string name)
    {
        string dir = Path.Combine(Program.TempRoot, "save49_" + name + "_" + Guid.NewGuid().ToString("N")[..6]);
        foreach (var sub in new[] { "entities", "chunks", "players" }) Directory.CreateDirectory(Path.Combine(dir, sub));
        File.WriteAllText(Path.Combine(dir, "metadata.json"), "{\"name\":\"Alt\",\"gameVersion\":\"0.49.0\"}");
        File.WriteAllText(Path.Combine(dir, "world_config.json"), "{\"seed\":1}");
        File.WriteAllText(Path.Combine(dir, "entities", "buildings.json"), "[\"alt\"]");
        File.WriteAllText(Path.Combine(dir, "entities", "units.json"), "[\"alt\"]");
        File.WriteAllText(Path.Combine(dir, "players", "local.json"), "{}");
        return dir;
    }

    static SaveFile Text(string path, string text) => new(path, Encoding.UTF8.GetBytes(text));

    static void WriteFailure()
    {
        string w = World("fail");
        string chunks = Path.Combine(w, "chunks");
        var wc = new WorldChanges(7);
        wc.Harvest(new ResourceId(ResourceKind.Tree, 3, 4), 6, 0f, 1);
        Directory.CreateDirectory(Path.Combine(w, "metadata.json.tmp")); // the temp file cannot be made: a real refusal by the system
        SaveResult Save()
        {
            var b = new SaveBatch(w, "world");
            b.Capture("chunks", () => b.AddRange(wc.CaptureSave(chunks)));
            b.Capture("buildings.json", () => b.Add(Text(Path.Combine(w, "entities", "buildings.json"), "[\"neu\"]")));
            b.Add(Text(Path.Combine(w, "metadata.json"), "{\"name\":\"Neu\"}"));
            SaveResult r = null;
            b.Done = x => r = x;
            var writer = new SaveWriter();
            writer.Enqueue(b);
            writer.WaitIdle();
            return r;
        }
        var failed = Save();
        Assert.True(!failed.Ok && !failed.Complete && !failed.Mixed, "failed");
        Assert.True(failed.Problem.Contains("metadata.json") && failed.Problem.Contains("nicht schreiben"), "reason: " + failed.Problem);
        Assert.Equal("[\"alt\"]", File.ReadAllText(Path.Combine(w, "entities", "buildings.json")), "old building file stays");
        Assert.Equal(0, Directory.GetFiles(chunks).Length, "no region written");
        Assert.Equal(0, Directory.GetFiles(w, "*.tmp", SearchOption.AllDirectories).Length, "no temp files left");
        Directory.Delete(Path.Combine(w, "metadata.json.tmp"));
        var again = Save();
        Assert.True(again.Complete && again.Problem == null, "second try: " + again.Problem);
        Assert.Equal(1, Directory.GetFiles(chunks).Length, "the region of the failed save came along");
    }

    static void HalfReplaced()
    {
        string w = World("half");
        string target = Path.Combine(w, "entities", "units.json");
        File.Delete(target);
        Directory.CreateDirectory(target); // a folder in the way: the temp file is fine, replacing is not
        var b = new SaveBatch(w, "world");
        b.Add(Text(Path.Combine(w, "entities", "buildings.json"), "[\"neu\"]"));
        b.Add(Text(target, "[]"));
        var r = SaveWriter.Run(b);
        Assert.True(!r.Ok && !r.Complete, "no success");
        Assert.True(r.Mixed, "files of two states: mixed");
    }

    static void Partial()
    {
        string w = World("partial");
        string buildings = Path.Combine(w, "entities", "buildings.json");
        SaveBatch Batch(bool broken)
        {
            var b = new SaveBatch(w, "world");
            b.Capture("units.json", () => b.Add(Text(Path.Combine(w, "entities", "units.json"), "[\"neu\"]")));
            b.Capture("buildings.json", () =>
            {
                b.Add(Text(buildings, "[\"halb\"]"));
                if (broken) throw new InvalidOperationException("kaputt");
            });
            return b;
        }
        var bad = Batch(true);
        Assert.Equal(1, bad.Files.Count, "no half part in the batch");
        var r = SaveWriter.Run(bad);
        Assert.True(r.Ok && !r.Complete && r.Mixed, "written, but not complete");
        Assert.Equal("Nicht gespeichert wurde: Gebäude.", r.Problem, "what the player reads");
        Assert.Equal("[\"alt\"]", File.ReadAllText(buildings), "old file stays");

        // While the writer is held, a good capture and then a broken one are merged, and the other way round.
        foreach (bool lastBroken in new[] { true, false })
        {
            var writer = new SaveWriter();
            using var gate = new System.Threading.ManualResetEventSlim();
            writer.Enqueue(new SaveBatch(w, "hold") { Prepare = () => gate.Wait(60000) });
            SaveResult last = null;
            var first = Batch(!lastBroken);
            var second = Batch(lastBroken);
            second.Done = x => last = x;
            writer.Enqueue(first);
            writer.Enqueue(second);
            var player = new SaveBatch(w, "player");
            player.Add(Text(Path.Combine(w, "players", "gast.json"), "{}"));
            writer.Enqueue(player); // knows nothing of the parts: must not heal anything
            gate.Set();
            writer.WaitIdle();
            Assert.Equal(!lastBroken, last.Complete, $"merged, last capture broken: {lastBroken}");
        }
    }

    static void Reasons()
    {
        Assert.Equal("Der Datenträger ist voll.", SaveProblems.Text(new IOException("x", unchecked((int)0x80070070))), "disk full");
        Assert.Equal("Der Datenträger ist voll.", SaveProblems.Text(new IOException("x", 28)), "disk full on Linux");
        Assert.True(SaveProblems.Text(new IOException("x", unchecked((int)0x80070020))).Contains("anderen Programm"), "locked");
        Assert.True(SaveProblems.Text(new UnauthorizedAccessException()).Contains("Zugriff verweigert"), "no right");
        Assert.True(SaveProblems.Text(new DirectoryNotFoundException()).Contains("nicht erreichbar"), "folder gone");
        Assert.Equal("Seltsam", SaveProblems.Text(new InvalidOperationException("Seltsam")), "unknown: the system's text");
        Assert.Equal("Nicht gespeichert wurde: Gebäude, Arbeiter und Einheiten.", SaveProblems.MissingText(new[] { "buildings.json", "units.json" }), "parts");
    }

    static void Rolling()
    {
        string w = World("roll");
        string meta = Path.Combine(w, "metadata.json");
        Directory.CreateDirectory(Path.Combine(w, "backups", "20261201-101010")); // partial copy of an older version
        var t0 = new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < 5; i++)
        {
            File.WriteAllText(Path.Combine(w, "entities", "buildings.json"), $"[\"stand {i}\"]");
            File.SetLastWriteTimeUtc(meta, t0.AddMinutes(5 * i));
            Assert.True(WorldBackups.CreateRolling(w) != null, "copy " + i);
        }
        var list = WorldBackups.List(w);
        Assert.Equal(WorldBackups.RollingKept, list.Count, "three stay");
        Assert.True(list.All(b => b.Reason == WorldBackups.Rolling && b.ReasonText == "Zwischenstand"), "kind");
        Assert.Equal(t0.AddMinutes(20), list[0].CreatedUtc, "the time the state was saved, not the time of the copy");
        Assert.False(Directory.Exists(Path.Combine(w, "backups", "20261201-101010")), "the partial copy is gone");
        foreach (var file in new[] { "metadata.json", "world_config.json", "entities/buildings.json", "entities/units.json", "players/local.json" })
            Assert.True(WorldBackups.ReadEntry(list[0].Path, file) != null, "inside: " + file);
        File.WriteAllText(Path.Combine(w, "entities", "buildings.json"), "{kaputt");
        Assert.Equal(list[0].FileName, WorldBackups.NewestHealthy(w)?.FileName, "offered for the damaged world");
        WorldBackups.Restore(w, list[0].Path, 5);
        Assert.Equal("[\"stand 4\"]", File.ReadAllText(Path.Combine(w, "entities", "buildings.json")), "buildings are back");
    }

    static void RollingSkipped()
    {
        string w = World("skip");
        string meta = Path.Combine(w, "metadata.json");
        var t0 = new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(meta, t0);
        Assert.True(WorldBackups.CreateRolling(w) != null, "first");
        Assert.True(WorldBackups.CreateRolling(w) == null, "same state");
        File.SetLastWriteTimeUtc(meta, t0.AddSeconds(30));
        Assert.True(WorldBackups.CreateRolling(w) == null, "saved again within the gap");
        File.SetLastWriteTimeUtc(meta, t0.AddMinutes(5));
        WorldBackups.Create(w, WorldBackups.Auto, 5, t0.AddMinutes(5).AddSeconds(1));
        Assert.True(WorldBackups.CreateRolling(w) == null, "the interval backup holds this state");
        File.SetLastWriteTimeUtc(meta, t0.AddMinutes(10));
        Assert.True(WorldBackups.CreateRolling(w) != null, "a newer state");
        string empty = Path.Combine(Program.TempRoot, "save49_empty_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(empty);
        Assert.True(WorldBackups.CreateRolling(empty) == null, "nothing saved yet");
    }

    static void Damaged()
    {
        string w = World("damage");
        string meta = Path.Combine(w, "metadata.json");
        File.WriteAllText(meta, "{\"name\":");
        Assert.Equal("Die Datei metadata.json ist beschädigt.", WorldBackups.UnreadableReason(w), "cut off");
        File.WriteAllText(meta, "");
        Assert.Equal("Die Datei metadata.json ist beschädigt.", WorldBackups.UnreadableReason(w), "empty");
        File.Delete(meta);
        Assert.Equal("Die Datei metadata.json fehlt.", WorldBackups.UnreadableReason(w), "missing");
        File.WriteAllText(meta, "{\"name\":\"X\"}");
        File.Delete(Path.Combine(w, "world_config.json"));
        Assert.Equal("Die Datei world_config.json fehlt.", WorldBackups.UnreadableReason(w), "settings missing");
        if (OperatingSystem.IsWindows())
        {
            using var held = new FileStream(meta, FileMode.Open, FileAccess.Read, FileShare.None);
            Assert.True(WorldBackups.UnreadableReason(w).Contains("anderes Programm"), "held by another program");
        }
        string foreign = Path.Combine(Program.TempRoot, "save49_foreign_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(Path.Combine(foreign, "Fotos"));
        Assert.True(WorldBackups.UnreadableReason(foreign) == null, "a foreign folder is no damaged world");
    }

    static void AllRegions()
    {
        string w = World("regions"), chunks = Path.Combine(w, "chunks");
        var wc = new WorldChanges(7);
        foreach (int k in new[] { 0, 1, 2 }) wc.Harvest(new ResourceId(ResourceKind.Tree, k * 1000, 4), 6, 0f, 1);
        int all = wc.CaptureSave(chunks).Count;
        Assert.True(all >= 2, "several regions");
        Assert.Equal(0, wc.CaptureSave(chunks).Count, "nothing changed since");
        wc.MarkAllChanged();
        Assert.Equal(all, wc.CaptureSave(chunks).Count, "every region again");
    }

    static void ProfilerNames()
    {
        string src = Path.Combine(Program.DataFolder, "..", "src");
        var known = Regex.Matches(File.ReadAllText(Path.Combine(src, "UI", "ProfilerOverlay.cs")), "\\[\"(?:tick:)?([a-z0-9_.]+)\"\\]\\s*=").Select(m => m.Groups[1].Value).ToHashSet();
        var missing = new SortedSet<string>();
        foreach (var f in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
        {
            foreach (Match call in Regex.Matches(File.ReadAllText(f), "(?:Profiler\\.Scope|Profiler\\.AddTicks|prof\\w*\\.Lap)\\(([^;]*?)\\)"))
                foreach (Match name in Regex.Matches(call.Groups[1].Value, "\"([a-z0-9_.]+)\""))
                    if (!known.Contains(name.Groups[1].Value)) missing.Add(name.Groups[1].Value);
        }
        Assert.True(missing.Count == 0, "no German name in ProfilerOverlay.Labels: " + string.Join(", ", missing));
    }
}
