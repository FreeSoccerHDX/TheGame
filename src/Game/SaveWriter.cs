using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Gnomeworks.Game;

// 0.20: asynchronous saving ("Speichern läuft im Hintergrund"). Godot-free (compiled into tools/CoreTests).
//
// A save is captured on the main thread into a SaveBatch: every file as finished bytes, or as an encoder that
// works only on a private copy (cloned units/buildings/piles, region DTOs) — never on live game objects. The
// SaveWriter then writes the batch on one background task: all temp files first (written, flushed, validated),
// and only when every file of the batch is good are they moved over the old files (metadata.json last). A
// failed batch replaces nothing, so the old save stays intact and consistent. Completions (per file and per
// batch) are queued and run on the main thread by Pump().

/// <summary>One file of a captured save: its bytes (or an encoder over captured data) and how to check it.</summary>
public sealed class SaveFile
{
    public SaveFile(string path, byte[] bytes, Action<string> validate = null)
    {
        Path = path;
        Bytes = bytes;
        Validate = validate;
    }

    public SaveFile(string path, Func<byte[]> encode, Action<string> validate = null)
    {
        Path = path;
        Encode = encode;
        Validate = validate;
    }

    public string Path { get; }
    /// <summary>Finished content (serialised on the main thread), or null when <see cref="Encode"/> is set.</summary>
    public byte[] Bytes { get; private set; }
    /// <summary>Produces the content on the writer thread; must use only data captured for this save (copies), never live objects.</summary>
    public Func<byte[]> Encode { get; }
    /// <summary>Reads the temp file back and throws when it is not what was meant to be written (writer thread; captured values only).</summary>
    public Action<string> Validate { get; }
    /// <summary>The existing file could not be read at load: keep it as "*.unreadable" before it is replaced.</summary>
    public bool KeepUnreadable { get; init; }
    internal static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Unreadable = new();

    /// <summary>
    /// A store could not read its file at load and starts empty: keep the file as "*.unreadable" before the next save replaces it.
    /// Copies at once; when that fails (file locked), <see cref="WriteTemp"/> tries again.
    /// </summary>
    public static void MarkUnreadable(string path)
    {
        try
        {
            File.Copy(path, path + ".unreadable", overwrite: true);
            Unreadable.TryRemove(path, out _);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Unreadable[path] = true;
        }
    }

    /// <summary>Main thread, after the batch was committed.</summary>
    public Action Written { get; set; }
    /// <summary>Main thread, after the batch failed (nothing of it replaced).</summary>
    public Action Failed { get; set; }

    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>The content (encodes once on first use).</summary>
    public byte[] Content() => Bytes ??= Encode?.Invoke() ?? Array.Empty<byte>();

    /// <summary>Writes this file now on the calling thread (temp → validate → replace); throws on failure.</summary>
    public void WriteNow()
    {
        string tmp = SaveWriter.WriteTemp(this);
        SaveWriter.Commit(tmp, Path);
    }
}

/// <summary>Everything one save request writes, captured at one point in time.</summary>
public sealed class SaveBatch
{
    public SaveBatch(string folder, string label = "save")
    {
        Folder = folder;
        Label = label;
    }

