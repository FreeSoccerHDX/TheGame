using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.47 AI villages, relations (package E; rules, numbers and texts in src/Game/AiRelations47.cs, the village itself in
// GameAuthority.AiVillage47.cs).
//
// - Relation: ChangeAiRelation47 (hits on the village, fighting its enemies near it, trade, gifts, border, war) changes
//   AiVillage.Relations; small changes are sent with the next tick (one TeamsEvent), not per hit.
// - Commands of the players (DiplomacyCommand, through ClanDebug → AiDebug47 → AiRelationOp47):
//   "ai-trade" (Team = the village, Name = "give>get" of one of its offers; the hero stands at the village),
//   "ai-gift" (Team, Name = item, Player = count; from the clan's stockpile).
//   Alliance, peace and war are the clans' ordinary ops; the village answers them at once (AiReact47).
// - Every act of the village is an ordinary command through AiCommand47: DiplomacyCommand (accept, decline, alliance,
//   peace, war) and UnitOrderCommand Move for its soldiers (attack, help, home).
// - Per decision (AiThink, so far villages decide 4× more rarely) AiRelationsThink47: drift, border, stances, attack
//   announcement, help for allies, recall on alarm, offers. Per tick only the announced march and the squad's return are
//   checked (a handful of villages).
// - Fights with an AI village need war but not the server's PvP switch (PvpWith47): the village is no player.
public sealed partial class GameAuthority
{
    readonly Dictionary<(int Ai, int Other), double> _aiRelRest47 = new();
    readonly Dictionary<(int Ai, int Other), double> _aiThinkDelta47 = new();
    readonly HashSet<int> _aiReact47 = new();
    readonly Dictionary<int, (double X, double Z)> _aiCentres47 = new();
    bool _aiPublish47;
    double _aiCentreClock47;
    /// <summary>Some AI village is at war with somebody (soldiers and towers then look for war troops even with PvP off).</summary>
    bool _aiWar47;

    // ---------------------------------------------------------------- interface (UI, tests)

    /// <summary>Relation of the AI village <paramref name="team"/> to <paramref name="other"/> (0 for clans of players).</summary>
    public int AiRelation47(int team, int other) => AiVillageOf(team)?.RelationTo(other) ?? 0;

    /// <summary>Changes the relation by <paramref name="delta"/> (fractions add up); sent to everybody with the next tick.</summary>
    public void ChangeAiRelation47(int team, int other, double delta, string why)
    {
        if (AiVillageOf(team) is not { } v || team == other || other <= 0 || delta == 0 || !double.IsFinite(delta)) return;
        v.Relations ??= new Dictionary<int, int>();
        int before = v.RelationTo(other);
        double rest = (_aiRelRest47.TryGetValue((team, other), out double r0) ? r0 : 0) + delta;
        int whole = (int)Math.Truncate(rest);
        _aiRelRest47[(team, other)] = rest - whole;
        if (whole == 0) return;
        int now = AiRelationRules.Clamp(before + whole);
        if (now == before) return;
        v.Relations[other] = now;
        _aiPublish47 = true;
        int warAt = AiRelationRules.War(v.Difficulty).WarAt;
        if (before > warAt + 20 && now <= warAt + 20) ClanNotice(other, AiRelationRules.TextHostile(Teams.NameOf(team), now));
        AiVillageChanged?.Invoke(team, "relation", $"{other} {before}->{now} {why}");
    }

    /// <summary>Fights with an AI village need war but not the PvP switch (the village is no player).</summary>
    bool PvpWith47(int a, int b) => PvpEnabled || AiVillageOf(a) != null || AiVillageOf(b) != null;

    /// <summary>The offers of the village for <paramref name="partner"/> with the partner's price (UI, tests).</summary>
    public List<AiOffer47> AiOffersFor47(int team, int partner) => AiOffersFor47(Teams, team, partner);

    /// <summary>Also for the clients (mirrored TeamStore).</summary>
    public static List<AiOffer47> AiOffersFor47(TeamStore teams, int team, int partner)
    {
        var v = teams?.Get(team)?.Ai;
        if (v?.Dip?.Offers == null) return new List<AiOffer47>();
        int rel = v.RelationTo(partner);
        bool allied = teams.Stance(team, partner) == DiplomacyStance.Alliance;
        return v.Dip.Offers.Select(o => new AiOffer47 { Give = o.Give, GiveCount = o.GiveCount, Get = o.Get, GetCount = AiRelationRules.GetFor(o, rel, allied) }).ToList();
    }

    // ---------------------------------------------------------------- tick (from TickAiVillages47)

    void TickAiRelations47(double dt)
    {
        _aiCentreClock47 -= dt;
        if (_aiCentreClock47 <= 0)
        {
            _aiCentreClock47 = 5;
            _aiCentres47.Clear();
            bool war = false;
            foreach (var t in Teams.Teams)
            {
                if (t.Ai == null) continue;
                if (AiCentre(t.Id) is { } c) _aiCentres47[t.Id] = AiCentreXZ(c);
                foreach (int o in Teams.AllTeams())
                    if (o != t.Id && StanceOf(t.Id, o) == DiplomacyStance.War) war = true;
            }
            _aiWar47 = war;
        }
        if (_aiReact47.Count > 0)
        {
            foreach (int team in _aiReact47.ToList())
                if (Teams.Get(team) is { Ai: { } v } t) AiStances47(t, v);
            _aiReact47.Clear();
        }
        foreach (var t in Teams.Teams)
        {
            if (t.Ai?.Dip is not { } d) continue;
            if (d.AttackAt > 0 && Changes.Now >= d.AttackAt) AiMarch47(t, t.Ai);
            if (d.Squad.Count > 0 && Changes.Now >= d.SquadBack) AiSquadHome47(t.Id, t.Ai, "back");
        }
        if (_aiPublish47)
        {
            _aiPublish47 = false;
            PublishTeams(null);
        }
    }

    /// <summary>One decision of the village about its neighbours (end of AiThink).</summary>
    void AiRelationsThink47(PlayerTeam team, AiVillage v, Building centre, double span)
    {
        v.Dip ??= new AiDiplomacy47();
        _aiThinkDelta47.Clear();
        var war = AiRelationRules.War(v.Difficulty);
        // drift back towards 0 (allies not below 0)
        foreach (int other in (v.Relations ?? new Dictionary<int, int>()).Keys.ToList())
        {
            int r = v.RelationTo(other);
            if (r == 0) continue;
            double step = Math.Min(Math.Abs(r), war.DriftPerMinute * span / 60.0);
            if (r > 0 && StanceOf(team.Id, other) == DiplomacyStance.Alliance) continue;
            ChangeAiRelation47(team.Id, other, r > 0 ? -step : step, "drift");
        }
        if (centre != null)
        {
            var (cx, cz) = AiCentreXZ(centre);
            _aiCentres47[team.Id] = (cx, cz);
            AiBorder47(team.Id, cx, cz);
        }
        AiStances47(team, v);
        if (v.Alarm && v.Dip.Squad.Count > 0) AiSquadHome47(team.Id, v, "alarm");
        if (centre != null) AiPlanAttack47(team, v, war);
        if (centre != null && !v.Alarm) AiHelpAllies47(team, v, war);
        AiRefreshOffers47(team.Id, v);
    }

    /// <summary>Soldiers of strangers inside the border: trespassers, unless they fight hostiles there (then defenders).</summary>
    void AiBorder47(int team, double cx, double cz)
    {
        double r2 = AiRelationRules.BorderRadius * AiRelationRules.BorderRadius;
        bool hostiles = false;
        var seen = new HashSet<int>();
        foreach (var u in Units?.All ?? Enumerable.Empty<Unit>())
        {
            if ((u.X - cx) * (u.X - cx) + (u.Z - cz) * (u.Z - cz) > r2) continue;
            if (CombatRules.IsHostile(u)) hostiles = true;
            else if (u.Team > 0 && u.Team != team && MilitaryRules.IsSoldier(u) && u.Activity != UnitActivity.Inside) seen.Add(u.Team);
        }
        foreach (int other in seen)
        {
            if (AiVillageOf(other) != null) continue;
            if (hostiles) ChangeAiRelation47(team, other, AiRelationRules.DefendPresence, "defenders");
            else if (StanceOf(team, other) != DiplomacyStance.Alliance) ChangeAiRelation47(team, other, AiRelationRules.Border, "border");
        }
    }

    /// <summary>Teams the village deals with: clans with members and the players' team 1 while somebody of it is online.</summary>
    IEnumerable<int> AiPartners47(int team)
    {
        foreach (int o in Teams.AllTeams())
        {
            if (o == team) continue;
            var t = Teams.Get(o);
            if (t != null ? t.Ai == null && t.Members.Count > 0 : AiTeamOnline47(o)) yield return o;
        }
    }

    bool AiTeamOnline47(int team)
    {
        foreach (int id in _players.Keys)
            if (TeamOf(id) == team) return true;
        return false;
    }

    /// <summary>Answers proposals and changes stances by the relation (DiplomacyCommand as the village).</summary>
    void AiStances47(PlayerTeam team, AiVillage v)
    {
        var war = AiRelationRules.War(v.Difficulty);
        var (x, z) = _aiCentres47.TryGetValue(team.Id, out var c) ? c : (0.0, 0.0);
        string name = Teams.NameOf(team.Id);
        foreach (int other in AiPartners47(team.Id).ToList())
        {
            int rel = v.RelationTo(other);
            var stance = StanceOf(team.Id, other);
            var r = Teams.RelationOf(team.Id, other);
            if (r != null && r.Proposal != null && r.ProposedBy == other)
            {
                bool alliance = r.Proposal == "alliance";
                int need = alliance ? AiRelationRules.AcceptAlliance : AiRelationRules.AcceptPeace;
                if (rel >= need) AiCommand47(team.Id, new DiplomacyCommand("accept", other), x, z);
                else
                {
                    AiCommand47(team.Id, new DiplomacyCommand("decline", other), x, z);
                    ClanNotice(other, AiRelationRules.TextDeclined(name, rel, need));
                }
                AiVillageChanged?.Invoke(team.Id, alliance ? "alliance" : "peace", $"{other} {(rel >= need ? "accepted" : "declined")} {rel}");
                continue;
            }
            switch (stance)
            {
                case DiplomacyStance.Alliance when rel < AiRelationRules.EndAlliance:
                    AiCommand47(team.Id, new DiplomacyCommand("peace", other), x, z); // ends the alliance
                    AiVillageChanged?.Invoke(team.Id, "alliance", $"{other} ended {rel}");
                    break;
                case DiplomacyStance.Neutral when rel >= AiRelationRules.ProposeAlliance && r?.Proposal == null && Changes.Now >= v.Dip.NextProposal:
                    v.Dip.NextProposal = Changes.Now + AiRelationRules.ProposalCooldown;
                    AiCommand47(team.Id, new DiplomacyCommand("alliance", other), x, z);
                    AiVillageChanged?.Invoke(team.Id, "alliance", $"{other} proposed {rel}");
                    break;
                case DiplomacyStance.Neutral when rel <= war.WarAt && Changes.Now >= war.GraceSeconds:
                    AiCommand47(team.Id, new DiplomacyCommand("war", other), x, z);
                    _aiWar47 = true;
                    AiVillageChanged?.Invoke(team.Id, "war", $"{other} declared {rel}");
                    break;
                case DiplomacyStance.War when rel >= AiRelationRules.OfferPeace && r?.Proposal == null:
                    AiCommand47(team.Id, new DiplomacyCommand("peace", other), x, z);
                    AiVillageChanged?.Invoke(team.Id, "peace", $"{other} offered {rel}");
                    break;
            }
        }
    }

    // ---------------------------------------------------------------- attacks

    /// <summary>Announces an attack on a clan at war (<paramref name="warning"/> &lt; 0 = the difficulty's; debug: any warning, no grace, no cooldown).</summary>
    void AiPlanAttack47(PlayerTeam team, AiVillage v, AiWarProfile war, double warning = -1)
    {
        var d = v.Dip;
        bool debug = warning >= 0;
        if (d.AttackAt > 0 || d.Squad.Count > 0 || v.Alarm || (!debug && (Changes.Now < war.GraceSeconds || Changes.Now < d.NextAttack))) return;
        if (!debug) warning = war.WarningSeconds;
        foreach (int other in AiPartners47(team.Id))
        {
            if (StanceOf(team.Id, other) != DiplomacyStance.War || !AiTeamOnline47(other) || AiCentre(other) == null) continue; // offline clans are not attacked
            int party = AiRelationRules.Party(AiIdleSoldiers47(team.Id).Count, SoldierCount(other), AiTowers47(other), v.Difficulty);
            if (party < 1) continue;
            d.AttackTarget = other;
            d.AttackSize = party;
            d.AttackAt = Changes.Now + warning;
            ClanNotice(other, AiRelationRules.TextAttackWarning(Teams.NameOf(team.Id), party, warning), topic: WarningRules.KindRaid);
            AiVillageChanged?.Invoke(team.Id, "attack-warn", $"{other} {party} in {warning:0}s");
            SyncRaidStates49(); // 0.49: the raid banner
            _aiPublish47 = true;
            return;
        }
    }

    void AiMarch47(PlayerTeam team, AiVillage v)
    {
        var d = v.Dip;
        int other = d.AttackTarget;
        int size = d.AttackSize;
        d.AttackAt = 0;
        d.AttackTarget = 0;
        d.AttackSize = 0;
        var war = AiRelationRules.War(v.Difficulty);
        d.NextAttack = Changes.Now + war.CooldownSeconds;
        if (StanceOf(team.Id, other) != DiplomacyStance.War || !AiTeamOnline47(other) || AiCentre(other) is not { } goal || v.Alarm)
        {
            AiVillageChanged?.Invoke(team.Id, "attack", $"{other} called off");
            return;
        }
        // never more than announced
        var units = AiIdleSoldiers47(team.Id).Take(size).ToList();
        if (units.Count == 0) return;
        if (AiSendSquad47(team.Id, v, units, goal, "attack", other) is int sent && sent > 0)
        {
            d.Attacks++;
            ClanNotice(other, AiRelationRules.TextAttack(Teams.NameOf(team.Id), sent), topic: WarningRules.KindRaid);
            AiVillageChanged?.Invoke(team.Id, "attack", $"{other} {sent}");
        }
    }

    /// <summary>Soldiers of the village at home and free (not in a tower, not in a squad).</summary>
    List<Unit> AiIdleSoldiers47(int team)
    {
        var squad = AiVillageOf(team)?.Dip?.Squad;
        return Units.All.Where(u => u.Team == team && MilitaryRules.IsSoldier(u) && u.Activity != UnitActivity.Inside && u.Order != UnitOrder.Work
                                    && (squad == null || !squad.Contains(u.Id)) && MilitaryRules.Get(u.Kind) is { Siege: false })
            .OrderBy(u => u.Id).ToList();
    }

    int AiTowers47(int team) => Buildings.All.Count(b => VillageRules.TeamOf(b) == team && b.Construction == null && DefenseRules.IsTower(b.Def));

    int? AiSendSquad47(int team, AiVillage v, List<Unit> units, Building goal, string kind, int target)
    {
        var f = goal.GetFootprint(BuildingDatabase.Get(goal.Def));
        double gx = f.CenterX, gz = f.Z1 + 4;
        var ids = units.Select(u => u.Id).ToList();
        AiCommand47(team, new UnitOrderCommand(ids, UnitOrder.Move, gx, gz), gx, gz);
        int sent = units.Count(u => u.Order == UnitOrder.Move);
        if (sent == 0) return 0;
        var d = v.Dip;
        d.Squad = units.Where(u => u.Order == UnitOrder.Move).Select(u => u.Id).ToList();
        d.SquadKind = kind;
        d.SquadSize = d.Squad.Count; // 0.49
        d.SquadTarget = target;
        double way = units.Max(u => Dist(u.X, u.Z, gx, gz)) / AiRelationRules.MarchSpeed;
        d.SquadBack = Changes.Now + way + AiRelationRules.StaySeconds;
        _aiPublish47 = true;
        return sent;
    }

    /// <summary>The squad walks home (time is up, the village has an alarm, or the help is no longer needed).</summary>
    void AiSquadHome47(int team, AiVillage v, string why)
    {
        var d = v.Dip;
        var alive = d.Squad.Select(Units.Get).Where(u => u != null && u.Team == team).ToList();
        if (alive.Count > 0 && AiCentre(team) is { } home)
        {
            var f = home.GetFootprint(BuildingDatabase.Get(home.Def));
            AiCommand47(team, new UnitOrderCommand(alive.Select(u => u.Id).ToList(), UnitOrder.Move, f.CenterX, f.Z1 + 4), f.CenterX, f.Z1 + 4);
        }
        AiVillageChanged?.Invoke(team, "home", $"{d.SquadKind} {d.SquadTarget} {alive.Count} {why}");
        d.Squad.Clear();
        d.SquadKind = "";
        d.SquadTarget = 0;
        d.SquadBack = 0;
        _aiPublish47 = true;
    }

    // ---------------------------------------------------------------- help for allies

    void AiHelpAllies47(PlayerTeam team, AiVillage v, AiWarProfile war)
    {
        var d = v.Dip;
        if (d.Squad.Count > 0 && d.SquadKind == "help" && AiCentre(d.SquadTarget) is { } helped && !AiThreatAt47(d.SquadTarget, helped))
        {
            AiSquadHome47(team.Id, v, "safe");
            return;
        }
        if (d.Squad.Count > 0 || d.AttackAt > 0 || Changes.Now < d.NextHelp) return;
        foreach (int other in Teams.AllTeams())
        {
            if (other == team.Id || StanceOf(team.Id, other) != DiplomacyStance.Alliance || AiCentre(other) is not { } c || !AiThreatAt47(other, c)) continue;
            var idle = AiIdleSoldiers47(team.Id);
            int n = Math.Min(idle.Count, (int)Math.Ceiling(idle.Count * war.HelpShare));
            if (n < 1) return;
            if (AiSendSquad47(team.Id, v, idle.Take(n).ToList(), c, "help", other) is int sent && sent > 0)
            {
                d.Helps++;
                d.NextHelp = Changes.Now + AiRelationRules.HelpCooldown;
                ClanNotice(other, AiRelationRules.TextHelp(Teams.NameOf(team.Id), sent), false);
                AiVillageChanged?.Invoke(team.Id, "help", $"{other} {sent}");
            }
            return;
        }
    }

    /// <summary>Enemies of <paramref name="team"/> (hostiles, troops of clans at war with it) near its town centre.</summary>
    bool AiThreatAt47(int team, Building centre)
    {
        var (cx, cz) = AiCentreXZ(centre);
        double r2 = AiRelationRules.HelpRadius * AiRelationRules.HelpRadius;
        foreach (var u in Units?.All ?? Enumerable.Empty<Unit>())
        {
            if (u.Team == team || (u.X - cx) * (u.X - cx) + (u.Z - cz) * (u.Z - cz) > r2) continue;
            if (CombatRules.IsHostile(u) || (u.Team > 0 && MilitaryRules.IsSoldier(u) && StanceOf(team, u.Team) == DiplomacyStance.War)) return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- hits (HurtUnit, HeroHitBuilding)

    /// <summary>HurtUnit hook: hits on the village's units lower the relation; hits on hostiles near a village raise it.</summary>
    void AiHurt47(Unit u, long byUnit, int byNet)
    {
        if (_aiCentres47.Count == 0 || u == null) return;
        int by = byNet != 0 && _players.ContainsKey(byNet) ? TeamOf(byNet) : Units.Get(byUnit) is { } a && !CombatRules.IsHostile(a) ? a.Team : 0;
        if (by <= 0) return;
        if (u.Team > 0 && u.Team != by && AiVillageOf(u.Team) != null && AiVillageOf(by) == null)
        {
            AiCapped47(u.Team, by, AiRelationRules.Hit, AiRelationRules.HitCap, "hit");
            return;
        }
        if (!CombatRules.IsHostile(u) || AiVillageOf(by) != null) return;
        double r2 = AiVillageRules.AlarmRadius * AiVillageRules.AlarmRadius;
        foreach (var (team, (cx, cz)) in _aiCentres47)
            if ((u.X - cx) * (u.X - cx) + (u.Z - cz) * (u.Z - cz) <= r2) AiCapped47(team, by, AiRelationRules.DefendHit, AiRelationRules.DefendCap, "defend");
    }

    /// <summary>A change that adds up to at most <paramref name="cap"/> per decision of the village.</summary>
    void AiCapped47(int team, int other, double delta, double cap, string why)
    {
        double sum = _aiThinkDelta47.TryGetValue((team, other), out double s) ? s : 0;
        double room = cap < 0 ? Math.Max(delta, cap - sum) : Math.Min(delta, cap - sum);
        if (cap < 0 ? room >= 0 : room <= 0) return;
        _aiThinkDelta47[(team, other)] = sum + room;
        ChangeAiRelation47(team, other, room, why);
    }

    /// <summary>HeroHitBuilding hook: a hit on a building of the village ("Plünderung").</summary>
    void AiBuildingHit47(int owner, int by)
    {
        if (AiVillageOf(owner) != null && owner != by && AiVillageOf(by) == null) AiCapped47(owner, by, AiRelationRules.BuildingHit, AiRelationRules.HitCap, "building");
    }

    // ---------------------------------------------------------------- trade and gifts

    void AiRefreshOffers47(int team, AiVillage v)
    {
        var offers = AiRelationRules.Offers(item => VillageCount(team, item), item => ItemDatabase.Get(item) != null);
        string before = string.Join(";", v.Dip.Offers.Select(o => o.Key)), after = string.Join(";", offers.Select(o => o.Key));
        if (before == after) return;
        v.Dip.Offers = offers;
        _aiPublish47 = true;
    }

    /// <summary>DiplomacyCommand "ai-trade" / "ai-gift" of a player, and stance ops towards a village (answered at once). True = handled.</summary>
    bool AiRelationOp47(int netId, DiplomacyCommand d)
    {
        if (d.Op is "alliance" or "peace" or "accept" or "war" && AiVillageOf(d.Team) != null && AiTeamOfNet(netId) == null)
        {
            int mine = TeamOf(netId);
            if (d.Op == "war" && StanceOf(mine, d.Team) != DiplomacyStance.War && CanControl(netId, mine, ClanRight.Manage))
                ChangeAiRelation47(d.Team, mine, AiRelationRules.WarDeclared, "war declared");
            _aiReact47.Add(d.Team); // the village answers in the next tick
            return false;
        }
        if (d.Op != "ai-trade" && d.Op != "ai-gift") return false;
        if (AiVillageOf(d.Team) is not { } v || !_players.TryGetValue(netId, out var p) || Village == null) return true;
        int team = TeamOf(netId);
        if (team == d.Team || AiTeamOfNet(netId) != null) return true;
        if (!ClanManages(netId, d.Op)) return true;
        string village = Teams.NameOf(d.Team);
        if (d.Op == "ai-gift")
        {
            string item = d.Name;
            int n = Math.Clamp(d.Player, 0, DiplomacyRules.MaxTradeCount);
            if (string.IsNullOrEmpty(item) || ItemDatabase.Get(item) == null || n <= 0) return true;
            if (VillageCount(team, item) < n) { DiplomacyRefuse(netId, $"{DiplomacyRules.TextTradeMissing}: {VillageRules.NameOf(item)}", "ai-gift"); return true; }
            Village.Take(team, item, n);
            Village.Add(d.Team, item, n);
            SyncVillage(team, item);
            SyncVillage(d.Team, item);
            double gain = AiRelationRules.GiftGain(item, n);
            v.Dip.Gifts++;
            ChangeAiRelation47(d.Team, team, gain, "gift");
            _aiPublish47 = true;
            Sink?.Send(netId, new NoticeEvent(AiRelationRules.TextGift(village, (int)Math.Round(gain)), false));
            AiVillageChanged?.Invoke(d.Team, "gift", $"{team} {item}x{n} +{gain:0.0}");
            _aiReact47.Add(d.Team);
            return true;
        }
        // ai-trade
        if (!_aiCentres47.TryGetValue(d.Team, out var c) && AiCentre(d.Team) is { } tc) c = AiCentreXZ(tc);
        if (Dist(p.X, p.Z, c.X, c.Z) > AiRelationRules.TradeReach) { DiplomacyRefuse(netId, AiRelationRules.TextTooFar, "ai-trade"); return true; }
        int rel = v.RelationTo(team);
        if (AiRelationRules.TradeProblem(rel, StanceOf(d.Team, team)) is { } why) { DiplomacyRefuse(netId, why, "ai-trade"); return true; }
        var offer = AiOffersFor47(d.Team, team).FirstOrDefault(o => $"{o.Give}>{o.Get}" == d.Name);
        if (offer == null) { DiplomacyRefuse(netId, AiRelationRules.TextNoOffer, "ai-trade"); return true; }
        if (VillageCount(team, offer.Give) < offer.GiveCount) { DiplomacyRefuse(netId, $"{DiplomacyRules.TextTradeMissing}: {VillageRules.NameOf(offer.Give)}", "ai-trade"); return true; }
        if (VillageCount(d.Team, offer.Get) - AiRelationRules.Reserve(offer.Get) < offer.GetCount) { DiplomacyRefuse(netId, AiRelationRules.TextAiStockGone, "ai-trade"); return true; }
        if (FreeOf(team, offer.Get, fresh: true) < offer.GetCount) { DiplomacyRefuse(netId, $"{DiplomacyRules.TextTradeNoRoom} {VillageRules.NameOf(offer.Get)}", "ai-trade"); return true; }
        Village.Take(team, offer.Give, offer.GiveCount);
        Village.Add(d.Team, offer.Give, offer.GiveCount);
        Village.Take(d.Team, offer.Get, offer.GetCount);
        Village.Add(team, offer.Get, offer.GetCount);
        SyncVillage(team, offer.Give, offer.Get);
        SyncVillage(d.Team, offer.Give, offer.Get);
        v.Dip.Trades++;
        ChangeAiRelation47(d.Team, team, AiRelationRules.Trade, "trade");
        AiRefreshOffers47(d.Team, v);
        _aiPublish47 = true;
        Sink?.Send(netId, new NoticeEvent($"Handel mit „{village}“: {offer.GiveCount}× {VillageRules.NameOf(offer.Give)} gegen {offer.GetCount}× {VillageRules.NameOf(offer.Get)}", false));
        AiVillageChanged?.Invoke(d.Team, "trade", $"{team} {offer.Give}x{offer.GiveCount}>{offer.Get}x{offer.GetCount} rel {rel}");
        return true;
    }

    /// <summary>Debug ops: "debug-ai-relation" (Team, Player = value; to the sender's team), "debug-ai-troops" (Team, Player = soldiers at its centre),
    /// "debug-ai-attack" (Team, Player = warning seconds).</summary>
    bool AiRelationDebug47(int netId, DiplomacyCommand d)
    {
        if (d.Op != "debug-ai-relation" && d.Op != "debug-ai-troops" && d.Op != "debug-ai-attack") return false;
        if (!AllowDebugCommands || AiVillageOf(d.Team) is not { } v) return true;
        if (d.Op == "debug-ai-relation")
        {
            SetAiRelation47(d.Team, TeamOf(netId), d.Player);
            _aiReact47.Add(d.Team);
            return true;
        }
        if (d.Op == "debug-ai-attack") // Player = warning seconds: an attack on a clan at war now (no grace, no cooldown)
        {
            if (Teams.Get(d.Team) is { } t) AiPlanAttack47(t, v, AiRelationRules.War(v.Difficulty), Math.Clamp(d.Player, 0, 600));
            if (v.Dip.AttackAt <= 0)
                DiplomacyChanged?.Invoke($"debug-ai-attack {d.Team}: none (alarm {v.Alarm}, squad {v.Dip.Squad.Count}, free soldiers {AiIdleSoldiers47(d.Team).Count}, war with {string.Join(",", AiPartners47(d.Team).Where(o => StanceOf(d.Team, o) == DiplomacyStance.War))})");
            return true;
        }
        if (AiCentre(d.Team) is { } c)
        {
            var (cx, cz) = AiCentreXZ(c);
            DebugAiTroops47(d.Team, Math.Clamp(d.Player, 1, 20), cx, cz + 8);
        }
        return true;
    }

    /// <summary>Tests: <paramref name="n"/> Krieger of the village near (x, z).</summary>
    public void DebugAiTroops47(int team, int n, double x, double z)
    {
        for (int i = 0; i < n; i++)
        {
            var (ox, oz) = UnitRules.FormationOffset(i, n);
            SpawnSoldier(team, MilitaryRules.Warrior, x + ox * 1.3, z + oz * 1.3);
        }
        SyncPopulation(team, force: false);
    }

    /// <summary>Tests: the stances and offers of every village now (what the next decision would do).</summary>
    public void AiRelationsNow47(int team = 0)
    {
        foreach (var t in Teams?.Teams.ToList() ?? new List<PlayerTeam>())
        {
            if (t.Ai == null || (team != 0 && t.Id != team)) continue;
            AiRelationsThink47(t, t.Ai, AiCentre(t.Id), 0);
        }
        TickAiRelations47(0);
    }
}
