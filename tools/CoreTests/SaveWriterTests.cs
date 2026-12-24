using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Gnomeworks.Game;

namespace Gnomeworks.CoreTests;

/// <summary>0.20: asynchronous saving (SaveWriter, CaptureSave of the stores).</summary>
public static class SaveWriterTests
{
    public static void Register(Action<string, Action> add)
    {
        add("async save: the snapshot is the capture moment while the game changes the state during the write", SnapshotConsistent);
        add("async save: requests during a write are coalesced, never two writers, newest content wins", Coalescing);
        add("async save: a failed file keeps every old file of the batch, the regions are saved again later", ErrorKeepsOldFiles);
        add("async save: waiting for the writer (load) sees the finished files; a pending file is readable meanwhile", LoadWaitsForWrite);
        add("async save: a job (backup zip) queued after a save runs after the write", JobAfterWrite);
        add("async save: the sync Save of each store writes the same bytes as its capture", SyncSameAsCapture);
        add("save files: a file another program reads for a moment is replaced once it lets go", BusyFileIsReplaced);
    }

    /// <summary>
    /// 0.38: holds a batch on the writer thread (in its Prepare, before any file is written) until the test
    /// releases it, so "busy", "not on disk yet" and coalescing do not depend on how fast the writer runs under
    /// machine load. The wall-clock limit only catches a hang.
    /// </summary>
    sealed class WriteGate
    {
        const int HangMs = 120000;
        readonly System.Threading.ManualResetEventSlim _started = new(), _release = new();
        public void Hold()
        {
            _started.Set();
            if (!_release.Wait(HangMs)) throw new TimeoutException("timeout (wall): batch never released");
        }
        public void WaitStarted() => Assert.True(_started.Wait(HangMs), "timeout (wall): the writer did not start the batch");
        public void Release() => _release.Set();
    }

