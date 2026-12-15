using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

/// <summary>0.42: the kinds of signal a player can set (order = clockwise on the wheel, starting at the top).</summary>
public enum PingKind
{
    Here = 0,
    Danger = 1,
    Attack = 2,
    Defend = 3,
    Resources = 4,
    Help = 5,
}

/// <summary>
/// 0.42 signals ("Pings"; authority src/Net/GameAuthority.Pings.cs, view src/Main/MainPings.cs). A player marks a spot in
/// the world or on the map; everybody of his clan sees a marker there (in the world, at the screen edge, on the map and the
/// minimap), hears a short sound and reads a chat line. A signal lasts <see cref="LifeSeconds"/> and is never saved.
/// </summary>
public static class PingRules
{
    /// <summary>How long a signal is shown (seconds of game time).</summary>
    public const double LifeSeconds = 8;
    /// <summary>Spam limit: at most <see cref="BurstMax"/> signals of one player within <see cref="BurstSeconds"/>.</summary>
    public const int BurstMax = 3;
    public const double BurstSeconds = 4;
    /// <summary>Holding the key at least this long opens the wheel; a shorter tap sets the standard signal.</summary>
    public const double HoldSeconds = 0.22;
    /// <summary>The standard signal of a tap.</summary>
    public const PingKind Standard = PingKind.Here;

    public const string TextTooMany = "Nicht so viele Signale – kurz warten";
    public const string TextBadPlace = "Dort kann kein Signal stehen";
    public const string KeyHint = "tippen: Signal an der Maus · halten: Auswahlrad";

    public static int Count => 6;

    public static bool Valid(int kind) => kind >= 0 && kind < Count;

    /// <summary>German label on the wheel and in the chat.</summary>
    public static string Label(PingKind kind) => kind switch
    {
        PingKind.Here => "Hier hin",
        PingKind.Danger => "Achtung, Gefahr!",
        PingKind.Attack => "Angriff!",
        PingKind.Defend => "Verteidigen!",
        PingKind.Resources => "Rohstoffe hier",
        PingKind.Help => "Hilfe!",
        _ => "Signal",
    };

    /// <summary>Colour of a kind (r, g, b in 0..1).</summary>
    public static (float R, float G, float B) Rgb(PingKind kind) => kind switch
    {
        PingKind.Here => (1f, 0.84f, 0.3f),
        PingKind.Danger => (1f, 0.5f, 0.15f),
        PingKind.Attack => (0.95f, 0.25f, 0.2f),
        PingKind.Defend => (0.35f, 0.65f, 1f),
        PingKind.Resources => (0.45f, 0.9f, 0.4f),
        PingKind.Help => (1f, 0.5f, 0.85f),
        _ => (1f, 1f, 1f),
    };

    /// <summary>Sound of a kind (assets/audio/sfx/&lt;id&gt;.wav, tools/generate_audio_pings.py).</summary>
    public static string Sound(PingKind kind) => kind switch
    {
        PingKind.Danger or PingKind.Attack => SoundAlert,
        PingKind.Help => SoundHelp,
        _ => SoundMark,
    };

    public const string SoundMark = "ping_mark", SoundAlert = "ping_alert", SoundHelp = "ping_help";

    /// <summary>The wheel sector under a pointer offset (screen pixels, y down) from the wheel's middle; -1 inside the dead zone.</summary>
    public static int SectorAt(double dx, double dy, double deadZone)
    {
        if (!double.IsFinite(dx) || !double.IsFinite(dy) || dx * dx + dy * dy < deadZone * deadZone) return -1;
        double a = Math.Atan2(dx, -dy); // 0 = up, clockwise
        if (a < 0) a += Math.PI * 2;
        double step = Math.PI * 2 / Count;
        return (int)Math.Floor((a + step * 0.5) / step) % Count;
    }

    /// <summary>Direction of a sector's middle (unit vector, screen y down).</summary>
    public static (double X, double Y) SectorDir(int sector)
    {
        double a = sector * Math.PI * 2 / Count;
        return (Math.Sin(a), -Math.Cos(a));
    }

    /// <summary>A world position a signal may have.</summary>
    public static bool PlaceOk(double x, double z) => double.IsFinite(x) && double.IsFinite(z) && Math.Abs(x) < 1e7 && Math.Abs(z) < 1e7;

