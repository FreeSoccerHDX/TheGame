using System;
using System.Threading;
using Godot;

namespace Gnomeworks;

// 0.44 (fix agent I): a hang must never be silent. In scripted runs (--mp-test, --shots) a background thread watches the
// frame counter of the main thread; when no frame has ended for HangWatchSeconds (wall time: this is no test timing,
// only a guard) it prints "[hang] …" with the step that ran last, again every minute while it lasts. tools/mp_test.ps1
// and the tour logs then show where it stopped instead of a log that simply ends (r44a shard M4: Anna silent for 1700 s).
public partial class Main
{
    /// <summary>Seconds without a finished frame before the watch speaks.</summary>
    public const int HangWatchSeconds = 30;

    long _hangBeat;
    string _hangMark = "start";
    Thread _hangThread;

    /// <summary>The step that runs now (shown by the hang line).</summary>
    void HangMark(string mark) => Volatile.Write(ref _hangMark, mark);

    /// <summary>Every frame: the main thread is alive.</summary>
    void HangBeat() => Interlocked.Increment(ref _hangBeat);

    /// <summary>Starts the watch once, in scripted runs only.</summary>
    void StartHangWatch()
    {
        if (_hangThread != null || _args == null || !(_args.Has("mp-test") || _args.Has("shots"))) return;
        if (_args.Has("hang-profile")) Gnomeworks.Game.Profiler.SetEnabled(true); // the hang line then names the open profiler scopes
        _hangThread = new Thread(HangWatchLoop) { IsBackground = true, Name = "HangWatch", Priority = ThreadPriority.BelowNormal };
        _hangThread.Start();
    }

    void HangWatchLoop()
    {
        long last = Interlocked.Read(ref _hangBeat);
        int still = 0, told = 0;
        while (true)
        {
            Thread.Sleep(1000);
            long now = Interlocked.Read(ref _hangBeat);
            if (now != last)
            {
                if (told > 0) Console.WriteLine($"[hang] the main thread runs again after {still} s (step {Volatile.Read(ref _hangMark)})");
                last = now;
                still = told = 0;
                continue;
            }
            still++;
            if (still < HangWatchSeconds || (still - HangWatchSeconds) % 60 != 0) continue;
            told++;
            string scopes = Gnomeworks.Game.Profiler.OpenPath();
            Console.WriteLine($"[hang] the main thread has not finished a frame for {still} s (step {Volatile.Read(ref _hangMark)}, frame {now}"
                              + (scopes.Length > 0 ? $", in {scopes})" : ")"));
            Console.Out.Flush();
        }
    }
}
