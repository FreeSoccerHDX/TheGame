using System;

namespace Gnomeworks.Net;

/// <summary>
/// ENet peer timeouts of client and server. A vanished peer is noticed after 12 s (0.49: always, before 5–12 s depending on
/// the ping; so the countdown of the ConnectionBanner is right and a short stall drops nobody). 0.34 (agent T): test runs
/// with many games at once (tools/test_parallel.ps1 → mp_test.ps1 -NetTimeoutMs) set the environment variable
/// GW_NET_TIMEOUT_MS, so a client whose main thread stalls while it loads the world under heavy load is not dropped.
/// </summary>
public static class NetTimeouts
{
    public const int Limit = 32;
    public static readonly int MaxMs = Read();
    public static int MinMs => MaxMs;

    /// <summary>A limit of the join steps: as given for players, at least the raised ENet timeout in test runs.</summary>
    public static double Step(double seconds) => MaxMs > 12000 ? Math.Max(seconds, MaxMs / 1000.0) : seconds;

    static int Read()
    {
        string text = Environment.GetEnvironmentVariable("GW_NET_TIMEOUT_MS");
        return int.TryParse(text, out int ms) ? Math.Clamp(ms, 12000, 300000) : 12000;
    }
}
