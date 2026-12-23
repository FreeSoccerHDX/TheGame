using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

/// <summary>
/// 0.49: command line switches that only serve tests and benchmarks (tour, tools/mp_test.ps1, load tests). The game players
/// get (GW_PLAYER) does not know them: <see cref="Core.CmdArgs"/> leaves them out, so nobody switches on debug commands or test
/// rules there. The --update-* switches stay: the release check installs a downloaded build with them (docs/TESTING.md).
/// </summary>
public static class TestSwitches
{
    static readonly HashSet<string> Names = new(StringComparer.Ordinal)
    {
        "shots", "tour-only", "mp-test", "mp-only", "mp-time", "debug-commands", "village-sites-only", "load-probe", "log-map", "hang-profile",
        "simulate-crash", "crash-wait", "crash-logs", "guard-loopback", "password-seconds", "password-answers", "password-keep", "mods-extra", "lang-report", "mod-fix-auto",
    };

    /// <summary>True for a switch (without the leading "--") that player builds ignore.</summary>
    public static bool Contains(string key) => key != null && (Names.Contains(key) || key.StartsWith("bench-", StringComparison.Ordinal));
}
