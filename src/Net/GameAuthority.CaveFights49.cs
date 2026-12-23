using System;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.49: experience and notices of fights in caves.
public sealed partial class GameAuthority
{
    /// <summary>Experience for slaying a unit: in caves more with the level (SkillRules.CaveXp); a cave's guardian is paid by <see cref="BossXp49"/>.</summary>
    int KillXp49(Unit u)
    {
        if (!_caveOfUnit.TryGetValue(u.Id, out int cave) || Caves?.Get(cave) is not { } site) return SkillRules.KillXp(u.Kind);
        return _caveRuns.TryGetValue(cave, out var run) && run.Boss == u.Id ? 0 : SkillRules.CaveXp(u.Kind, site.Level, false);
    }

    /// <summary>The guardian fell: every hero in the cave (and the one who slew him) gets the full experience.</summary>
    void BossXp49(Unit boss, CaveSite site, int byNet)
    {
        int xp = SkillRules.CaveXp(boss.Kind, site.Level, true);
        foreach (int netId in new System.Collections.Generic.List<int>(_players.Keys))
            if (netId == byNet || _players[netId] is { } p && site.Contains(p.X, p.Z)) GainXp(netId, xp);
    }

    /// <summary>A monster of a cave noticed a hero: only a guardian is worth a word, to the heroes in his cave.</summary>
    void NoticeCave49(Unit u, EnemyKindDef kind)
    {
        if (kind.Awake.Length == 0 || Sink == null || Caves?.Get(_caveOfUnit[u.Id]) is not { } site) return;
        foreach (var (netId, p) in _players)
            if (site.Contains(p.X, p.Z)) Sink.Send(netId, new NoticeEvent(kind.Awake, true));
    }
}
