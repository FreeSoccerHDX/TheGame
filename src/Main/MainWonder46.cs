using System.Collections.Generic;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.46 (package G) the finished wonder on this machine: celebration at the building (everybody near it) and the closing
// window (own clan). Seen by the record that appears at a wonder while playing; what is already there when the world opens
// or a player joins is only noted, so nobody sees an old celebration again.
public partial class Main
{
    readonly HashSet<long> _wondersFinished = new();
    bool _wondersNoted;
    double _wonderScan;

    void BindWonder46()
    {
        _wondersFinished.Clear();
        _wondersNoted = false;
        _wonderScan = 0;
        WonderWindow.Find(_hud)?.Close();
        WonderSection.RecordRequested -= OpenWonderRecord;
        WonderSection.RecordRequested += OpenWonderRecord;
    }

    void OpenWonderRecord(long id)
    {
        if (_session?.Buildings?.Get(id) is { Wonder.Record: not null } b) WonderWindow.Ensure(_hud).Open(b);
    }

    void TickWonder46(double delta)
    {
        _wonderScan -= delta;
        if (_wonderScan > 0 || _session?.Buildings == null) return;
        _wonderScan = 0.25;
        foreach (var b in _session.Buildings.All)
        {
            if (!WonderRules.Is(b.Def) || b.Wonder?.Record == null || !_wondersFinished.Add(b.Id)) continue;
            if (VillageRules.TeamOf(b) == VillageRules.LocalTeam && !GameSettings.Current.WonderFinished) // 0.49: also for wonders finished in an older version
            {
                GameSettings.Current.WonderFinished = true;
                GameSettings.Current.Save();
            }
            if (!_wondersNoted) continue;
            if (_world?.Buildings?.NodeOf(b.Id) is { } node) WonderCelebration.Start(node);
            GD.Print($"[wonder] #{b.Id} of team {VillageRules.TeamOf(b)} finished: celebration");
            if (VillageRules.TeamOf(b) == VillageRules.LocalTeam) OpenWonderRecord(b.Id);
        }
        _wondersNoted = true;
    }
}
