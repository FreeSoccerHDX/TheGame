using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox;

// 0.31 the hero builds a wall line to the end: when he finished a wall, gate or tower site and nothing else is
// queued for him, the next own unfinished site joined to it (WallJoin.LineSites: along the line, finished segments
// bridge) goes into his queue (MainConstruction.cs); he walks there and builds on until
// the line is done. Walking (WASD), another order or a new placement ends it as for any queue. Lines drawn in the
// build menu are queued as a whole already (BuildMenuWalls: the segments count as placed by a click).
public partial class Main
{
    /// <summary>The site the hero works on was a construction site when he started (not a repair or an upgrade).</summary>
    bool _heroSiteWasSite;

    /// <summary>Sites the hero went on to along a wall line by himself (tests).</summary>
    public int WallLineContinued { get; private set; }

    void ContinueWallLine(Building finished)
    {
        if (finished == null || _session?.Buildings == null || _state != State.Playing) return;
        if (BuildingDatabase.Get(finished.Def)?.Defense == null) return;
        if (_autoQueue.Any(e => e.Place != null || (_session.Buildings.Get(e.Site) is { } s && s.Construction != null && s.Id != finished.Id))) return; // a queue goes on anyway
        var next = WallJoin.LineSites(finished, _session.Buildings.All, VillageRules.LocalTeam).FirstOrDefault();
        if (next == null) return;
        _autoQueue.Clear();
        _autoQueue.Add(new AutoEntry { Site = next.Id });
        WallLineContinued++;
    }
}
