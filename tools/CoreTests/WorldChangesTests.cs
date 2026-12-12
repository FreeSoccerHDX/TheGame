using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ModularSandbox.Game;

namespace ModularSandbox.CoreTests;

public static class WorldChangesTests
{
    const double Hour = 3600.0;

    public static void Register(Action<string, Action> add)
    {
        add("world: harvest until depleted, depletion is permanent (K17/K18)", HarvestUntilDepleted);
        add("world: less than one whole unit left depletes the node", FractionalRemainderDepletes);
        add("world: regeneration over time (lazy, capped at max)", Regeneration);
        add("world: equilibrium – harvesting slower than regeneration keeps the node", Equilibrium);
        add("world: unlimited mode never depletes", Unlimited);
        add("world: save/load round trip in the documented file format", SaveLoadRoundTrip);
        add("world: corrupt and newer region files are skipped, the rest loads", CorruptFilesSkipped);
        add("world: save writes only regions changed since load/save", SaveOnlyDirty);
        add("world: InArea snapshot by grid cell, half-open rectangle", InArea);
        add("world: concurrent reads while the main thread harvests", ConcurrentReads);
        add("world: All, ApplyState and ReplaceAll mirror stored states (multiplayer)", MirrorStates);
    }

    static readonly ResourceId Tree = new(ResourceKind.Tree, 10, -3);
    static readonly ResourceId Rock = new(ResourceKind.Rock, -2, 7);

    static void HarvestUntilDepleted()
    {
        var wc = new WorldChanges(1);
        var changed = new List<ResourceId>();
        wc.Changed += changed.Add;
        Assert.Equal(4.0, wc.UnitsLeft(Tree, 4, 0f), "untouched node has max units");
        Assert.False(wc.TryGet(Tree, out _), "untouched node not stored");
        Assert.Equal(0, wc.Count, "nothing stored");

        for (int i = 0; i < 4; i++)
        {
            Assert.False(wc.IsDepleted(Tree), $"not depleted before unit {i + 1}");
            Assert.Equal(1, wc.Harvest(Tree, 4, 0f), $"unit {i + 1} taken");
            wc.Now += 5;
        }
        Assert.True(wc.IsDepleted(Tree), "depleted after 4 units");
        Assert.Equal(4, changed.Count, "Changed per successful harvest");
        Assert.True(changed.All(id => id == Tree), "Changed carries the id");
        Assert.True(wc.TryGet(Tree, out var s) && s.Status == NodeStatus.Depleted && s.Units == 0 && s.MaxUnits == 4, "stored as depleted");
        Assert.Equal(0, wc.Harvest(Tree, 4, 0f), "nothing more");
        Assert.Equal(4, changed.Count, "no Changed when nothing taken");

        wc.Now += 1000 * Hour;
        Assert.True(wc.IsDepleted(Tree), "still depleted after a long time");
        Assert.Equal(0.0, wc.UnitsLeft(Tree, 4, 5f), "depleted stays at 0 even with a regen rate");
        Assert.Equal(0, wc.Harvest(Tree, 4, 5f), "cannot harvest a depleted node");

        // A rock with regeneration depleted by fast mining never comes back either.
        Assert.Equal(3, wc.Harvest(Rock, 3, 2f, units: 10), "takes only what is there");
        Assert.True(wc.IsDepleted(Rock), "rock depleted");
        wc.Now += 500 * Hour;
        Assert.Equal(0.0, wc.UnitsLeft(Rock, 3, 2f), "no regeneration after depletion (K17)");
        Assert.Equal(0, wc.Harvest(Rock, 3, 2f), "still gone");
        Assert.Equal(0, wc.Harvest(new ResourceId(ResourceKind.Rock, 1, 1), 3, 2f, units: 0), "0 units requested → 0");
    }

    static void FractionalRemainderDepletes()
    {
        var wc = new WorldChanges(1);
        Assert.Equal(4, wc.Harvest(Rock, 5, 1f, units: 4), "4 of 5");
        Assert.False(wc.IsDepleted(Rock), "exactly 1 left → still active");
        Assert.Equal(1, wc.Harvest(Rock, 5, 1f), "last unit");
        Assert.True(wc.IsDepleted(Rock), "0 left → depleted");

        var other = new ResourceId(ResourceKind.Rock, 40, 40);
        Assert.Equal(2, wc.Harvest(other, 5, 1f, units: 2), "2 of 5");
        wc.Now += 0.5 * Hour; // 3.5 now
        Assert.Near(3.5, wc.UnitsLeft(other, 5, 1f), 1e-9, "regenerated half a unit");
        Assert.Equal(3, wc.Harvest(other, 5, 1f, units: 3), "3 whole units");
        Assert.True(wc.IsDepleted(other), "0.5 left cannot yield another unit → depleted");
    }

