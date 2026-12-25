using System;
using System.Collections.Generic;
using System.Diagnostics.Tracing;
using System.Linq;
using static System.FormattableString;

namespace Gnomeworks;

/// <summary>
/// 0.51 (--bench-types): which types the garbage of a frame is made of, sampled by the runtime about every 100 KB and split
/// into the main thread and all others. The listener makes garbage itself: read shares from it, not totals.
/// </summary>
sealed class AllocTypes51 : EventListener
{
    readonly long _main;
    readonly Dictionary<(bool Main, string Type), int> _seen = new();

    AllocTypes51(long mainThread) => _main = mainThread;

    public static AllocTypes51 Start(long mainThread)
    {
        var listener = new AllocTypes51(mainThread);
        foreach (var source in EventSource.GetSources())
            if (source.Name == "Microsoft-Windows-DotNETRuntime") listener.EnableEvents(source, EventLevel.Verbose, (EventKeywords)1);
        return listener;
    }

    protected override void OnEventWritten(EventWrittenEventArgs e)
    {
        if (e.EventName?.StartsWith("GCAllocationTick", StringComparison.Ordinal) != true || e.PayloadNames is not { } names) return;
        int at = names.IndexOf("TypeName");
        if (at < 0) return;
        var key = (e.OSThreadId == _main, e.Payload[at] as string ?? "?");
        lock (_seen) _seen[key] = _seen.GetValueOrDefault(key) + 1;
    }

    public IEnumerable<string> Lines(int frames)
    {
        lock (_seen)
        {
            foreach (bool main in new[] { true, false })
            {
                var part = _seen.Where(kv => kv.Key.Main == main).OrderByDescending(kv => kv.Value).ToList();
                yield return Invariant($"{(main ? "main thread" : "other threads")}, {part.Sum(kv => kv.Value)} samples: ")
                    + string.Join(", ", part.Take(16).Select(kv => Invariant($"{kv.Key.Type} {kv.Value}")));
            }
        }
    }
}
