using System;
using System.Collections.Generic;
using ModularSandbox.Net;

namespace ModularSandbox.World;

/// <summary>
/// Movement buffer of one remote player (no Godot types): keeps the latest <see cref="MoveState"/>s
/// and answers where and how the figure is drawn at a given local time.
/// </summary>
/// <remarks>
/// <para>Timeline: states are timestamped from their Seq, not from their jittery arrival. A line
/// "receive time = a + b · Seq" is fitted robustly through the last ~2 s of arrivals (median
/// based, so bursts after a hitch do not tilt it), so the sender's real rate is measured
/// (nominally 1/<see cref="NetConst.StateRate"/> s per step) and lost packets simply leave a
/// gap. A state that lands far off the line (sender hitch, reconnect) restarts the fit.</para>
/// <para>Position, height, facing and speed are drawn <see cref="Delay"/> behind the arrivals:
/// linear between the two states around that time (shortest angle for the facing), extrapolated
/// along the last step for at most <see cref="MaxExtrapolation"/> when states are late, then held
/// (standing). A step longer than <see cref="SnapDistance"/> is a teleport: no sliding.</para>
/// <para>The work swing is sampled <see cref="Delay"/> later than the position (at the arrival
/// time itself), so a remote strike lands together with the authority's strike event (chips,
/// shake, sound), which arrives without the interpolation delay. While working the figure
/// stands, so the lead does not show.</para>
/// <para>New data changes the curve: the jump between the old and the new answer for the same
/// moment is kept as an offset that fades within about 0.2 s, so late or corrected states never
/// make the figure pop (except across teleports).</para>
/// </remarks>
public sealed class RemoteMotion
{
    /// <summary>Interpolation delay behind the arrivals (s).</summary>
    public const double Delay = 0.1;
    /// <summary>Longest extrapolation past the newest state (s); after that the figure stands.</summary>
    public const double MaxExtrapolation = 0.25;
    /// <summary>Steps longer than this (m) are teleports: shown as a jump, never slid or smoothed.</summary>
    public const double SnapDistance = 8.0;

    const int Capacity = 32;        // states kept (1.6 s at 20/s; the delay needs only a few)
    const int FitCapacity = 40;     // arrivals in the timeline fit (~2 s)
    const int MinSlopePoints = 8;   // fewer arrivals: keep the last measured (or nominal) rate
    const double MinSlopeSpan = 0.25; // s between the outer thirds needed to measure the rate
    const double SlopeEase = 0.15;  // share of a new rate measurement taken per arrival
    const double JitterEase = 0.1;  // share of a new jitter measurement taken per arrival
    const double MaxJitterMargin = 0.2; // s, largest extra delay for very jittery connections
    const double ResyncThreshold = 0.3; // s off the line: the timeline starts again
    const double SameBurst = 0.003; // s; states arriving closer together came in one burst
    const double MinInterval = 1.0 / 60.0, MaxInterval = 0.25;
    const double MaxSpeed = 15.0;   // m/s, extrapolation limit
    const float MaxClimb = 6f;      // m/s, extrapolation limit of the height
    const float ErrorRate = 12f;    // 1/s, fading of the smoothing offset
    const float DefaultWorkRate = 1f; // swings per second until measured

    /// <summary>What to draw.</summary>
    public struct Pose
    {
        public double X, Z;
        public float Elevation, Facing, Speed;
        public bool Swimming;
        /// <summary>Jumping or falling (0.10, jump pose).</summary>
        public bool Airborne;
        public string Tool;
        /// <summary>0..1 swing phase, -1 = not working.</summary>
        public float WorkPhase;
        /// <summary>No state for longer than the extrapolation allows: the figure stands where it was.</summary>
        public bool Stale;
    }

    readonly List<MoveState> _states = new(Capacity);
    readonly List<(uint Seq, double Recv)> _fit = new(FitCapacity);
    uint _base;
    double _a, _b = 1.0 / NetConst.StateRate, _jitter;
    float _workRate = DefaultWorkRate;
    double _errX, _errZ;
    float _errY, _errFacing;