    static void Regeneration()
    {
        var wc = new WorldChanges(5);
        Assert.Equal(5, wc.Harvest(Rock, 10, 2f, units: 5), "take 5 of 10");
        Assert.Equal(5.0, wc.UnitsLeft(Rock, 10, 2f), "5 left right away");
        wc.Now = 0.5 * Hour;
        Assert.Near(6.0, wc.UnitsLeft(Rock, 10, 2f), 1e-9, "+1 after half an hour at 2/h");
        wc.Now = 2 * Hour;
        Assert.Near(9.0, wc.UnitsLeft(Rock, 10, 2f), 1e-9, "+4 after two hours");
        Assert.True(wc.TryGet(Rock, out var lazy) && lazy.Units == 5 && lazy.LastTime == 0, "stored state is lazy (not rewritten by reads)");
        wc.Now = 10 * Hour;
        Assert.Equal(10.0, wc.UnitsLeft(Rock, 10, 2f), "capped at max");
        Assert.Equal(1, wc.Harvest(Rock, 10, 2f), "harvest one");
        Assert.True(wc.TryGet(Rock, out var s) && s.Units == 9 && s.LastTime == 10 * Hour, "stored 9 at the harvest time");

        wc.Now = -50; // clock earlier than the last write (e.g. an older save): no negative regeneration
        Assert.Equal(9.0, wc.UnitsLeft(Rock, 10, 2f), "no regeneration backwards in time");
        wc.Now = 10 * Hour + 3 * Hour;
        Assert.Near(9.75, wc.UnitsLeft(Rock, 10, 0.25f), 1e-9, "rate is taken from the argument: 0.25/h for 3 h");
        Assert.Equal(10.0, wc.UnitsLeft(Rock, 10, 2f), "2/h for 3 h is capped at max");
    }

    static void Equilibrium()
    {
        var rock = ResourceDatabase.Get(ResourceDatabase.Rock);
        var wc = new WorldChanges(2024);
        int max = ResourceRules.MaxUnits(rock, 1.0f); // 7
        const float regen = 1.5f;

        // One unit per hour against 1.5 units per hour regeneration: sustainable forever.
        int taken = 0;
        for (int cycle = 0; cycle < 1000; cycle++)
        {
            taken += wc.Harvest(Rock, max, regen);
            wc.Now += Hour;
        }
        Assert.Equal(1000, taken, "every hourly harvest succeeded");
        Assert.False(wc.IsDepleted(Rock), "node alive after 1000 cycles");

        // Short over-harvesting is fine as long as stock is left, then regeneration catches up.
        Assert.Equal(3, wc.Harvest(Rock, max, regen, units: 3), "burst of 3");
        Assert.False(wc.IsDepleted(Rock), "burst left stock");
        for (int cycle = 0; cycle < 200; cycle++)
        {
            Assert.Equal(1, wc.Harvest(Rock, max, regen), $"cycle {cycle} after burst");
            wc.Now += Hour;
        }
        Assert.False(wc.IsDepleted(Rock), "recovered after the burst");

        // Harvesting faster than regeneration (2 units/h against 1.5/h) eventually depletes.
        var other = new ResourceId(ResourceKind.Rock, 99, 99);
        int cycles = 0;
        while (!wc.IsDepleted(other) && cycles < 100)
        {
            wc.Harvest(other, max, regen, units: 2);
            wc.Now += Hour;
            cycles++;
        }
        Assert.True(wc.IsDepleted(other), "over-harvesting depletes the node");
        Assert.True(cycles > 3, $"over-harvesting needed several cycles ({cycles})");
    }

