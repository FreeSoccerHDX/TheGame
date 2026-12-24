using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Net;

namespace Gnomeworks;

// 0.49 (test rework): scripted joins and hosts wait for their world by its progress, not by a time. Before, 90 s of the
// test clock had to do; while a guest loads, that clock is the server's, so on a busy PC the guest gave up ("join failed:
// timeout") while its ground was still being built, and every check after it was red.
public partial class Main
{
    /// <summary>Seconds without any progress of the loading bar after which loading counts as stuck.</summary>
    const double LoadStuckSeconds = 180;

    /// <summary>
    /// Waits until the world runs. Null: it runs, or <paramref name="ended"/> came first; otherwise where loading stopped.
    /// A frame counts as one second at most: a main thread that stood still for a minute has not waited in vain.
    /// </summary>
    async Task<string> WaitInWorld(Func<bool> ended)
    {
        double still = 0, bar = -1;
        bool preparing = PreparingWorld;
        ulong last = Time.GetTicksMsec();
        while (_state != State.Playing && !ended())
        {
            await Frames(1);
            ulong now = Time.GetTicksMsec();
            still += Math.Min(1.0, (now - last) / 1000.0);
            last = now;
            if (_loading.Progress != bar || PreparingWorld != preparing)
            {
                (bar, preparing, still) = (_loading.Progress, PreparingWorld, 0);
            }
            if (still > LoadStuckSeconds)
                return string.Create(CultureInfo.InvariantCulture, $"loading stuck at {bar:P0} for {still:0} s (state {_state})");
        }
        return null;
    }

#if !GW_PLAYER
    /// <summary>
    /// Both roles of every pair of mp_test.ps1 that begins its step together (<see cref="MpPartner"/>). Not here: roles that
    /// run alone or as a third player ("w6c"), and pairs whose first player works before the second one is started
    /// ("mma", "wpa", "sp4a"): these meet inside their step (<see cref="MpMeet49"/>).
    /// </summary>
    static readonly HashSet<string> MpPairRoles = new()
    {
        "dipa", "dipb", "clana", "clanb", "c43a", "c43b", "a47a", "a47b", "a47r1", "a47r2", "mila", "milb", "sga", "sgb", "cqa", "cqb",
        "twa", "twb", "eva", "evb", "mka", "pga", "cga", "k49a", "j9a", "k9a", "c4a", "h4a", "l5a", "ho5a", "ho6a", "w49a", "u9a", "m6a",
        "c5a", "w6a", "dr6a", "d6a", "o5a", "hc5a",
        "mkb", "pgb", "cgb", "k49b", "j9b", "k9b", "c4b", "h4b", "l5b", "ho5b", "ho6b", "w49b", "u9b", "m6b", "c5b", "w6b", "dr6b", "d6b",
        "o5b", "hc5b",
    };

    /// <summary>
    /// A scripted guest connects once the game has started, as a player does: after 30 frames in a row under a second. On a
    /// busy PC a guest connected in frame 13 and then stood still for 53 s, the host stalled too: the host never listed the
    /// connection, the guest took itself for connected and waited for a world nobody would send. (ENet drops a half-open
    /// connection silently; a host that stands still for 35 s after its answer does it every time.)
    /// </summary>
    async Task MpCalmStart()
    {
        ulong start = Time.GetTicksMsec(), last = start;
        for (int calm = 0; calm < 30 && last - start < 300_000;)
        {
            await Frames(1);
            ulong now = Time.GetTicksMsec();
            calm = now - last < 1000 ? calm + 1 : 0;
            last = now;
        }
        GD.Print($"[mp] started after {(last - start) / 1000.0:0} s");
        // --mp-join-when=FILE: ready, but connects only once the file exists (the new game after a crash: the server must
        // still hold the old connection, however long a game takes to start). The hour only ends a game whose script died.
        if (_args.Get("mp-join-when") is not { Length: > 0 } file) return;
        start = Time.GetTicksMsec();
        while (!System.IO.File.Exists(file) && Time.GetTicksMsec() - start < 3_600_000) await Frames(1);
    }

    /// <summary>True once <see cref="MpPartner"/> gave up: the steps do not wait for the second player again.</summary>
    bool _mpAlone;

    /// <summary>
    /// Waits for the second player before the steps' own (short) waits begin, so that a guest whose game starts slowly
    /// takes nothing off their time. A player is listed while he still loads: both also say "bereit" from their own worlds
    /// (<see cref="MpMeet49"/>). True when he came; after ten minutes the steps run alone and say what is missing.
    /// </summary>
    async Task<bool> MpPartner(IPlayerDirectory dir)
    {
        ulong start = Time.GetTicksMsec();
        while (InGame && dir.Players.Count < 2 && Time.GetTicksMsec() - start < 600_000) await Frames(1);
        bool came = dir.Players.Count >= 2 && await MpMeet49("pair", dir, 600);
        _mpAlone = !came;
        GD.Print($"[mp] partner {(came ? "came" : "did not come")} after {(Time.GetTicksMsec() - start) / 1000} s");
        return came;
    }

    /// <summary>
    /// The first player waits until the newcomer walks: a player is listed while his world still loads, and would miss the
    /// first player's own walk. Ends also when he is gone again or after ten minutes.
    /// </summary>
    async Task MpNewcomerWalks(IPlayerDirectory dir)
    {
        ulong start = Time.GetTicksMsec();
        while (InGame && dir.Players.Count >= 2 && !SeenRemotes(dir).Any(r => r.Moved > 1.0) && Time.GetTicksMsec() - start < 600_000) await Frames(1);
    }

    /// <summary>
    /// --mp-hold=FILE: stays in the game until the file exists. mp_test.ps1 writes it once every game that needs this player
    /// has its answer (the second "Anna" was accepted by a server the slow start had let run empty). The script's own waits
    /// end on readiness, exit or standstill; the hour here only ends a game whose script died.
    /// </summary>
    async Task MpHold()
    {
        if (_args.Get("mp-hold") is not { Length: > 0 } file) return;
        ulong start = Time.GetTicksMsec();
        while (InGame && !System.IO.File.Exists(file) && Time.GetTicksMsec() - start < 3_600_000) await Wait(0.5);
        GD.Print($"[mp] held for {(Time.GetTicksMsec() - start) / 1000} s, released {System.IO.File.Exists(file)}");
    }
#endif
}
