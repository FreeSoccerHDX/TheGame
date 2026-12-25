using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.49 the state of every attack on a clan for its raid banner (RaidWarningEvent): announced, under way with the attackers
// left, going home, over. One place looks at the raids (TeamRaid) and at the attacks of AI villages (AiDiplomacy47) and
// sends what changed; the state is repeated now and then for players who join.
public sealed partial class GameAuthority
{
    readonly Dictionary<(int Team, int From), (RaidWarningEvent Event, double Arrives, double At)> _raidSent49 = new();
    readonly Dictionary<(int Team, int From), RaidWarningEvent> _raidLive49 = new();
    const double RunningRepeat49 = 3;

    void SyncRaidStates49()
    {
        if (Sink == null || FactionStates == null) return;
        _raidLive49.Clear();
        foreach (var r in FactionStates.Raids)
            if (RaidState49(r) is { } e) _raidLive49[(r.Team, 0)] = e;
        if (Teams != null)
            foreach (var t in Teams.Teams)
                if (t.Ai?.Dip is { } d && VillageAttack49(t.Id, d) is { } a) _raidLive49[(a.Target, t.Id)] = a.Event;
        double now = Changes.Now;
        foreach (var (key, e) in _raidLive49)
        {
            double arrives = e.Seconds > 0 ? now + e.Seconds : 0;
            bool news = !_raidSent49.TryGetValue(key, out var was);
            var o = was.Event;
            bool changed = news || (o.Seconds > 0) != (e.Seconds > 0) || Math.Abs(was.Arrives - arrives) > 0.5 || o.Left != e.Left || o.Total != e.Total
                || o.Leaving != e.Leaving || o.Wind != e.Wind;
            if (!changed && now >= was.At && now - was.At < (e.Seconds > 0 ? RaidWarnRepeat : RunningRepeat49)) continue;
            _raidSent49[key] = (e, arrives, now);
            SendClan49(key.Team, e);
        }
        if (_raidSent49.Count == _raidLive49.Count) return;
        foreach (var key in _raidSent49.Keys.Where(k => !_raidLive49.ContainsKey(k)).ToList())
        {
            _raidSent49.Remove(key, out var was);
            SendClan49(key.Team, new RaidWarningEvent(0, was.Event.X, was.Event.Z, "", "", From: key.From));
            if (key.From != 0) VillageAttackOver49(key.Team, key.From, was.Event);
        }
    }

    void SendClan49(int team, GameEvent e)
    {
        foreach (int id in _players.Keys)
            if (TeamOf(id) == team) Sink.Send(id, e);
    }

    RaidWarningEvent RaidState49(TeamRaid r)
    {
        if (!r.Announced && !r.Running) return null;
        if (NearestTownCentre(r.Team, r.FromX, r.FromZ)?.GetFootprint() is not { } f) return null;
        string wind = RaidWind(r, f);
        if (r.Announced)
        {
            var (sx, sz) = r.HasSpawn ? (r.SpawnX, r.SpawnZ) : (r.FromX, r.FromZ); // 0.43: where they appear
            return new RaidWarningEvent(Math.Round(Math.Max(0.1, r.ArrivesAt - Changes.Now), 1), Math.Round(sx, 1), Math.Round(sz, 1), wind,
                ThreatRules.RoughSize(r.Plan) + " · " + ThreatText(r.Team));
        }
        var (left, x, z, leaving) = Attackers49(r.Units);
        return left == 0 ? null : new RaidWarningEvent(0, x, z, wind, "", left, Math.Max(left, r.Came), leaving);
    }

    /// <summary>Attackers alive, where the one nearest to their middle stands, and whether all of them go home.</summary>
    (int Left, double X, double Z, bool Leaving) Attackers49(List<long> ids)
    {
        int n = 0;
        double sx = 0, sz = 0;
        bool leaving = true;
        foreach (long id in ids)
        {
            if (Units.Get(id) is not { } u) continue;
            n++;
            sx += u.X;
            sz += u.Z;
            if (WarbandRules.Raids(u, Changes.Now)) leaving = false;
        }
        if (n == 0) return default;
        double best = double.MaxValue, bx = 0, bz = 0;
        foreach (long id in ids)
        {
            if (Units.Get(id) is not { } u) continue;
            double d = Dist(u.X, u.Z, sx / n, sz / n);
            if (d < best) (best, bx, bz) = (d, u.X, u.Z);
        }
        return (n, Math.Round(bx, 1), Math.Round(bz, 1), leaving);
    }

    (int Target, RaidWarningEvent Event)? VillageAttack49(int team, AiDiplomacy47 d)
    {
        bool announced = d.AttackAt > 0 && d.AttackTarget > 0;
        if (!announced && (d.SquadKind != "attack" || d.Squad.Count == 0)) return null;
        int target = announced ? d.AttackTarget : d.SquadTarget;
        if (VillageAi.CentreOf(target) is not { } goal || VillageAi.CentreOf(team) is not { } home) return null;
        var (gx, gz) = VillageAi.CentreXZ(goal);
        var (hx, hz) = VillageAi.CentreXZ(home);
        string wind = ThreatRules.Wind(hx - gx, hz - gz), name = Teams.NameOf(team);
        if (announced)
            return (target, new RaidWarningEvent(Math.Round(Math.Max(0.1, d.AttackAt - Changes.Now), 1), Math.Round(hx, 1), Math.Round(hz, 1), wind,
                AiRelationRules.TextParty(d.AttackSize), From: team, Village: name));
        var (left, x, z, _) = Attackers49(d.Squad);
        return left == 0 ? null : (target, new RaidWarningEvent(0, x, z, wind, "", left, Math.Max(left, d.SquadSize), false, team, name));
    }

    /// <summary>The attack of a village ended: called off before it marched, beaten, or its soldiers walk home.</summary>
    void VillageAttackOver49(int target, int village, RaidWarningEvent was)
    {
        string name = Teams.NameOf(village);
        bool home = Teams.Get(village)?.Ai?.Dip is not { SquadKind: "attack", Squad.Count: > 0 };
        ClanNotice(target, was.Seconds > 0 ? AiRelationRules.TextAttackOff(name) : home ? AiRelationRules.TextAttackHome(name) : AiRelationRules.TextAttackBeaten(name), false);
    }
}