    static void Unlimited()
    {
        var wc = new WorldChanges(3) { Unlimited = true };
        int events = 0;
        wc.Changed += _ => events++;
        for (int i = 0; i < 100; i++) Assert.Equal(1, wc.Harvest(Tree, 4, 0f), $"unlimited harvest {i}");
        Assert.False(wc.IsDepleted(Tree), "tree never depletes");
        Assert.True(wc.UnitsLeft(Tree, 4, 0f) >= 1.0, "at least 1 unit stays");
        Assert.Equal(1, wc.Harvest(Tree, 4, 0f, units: 10), "with 1 unit left, a big request takes 1");
        Assert.Equal(101, events, "Changed raised for each harvest");

        Assert.Equal(6, wc.Harvest(Rock, 6, 1f, units: 6), "all units of a fresh node");
        Assert.False(wc.IsDepleted(Rock), "rock not depleted in unlimited mode");
        wc.Now += 3 * Hour;
        Assert.Near(4.0, wc.UnitsLeft(Rock, 6, 1f), 1e-9, "1 kept + 3 regenerated");
    }

    static WorldChanges Sample(out List<ResourceId> ids)
    {
        var wc = new WorldChanges(777);
        ids = new List<ResourceId>
        {
            new(ResourceKind.Tree, 3, 4),          // region 0,0
            new(ResourceKind.Tree, -200, 7),       // region -2,0
            new(ResourceKind.Rock, 300, -65),      // region 4,-2
            new(ResourceKind.Rock, 1, 2),          // region 0,0
            new(ResourceKind.Tree, 128, 128),      // region 1,1 – will be depleted
        };
        wc.Now = 1234.5;
        wc.Harvest(ids[0], 5, 0f, 2);
        wc.Now = 2000.25;
        wc.Harvest(ids[1], 6, 0f, 1);
        wc.Harvest(ids[2], 12, 1.37f, 5);
        wc.Now = 2222;
        wc.Harvest(ids[3], 3, 0.8f, 1);
        wc.Harvest(ids[4], 4, 0f, 4);
        return wc;
    }

    static void SaveLoadRoundTrip()
    {
        string folder = Program.NewTempFolder("chunks");
        var wc = Sample(out var ids);
        Assert.True(wc.HasUnsavedChanges, "unsaved changes before save");
        wc.Save(folder);
        Assert.True(wc.LastError == null, "save without error: " + wc.LastError);
        Assert.False(wc.HasUnsavedChanges, "clean after save");

        var files = Directory.GetFiles(folder).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal("r_-2_0.json.gz,r_0_0.json.gz,r_1_1.json.gz,r_4_-2.json.gz", string.Join(",", files), "one file per touched region, no temp files");

        // Documented format: gzip JSON {"version":1,"region":[rx,rz],"nodes":[{"id","units","max","status","t"}]}
        using (var doc = JsonDocument.Parse(Gunzip(Path.Combine(folder, "r_0_0.json.gz"))))
        {
            var root = doc.RootElement;
            Assert.Equal(1, root.GetProperty("version").GetInt32(), "version");
            Assert.Equal("[0,0]", root.GetProperty("region").GetRawText(), "region");
            var nodes = root.GetProperty("nodes").EnumerateArray().ToList();
            Assert.Equal(2, nodes.Count, "two nodes in region 0,0");
            var t = nodes.Single(n => n.GetProperty("id").GetString() == "T:3,4");
            Assert.Equal(3.0, t.GetProperty("units").GetDouble(), "units");
            Assert.Equal(5, t.GetProperty("max").GetInt32(), "max");
            Assert.Equal("active", t.GetProperty("status").GetString(), "status");
            Assert.Equal(1234.5, t.GetProperty("t").GetDouble(), "t");
        }
        using (var doc = JsonDocument.Parse(Gunzip(Path.Combine(folder, "r_1_1.json.gz"))))
        {
            var n = doc.RootElement.GetProperty("nodes")[0];
            Assert.Equal("depleted", n.GetProperty("status").GetString(), "depleted status written");
        }

        var loaded = new WorldChanges(777);
        int events = 0;
        loaded.Changed += _ => events++;
        loaded.Load(folder);
        Assert.True(loaded.LastError == null, "load without error: " + loaded.LastError);
        Assert.Equal(wc.Count, loaded.Count, "same node count");
        Assert.False(loaded.HasUnsavedChanges, "clean after load");
        Assert.Equal(0, events, "load raises no Changed events");
        foreach (var id in ids)
        {
            Assert.True(wc.TryGet(id, out var a), $"{id} present before save");
            Assert.True(loaded.TryGet(id, out var b), $"{id} present after load");
            Assert.Equal(a, b, $"{id} state equal after round trip");
        }
        Assert.True(loaded.IsDepleted(ids[4]), "depleted survives save/load");

        var empty = new WorldChanges(1);
        empty.Load(Path.Combine(folder, "does_not_exist"));
        Assert.True(empty.LastError == null && empty.Count == 0, "missing folder = no changes");
        empty.Save(Path.Combine(folder, "unused"));
        Assert.False(Directory.Exists(Path.Combine(folder, "unused")), "nothing to save → no folder created");
    }

