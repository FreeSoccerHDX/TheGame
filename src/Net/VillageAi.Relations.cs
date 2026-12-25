using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.47 AI villages, relations (package E; rules, numbers and texts in src/Game/AiRelations47.cs, the village itself in
// VillageAi.cs).
//
// - Relation: ChangeRelation (hits on the village, fighting its enemies near it, trade, gifts, border, war) changes
//   AiVillage.Relations; small changes are sent with the next tick (one TeamsEvent), not per hit.
// - Commands of the players (DiplomacyCommand, through ClanDebug → AiDebug47 → PlayerOp):
//   "ai-trade" (Team = the village, Name = "give>get" of one of its offers; the hero stands at the village),
//   "ai-gift" (Team, Name = item, Player = count; from the clan's stockpile).
//   Alliance, peace and war are the clans' ordinary ops; the village answers them at once (React).
// - Every act of the village is an ordinary command through IVillageAiHost.Order: DiplomacyCommand (accept, decline, alliance,
//   peace, war) and UnitOrderCommand Move for its soldiers (attack, help, home).
// - Per decision (Think, so far villages decide 4× more rarely) RelationsThink: drift, border, stances, attack
//   announcement, help for allies, recall on alarm, offers. Per tick only the announced march and the squad's return are
//   checked (a handful of villages).
// - Fights with an AI village need war but not the server's PvP switch (PvpWith47): the village is no player.
public sealed partial class VillageAi
{
    readonly Dictionary<(int Ai, int Other), double> _relationRest = new();
    readonly Dictionary<(int Ai, int Other), double> _thinkDelta = new();
    readonly HashSet<int> _react = new();
    readonly Dictionary<int, (double X, double Z)> _centres = new();
    bool _publish;
    double _centreClock;
    /// <summary>Some AI village is at war with somebody (soldiers and towers then look for war troops even with PvP off).</summary>
    internal bool AtWar { get; private set; }

    // ---------------------------------------------------------------- interface (UI, tests)

    /// <summary>Relation of the AI village <paramref name="team"/> to <paramref name="other"/> (0 for clans of players).</summary>
    public int Relation(int team, int other) => Of(team)?.RelationTo(other) ?? 0;

    /// <summary>Changes the relation by <paramref name="delta"/> (fractions add up); sent to everybody with the next tick.</summary>
    public void ChangeRelation(int team, int other, double delta, string why)
    {
        if (Of(team) is not { } v || team == other || other <= 0 || delta == 0 || !double.IsFinite(delta)) return;
        v.Relations ??= new Dictionary<int, int>();
        int before = v.RelationTo(other);
        double rest = (_relationRest.TryGetValue((team, other), out double r0) ? r0 : 0) + delta;
        int whole = (int)Math.Truncate(rest);
        _relationRest[(team, other)] = rest - whole;
        if (whole == 0) return;
        int now = AiRelationRules.Clamp(before + whole);
        if (now == before) return;
        v.Relations[other] = now;
        _publish = true;
        int warAt = AiRelationRules.War(v.Difficulty).WarAt;
        if (before > warAt + 20 && now <= warAt + 20) _host.ClanNotice(other, AiRelationRules.TextHostile(Teams.NameOf(team), now));
        Changed?.Invoke(team, "relation", $"{other} {before}->{now} {why}");
    }

    /// <summary>The offers of the village for <paramref name="partner"/> with the partner's price (UI, tests).</summary>
    public List<AiOffer47> OffersFor(int team, int partner) => OffersFor(Teams, team, partner);

    /// <summary>Also for the clients (mirrored TeamStore).</summary>
    public static List<AiOffer47> OffersFor(TeamStore teams, int team, int partner)
    {
        var v = teams?.Get(team)?.Ai;
        if (v?.Dip?.Offers == null) return new List<AiOffer47>();
        int rel = v.RelationTo(partner);
        bool allied = teams.Stance(team, partner) == DiplomacyStance.Alliance;
        return v.Dip.Offers.Select(o => new AiOffer47 { Give = o.Give, GiveCount = o.GiveCount, Get = o.Get, GetCount = AiRelationRules.GetFor(o, rel, allied) }).ToList();
    }

    // ---------------------------------------------------------------- tick (from Tick)

    void TickRelations(double dt)
    {
        _centreClock -= dt;
        if (_centreClock <= 0)
        {
            _centreClock = 5;
            _centres.Clear();
            bool war = false;
            foreach (var t in Teams.Teams)
            {
                if (t.Ai == null) continue;
                if (CentreOf(t.Id) is { } c) _centres[t.Id] = CentreXZ(c);
                foreach (int o in Teams.AllTeams())
                    if (o != t.Id && StanceOf(t.Id, o) == DiplomacyStance.War) war = true;
            }
            AtWar = war;
        }
        if (_react.Count > 0)
        {
            foreach (int team in _react.ToList())
                if (Teams.Get(team) is { Ai: { } v } t) Stances(t, v);
            _react.Clear();
        }
        foreach (var t in Teams.Teams)
        {
            if (t.Ai?.Dip is not { } d) continue;
            if (d.AttackAt > 0 && _host.Now >= d.AttackAt) March(t, t.Ai);
            if (d.Squad.Count > 0 && _host.Now >= d.SquadBack) SquadHome(t.Id, t.Ai, "back");
        }
        if (_publish)
        {
            _publish = false;
            _host.PublishTeams(null);
        }
    }

    /// <summary>One decision of the village about its neighbours (end of AiThink).</summary>
    void RelationsThink(PlayerTeam team, AiVillage v, Building centre, double span)
    {
        v.Dip ??= new AiDiplomacy47();
        _thinkDelta.Clear();
        var war = AiRelationRules.War(v.Difficulty);
        // drift back towards 0 (allies not below 0)
        foreach (int other in (v.Relations ?? new Dictionary<int, int>()).Keys.ToList())
        {
            int r = v.RelationTo(other);
            if (r == 0) continue;
            double step = Math.Min(Math.Abs(r), war.DriftPerMinute * span / 60.0);
            if (r > 0 && StanceOf(team.Id, other) == DiplomacyStance.Alliance) continue;
            ChangeRelation(team.Id, other, r > 0 ? -step : step, "drift");
        }
        if (centre != null)
        {
            var (cx, cz) = CentreXZ(centre);
            _centres[team.Id] = (cx, cz);
            Border(team.Id, cx, cz);
        }
        Stances(team, v);
        if (v.Alarm && v.Dip.Squad.Count > 0) SquadHome(team.Id, v, "alarm");
        if (centre != null) PlanAttack(team, v, war);
        if (centre != null && !v.Alarm) HelpAllies(team, v, war);
        RefreshOffers(team.Id, v);
    }

    /// <summary>Soldiers of strangers inside the border: trespassers, unless they fight hostiles there (then defenders).</summary>
    void Border(int team, double cx, double cz)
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
            if (Of(other) != null) continue;
            if (hostiles) ChangeRelation(team, other, AiRelationRules.DefendPresence, "defenders");
            else if (StanceOf(team, other) != DiplomacyStance.Alliance) ChangeRelation(team, other, AiRelationRules.Border, "border");
        }
    }

    /// <summary>Teams the village deals with: clans with members and the players' team 1 while somebody of it is online.</summary>
    IEnumerable<int> Partners(int team)
    {
        foreach (int o in Teams.AllTeams())
        {
            if (o == team) continue;
            var t = Teams.Get(o);
            if (t != null ? t.Ai == null && t.Members.Count > 0 : TeamOnline(o)) yield return o;
        }
    }

    bool TeamOnline(int team) => _host.OnlineTeams.Contains(team);

    /// <summary>Answers proposals and changes stances by the relation (DiplomacyCommand as the village).</summary>
    void Stances(PlayerTeam team, AiVillage v)
    {
        var war = AiRelationRules.War(v.Difficulty);
        var (x, z) = _centres.TryGetValue(team.Id, out var c) ? c : (0.0, 0.0);
        string name = Teams.NameOf(team.Id);
        foreach (int other in Partners(team.Id).ToList())
        {
            int rel = v.RelationTo(other);
            var stance = StanceOf(team.Id, other);
            var r = Teams.RelationOf(team.Id, other);
            if (r != null && r.Proposal != null && r.ProposedBy == other)
            {
                bool alliance = r.Proposal == "alliance";
                int need = alliance ? AiRelationRules.AcceptAlliance : AiRelationRules.AcceptPeace;
                if (rel >= need) _host.Order(team.Id, x, z, new DiplomacyCommand("accept", other));
                else
                {
                    _host.Order(team.Id, x, z, new DiplomacyCommand("decline", other));
                    _host.ClanNotice(other, AiRelationRules.TextDeclined(name, rel, need));
                }
                Changed?.Invoke(team.Id, alliance ? "alliance" : "peace", $"{other} {(rel >= need ? "accepted" : "declined")} {rel}");
                continue;
            }
            switch (stance)
            {
                case DiplomacyStance.Alliance when rel < AiRelationRules.EndAlliance:
                    _host.Order(team.Id, x, z, new DiplomacyCommand("peace", other)); // ends the alliance
                    Changed?.Invoke(team.Id, "alliance", $"{other} ended {rel}");
                    break;
                case DiplomacyStance.Neutral when rel >= AiRelationRules.ProposeAlliance && r?.Proposal == null && _host.Now >= v.Dip.NextProposal:
                    v.Dip.NextProposal = _host.Now + AiRelationRules.ProposalCooldown;
                    _host.Order(team.Id, x, z, new DiplomacyCommand("alliance", other));
                    Changed?.Invoke(team.Id, "alliance", $"{other} proposed {rel}");
                    break;
                case DiplomacyStance.Neutral when rel <= war.WarAt && _host.Now >= war.GraceSeconds:
                    _host.Order(team.Id, x, z, new DiplomacyCommand("war", other));
                    AtWar = true;
                    Changed?.Invoke(team.Id, "war", $"{other} declared {rel}");
                    break;
                case DiplomacyStance.War when rel >= AiRelationRules.OfferPeace && r?.Proposal == null:
                    _host.Order(team.Id, x, z, new DiplomacyCommand("peace", other));
                    Changed?.Invoke(team.Id, "peace", $"{other} offered {rel}");
                    break;
            }
        }
    }

    // ---------------------------------------------------------------- attacks

    /// <summary>Announces an attack on a clan at war (<paramref name="warning"/> &lt; 0 = the difficulty's; debug: any warning, no grace, no cooldown).</summary>
    void PlanAttack(PlayerTeam team, AiVillage v, AiWarProfile war, double warning = -1)
    {
        var d = v.Dip;
        bool debug = warning >= 0;
        if (d.AttackAt > 0 || d.Squad.Count > 0 || v.Alarm || (!debug && (_host.Now < war.GraceSeconds || _host.Now < d.NextAttack))) return;
        if (!debug) warning = war.WarningSeconds;
        foreach (int other in Partners(team.Id))
        {
            if (StanceOf(team.Id, other) != DiplomacyStance.War || !TeamOnline(other) || CentreOf(other) == null) continue; // offline clans are not attacked
            int party = AiRelationRules.Party(IdleSoldiers(team.Id).Count, _host.Soldiers(other), Towers(other), v.Difficulty);
            if (party < 1) continue;
            d.AttackTarget = other;
            d.AttackSize = party;
            d.AttackAt = _host.Now + warning;
            _host.ClanNotice(other, AiRelationRules.TextAttackWarning(Teams.NameOf(team.Id), party, warning), topic: WarningRules.KindRaid);
            Changed?.Invoke(team.Id, "attack-warn", $"{other} {party} in {warning:0}s");
            _host.AttackAnnounced(); // 0.49: the raid banner
            _publish = true;
            return;
        }
    }

    void March(PlayerTeam team, AiVillage v)
    {
        var d = v.Dip;
        int other = d.AttackTarget;
        int size = d.AttackSize;
        d.AttackAt = 0;
        d.AttackTarget = 0;
        d.AttackSize = 0;
        var war = AiRelationRules.War(v.Difficulty);
        d.NextAttack = _host.Now + war.CooldownSeconds;
        if (StanceOf(team.Id, other) != DiplomacyStance.War || !TeamOnline(other) || CentreOf(other) is not { } goal || v.Alarm)
        {
            Changed?.Invoke(team.Id, "attack", $"{other} called off");
            return;
        }
        // never more than announced
        var units = IdleSoldiers(team.Id).Take(size).ToList();
        if (units.Count == 0) return;
        if (SendSquad(team.Id, v, units, goal, "attack", other) is int sent && sent > 0)
        {
            d.Attacks++;
            _host.ClanNotice(other, AiRelationRules.TextAttack(Teams.NameOf(team.Id), sent), topic: WarningRules.KindRaid);
            Changed?.Invoke(team.Id, "attack", $"{other} {sent}");
        }
    }

    /// <summary>Soldiers of the village at home and free (not in a tower, not in a squad).</summary>
    List<Unit> IdleSoldiers(int team)
    {
        var squad = Of(team)?.Dip?.Squad;
        return Units.All.Where(u => u.Team == team && MilitaryRules.IsSoldier(u) && u.Activity != UnitActivity.Inside && u.Order != UnitOrder.Work
                                    && (squad == null || !squad.Contains(u.Id)) && MilitaryRules.Get(u.Kind) is { Siege: false })
            .OrderBy(u => u.Id).ToList();
    }

    int Towers(int team) => Buildings.All.Count(b => VillageRules.TeamOf(b) == team && b.Construction == null && DefenseRules.IsTower(b.Def));

    int? SendSquad(int team, AiVillage v, List<Unit> units, Building goal, string kind, int target)
    {
        var f = goal.GetFootprint(BuildingDatabase.Get(goal.Def));
        double gx = f.CenterX, gz = f.Z1 + 4;
        var ids = units.Select(u => u.Id).ToList();
        _host.Order(team, gx, gz, new UnitOrderCommand(ids, UnitOrder.Move, gx, gz));
        int sent = units.Count(u => u.Order == UnitOrder.Move);
        if (sent == 0) return 0;
        var d = v.Dip;
        d.Squad = units.Where(u => u.Order == UnitOrder.Move).Select(u => u.Id).ToList();
        d.SquadKind = kind;
        d.SquadSize = d.Squad.Count; // 0.49
        d.SquadTarget = target;
        double way = units.Max(u => Dist(u.X, u.Z, gx, gz)) / AiRelationRules.MarchSpeed;
        d.SquadBack = _host.Now + way + AiRelationRules.StaySeconds;
        _publish = true;
        return sent;
    }

    /// <summary>The squad walks home (time is up, the village has an alarm, or the help is no longer needed).</summary>
    void SquadHome(int team, AiVillage v, string why)
    {
        var d = v.Dip;
        var alive = d.Squad.Select(Units.Get).Where(u => u != null && u.Team == team).ToList();
        if (alive.Count > 0 && CentreOf(team) is { } home)
        {
            var f = home.GetFootprint(BuildingDatabase.Get(home.Def));
            _host.Order(team, f.CenterX, f.Z1 + 4, new UnitOrderCommand(alive.Select(u => u.Id).ToList(), UnitOrder.Move, f.CenterX, f.Z1 + 4));
        }
        Changed?.Invoke(team, "home", $"{d.SquadKind} {d.SquadTarget} {alive.Count} {why}");
        d.Squad.Clear();
        d.SquadKind = "";
        d.SquadTarget = 0;
        d.SquadBack = 0;
        _publish = true;
    }

    // ---------------------------------------------------------------- help for allies

    void HelpAllies(PlayerTeam team, AiVillage v, AiWarProfile war)
    {
        var d = v.Dip;
        if (d.Squad.Count > 0 && d.SquadKind == "help" && CentreOf(d.SquadTarget) is { } helped && !ThreatAt(d.SquadTarget, helped))
        {
            SquadHome(team.Id, v, "safe");
            return;
        }
        if (d.Squad.Count > 0 || d.AttackAt > 0 || _host.Now < d.NextHelp) return;
        foreach (int other in Teams.AllTeams())
        {
            if (other == team.Id || StanceOf(team.Id, other) != DiplomacyStance.Alliance || CentreOf(other) is not { } c || !ThreatAt(other, c)) continue;
            var idle = IdleSoldiers(team.Id);
            int n = Math.Min(idle.Count, (int)Math.Ceiling(idle.Count * war.HelpShare));
            if (n < 1) return;
            if (SendSquad(team.Id, v, idle.Take(n).ToList(), c, "help", other) is int sent && sent > 0)
            {
                d.Helps++;
                d.NextHelp = _host.Now + AiRelationRules.HelpCooldown;
                _host.ClanNotice(other, AiRelationRules.TextHelp(Teams.NameOf(team.Id), sent), false);
                Changed?.Invoke(team.Id, "help", $"{other} {sent}");
            }
            return;
        }
    }

    /// <summary>Enemies of <paramref name="team"/> (hostiles, troops of clans at war with it) near its town centre.</summary>
    bool ThreatAt(int team, Building centre)
    {
        var (cx, cz) = CentreXZ(centre);
        double r2 = AiRelationRules.HelpRadius * AiRelationRules.HelpRadius;
        foreach (var u in Units?.All ?? Enumerable.Empty<Unit>())
        {
            if (u.Team == team || (u.X - cx) * (u.X - cx) + (u.Z - cz) * (u.Z - cz) > r2) continue;
            if (CombatRules.IsHostile(u) || (u.Team > 0 && MilitaryRules.IsSoldier(u) && StanceOf(team, u.Team) == DiplomacyStance.War)) return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- hits (HurtUnit, HeroHitBuilding)

    /// <summary>Hits are of interest (the centres are known after the first tick with an AI village).</summary>
    internal bool Watching => _centres.Count > 0;

    /// <summary>HurtUnit hook: hits of team <paramref name="by"/> on the village's units lower the relation; hits on hostiles near a village raise it.</summary>
    internal void Hurt(Unit u, int by)
    {
        if (u.Team > 0 && u.Team != by && Of(u.Team) != null && Of(by) == null)
        {
            Capped(u.Team, by, AiRelationRules.Hit, AiRelationRules.HitCap, "hit");
            return;
        }
        if (!CombatRules.IsHostile(u) || Of(by) != null) return;
        double r2 = AiVillageRules.AlarmRadius * AiVillageRules.AlarmRadius;
        foreach (var (team, (cx, cz)) in _centres)
            if ((u.X - cx) * (u.X - cx) + (u.Z - cz) * (u.Z - cz) <= r2) Capped(team, by, AiRelationRules.DefendHit, AiRelationRules.DefendCap, "defend");
    }

    /// <summary>A change that adds up to at most <paramref name="cap"/> per decision of the village.</summary>
    void Capped(int team, int other, double delta, double cap, string why)
    {
        double sum = _thinkDelta.TryGetValue((team, other), out double s) ? s : 0;
        double room = cap < 0 ? Math.Max(delta, cap - sum) : Math.Min(delta, cap - sum);
        if (cap < 0 ? room >= 0 : room <= 0) return;
        _thinkDelta[(team, other)] = sum + room;
        ChangeRelation(team, other, room, why);
    }

    /// <summary>HeroHitBuilding hook: a hit on a building of the village ("Plünderung").</summary>
    internal void BuildingHit(int owner, int by)
    {
        if (Of(owner) != null && owner != by && Of(by) == null) Capped(owner, by, AiRelationRules.BuildingHit, AiRelationRules.HitCap, "building");
    }

    // ---------------------------------------------------------------- trade and gifts

    void RefreshOffers(int team, AiVillage v)
    {
        var offers = AiRelationRules.Offers(item => _host.Stock(team, item), item => ItemDatabase.Get(item) != null);
        string before = string.Join(";", v.Dip.Offers.Select(o => o.Key)), after = string.Join(";", offers.Select(o => o.Key));
        if (before == after) return;
        v.Dip.Offers = offers;
        _publish = true;
    }

    /// <summary>DiplomacyCommand "ai-trade" / "ai-gift" of a player, and stance ops towards a village (answered at once). True = handled.</summary>
    internal bool PlayerOp(int netId, DiplomacyCommand d)
    {
        if (d.Op is "alliance" or "peace" or "accept" or "war" && Of(d.Team) != null && !IsActor(netId))
        {
            int mine = _host.TeamOf(netId);
            if (d.Op == "war" && StanceOf(mine, d.Team) != DiplomacyStance.War && _host.MayManage(netId))
                ChangeRelation(d.Team, mine, AiRelationRules.WarDeclared, "war declared");
            _react.Add(d.Team); // the village answers in the next tick
            return false;
        }
        if (d.Op != "ai-trade" && d.Op != "ai-gift") return false;
        if (Of(d.Team) is not { } v || _host.PlayerAt(netId) is not { } at) return true;
        int team = _host.TeamOf(netId);
        if (team == d.Team || IsActor(netId)) return true;
        if (!_host.MayManage(netId, d.Op)) return true;
        string village = Teams.NameOf(d.Team);
        if (d.Op == "ai-gift")
        {
            string item = d.Name;
            int n = Math.Clamp(d.Player, 0, DiplomacyRules.MaxTradeCount);
            if (string.IsNullOrEmpty(item) || ItemDatabase.Get(item) == null || n <= 0) return true;
            if (_host.Stock(team, item) < n) { _host.Refuse(netId, $"{DiplomacyRules.TextTradeMissing}: {VillageRules.NameOf(item)}", "ai-gift"); return true; }
            _host.Exchange(team, d.Team, item, n);
            double gain = AiRelationRules.GiftGain(item, n);
            v.Dip.Gifts++;
            ChangeRelation(d.Team, team, gain, "gift");
            _publish = true;
            _host.Notice(netId, AiRelationRules.TextGift(village, (int)Math.Round(gain)));
            Changed?.Invoke(d.Team, "gift", $"{team} {item}x{n} +{gain:0.0}");
            _react.Add(d.Team);
            return true;
        }
        // ai-trade
        if (!_centres.TryGetValue(d.Team, out var c) && CentreOf(d.Team) is { } tc) c = CentreXZ(tc);
        if (Dist(at.X, at.Z, c.X, c.Z) > AiRelationRules.TradeReach) { _host.Refuse(netId, AiRelationRules.TextTooFar, "ai-trade"); return true; }
        int rel = v.RelationTo(team);
        if (AiRelationRules.TradeProblem(rel, StanceOf(d.Team, team)) is { } why) { _host.Refuse(netId, why, "ai-trade"); return true; }
        var offer = OffersFor(d.Team, team).FirstOrDefault(o => $"{o.Give}>{o.Get}" == d.Name);
        if (offer == null) { _host.Refuse(netId, AiRelationRules.TextNoOffer, "ai-trade"); return true; }
        if (_host.Stock(team, offer.Give) < offer.GiveCount) { _host.Refuse(netId, $"{DiplomacyRules.TextTradeMissing}: {VillageRules.NameOf(offer.Give)}", "ai-trade"); return true; }
        if (_host.Stock(d.Team, offer.Get) - AiRelationRules.Reserve(offer.Get) < offer.GetCount) { _host.Refuse(netId, AiRelationRules.TextAiStockGone, "ai-trade"); return true; }
        if (_host.Free(team, offer.Get) < offer.GetCount) { _host.Refuse(netId, $"{DiplomacyRules.TextTradeNoRoom} {VillageRules.NameOf(offer.Get)}", "ai-trade"); return true; }
        _host.Exchange(team, d.Team, offer.Give, offer.GiveCount, offer.Get, offer.GetCount);
        v.Dip.Trades++;
        ChangeRelation(d.Team, team, AiRelationRules.Trade, "trade");
        RefreshOffers(d.Team, v);
        _publish = true;
        _host.Notice(netId, $"Handel mit „{village}“: {VillageRules.Amount(offer.Give, offer.GiveCount)} gegen {VillageRules.Amount(offer.Get, offer.GetCount)}");
        Changed?.Invoke(d.Team, "trade", $"{team} {offer.Give}x{offer.GiveCount}>{offer.Get}x{offer.GetCount} rel {rel}");
        return true;
    }

    /// <summary>The village answers with its stances in the next tick.</summary>
    internal void React(int team) => _react.Add(team);

    /// <summary>Debug: announces an attack on a clan at war now (no grace, no cooldown); null = done, else why there is none.</summary>
    internal string DebugAttack(int team, double warning)
    {
        if (Teams.Get(team) is not { Ai: { } v } t) return null;
        PlanAttack(t, v, AiRelationRules.War(v.Difficulty), warning);
        return v.Dip.AttackAt > 0 ? null
            : $"none (alarm {v.Alarm}, squad {v.Dip.Squad.Count}, free soldiers {IdleSoldiers(team).Count}, war with {string.Join(",", Partners(team).Where(o => StanceOf(team, o) == DiplomacyStance.War))})";
    }

    /// <summary>Tests: the stances and offers of every village now (what the next decision would do).</summary>
    public void RelationsNow(int team = 0)
    {
        foreach (var t in Teams?.Teams.ToList() ?? new List<PlayerTeam>())
        {
            if (t.Ai == null || (team != 0 && t.Id != team)) continue;
            RelationsThink(t, t.Ai, CentreOf(t.Id), 0);
        }
        TickRelations(0);
    }

    /// <summary>The net id is the actor of an AI village, not a player.</summary>
    bool IsActor(int netId) => AiVillageRules.TeamOfActorNet(netId) is int t && Of(t) != null;

    DiplomacyStance StanceOf(int a, int b) => Teams.Stance(a, b);

    static double Dist(double ax, double az, double bx, double bz)
    {
        double dx = ax - bx, dz = az - bz;
        return Math.Sqrt(dx * dx + dz * dz);
    }
}
