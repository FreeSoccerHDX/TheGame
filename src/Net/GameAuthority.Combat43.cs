using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.43 combat fixes (plan43, package D):
// - Raids pause while nobody of the raided clan is online: no raid is planned or launched, and attackers under way stop
//   their siege and go home (Raiding in GameAuthority.Combat.cs). Debug raids (tests) are exempt.
// - Towers also shoot at soldiers and rams of clans at war with theirs (PvP on), like soldiers do (IsTroopTarget).
// - Combat notices about a village go only to its clan (ClanNotice) instead of to everybody.
// - Soldiers with stance Angreifen fight foreign heroes of a clan at war, for Combat43Rules.HeroDamageFactor of their blow.
public sealed partial class GameAuthority
{
    /// <summary>Soldier -> hero (net id) it fights (0.43; only while no unit is in reach).</summary>
    readonly Dictionary<long, int> _troopHero = new();
    readonly List<Unit> _warTroopScratch = new(), _towerFoes = new();

    /// <summary>Is any player of this clan (team) connected?</summary>
    public bool ClanOnline(int team)
    {
        foreach (int id in _players.Keys)
            if (TeamOf(id) == team) return true;
        return false;
    }

    /// <summary>An announced raid that waits for its clan: nobody of it online (debug raids never wait).</summary>
    bool RaidHeld(TeamRaid r) => r.Source != "debug" && !ClanOnline(r.Team);

    /// <summary>A raider whose clan is offline pauses its siege (and walks home).</summary>
    bool RaidPaused(Unit u, Building tc)
    {
        var r = RaidBehind(u);
        if (r?.Source == "debug") return false;
        return !ClanOnline(r?.Team ?? VillageRules.TeamOf(tc));
    }

    /// <summary>Tests: announces a raid of two bandits on a clan as if a camp at (x, z) sent it (unlike DebugRaid it waits for the clan like a real one).</summary>
    public bool TestAnnounceCampRaid(int team, double x, double z, double warn)
    {
        var r = RaidOf(team);
        if (r.Running) EndRaid(r, null);
        return AnnounceRaid(team, new RaidPlan { Bandits = 2 }, "camp", -1, x, z, warn);
    }

    /// <summary>A notice to every online player of the clan; with <paramref name="topic"/> (WarningRules.Kind…) for the warning column, at its place.</summary>
    void ClanNotice(int team, string text, bool warning = true, string topic = null, double? x = null, double? z = null)
    {
        if (Sink == null) return;
        foreach (int id in _players.Keys)
            if (TeamOf(id) == team) Sink.Send(id, new NoticeEvent(text, warning, topic, x, z));
    }

    static int ClanOfUnit(Unit u) => u.Team > 0 ? u.Team : VillageRules.DefaultTeam;

    /// <summary>"Bedrohung: mittel (Bewohner)" of a colony now.</summary>
    public string ThreatText(int team) => Combat43Rules.Text(FactsOf(team), EnemyMode);

    // ---------------------------------------------------------------- towers

    /// <summary>Soldiers and rams of player clans (only with PvP on), listed once per tower step.</summary>
    void ListWarTroops()
    {
        _warTroopScratch.Clear();
        if (!PvpEnabled && !VillageAi.AtWar) return; // 0.47: AI villages at war (VillageAi.Relations.cs)
        foreach (var u in Units.All)
            if (u.Team > 0 && MilitaryRules.IsSoldier(u) && u.Activity != UnitActivity.Inside) _warTroopScratch.Add(u);
    }

    /// <summary>What a tower of <paramref name="team"/> may shoot: hostiles and the troops of clans at war with it.</summary>
    List<Unit> TowerFoes(int team)
    {
        _towerFoes.Clear();
        _towerFoes.AddRange(_hostileScratch);
        foreach (var u in _warTroopScratch)
            if (u.Team != team && Units.Get(u.Id) == u && StanceOf(team, u.Team) == DiplomacyStance.War && PvpWith47(team, u.Team)) _towerFoes.Add(u);
        return _towerFoes;
    }

    /// <summary>A tower's target died: off both lists.</summary>
    void TowerFoeGone(Unit u)
    {
        _hostileScratch.Remove(u);
        _warTroopScratch.Remove(u);
    }

    // ---------------------------------------------------------------- soldiers against heroes