    static void CorruptFilesSkipped()
    {
        string folder = Program.NewTempFolder("corrupt");
        var wc = Sample(out var ids);
        wc.Save(folder);

        File.WriteAllBytes(Path.Combine(folder, "r_9_9.json.gz"), Encoding.UTF8.GetBytes("this is not gzip"));
        File.WriteAllBytes(Path.Combine(folder, "r_8_8.json.gz"), Gzip("{\"version\":99,\"region\":[8,8],\"nodes\":[{\"id\":\"T:1024,1024\",\"units\":1,\"max\":5,\"status\":\"active\",\"t\":0}]}"));
        File.WriteAllBytes(Path.Combine(folder, "r_7_7.json.gz"), Gzip("{\"version\":1,\"region\":[7,7],\"nodes\":[ {\"id\":")); // truncated JSON
        File.WriteAllBytes(Path.Combine(folder, "r_6_6.json.gz"), Gzip(
            "{\"version\":1,\"region\":[6,6],\"nodes\":[{\"id\":\"T:768,768\",\"units\":2,\"max\":5,\"status\":\"active\",\"t\":3}," +
            "{\"id\":\"garbage\",\"units\":2,\"max\":5,\"status\":\"active\",\"t\":3}]}")); // one bad node
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "ignored");
        File.WriteAllText(Path.Combine(folder, "r_0_0.json.gz.tmp"), "stale temp file");

        var loaded = new WorldChanges(777);
        loaded.Load(folder);
        Assert.True(loaded.LastError != null, "LastError set");
        Assert.True(loaded.LastError.Contains("r_9_9") && loaded.LastError.Contains("r_8_8") && loaded.LastError.Contains("r_7_7"), "all bad files named: " + loaded.LastError);
        Assert.True(loaded.LastError.Contains("newer"), "newer version reported");
        Assert.Equal(ids.Count + 1, loaded.Count, "the good files (and the good node of r_6_6) still load");
        foreach (var id in ids) Assert.True(loaded.TryGet(id, out _), $"{id} loaded");
        Assert.True(loaded.TryGet(new ResourceId(ResourceKind.Tree, 768, 768), out _), "good node next to a bad one loaded");
        Assert.False(loaded.TryGet(new ResourceId(ResourceKind.Tree, 1024, 1024), out _), "node of the newer file not loaded");