    public bool HasState => _states.Count > 0;
    public int Count => _states.Count;
    /// <summary>Newest accepted state (only valid with <see cref="HasState"/>).</summary>
    public MoveState Newest => _states[^1];
    /// <summary>Measured seconds per Seq step of the sender (nominally 1/20).</summary>
    public double Interval => _b;
    /// <summary>Current smoothing offset (m), for tests.</summary>
    public double ErrorDistance => Math.Sqrt(_errX * _errX + _errZ * _errZ);

    /// <summary>
    /// Adds a state received at local time <paramref name="recv"/> (s). Returns false if it is not
    /// newer than the newest one (dropped). A Seq far below the newest one counts as a restarted sender.
    /// </summary>
    /// <summary>0.14: forgets every state (a defeated hero stands again far away: no gliding there).</summary>
    public void Restart()
    {
        _states.Clear();
        _fit.Clear();
        ClearError();
    }

    public bool Push(MoveState state, double recv)
    {
        bool had = _states.Count > 0;
        if (had)
        {
            int ahead = unchecked((int)(state.Seq - Newest.Seq));
            if (ahead <= 0 && ahead > -1000) return false;
            if (ahead <= -1000)
            {
                // The sender started counting again (rejoined with the same net id): forget the old stream.
                _states.Clear();
                _fit.Clear();
                had = false;
            }
        }
        Pose before = had ? Raw(recv) : default;

        if (_fit.Count > 0 && Math.Abs(recv - TimeOf(state.Seq)) > ResyncThreshold)
        {
            // Off the timeline (sender hitch, lag spike): start it again from this state. The older
            // states belong to the old timeline and would replay as a fast catch-up; the smoothing
            // offset glides from what is on screen instead.
            _fit.Clear();
            _states.Clear();
        }
        // Arrived together with this newer state (a burst after a hitch of either side): the
        // previous one was held up and says nothing about the timing. Its pose stays in the buffer.
        if (_fit.Count > 0 && recv - _fit[^1].Recv < SameBurst) _fit.RemoveAt(_fit.Count - 1);
        if (_fit.Count == 0) _base = state.Seq;
        _fit.Add((state.Seq, recv));
        if (_fit.Count > FitCapacity) _fit.RemoveAt(0);
        Refit();

        _states.Add(state);
        if (_states.Count > Capacity) _states.RemoveAt(0);
        int n = _states.Count;
        if (n >= 2 && _states[n - 1].WorkPhase >= 0f && _states[n - 2].WorkPhase >= 0f)
        {
            double dt = TimeOf(_states[n - 1].Seq) - TimeOf(_states[n - 2].Seq);
            if (dt > 1e-3) _workRate = Math.Clamp((float)(Forward(_states[n - 2].WorkPhase, _states[n - 1].WorkPhase) / dt), 0.2f, 6f);
        }

        if (!had)
        {
            ClearError();
            return true;
        }
        // Keep what is on screen where it is; the offset fades in Advance.
        var after = Raw(recv);
        double ex = _errX + before.X - after.X, ez = _errZ + before.Z - after.Z;
        if (ex * ex + ez * ez > SnapDistance * SnapDistance) ClearError();
        else
        {
            _errX = ex;
            _errZ = ez;
            _errY += before.Elevation - after.Elevation;
            _errFacing = WrapAngle(_errFacing + WrapAngle(before.Facing - after.Facing));
        }
        return true;
    }

    /// <summary>Lets the smoothing offset fade; call once per frame before <see cref="Sample"/>.</summary>
    public void Advance(double dt)
    {
        if (dt <= 0) return;
        double k = Math.Exp(-dt * ErrorRate);
        _errX *= k;
        _errZ *= k;
        _errY *= (float)k;
        _errFacing *= (float)k;
    }

    /// <summary>Pose to draw at local time <paramref name="now"/> (same clock as the receive times).</summary>
    public Pose Sample(double now)
    {
        var p = Raw(now);
        if (!HasState) return p;
        p.X += _errX;
        p.Z += _errZ;
        p.Elevation += _errY;
        p.Facing = WrapAngle(p.Facing + _errFacing);
        return p;
    }

