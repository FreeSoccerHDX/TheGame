using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.46 (package E) worker level 5 "Vernetzt" (IntelligenceRules.NetworkLevel): the village shares its jobs out by the shortest
// way. Below it a free worker takes the best job for himself when his turn comes, even if somebody else stands next to it
// (only workplaces went to a clearly nearer one). With the net the job goes to the free worker nearest to its start first and
// he looks again; and a job is offered to free workers twice as far away (NetworkReach), so nobody idles at the other end.
public sealed partial class GameAuthority
{
    /// <summary>Jobs are offered this many times as far on level 5.</summary>
    public const double NetworkReach = 2;
    /// <summary>A way shorter than this (m) is not worth asking around; another worker must save at least a quarter of it.</summary>
    const double NetworkAskFrom = 8, NetworkShare = 0.75;

    bool _networkAsking;

    /// <summary>Jobs that went to a nearer worker (tests, statistics).</summary>
    public long NetworkHandOvers { get; private set; }

    double ReachOf(Unit u) => WorkerLevel(u) >= IntelligenceRules.NetworkLevel ? NetworkReach : 1;

    /// <summary>TryAssign on level 5: a free worker with a clearly shorter way gets a job first (his best one, as a rule this one). True = u looks again.</summary>
    bool AsksNearer(Unit u, OpenJob job, long source, JobBoard board, int squad)
    {
        if (_networkAsking || u.CarryCount > 0 || u.Kind != UnitRules.Worker || WorkerLevel(u) < IntelligenceRules.NetworkLevel) return false;
        double x = job.X, z = job.Z;
        var start = job.Order != UnitOrder.Carry || job.Source != 0 ? null : source > 0 ? Buildings.Get(source) : job.StoreDrop;
        if (start != null)
        {
            var f = start.GetFootprint();
            (x, z) = (f.CenterX, f.CenterZ);
        }
        if (NearerIdle(u, job, squad, x, z, NetworkAskFrom, NetworkShare) is not { } nearer || NightHoldsIdle(nearer)) return false;
        _networkAsking = true;
        try
        {
            if (!TryAssign(nearer, board)) return false;
            NetworkHandOvers++;
            return true;
        }
        finally
        {
            _networkAsking = false;
        }
    }

    /// <summary>The second look of a worker whose job went to a nearer one (without asking around again).</summary>
    bool AssignAfter(Unit u, JobBoard board)
    {
        _networkAsking = true;
        try
        {
            return TryAssign(u, board);
        }
        finally
        {
            _networkAsking = false;
        }
    }
}