    /// <summary>May soldier <paramref name="u"/> fight the hero <paramref name="netId"/> (war, PvP on, standing, not protected)?</summary>
    bool IsHeroTarget(Unit u, int netId, out Player p)
    {
        p = null;
        if (!_players.TryGetValue(netId, out p)) return false;
        int team = TeamOf(netId);
        if (team == u.Team || team <= 0 || StanceOf(u.Team, team) != DiplomacyStance.War || !PvpWith47(u.Team, team)) return false; // 0.47
        return !p.Swimming && p.Vitals.Health > 0 && !HeroIsDown(netId) && !HeroProtected(netId);
    }

    /// <summary>
    /// No unit to fight near the post: a soldier with stance Angreifen keeps or finds a foreign hero of a clan at war and
    /// fights him (blow times Combat43Rules.HeroDamageFactor). False = no hero to fight.
    /// </summary>
    bool WarHeroStep(Unit u, UnitBrain b, TroopState s, TroopDef def, bool holding, double postX, double postZ, double notice, double keep, double dt)
    {
        if (notice <= 0 || (!PvpEnabled && !VillageAi.AtWar))
        {
            _troopHero.Remove(u.Id);
            return false;
        }
        Player p = null;
        int net = _troopHero.GetValueOrDefault(u.Id);
        if (net != 0 && (!IsHeroTarget(u, net, out p) || !CombatRules.WithinLeash(postX, postZ, p.X, p.Z, keep))) net = 0;
        if (net == 0)
        {
            double best = def.Ranged ? notice : notice * SightFactor(u.X, u.Z);
            foreach (int id in _players.Keys)
            {
                if (!IsHeroTarget(u, id, out var q)) continue;
                double d = Dist(u.X, u.Z, q.X, q.Z);
                if (d > best || !CombatRules.WithinLeash(postX, postZ, q.X, q.Z, keep)) continue;
                if (def.Ranged && !FlightRules.Flies(u) && ShotBlocked(u.X, u.Z, q.X, q.Z, u.Up, q.Up)) continue;
                (best, net, p) = (d, id, q);
            }
        }
        if (net == 0)
        {
            _troopHero.Remove(u.Id);
            return false;
        }
        _troopHero[u.Id] = net;
        double reach = MilitaryRules.AttackReach(def, PlayerRadius, TroopRangeFactor(u, def));
        double dist = Dist(u.X, u.Z, p.X, p.Z);
        bool blocked = def.Ranged ? !FlightRules.Flies(u) && ShotBlockedFor(u.Id, u.X, u.Z, p.X, p.Z, u.Up, p.Up) : HeightGap(u.X, u.Z, p.X, p.Z, u.Up, p.Up);
        if (dist <= reach && !blocked)
        {
            StopWalking(b);
            CombatOf(u).HasChase = false;
            if (u.Activity != UnitActivity.Work) _unitsDirty.Add(u.Id);
            u.Activity = UnitActivity.Work;
            Face(u, p.X - u.X, p.Z - u.Z);
            if (s.Cooldown <= 0)
            {
                s.Cooldown = def.AttackSeconds;
                StrikeHero(u, def, net, p);
            }
            return true;
        }
        if (holding || blocked)
        {
            _troopHero.Remove(u.Id);
            return false;
        }
        var c = CombatOf(u);
        c.Returning = false;
        Chase(u, b, c, p.X, p.Z, reach, dt);
        if (c.Returning)
        {
            c.Returning = false;
            _troopHero.Remove(u.Id);
            s.Scan = 2;
        }
        return true;
    }

    /// <summary>A soldier's blow (or arrow) at a foreign hero.</summary>
    void StrikeHero(Unit u, TroopDef def, int netId, Player p)
    {
        float blow = MilitaryRules.Blow(u, null, TroopDamageFactor(u), _troopHungry.GetValueOrDefault(u.Team));
        if (def.Ranged && Sink != null)
        {
            var e = new TroopArrowEvent(u.Id, 0, Math.Round(u.X, 2), Math.Round(u.Z, 2), Math.Round(p.X, 2), Math.Round(p.Z, 2));
            foreach (var (id, o) in _players)
                if (PlayerSees(id, o, u.X, u.Z, DefenseRules.EventRadius) && InInterest(id, u.X, u.Z)) Sink.Send(id, e);
        }
        HeroesStruck++;
        HurtHero(netId, p, Combat43Rules.HeroBlow(blow), u);
    }

    /// <summary>Blows of soldiers at foreign heroes so far (tests).</summary>
    public int HeroesStruck { get; private set; }
}