        // Harvesting in the skipped newer region keeps a copy of the unreadable file before overwriting it.
        var inSkipped = new ResourceId(ResourceKind.Tree, 1030, 1030); // region 8,8
        loaded.Harvest(inSkipped, 5, 0f);
        loaded.Save(folder);
        Assert.True(loaded.LastError == null, "save ok: " + loaded.LastError);
        Assert.True(File.Exists(Path.Combine(folder, "r_8_8.json.gz.unreadable")), "copy of the unreadable file kept");
        var again = new WorldChanges(777);
        again.Load(folder);
        Assert.True(again.TryGet(inSkipped, out _), "rewritten region loads");
    }

    static void SaveOnlyDirty()
    {
        string folder = Program.NewTempFolder("dirty");
        var wc = Sample(out var ids);
        wc.Save(folder);
        string a = Path.Combine(folder, "r_-2_0.json.gz");
        string b = Path.Combine(folder, "r_0_0.json.gz");
        File.Delete(a);
        var oldB = File.ReadAllBytes(b);

        wc.Save(folder);
        Assert.False(File.Exists(a), "nothing changed → nothing written");

        wc.Now += Hour;
        wc.Harvest(ids[0], 5, 0f); // region 0,0
        wc.Save(folder);
        Assert.False(File.Exists(a), "unchanged region not rewritten");
        Assert.False(oldB.SequenceEqual(File.ReadAllBytes(b)), "changed region rewritten");
        Assert.Equal(0, Directory.GetFiles(folder, "*.tmp").Length, "no temp files left");

        var re = new WorldChanges(777);
        re.Load(folder);
        Assert.True(re.TryGet(ids[0], out var s) && s.Units == 2, "new state saved");
        re.Harvest(ids[1], 6, 0f); // region -2,0 – after load only this region is dirty
        re.Save(folder);
        Assert.True(File.Exists(a), "region written again after a change following load");
    }

    static void InArea()
    {
        var wc = new WorldChanges(1);
        var t1 = new ResourceId(ResourceKind.Tree, 10, 10);   // cell 40,40
        var r1 = new ResourceId(ResourceKind.Rock, 10, 10);   // cell 80,80
        var t2 = new ResourceId(ResourceKind.Tree, -1, -1);   // cell -4,-4
        var far = new ResourceId(ResourceKind.Tree, 1000, 1000); // cell 4000,4000
        foreach (var id in new[] { t1, r1, t2, far }) wc.Harvest(id, 5, 0f);

        Ids(wc.InArea(0, 0, 64, 64), "0..64", t1);
        Ids(wc.InArea(-10, -10, 100, 100), "-10..100", t1, r1, t2);
        Ids(wc.InArea(0, 0, 40, 40), "max is exclusive");
        Ids(wc.InArea(40, 40, 41, 41), "min is inclusive", t1);
        Ids(wc.InArea(-4, -4, 0, 0), "negative cell", t2);
        Ids(wc.InArea(3990, 3990, 4100, 4100), "far region", far);
        Ids(wc.InArea(-1e9, -1e9, 1e9, 1e9), "everything", t1, r1, t2, far);
        var snap = wc.InArea(0, 0, 64, 64);
        Assert.Equal(4.0, snap[0].Value.Units, "snapshot carries the state");
    }

    static void Ids(List<KeyValuePair<ResourceId, ResourceState>> list, string what, params ResourceId[] expected)
    {
        var got = list.Select(kv => kv.Key.ToString()).OrderBy(s => s, StringComparer.Ordinal).ToArray();
        var want = expected.Select(id => id.ToString()).OrderBy(s => s, StringComparer.Ordinal).ToArray();
        Assert.Equal(string.Join(" ", want), string.Join(" ", got), $"InArea {what}");
    }

    static void ConcurrentReads()
    {
        // 0.38: deterministic under machine load. The readers signal that they run before the first write, and
        // after every batch of writes the main thread waits until each reader has read again, so reads provably
        // overlap the writes however the threads are scheduled. Only a hang is caught by a wall-clock limit.
        const int Readers = 4, Batches = 10, PerBatch = 300;
        var wc = new WorldChanges(9);
        using var stop = new CancellationTokenSource();
        using var started = new CountdownEvent(Readers);
        var reads = new long[Readers];
        var readers = Enumerable.Range(0, Readers).Select(k => Task.Factory.StartNew(() =>
        {
            var rnd = new Random(k);
            started.Signal();
            while (!stop.IsCancellationRequested)
            {
                var id = new ResourceId(ResourceKind.Tree, rnd.Next(0, 300), rnd.Next(0, 300));
                wc.TryGet(id, out _);
                wc.IsDepleted(id);
                wc.UnitsLeft(id, 5, 0f);
                var area = wc.InArea(0, 0, 600, 600);
                _ = wc.Count;
                if (area.Any(kv => kv.Value == null)) throw new InvalidOperationException("null state in snapshot");
                Interlocked.Increment(ref reads[k]);
            }
        }, TaskCreationOptions.LongRunning)).ToArray(); // own threads: no wait for the thread pool

        var wall = System.Diagnostics.Stopwatch.StartNew(); // hang guard only, never a pass condition
        bool timedOut = false;
        void WaitFor(Func<bool> done)
        {
            while (!done() && !timedOut)
            {
                if (readers.Any(t => t.IsCompleted)) break; // a reader failed: reported by WaitAll below
                if (wall.Elapsed.TotalSeconds > 120) timedOut = true;
                else Thread.Sleep(1);
            }
        }

        WaitFor(() => started.CurrentCount == 0);
        int overlapped = 0;
        for (int b = 0; b < Batches && !timedOut; b++)
        {
            var before = reads.Select(r => Interlocked.Read(ref r)).ToArray();
            for (int n = 0; n < PerBatch; n++)
            {
                int i = b * PerBatch + n;
                wc.Now = i;
                wc.Harvest(new ResourceId(ResourceKind.Tree, i % 150, i / 150 * 7), 5, 0f, 1 + i % 3);
            }
            WaitFor(() => Enumerable.Range(0, Readers).All(k => Interlocked.Read(ref reads[k]) > before[k]));
            if (Enumerable.Range(0, Readers).All(k => Interlocked.Read(ref reads[k]) > before[k])) overlapped++;
        }
        stop.Cancel();
        Task.WaitAll(readers); // rethrows any reader exception (inconsistent read)
        Assert.True(!timedOut, "timeout (wall): readers did not run within 120 s");
        Assert.Equal(150 * 20, wc.Count, "all nodes stored");
        Assert.Equal(Batches, overlapped, "every reader read after every batch of writes");
    }

    static void MirrorStates()
    {
        var authority = new WorldChanges(5) { Now = 100 };
        authority.Harvest(Tree, 5, 0f, 2);
        authority.Now = 130;
        authority.Harvest(Rock, 4, 1f, 4); // used up
        var far = new ResourceId(ResourceKind.Tree, 900, 900); // another region
        authority.Harvest(far, 3, 0f, 1);

        var all = authority.All();
        Assert.Equal(3, all.Count, "All lists every stored node");
        Assert.True(all[0].Key == Tree && all[1].Key == far && all[2].Key == Rock, "All ordered by kind, GZ, GX");

        var mirror = new WorldChanges(5) { Now = 130 };
        var changed = new List<ResourceId>();
        mirror.Changed += changed.Add;
        authority.TryGet(Tree, out var treeState);
        mirror.ApplyState(Tree, treeState);
        Assert.True(mirror.TryGet(Tree, out var got) && got == treeState, "ApplyState stores the state as given");
        Assert.Equal(3.0, mirror.UnitsLeft(Tree, 5, 0f), "units follow the applied state");
        Assert.Equal(1, mirror.Count, "count after apply");
        Assert.True(changed.SequenceEqual(new[] { Tree }), "ApplyState raises Changed");
        Assert.True(mirror.HasUnsavedChanges, "applied region is marked changed");

        mirror.ApplyState(Tree, null);
        Assert.False(mirror.TryGet(Tree, out _), "null removes the stored state");
        Assert.Equal(0, mirror.Count, "count after remove");
        Assert.Equal(5.0, mirror.UnitsLeft(Tree, 5, 0f), "removed node is untouched again");
        Assert.Equal(2, changed.Count, "removal raises Changed");
        mirror.ApplyState(Rock, null); // unknown: still raises, no harm
        Assert.Equal(0, mirror.Count, "removing an unknown node changes nothing");

        // Replace: Tree differs (added), Rock added, far added; a stale node goes away.
        var stale = new ResourceId(ResourceKind.Rock, 1, 1);
        mirror.ApplyState(stale, new ResourceState(1, 2, NodeStatus.Active, 50));
        changed.Clear();
        mirror.ReplaceAll(all);
        Assert.Equal(3, mirror.Count, "count after replace");
        Assert.False(mirror.TryGet(stale, out _), "stale node removed");
        Assert.True(mirror.IsDepleted(Rock), "depleted state taken over");
        Assert.Equal(4, changed.Count, "Changed for 3 new + 1 removed");
        Assert.True(changed.Contains(stale) && changed.Contains(Tree) && changed.Contains(Rock) && changed.Contains(far), "Changed ids");
        Assert.True(mirror.All().SequenceEqual(all), "mirror equals authority");

        changed.Clear();
        mirror.ReplaceAll(authority.All());
        Assert.Equal(0, changed.Count, "same states again: no Changed");
        mirror.ReplaceAll(null);
        Assert.Equal(0, mirror.Count, "null replaces with nothing");
        Assert.Equal(3, changed.Count, "Changed for every removed node");
    }

    static string Gunzip(string path)
    {
        using var fs = File.OpenRead(path);
        using var gz = new GZipStream(fs, CompressionMode.Decompress);
        using var reader = new StreamReader(gz, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    static byte[] Gzip(string text)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            gz.Write(bytes, 0, bytes.Length);
        }
        return ms.ToArray();
    }
}
