using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Core;

/// <summary>User arguments after "--" on the Godot command line, as --key=value or --flag.</summary>
public sealed class CmdArgs
{
    readonly Dictionary<string, string> _values = new();

    public CmdArgs(string[] args)
    {
        foreach (var raw in args)
        {
            if (!raw.StartsWith("--")) continue;
            int eq = raw.IndexOf('=');
            string key = eq < 0 ? raw[2..] : raw[2..eq];
#if GW_PLAYER
            if (Gnomeworks.Game.TestSwitches.Contains(key)) continue; // 0.49: no test switches in the game players get
#endif
            _values[key] = eq < 0 ? "" : raw[(eq + 1)..].Trim('"');
        }
    }

    /// <summary>0.49: a player's start: nothing but folders, files and names given. Everything else is a script (tours, tests, benchmarks).</summary>
    public bool PlayerStart => _values.Keys.All(k => k is "saves" or "settings" or "name" or "player-id" or "lang" or "window-test");

    public bool Has(string key) => _values.ContainsKey(key);

    public string Get(string key, string fallback = null) => _values.TryGetValue(key, out var v) ? v : fallback;
}