    /// <summary>Compass direction in German short form (north = −Z): N, NO, O, SO, S, SW, W, NW.</summary>
    public static string Direction(double dx, double dz)
    {
        if (dx * dx + dz * dz < 1e-6) return "";
        double a = Math.Atan2(dx, -dz) * 180 / Math.PI;
        if (a < 0) a += 360;
        string[] names = { "N", "NO", "O", "SO", "S", "SW", "W", "NW" };
        return names[(int)Math.Floor((a + 22.5) / 45) % 8];
    }

    /// <summary>The chat line of a signal (without the name): "Achtung, Gefahr! · 35 m NO" ("· hier" when near).</summary>
    public static string ChatText(PingKind kind, double dx, double dz)
    {
        double d = Math.Sqrt(dx * dx + dz * dz);
        string where = d < 4 ? "hier" : $"{Math.Round(d):0} m {Direction(dx, dz)}";
        return $"{Label(kind)} · {where}";
    }

    /// <summary>Distance text under a marker ("35 m", "1,2 km").</summary>
    public static string DistanceText(double d) =>
        d >= 1000 ? (d / 1000).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("de-DE")) + " km" : $"{Math.Round(d):0} m";
}

/// <summary>0.42: spam limit per player (times in seconds of game time).</summary>
public sealed class PingLimiter
{
    readonly Dictionary<int, Queue<double>> _sent = new();

    /// <summary>True (and counted) if the player may send another signal at <paramref name="now"/>.</summary>
    public bool Allow(int player, double now)
    {
        if (!_sent.TryGetValue(player, out var q)) _sent[player] = q = new Queue<double>();
        while (q.Count > 0 && now - q.Peek() >= PingRules.BurstSeconds - 1e-9) q.Dequeue();
        if (q.Count >= PingRules.BurstMax) return false;
        q.Enqueue(now);
        return true;
    }

    public void Forget(int player) => _sent.Remove(player);
}

/// <summary>
/// 0.42: leaving and entering a cave on foot (authority src/Net/GameAuthority.CaveGate.cs). The hero walks into the mouth
/// (outside) or the exit (inside) and stands still: after <see cref="DwellSeconds"/> he goes through, in first person and
/// from above alike. Moving cancels the bar; it starts again when he stands still. After a trip, a join or a jump into the
/// zone it reacts only after he has left it once (no going back and forth).
/// </summary>
public static class CaveGateRules
{
    public const double DwellSeconds = 1.5;
    /// <summary>Radius around the mouth's middle (outside) or the exit (inside) that counts as standing in it.</summary>
    public const double EntranceRadius = 1.6, ExitRadius = 1.6;
    /// <summary>The hero counts as standing while he stays within this distance of where he stopped.</summary>
    public const double MoveTolerance = 0.25;
    /// <summary>He must stand this long before the bar shows (packets of a walking hero arrive in steps).</summary>
    public const double SettleSeconds = 0.15;
    /// <summary>A position change larger than this in one tick is a jump (teleport, travel), not a walk.</summary>
    public const double JumpDistance = 2.0;

    public const string TextEnter = "Stehen bleiben: Höhle betreten …";
    public const string TextLeave = "Stehen bleiben: Höhle verlassen …";

    /// <summary>The mouth or exit zone at (x, z): the cave and what standing there does, or null.</summary>
    public static (int Cave, CaveAction Action)? ZoneAt(CaveWorld caves, double x, double z)
    {
        if (caves == null) return null;
        var site = caves.SiteAt(x, z);
        if (site != null)
        {
            if (!site.HasEntrance) return null;
            var (ex, ez) = site.ExitPos;
            return Dist(x, z, ex, ez) <= ExitRadius ? (site.Id, CaveAction.Leave) : null;
        }
        if (caves.MouthDistance(x, z) > EntranceRadius) return null;
        foreach (var s in caves.Open)
        {
            double dx = x - s.EntranceX, dz = z - s.EntranceZ;
            if (dx * dx + dz * dz > EntranceRadius * EntranceRadius) continue;
            var (fx, fz) = s.FrontDir;
            if (dx * fx + dz * fz < -1.0) continue; // behind the opening: in the rock
            return (s.Id, CaveAction.Enter);
        }
        return null;
    }

    public static string Text(CaveAction action) => action == CaveAction.Leave ? TextLeave : TextEnter;

    static double Dist(double x0, double z0, double x1, double z1) => Math.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0));
}
