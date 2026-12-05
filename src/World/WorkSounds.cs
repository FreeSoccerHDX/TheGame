using System.Collections.Generic;
using Godot;
using ModularSandbox.Core;

namespace ModularSandbox.World;

/// <summary>
/// Rate-limited positional work sounds (0.13): construction hits of the hero, other players and
/// worker units, and the chopping/mining of workers. Everything is played client-side from the
/// activity every client already sees (no network traffic). Per source key (a site, a node, a
/// figure) at most one hit every <see cref="PerKeyInterval"/> seconds, and at most
/// <see cref="GlobalPerSecond"/> hits per second overall, so twenty builders do not make a wall of
/// noise. Hits farther than <see cref="Range"/> from the camera are skipped (the 3D attenuation of
/// the AudioManager would make them nearly silent anyway).
/// </summary>
public static class WorkSounds
{
    public const double PerKeyInterval = 0.4;
    public const int GlobalPerSecond = 8;
    public const float Range = 70f;

    static readonly Dictionary<long, double> _lastByKey = new();
    static readonly Queue<double> _recent = new();

    /// <summary>Construction hits played so far (tests).</summary>
    public static int BuildHits { get; private set; }
    /// <summary>Worker chop/mine hits played so far (tests).</summary>
    public static int GatherHits { get; private set; }
    /// <summary>"Finished" sounds played so far (tests).</summary>
    public static int Finished { get; private set; }
    /// <summary>0.13 field care sounds (watering, weeding, loosening) played so far (tests).</summary>
    public static int TendSounds { get; private set; }

    static double Now => Time.GetTicksMsec() / 1000.0;

    /// <summary>Plays <paramref name="id"/> at a render position if the key and the global budget allow it; true = played.</summary>
    public static bool TryPlay(string id, long key, Vector3 position, float volumeDb = 0f, double interval = PerKeyInterval)
    {
        if (!Audible(position)) return false;
        double now = Now;
        if (_lastByKey.TryGetValue(key, out double last) && now - last < interval && now >= last) return false;
        while (_recent.Count > 0 && now - _recent.Peek() > 1.0) _recent.Dequeue();
        if (_recent.Count >= GlobalPerSecond) return false;
        _recent.Enqueue(now);
        _lastByKey[key] = now;
        if (_lastByKey.Count > 512) _lastByKey.Clear();
        AudioManager.PlayAt(id, position, volumeDb);
        if (id == Sfx.BuildHit) BuildHits++;
        else if (id == Sfx.BuildDone) Finished++;
        else if (id is Sfx.TendWater or Sfx.TendWeed or Sfx.TendLoosen) TendSounds++;
        else GatherHits++;
        return true;
    }

    /// <summary>A construction hit at a site (key = site id).</summary>
    public static bool BuildHit(long siteId, Vector3 position) => TryPlay(Sfx.BuildHit, 0x5100_0000_0000L ^ siteId, position);

    /// <summary>The "finished" sound of a site (not rate-limited per key, only by the global budget).</summary>
    public static bool BuildDone(long siteId, Vector3 position) => TryPlay(Sfx.BuildDone, 0x5200_0000_0000L ^ siteId, position);

    static bool Audible(Vector3 position)
    {
        var cam = AudioManager.Instance?.GetViewport()?.GetCamera3D();
        if (cam == null) return true;
        var c = cam.GlobalPosition;
        // Horizontal distance to the camera's ground point region: the camera may hover high above.
        float dx = position.X - c.X, dz = position.Z - c.Z;
        return dx * dx + dz * dz <= Range * Range * 1.5f;
    }
}