    /// <summary>Pose without the smoothing offset.</summary>
    public Pose Raw(double now)
    {
        var p = new Pose { WorkPhase = -1f };
        int n = _states.Count;
        if (n == 0) return p;

        // ---- position: Delay behind the arrivals
        double rt = now - Delay;
        int last = n - 1;
        double tLast = TimeOf(_states[last].Seq);
        if (rt >= tLast)
        {
            var s = _states[last];
            double ex = Math.Min(rt - tLast, MaxExtrapolation);
            double vx = 0, vz = 0;
            float vy = 0f;
            if (n >= 2)
            {
                var q = _states[last - 1];
                double dt = tLast - TimeOf(q.Seq);
                if (dt > 1e-3 && !IsJump(q, s))
                {
                    vx = (s.X - q.X) / dt;
                    vz = (s.Z - q.Z) / dt;
                    double v = Math.Sqrt(vx * vx + vz * vz);
                    if (v > MaxSpeed)
                    {
                        vx *= MaxSpeed / v;
                        vz *= MaxSpeed / v;
                    }
                    vy = Math.Clamp((float)((s.Elevation - q.Elevation) / dt), -MaxClimb, MaxClimb);
                    if (q.Airborne && !s.Airborne) vy = 0f; // landed: the fall does not go on into the ground
                }
            }
            p.X = s.X + vx * ex;
            p.Z = s.Z + vz * ex;
            p.Elevation = s.Elevation + vy * (float)ex;
            p.Facing = s.Facing;
            p.Speed = s.Speed;
            p.Swimming = s.Swimming;
            p.Airborne = s.Airborne && !(rt - tLast > MaxExtrapolation);
            p.Stale = rt - tLast > MaxExtrapolation;
            if (p.Stale) p.Speed = 0f;
        }
        else
        {
            int i = Find(rt);
            var a = _states[Math.Max(i, 0)];
            var b = _states[Math.Min(i + 1, last)];
            double ta = TimeOf(a.Seq), tb = TimeOf(b.Seq);
            float u = i < 0 || tb - ta < 1e-6 ? 0f : (float)Math.Clamp((rt - ta) / (tb - ta), 0.0, 1.0);
            if (IsJump(a, b)) u = 0f; // teleport: stay until the new place is due
            p.X = a.X + (b.X - a.X) * u;
            p.Z = a.Z + (b.Z - a.Z) * u;
            p.Elevation = a.Elevation + (b.Elevation - a.Elevation) * u;
            p.Facing = WrapAngle(a.Facing + WrapAngle(b.Facing - a.Facing) * u);
            p.Speed = a.Speed + (b.Speed - a.Speed) * u;
            p.Swimming = u < 0.5f ? a.Swimming : b.Swimming;
            p.Airborne = u < 0.5f ? a.Airborne : b.Airborne;
        }

        // ---- work swing and tool: at the arrival time itself (see remarks)
        double tl = now;
        if (tl >= tLast)
        {
            var s = _states[last];
            p.Tool = s.Tool;
            p.WorkPhase = s.WorkPhase < 0f || p.Stale ? -1f : Frac(s.WorkPhase + WorkRate(last) * (float)(tl - tLast));
        }
        else
        {
            int j = Find(tl);
            var a = _states[Math.Max(j, 0)];
            var b = _states[Math.Min(j + 1, last)];
            double ta = TimeOf(a.Seq), tb = TimeOf(b.Seq);
            float u = j < 0 || tb - ta < 1e-6 ? 0f : (float)Math.Clamp((tl - ta) / (tb - ta), 0.0, 1.0);
            p.Tool = u < 0.5f ? a.Tool : b.Tool;
            if (a.WorkPhase >= 0f && b.WorkPhase >= 0f) p.WorkPhase = Frac(a.WorkPhase + Forward(a.WorkPhase, b.WorkPhase) * u);
            else if (a.WorkPhase >= 0f) p.WorkPhase = Math.Min(a.WorkPhase + WorkRate(Math.Max(j, 0)) * (float)(tl - ta), 0.999f); // swing runs on until the stop is due
            else p.WorkPhase = u >= 0.5f ? b.WorkPhase : -1f;
        }
        return p;
    }

