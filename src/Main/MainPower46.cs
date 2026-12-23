using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.46 (package B): buildings that stand still for lack of power in the warning column. One line for all of them (its text
// and number are updated in place), it comes up again at most every PowerWarnAgain seconds when further ones stop.
// Buildings count only after PowerWarnDelay seconds, so a short gap says nothing. Client only, from the synced buildings.
public partial class Main
{
    const double PowerWarnDelay = 4, PowerWarnAgain = 60;
    readonly Dictionary<long, double> _powerStopped = new();
    readonly HashSet<long> _powerWarned = new();
    double _powerWarnedAt = double.NegativeInfinity;

    void BindPower46()
    {
        _powerStopped.Clear();
        _powerWarned.Clear();
        _powerWarnedAt = double.NegativeInfinity;
        PowerOverviewTab.Jump = (x, z) => JumpToWarning(new WarningEntry { X = x, Z = z });
    }

    /// <summary>TickWarnings44, once a second.</summary>
    bool ScanPowerWarnings46(int team)
    {
        double now = TestClock;
        var due = new List<Building>();
        var stopped = new HashSet<long>();
        foreach (var b in _session.Buildings.All)
        {
            if (!b.PowerDraw || VillageRules.TeamOf(b) != team || !PowerNeedRules.Stopped(b, BuildingDatabase.Get(b.Def))) continue;
            stopped.Add(b.Id);
            if (!_powerStopped.TryGetValue(b.Id, out double since)) _powerStopped[b.Id] = since = now;
            if (now - since >= PowerWarnDelay && b.Power < PowerNeedRules.StartingShare - 0.001f) due.Add(b); // not while it starts again
        }
        if (_powerStopped.Count > stopped.Count)
            foreach (long id in _powerStopped.Keys.Where(id => !stopped.Contains(id)).ToList())
            {
                _powerStopped.Remove(id);
                _powerWarned.Remove(id);
            }
        if (due.Count == 0) return false;
        var fresh = due.FirstOrDefault(b => !_powerWarned.Contains(b.Id));
        bool raise = fresh != null && now - _powerWarnedAt >= PowerWarnAgain;
        if (raise)
        {
            _powerWarnedAt = now;
            foreach (var b in due) _powerWarned.Add(b.Id);
        }
        string text = WarningRules.TextPower(due.All(b => b.Power > 0.01f), due.Count, BuildingDatabase.Get(due[0].Def)?.Name);
        var f = (fresh ?? due[0]).GetFootprint();
        Warnings?.Log.Standing(WarningRules.KindPower, text, now, raise, f.CenterX, f.CenterZ, _session?.Clock?.ClockText ?? "");
        return true;
    }
}