    /// <summary>World folder: requests for the same folder are written one after the other and coalesced while waiting.</summary>
    public string Folder { get; }
    public string Label { get; set; }
    public List<SaveFile> Files { get; } = new();
    /// <summary>Writer thread, before the files (e.g. the copy of the previous files into backups/). Errors are only warnings.</summary>
    public Action Prepare { get; set; }
    /// <summary>A background job instead of files (e.g. a backup zip); its text is the result. Never coalesced.</summary>
    public Func<string> Job { get; set; }
    /// <summary>Main-thread time spent capturing this batch (ms), for the log and the bench.</summary>
    public double CaptureMs { get; set; }
    /// <summary>Main thread, when the batch is done (written or failed).</summary>
    public Action<SaveResult> Done { get; set; }
    /// <summary>Capture problems (a store that could not be serialised); written into the result as warnings.</summary>
    public List<string> Warnings { get; } = new();
    /// <summary>0.49: parts captured for this batch, and those of them that failed: their old files stay (<see cref="SaveProblems.PartName"/>).</summary>
    public HashSet<string> Parts { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Missing { get; } = new();

    /// <summary>0.49: captures one part of the save; a part that cannot be captured keeps its old file and makes the save incomplete.</summary>
    public void Capture(string part, Action capture)
    {
        Parts.Add(part);
        int before = Files.Count;
        try
        {
            capture();
        }
        catch (Exception e)
        {
            Files.RemoveRange(before, Files.Count - before); // no half part
            Missing.Add(part);
            Warnings.Add($"{part}: not saved ({e.Message})");
        }
    }

    public void Add(SaveFile file)
    {
        if (file == null) return;
        int i = Files.FindIndex(f => string.Equals(f.Path, file.Path, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) Files[i] = file;
        else Files.Add(file);
    }

    public void AddRange(IEnumerable<SaveFile> files)
    {
        foreach (var f in files ?? Enumerable.Empty<SaveFile>()) Add(f);
    }
}

/// <summary>Outcome of one batch.</summary>
public sealed class SaveResult
{
    /// <summary>Every captured file is on disk. Parts that could not be captured are in <see cref="Missing"/>: "Gespeichert" needs <see cref="Complete"/>.</summary>
    public bool Ok { get; init; }
    /// <summary>0.49: the whole world is on disk.</summary>
    public bool Complete => Ok && Missing.Count == 0;
    /// <summary>0.49: parts that were not captured (their old files stay).</summary>
    public List<string> Missing { get; init; } = new();
    /// <summary>0.49: the folder now holds files of two points in time (a part missing, or replacing the files stopped halfway).</summary>
    public bool Mixed { get; init; }
    /// <summary>First problem (German, for the player) or null.</summary>
    public string Error { get; init; }
    /// <summary>0.49: what the player reads when the save is not <see cref="Complete"/> (one or two whole sentences).</summary>
    public string Problem => !Ok ? (string.IsNullOrWhiteSpace(Error) ? "Unbekannter Fehler." : Error) : Missing.Count > 0 ? SaveProblems.MissingText(Missing) : null;
    public List<string> Warnings { get; init; } = new();
    public int Files { get; init; }
    public long Bytes { get; init; }
    public double CaptureMs { get; init; }
    /// <summary>Background time of the write (ms).</summary>
    public double WriteMs { get; init; }
    /// <summary>Requests merged into this write (1 = not coalesced).</summary>
    public int Requests { get; init; }
    /// <summary>Text of a <see cref="SaveBatch.Job"/>.</summary>
    public string JobText { get; init; }
}

/// <summary>
/// Writes captured saves on one background task, strictly one after the other (never two writers on a folder).
/// A request that arrives while an earlier one for the same folder still waits is merged into it (newer files win).
/// Thread rules: Enqueue, Pump and WaitIdle belong to the main thread; the writer thread touches only the batches.
/// </summary>
public sealed class SaveWriter
{
    readonly object _gate = new();
    readonly List<SaveBatch> _queue = new();
    readonly List<int> _requests = new();
    readonly ConcurrentQueue<Action> _completions = new();
    readonly ConcurrentDictionary<string, byte[]> _inFlight = new(StringComparer.OrdinalIgnoreCase);
    readonly ManualResetEventSlim _idle = new(true);
    bool _running;

    /// <summary>Tests: delay per batch on the writer thread (simulates a slow disk).</summary>
    public int TestDelayMs { get; set; }
    /// <summary>Number of requests merged into a waiting batch so far.</summary>
    public int Coalesced { get; private set; }
    /// <summary>Batches written (ok or failed).</summary>
    public int Completed { get; private set; }
    /// <summary>Result of the last finished batch.</summary>
    public SaveResult Last { get; private set; }

    /// <summary>A batch is waiting or being written.</summary>
    public bool Busy
    {
        get { lock (_gate) return _running || _queue.Count > 0; }
    }

    /// <summary>Queues a captured batch; starts the writer task if it is not running. Main thread.</summary>
    public void Enqueue(SaveBatch batch)
    {
        if (batch == null) return;
        lock (_gate)
        {
            foreach (var f in batch.Files)
            {
                if (f.Bytes != null) _inFlight[f.Path] = f.Bytes;
            }
            var last = _queue.Count > 0 ? _queue[^1] : null;
            if (last != null && last.Job == null && batch.Job == null && batch.Folder != null
                && string.Equals(last.Folder, batch.Folder, StringComparison.OrdinalIgnoreCase))
            {
                Merge(last, batch);
                _requests[^1]++;
                Coalesced++;
            }
            else
            {
                _queue.Add(batch);
                _requests.Add(1);
            }
            if (!_running)
            {
                _running = true;
                _idle.Reset();
                Task.Run(Loop);
            }
        }
    }

    /// <summary>Queues a background job (e.g. a backup zip) behind the pending writes. Main thread.</summary>
    public void EnqueueJob(string folder, string label, Func<string> job, Action<SaveResult> done)
    {
        Enqueue(new SaveBatch(folder, label) { Job = job, Done = done });
    }

    /// <summary>Content of a file that is queued or being written (newest), so a reader never sees an old file. Any thread.</summary>
    public bool TryGetPending(string path, out byte[] bytes) => _inFlight.TryGetValue(path, out bytes);

    /// <summary>Runs the queued completions (per-file and per-batch callbacks). Main thread; returns how many ran.</summary>
    public int Pump()
    {
        int n = 0;
        while (_completions.TryDequeue(out var a))
        {
            n++;
            a();
        }
        return n;
    }

    /// <summary>0.39: blocks until every queued write is done without running completions. Any thread.</summary>
    public void WaitWritten() => _idle.Wait();

    /// <summary>Blocks until every queued write is done, then runs the completions. Main thread. False on timeout.</summary>
    public bool WaitIdle(int timeoutMs = Timeout.Infinite)
    {
        bool done = _idle.Wait(timeoutMs);
        Pump();
        return done;
    }

    // ---- writer thread --------------------------------------------------------------------------

    void Loop()
    {
        while (true)
        {
            SaveBatch batch;
            int requests;
            lock (_gate)
            {
                if (_queue.Count == 0)
                {
                    _running = false;
                    _idle.Set();
                    return;
                }
                batch = _queue[0];
                requests = _requests[0];
                _queue.RemoveAt(0);
                _requests.RemoveAt(0);
            }
            SaveResult result;
            try
            {
                result = Run(batch, requests, TestDelayMs);
            }
            catch (Exception e) // never let the loop die
            {
                result = new SaveResult { Ok = false, Error = SaveProblems.Text(e), CaptureMs = batch.CaptureMs, Requests = requests };
            }
            foreach (var f in batch.Files)
            {
                if (_inFlight.TryGetValue(f.Path, out var b) && ReferenceEquals(b, f.Bytes)) _inFlight.TryRemove(new KeyValuePair<string, byte[]>(f.Path, b));
            }
            var files = batch.Files.ToList();
            _completions.Enqueue(() =>
            {
                Last = result;
                Completed++;
                foreach (var f in files) (result.Ok ? f.Written : f.Failed)?.Invoke();
                batch.Done?.Invoke(result);
            });
        }
    }

    /// <summary>Writes one batch on the calling thread (the writer task; tests and tools may call it directly).</summary>
    public static SaveResult Run(SaveBatch batch, int requests = 1, int delayMs = 0)
    {
        long t0 = Stopwatch.GetTimestamp();
        var warnings = new List<string>(batch.Warnings);
        if (delayMs > 0) Thread.Sleep(delayMs);
        if (batch.Job != null)
        {
            string text = null, error = null;
            try { text = batch.Job(); }
            catch (Exception e)
            {
                error = SaveProblems.Text(e);
                warnings.Add($"{batch.Label}: {e.GetType().Name}: {e.Message}");
            }
            return new SaveResult { Ok = error == null, Error = error, JobText = text, WriteMs = Ms(t0), CaptureMs = batch.CaptureMs, Requests = requests, Warnings = warnings };
        }
        try { batch.Prepare?.Invoke(); }
        catch (Exception e) { warnings.Add("backup copy: " + e.Message); }

        // Phase 1: every temp file written, flushed and validated (in parallel for many files).
        var files = batch.Files;
        var temps = new string[files.Count];
        var errors = new ConcurrentQueue<string>();
        void One(int i)
        {
            try { temps[i] = WriteTemp(files[i]); }
            catch (Exception e)
            {
                errors.Enqueue($"{SaveProblems.Text(e)} Betroffen ist die Datei {files[i].Name}.");
                lock (warnings) warnings.Add($"{files[i].Name}: {e.GetType().Name}: {e.Message}");
            }
        }
        if (files.Count < 4) for (int i = 0; i < files.Count; i++) One(i);
        else Parallel.For(0, files.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8) }, One);

        long bytes = 0;
        foreach (var f in files) bytes += f.Bytes?.LongLength ?? 0;
        if (!errors.IsEmpty)
        {
            foreach (var t in temps) if (t != null) TryDelete(t);
            return new SaveResult { Ok = false, Error = errors.First(), Missing = batch.Missing.ToList(), Warnings = warnings, Files = files.Count, Bytes = bytes, CaptureMs = batch.CaptureMs, WriteMs = Ms(t0), Requests = requests };
        }

        // Phase 2: replace the old files (renames only; in list order, metadata.json comes last).
        string commitError = null;
        int replaced = 0;
        for (int i = 0; i < files.Count; i++)
        {
            try
            {
                Commit(temps[i], files[i].Path);
                replaced++;
            }
            catch (Exception e)
            {
                commitError ??= $"{SaveProblems.Text(e)} Betroffen ist die Datei {files[i].Name}.";
                warnings.Add($"{files[i].Name}: {e.GetType().Name}: {e.Message}");
                TryDelete(temps[i]);
            }
        }
        bool mixed = replaced > 0 && (commitError != null || batch.Missing.Count > 0);
        return new SaveResult { Ok = commitError == null, Error = commitError, Missing = batch.Missing.ToList(), Mixed = mixed, Warnings = warnings, Files = files.Count, Bytes = bytes, CaptureMs = batch.CaptureMs, WriteMs = Ms(t0), Requests = requests };
    }