    static string NewFolder(string name)
    {
        string dir = Path.Combine(Program.TempRoot, "async_" + name + "_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    static void BusyFileIsReplaced()
    {
        string path = Path.Combine(NewFolder("busy"), "mods.json"), tmp = path + ".tmp";
        File.WriteAllText(path, "old");
        File.WriteAllText(tmp, "new");
        var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        int waits = 0;
        try
        {
            SaveWriter.Commit(tmp, path, attempt => { waits++; if (attempt == 2) reader.Dispose(); });
        }
        finally { reader.Dispose(); }
        Assert.True(File.ReadAllText(path) == "new" && !File.Exists(tmp), "the new content is there");
        if (OperatingSystem.IsWindows()) Assert.True(waits == 3, $"three failed tries before, was {waits}"); // elsewhere an open file can be replaced
    }

    static void SnapshotConsistent()
    {
        string folder = NewFolder("snap");
        string entities = Path.Combine(folder, "entities"), chunks = Path.Combine(folder, "chunks");
        var units = new UnitStore();
        var u1 = units.Add(new Unit { Team = 1, X = 1, Z = 2, Carry = "item.wood", CarryCount = 3 });
        units.Add(new Unit { Team = 1, X = 5, Z = 6 });
        var wc = new WorldChanges(7);
        var tree = new ResourceId(ResourceKind.Tree, 3, 4);
        wc.Harvest(tree, 6, 0f, 1); // 5 left
        var piles = new PileStore();
        var pile = piles.Drop(10, 10, new[] { new ItemStack("item.stone", 4) });

        var writer = new SaveWriter();
        var gate = new WriteGate();
        var batch = new SaveBatch(folder) { Prepare = gate.Hold };
        batch.Add(units.CaptureSave(entities));
        batch.Add(piles.CaptureSave(entities));
        batch.AddRange(wc.CaptureSave(chunks));
        Assert.False(wc.HasUnsavedChanges, "captured regions count as saved");
        writer.Enqueue(batch);
        gate.WaitStarted();

        // The game goes on while the writer works: units move and change, a third unit, more harvesting, the pile grows.
        Assert.True(writer.Busy, "writer busy during the write");
        u1.X = 999;
        u1.Carry = null;
        u1.CarryCount = 0;
        units.Add(new Unit { Team = 2, X = 7, Z = 8 });
        wc.Harvest(tree, 6, 0f, 2); // 3 left
        pile.Items[0].Count = 40;
        gate.Release();
        writer.WaitIdle();
        Assert.True(writer.Last.Ok, "written: " + writer.Last.Error);

        var back = new UnitStore();
        back.Load(entities);
        Assert.Equal(2, back.Count, "units of the capture moment");
        var b1 = back.Get(u1.Id);
        Assert.True(b1 != null && b1.X == 1 && b1.Carry == "item.wood" && b1.CarryCount == 3, $"unit as captured: x={b1?.X} carry={b1?.Carry}×{b1?.CarryCount}");
        var wc2 = new WorldChanges(7);
        wc2.Load(chunks);
        Assert.True(wc2.TryGet(tree, out var st) && Math.Abs(st.Units - 5) < 1e-9, $"node as captured: {st?.Units}");
        var p2 = new PileStore();
        p2.Load(entities);
        Assert.Equal(4, p2.All.Single().Items[0].Count, "pile as captured");
        Assert.True(wc.HasUnsavedChanges, "the region changed after the capture is dirty again");
        Assert.False(Directory.EnumerateFiles(folder, "*.tmp", SearchOption.AllDirectories).Any(), "no temp files left");
    }

    static SaveBatch TextBatch(string folder, string text, Action<SaveResult> done = null)
    {
        var b = new SaveBatch(folder) { Done = done };
        b.Add(new SaveFile(Path.Combine(folder, "a.txt"), Encoding.UTF8.GetBytes("a" + text)));
        b.Add(new SaveFile(Path.Combine(folder, "metadata.json"), Encoding.UTF8.GetBytes("{\"v\":\"" + text + "\"}")));
        return b;
    }

    static void Coalescing()
    {
        string folder = NewFolder("coalesce");
        var writer = new SaveWriter();
        var done = new List<string>();
        int running = 0, maxRunning = 0;
        var gate = new WriteGate();
        SaveBatch Tracked(string text, WriteGate hold = null)
        {
            var b = TextBatch(folder, text, r => done.Add(text + (r.Ok ? "" : "!")));
            b.Prepare = () =>
            {
                int now = System.Threading.Interlocked.Increment(ref running);
                lock (done) maxRunning = Math.Max(maxRunning, now);
                hold?.Hold(); // 0.38: batch 1 stays in the writer until 2, 3 and the extra file are queued
                System.Threading.Thread.Sleep(5);
                System.Threading.Interlocked.Decrement(ref running);
            };
            return b;
        }
        writer.Enqueue(Tracked("1", gate)); // starts at once
        gate.WaitStarted(); // (was: sleep 50 ms and hope the writer took it)
        writer.Enqueue(Tracked("2")); // waits
        writer.Enqueue(Tracked("3")); // merged into 2
        var extra = new SaveBatch(folder);
        extra.Add(new SaveFile(Path.Combine(folder, "players", "guest.json"), Encoding.UTF8.GetBytes("{}")));
        writer.Enqueue(extra); // merged too (another file of the same folder)
        Assert.True(writer.Busy, "busy");
        gate.Release();
        writer.WaitIdle();
        Assert.Equal(2, writer.Coalesced, "two requests merged into the waiting one");
        Assert.Equal(2, writer.Completed, "two writes for four requests");
        Assert.Equal(1, maxRunning, "never two writers at the same time");
        Assert.Equal("a3", File.ReadAllText(Path.Combine(folder, "a.txt")), "newest content wins");
        Assert.True(File.ReadAllText(Path.Combine(folder, "metadata.json")).Contains("\"3\""), "metadata of the newest request");
        Assert.True(File.Exists(Path.Combine(folder, "players", "guest.json")), "merged extra file written");
        Assert.Equal("1,2,3", string.Join(",", done), "every request's completion ran (main thread, in order)");
        Assert.Equal(3, writer.Last.Requests, "last write carried 3 requests");
    }

    static void ErrorKeepsOldFiles()
    {
        string folder = NewFolder("error");
        string chunks = Path.Combine(folder, "chunks");
        var writer = new SaveWriter();
        var wc = new WorldChanges(3);
        var rock = new ResourceId(ResourceKind.Rock, 1, 1);
        wc.Harvest(rock, 8, 0f, 1);
        var first = new SaveBatch(folder);
        first.AddRange(wc.CaptureSave(chunks));
        first.Add(new SaveFile(Path.Combine(folder, "metadata.json"), Encoding.UTF8.GetBytes("{\"v\":1}")));
        writer.Enqueue(first);
        writer.WaitIdle();
        Assert.True(writer.Last.Ok, "first save ok");
        string region = Directory.GetFiles(chunks).Single();
        byte[] oldRegion = File.ReadAllBytes(region);
        string oldMeta = File.ReadAllText(Path.Combine(folder, "metadata.json"));

        wc.Harvest(rock, 8, 0f, 2);
        var bad = new SaveBatch(folder);
        bad.AddRange(wc.CaptureSave(chunks));
        bad.Add(new SaveFile(Path.Combine(folder, "entities", "units.json"), Encoding.UTF8.GetBytes("{broken"),
            tmp => throw new InvalidDataException("validation of the written unit file failed")));
        bad.Add(new SaveFile(Path.Combine(folder, "metadata.json"), Encoding.UTF8.GetBytes("{\"v\":2}")));
        SaveResult result = null;
        bad.Done = r => result = r;
        Assert.False(wc.HasUnsavedChanges, "captured");
        writer.Enqueue(bad);
        writer.WaitIdle();
        Assert.True(result != null && !result.Ok && result.Error.Contains("units.json"), "failure reported: " + result?.Error);
        Assert.True(File.ReadAllBytes(region).SequenceEqual(oldRegion), "old region file intact (nothing replaced)");
        Assert.Equal(oldMeta, File.ReadAllText(Path.Combine(folder, "metadata.json")), "old metadata intact");
        Assert.False(File.Exists(Path.Combine(folder, "entities", "units.json")), "failed file not created");
        Assert.False(Directory.EnumerateFiles(folder, "*.tmp", SearchOption.AllDirectories).Any(), "temp files removed");
        Assert.True(wc.HasUnsavedChanges, "the region is marked again for the next save");

        // The next save writes it.
        var again = new SaveBatch(folder);
        again.AddRange(wc.CaptureSave(chunks));
        writer.Enqueue(again);
        writer.WaitIdle();
        var wc2 = new WorldChanges(3);
        wc2.Load(chunks);
        Assert.True(writer.Last.Ok && wc2.TryGet(rock, out var s) && Math.Abs(s.Units - 5) < 1e-9, "saved by the next save");
    }

    static void LoadWaitsForWrite()
    {
        string folder = NewFolder("wait");
        string entities = Path.Combine(folder, "entities");
        var units = new UnitStore();
        for (int i = 0; i < 50; i++) units.Add(new Unit { X = i, Z = -i });
        var writer = new SaveWriter();
        var gate = new WriteGate();
        var batch = new SaveBatch(folder) { Prepare = gate.Hold };
        batch.Add(units.CaptureSave(entities));
        string player = Path.Combine(folder, "players", "local.json");
        batch.Add(new SaveFile(player, Encoding.UTF8.GetBytes("{\"x\":5}")));
        writer.Enqueue(batch);
        Assert.False(File.Exists(Path.Combine(entities, UnitStore.FileName)), "not on disk yet");
        Assert.True(writer.TryGetPending(player, out var pending) && Encoding.UTF8.GetString(pending) == "{\"x\":5}", "pending player file readable from the writer");
        gate.WaitStarted();
        Assert.False(File.Exists(Path.Combine(entities, UnitStore.FileName)), "not on disk while the writer holds the batch");
        gate.Release();
        Assert.True(writer.WaitIdle(120000), "timeout (wall): writer done");
        var back = new UnitStore();
        back.Load(entities);
        Assert.Equal(50, back.Count, "load after the wait sees the finished file");
        Assert.False(writer.TryGetPending(player, out _), "nothing pending after the write");
        Assert.False(writer.Busy, "idle");
    }

    static void JobAfterWrite()
    {
        string folder = NewFolder("job");
        var writer = new SaveWriter { TestDelayMs = 100 };
        writer.Enqueue(TextBatch(folder, "new"));
        string seen = null;
        SaveResult jr = null;
        writer.EnqueueJob(folder, "zip", () => seen = File.ReadAllText(Path.Combine(folder, "a.txt")), r => jr = r);
        writer.Enqueue(TextBatch(folder, "later")); // not merged across the job
        writer.WaitIdle();
        Assert.Equal("anew", seen, "the job saw the finished write");
        Assert.True(jr != null && jr.Ok && jr.JobText == "anew", "job result on the main thread");
        Assert.Equal(0, writer.Coalesced, "no request merged across a job");
        Assert.Equal("alater", File.ReadAllText(Path.Combine(folder, "a.txt")), "the save after the job written too");
    }

    static void SyncSameAsCapture()
    {
        string a = NewFolder("sync_a"), b = NewFolder("sync_b");
        var units = new UnitStore();
        units.Add(new Unit { X = 3, Z = 4, Carry = "item.wood", CarryCount = 2 });
        var piles = new PileStore();
        piles.Drop(1, 2, new[] { new ItemStack("item.stone", 3) });
        var buildings = new BuildingStore();
        buildings.Add(new Building { Def = "building.storage", X = 4, Z = 5, Storage = new List<SlotData> { new() { Slot = 0, Item = "item.wood", Count = 9, Wear = 2 } } });
        units.Save(a);
        piles.Save(a);
        buildings.Save(a);
        var batch = new SaveBatch(b);
        batch.Add(units.CaptureSave(b));
        batch.Add(piles.CaptureSave(b));
        batch.Add(buildings.CaptureSave(b));
        var r = SaveWriter.Run(batch);
        Assert.True(r.Ok, "run: " + r.Error);
        foreach (var name in new[] { UnitStore.FileName, PileStore.FileName, BuildingStore.FileName })
            Assert.True(File.ReadAllBytes(Path.Combine(a, name)).SequenceEqual(File.ReadAllBytes(Path.Combine(b, name))), $"{name}: same bytes");
    }
}
