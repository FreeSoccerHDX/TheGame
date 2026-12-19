using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

// 0.46 (package B) required power. A building with "requiresPower" (next to "powerUse") works only while its network can give
// it its full powerUse; mill and sawmill (powerUse without requiresPower) keep power as a pure accelerator.
// In a shortage the required buildings come first, one after the other with their full need (never a half-powered factory);
// what is left goes to accelerators and lamps, shared evenly. Against flickering a running building keeps its place
// (PowerReserve), stops only after HoldOff and starts again only after HoldOn seconds of unbroken state.
// Godot-free (also compiled into CoreTests); the authority side is src/Net/GameAuthority.Power46.cs.

/// <summary>Why a building with required power stands still (window, symbol, warning column).</summary>
public enum PowerProblem { None, NotConnected, NoSupply, Shortage, Starting }

/// <summary>Rules and texts of required power (0.46).</summary>
public static class PowerNeedRules
{
    /// <summary>Seconds a shortage must last before a running building stops (bridges a generator lighting its next fuel).</summary>
    public const double HoldOff = 2;
    /// <summary>Seconds the power must be enough again before a stopped building starts.</summary>
    public const double HoldOn = 5;
    /// <summary>Seconds a building that just finished its work keeps its share of the power (pause between two batches).</summary>
    public const double PowerReserve = 20;

    public const string TextNoPower = "Kein Strom";
    public const string TextShortage = "Zu wenig Strom";
    public const string TextStarting = "Strom ist da";
    /// <summary>The synced Power of a stopped building that gets enough again and starts after HoldOn.</summary>
    public const float StartingShare = 0.95f;

    /// <summary>This type works only with power.</summary>
    public static bool Requires(BuildingDef def) => def is { RequiresPower: true, PowerUse: > 0 };

    /// <summary>Tests (tour, debug op "requirepower"): a type needs this much power from now on, 0 = none again.</summary>
    public static void SetForTest(string defId, float kw)
    {
        if (BuildingDatabase.Get(defId) is not { } def) return;
        (def.PowerUse, def.RequiresPower) = (Math.Max(0, kw), kw > 0);
    }

    /// <summary>
    /// The building may work as far as power goes: true for every type without required power. Reads only the synced
    /// <see cref="Building.Power"/> (1 = supplied, less = stands still), so it is right on the server and on clients.
    /// </summary>
    public static bool Powered(Building b, BuildingDef def) => !Requires(def) || b != null && b.Construction == null && b.Power >= 0.999f;
    public static bool Powered(Building b) => Powered(b, BuildingDatabase.Get(b?.Def));

    /// <summary>It wants to work and stands still for lack of power right now (symbol over the building, warning).</summary>
    public static bool Stopped(Building b, BuildingDef def) => Requires(def) && b is { Construction: null, PowerDraw: true } && !Powered(b, def);

    /// <summary>The synced Power of a stopped building: 0 = the network delivers nothing, else the covered share in tenths (0.1 … 0.9).</summary>
    public static float StoppedShare(float supply, float need) =>
        supply <= 0f ? 0f : Math.Clamp(MathF.Floor(10f * supply / Math.Max(need, 0.01f)) / 10f, 0.1f, 0.9f);

    /// <summary>The cause; <paramref name="members"/> = buildings in its network (PowerGraph.NetworkIds, 1 or less = alone).</summary>
    public static PowerProblem Problem(Building b, BuildingDef def, int members)
    {
        if (!Requires(def) || b == null || b.Construction != null || Powered(b, def)) return PowerProblem.None;
        if (members <= 1) return PowerProblem.NotConnected;
        return b.Power >= StartingShare - 0.001f ? PowerProblem.Starting : b.Power > 0.01f ? PowerProblem.Shortage : PowerProblem.NoSupply;
    }

    /// <summary>"Kein Strom" / "Zu wenig Strom" ("" = all right).</summary>
    public static string Title(PowerProblem p) => p switch
    {
        PowerProblem.None => "",
        PowerProblem.Shortage => TextShortage,
        PowerProblem.Starting => TextStarting,
        _ => TextNoPower,
    };

    /// <summary>The cause in a short sentence.</summary>
    public static string Cause(PowerProblem p, float supply, float demand) => p switch
    {
        PowerProblem.NotConnected => "kein Strommast in Reichweite",
        PowerProblem.NoSupply => "im Netz läuft kein Erzeuger",
        PowerProblem.Shortage => $"das Netz liefert {supply:0} kW, gebraucht werden {demand:0} kW",
        PowerProblem.Starting => "läuft in ein paar Sekunden an",
        _ => "",
    };
}

/// <summary>What the balance remembers of one building with required power (authority only, not saved).</summary>
public sealed class PowerClaim
{
    public long Id;
    public float Need;
    /// <summary>Building.Priority: the more important building is supplied first.</summary>
    public int Priority;
    /// <summary>It wants to work right now.</summary>
    public bool Wants;
    /// <summary>It is supplied (after the hold times).</summary>
    public bool On;
    /// <summary>The last balance had enough for it.</summary>
    public bool Enough;
    /// <summary>The first balance has set <see cref="On"/>.</summary>
    public bool Known;
    /// <summary>Time of the last balance that wanted power.</summary>
    public double LastWant = double.NegativeInfinity;
    /// <summary>Since when the supply says the opposite of <see cref="On"/> (NaN = it agrees).</summary>
    public double ChangeSince = double.NaN;

    public bool Reserves(double now) => Wants || On && now - LastWant <= PowerNeedRules.PowerReserve;
}

/// <summary>Shares the supply of one network among its buildings with required power.</summary>
public static class PowerShare
{
    /// <summary>
    /// Supplies the claims in order (priority, running ones first, then the oldest id), each with its full need or not at
    /// all; a claim that does not fit is skipped, a smaller one behind it may still fit. Returns what is left for
    /// accelerators and lamps.
    /// </summary>
    public static float Share(List<PowerClaim> claims, float supply, double now)
    {
        foreach (var c in claims) if (c.Wants) c.LastWant = now;
        claims.Sort((a, b) =>
        {
            int p = b.Priority.CompareTo(a.Priority);
            if (p != 0) return p;
            int r = Rank(a, now).CompareTo(Rank(b, now));
            return r != 0 ? r : a.Id.CompareTo(b.Id);
        });
        float left = Math.Max(0f, supply);
        foreach (var c in claims)
        {
            bool enough = supply > 0f && left + 0.001f >= c.Need;
            c.Enough = enough;
            if (enough && c.Reserves(now)) left = Math.Max(0f, left - c.Need);
            if (!c.Known)
            {
                (c.Known, c.On) = (true, c.On || enough);
                if (c.On == enough) continue;
            }
            if (enough == c.On)
            {
                c.ChangeSince = double.NaN;
                continue;
            }
            if (double.IsNaN(c.ChangeSince)) c.ChangeSince = now;
            if (now - c.ChangeSince < (enough ? PowerNeedRules.HoldOn : PowerNeedRules.HoldOff) - 1e-6) continue;
            c.On = enough;
            c.ChangeSince = double.NaN;
        }
        return left;
    }

    static int Rank(PowerClaim c, double now) => !c.Reserves(now) ? 2 : c.On ? 0 : 1;
}
