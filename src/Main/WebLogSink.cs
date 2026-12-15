using System.Collections.Generic;
using Godot;

namespace Gnomeworks;

/// <summary>
/// 0.42: keeps the last lines of the server log for the web administration ("Protokoll"). Godot calls it from any
/// thread for every print, warning and error (OS.AddLogger); it only stores text and never prints itself.
/// </summary>
public partial class WebLogSink : Logger
{
    public const int MaxLines = 1000;
    readonly object _lock = new();
    readonly Queue<string> _lines = new();

    public override void _LogMessage(string message, bool error)
    {
        if (string.IsNullOrEmpty(message)) return;
        foreach (var line in message.Split('\n'))
        {
            string l = line.TrimEnd('\r');
            if (l.Length > 0) Add(error ? "! " + l : l);
        }
    }

    public override void _LogError(string function, string file, int line, string code, string rationale, bool editorNotify, int errorType,
        Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
    {
        string text = string.IsNullOrEmpty(rationale) ? code : rationale;
        Add((errorType == 1 ? "WARNUNG: " : "FEHLER: ") + text);
    }

    void Add(string line)
    {
        if (line.Length > 2000) line = line[..2000] + " …";
        lock (_lock)
        {
            _lines.Enqueue(line);
            while (_lines.Count > MaxLines) _lines.Dequeue();
        }
    }

    /// <summary>The last <paramref name="count"/> lines, oldest first.</summary>
    public List<string> Tail(int count)
    {
        lock (_lock)
        {
            var all = new List<string>(_lines);
            return all.GetRange(System.Math.Max(0, all.Count - count), System.Math.Min(count, all.Count));
        }
    }
}