    /// <summary>Index of the newest state at or before <paramref name="t"/>; -1 if all are later.</summary>
    int Find(double t)
    {
        for (int i = _states.Count - 1; i >= 0; i--)
            if (TimeOf(_states[i].Seq) <= t) return i;
        return -1;
    }

    /// <summary>Swing phases per second around state <paramref name="k"/> (from it and its predecessor, else the last measured).</summary>
    float WorkRate(int k)
    {
        if (k >= 1 && _states[k].WorkPhase >= 0f && _states[k - 1].WorkPhase >= 0f)
        {
            double dt = TimeOf(_states[k].Seq) - TimeOf(_states[k - 1].Seq);
            if (dt > 1e-3) return Math.Clamp((float)(Forward(_states[k - 1].WorkPhase, _states[k].WorkPhase) / dt), 0.2f, 6f);
        }
        return _workRate;
    }

    /// <summary>Local time (s) a state of this Seq belongs to, from the fitted timeline.</summary>
    double TimeOf(uint seq) => _a + _b * unchecked((int)(seq - _base));

    /// <summary>
    /// Robust line fit. Packets are only ever late (jitter, bursts after a hitch of either side),
    /// never early, so the rate is measured on the lower envelope: the fastest arrival of the first
    /// and of the last third of the window (eased in, only over a long enough span). The line lies
    /// at the median arrival, so half the packets may be up to <see cref="Delay"/> later than it.
    /// </summary>
    void Refit()
    {
        int n = _fit.Count;
        if (n >= MinSlopePoints)
        {
            int k = n / 3;
            var (xL, rL) = Fastest(0, k);
            var (xR, rR) = Fastest(n - k, k);
            if (xR - xL >= MinSlopePoints * 0.5 && (xR - xL) * _b >= MinSlopeSpan)
            {
                double b = Math.Clamp(_b + (rR - rL) / (xR - xL), MinInterval, MaxInterval);
                _b += (b - _b) * SlopeEase;
            }
        }

        // Offset: the fastest arrival plus the usual jitter (median minus fastest). The jitter is
        // measured on full windows and kept across restarts: right after one the window may hold
        // little more than a late burst, whose median would put the line too late.
        for (int i = 0; i < n; i++)
        {
            var (seq, recv) = _fit[i];
            _scratch[i] = recv - _b * unchecked((int)(seq - _base));
        }
        Array.Sort(_scratch, 0, n);
        double fastest = _scratch[0];
        if (n >= MinSlopePoints)
        {
            double median = n % 2 == 1 ? _scratch[n / 2] : 0.5 * (_scratch[n / 2 - 1] + _scratch[n / 2]);
            _jitter += (Math.Clamp(median - fastest, 0.0, MaxJitterMargin) - _jitter) * JitterEase;
        }
        _a = fastest + _jitter;
    }

    readonly double[] _scratch = new double[FitCapacity];

    /// <summary>Fit point of [from, from + count) that arrived earliest relative to the current rate: (x, residual).</summary>
    (double X, double Residual) Fastest(int from, int count)
    {
        double bestX = 0, best = double.MaxValue;
        for (int i = from; i < from + count; i++)
        {
            var (seq, recv) = _fit[i];
            double x = unchecked((int)(seq - _base));
            double r = recv - _b * x;
            if (r < best)
            {
                best = r;
                bestX = x;
            }
        }
        return (bestX, best);
    }

    void ClearError()
    {
        _errX = _errZ = 0;
        _errY = _errFacing = 0f;
    }

    static bool IsJump(in MoveState a, in MoveState b)
    {
        double dx = b.X - a.X, dz = b.Z - a.Z;
        return dx * dx + dz * dz > SnapDistance * SnapDistance;
    }

    /// <summary>Forward distance from phase a to phase b on the 0..1 circle.</summary>
    static float Forward(float a, float b)
    {
        float d = b - a;
        return d < 0f ? d + 1f : d;
    }

    static float Frac(float x) => x - MathF.Floor(x);

    static float WrapAngle(float a)
    {
        a = MathF.IEEERemainder(a, MathF.Tau);
        return a;
    }
}
