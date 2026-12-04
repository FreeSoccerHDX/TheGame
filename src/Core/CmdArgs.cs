using System.Collections.Generic;

namespace ModularSandbox.Core;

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
            if (eq < 0) _values[raw[2..]] = "";
            else _values[raw[2..eq]] = raw[(eq + 1)..].Trim('"');
        }
    }

    public bool Has(string key) => _values.ContainsKey(key);

    public string Get(string key, string fallback = null) => _values.TryGetValue(key, out var v) ? v : fallback;
}