    /// <summary>Writes "path.tmp" (directory created, flushed to disk) and validates it; returns the temp path. Throws on failure (temp removed).</summary>
    public static string WriteTemp(SaveFile f)
    {
        string dir = Path.GetDirectoryName(f.Path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        if ((f.KeepUnreadable || SaveFile.Unreadable.ContainsKey(f.Path)) && File.Exists(f.Path))
        {
            File.Copy(f.Path, f.Path + ".unreadable", overwrite: true);
            SaveFile.Unreadable.TryRemove(f.Path, out _);
        }
        byte[] bytes = f.Content();
        string tmp = f.Path + ".tmp";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }
            f.Validate?.Invoke(tmp);
            return tmp;
        }
        catch
        {
            TryDelete(tmp);
            throw;
        }
    }

    /// <summary>Moves the validated temp file over the target (a few retries: a reader may hold the old file for a moment).</summary>
    public static void Commit(string tmp, string path, Action<int> pause = null)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(tmp, path, overwrite: true);
                return;
            }
            catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && attempt < 8)
            {
                if (pause != null) pause(attempt); // tests
                else Thread.Sleep(15 * (attempt + 1)); // together about half a second
            }
        }
    }

    static void Merge(SaveBatch into, SaveBatch newer)
    {
        foreach (var f in newer.Files)
        {
            int i = into.Files.FindIndex(o => string.Equals(o.Path, f.Path, StringComparison.OrdinalIgnoreCase));
            if (i >= 0)
            {
                var old = into.Files[i];
                f.Written = old.Written + f.Written;
                f.Failed = old.Failed + f.Failed;
                into.Files.RemoveAt(i);
            }
            into.Files.Add(f);
        }
        // metadata.json stays the last file to be replaced.
        int meta = into.Files.FindIndex(o => string.Equals(o.Name, "metadata.json", StringComparison.OrdinalIgnoreCase));
        if (meta >= 0 && meta != into.Files.Count - 1)
        {
            var m = into.Files[meta];
            into.Files.RemoveAt(meta);
            into.Files.Add(m);
        }
        into.Prepare ??= newer.Prepare;
        into.Done += newer.Done;
        into.Warnings.AddRange(newer.Warnings);
        into.Missing.RemoveAll(newer.Parts.Contains); // 0.49: the newer request has the last word on the parts it captured
        into.Missing.AddRange(newer.Missing);
        into.Parts.UnionWith(newer.Parts);
        into.CaptureMs += newer.CaptureMs;
        into.Label = newer.Label;
    }

    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    static double Ms(long t0) => (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
}
