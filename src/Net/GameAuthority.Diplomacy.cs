using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.19 player factions and diplomacy in multiplayer (roadmap stage 49, concept 14.6; rules in src/Game/Diplomacy.cs).
//
// - Team of a player: TeamStore by the stable player id (HeroKey); without a faction team 1 (co-op, as before 0.19).
//   Everything that was already per team (stockpile, buildings, workers, research, job board, NPC faction relations)
//   now simply works per faction.
// - DiplomacyCommand: found (new faction with town centre and start stock near the hero), invite, join, leave,
//   alliance (propose / accept), peace, war, accept, decline. Every change goes to everybody as TeamsEvent.
// - Ownership: commands on a building of another team are refused (TextNotYours) before any other rule runs; unit
//   orders were already limited to the own team (GameAuthority.Units.cs).
// - PvP: a hero hit on a worker of another team (HitEnemyCommand) or on a building (HitBuildingCommand) needs war
//   between the teams AND PvpEnabled (server setting, default off); otherwise it is refused with a notice.
// - TradeCommand: offer (to a player of another team, not at war), accept (the receiver; validated and applied in one
//   step: either all goods move or none), decline, cancel. Open offers are part of TeamsData but not saved.
public sealed partial class GameAuthority
{
    /// <summary>Player factions and stances (the session's store on a host; saved as entities/teams.json).</summary>
    public TeamStore Teams { get; set; } = new();

    /// <summary>Server setting: damage between teams at war is allowed (default off: no damage between teams).</summary>
    public bool PvpEnabled
    {
        get => Teams?.Pvp ?? false;
        set { if (Teams != null) Teams.Pvp = value; }
    }

    /// <summary>A diplomacy rule changed something or refused a command (text for the logs and tests).</summary>
    public event Action<string> DiplomacyChanged;

    long _nextTrade = 1;

    /// <summary>Team of a connected player (by the stable player id; no faction = team 1).</summary>
    int TeamOfNet(long netId) => Teams == null || Teams.Teams.Count == 0 ? VillageRules.TeamOfPlayer(netId) : Teams.TeamOfPlayer(HeroKey((int)netId));

    /// <summary>Stance between two teams (same team = alliance).</summary>
    public DiplomacyStance StanceOf(int a, int b) => Teams?.Stance(a, b) ?? (a == b ? DiplomacyStance.Alliance : DiplomacyStance.Neutral);

    void AddDiplomacy(WorldSnapshot snapshot) => snapshot.Teams = Teams?.ToData();

    void PublishTeams(string log)
    {
        Teams.Reindex();
        Sink?.Broadcast(new TeamsEvent(Teams.ToData()));
        Teams.Raise();
        if (log != null) DiplomacyChanged?.Invoke(log);
    }

    void DiplomacyRefuse(int netId, string text, string log)
    {
        Sink?.Send(netId, new NoticeEvent(text, true));
        DiplomacyChanged?.Invoke($"#{netId} refused {log}: {text}");
    }

    // ---------------------------------------------------------------- commands

    bool HandleDiplomacy(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case DiplomacyCommand d:
                Teams ??= new TeamStore();
                DiplomacyAct(netId, p, d);
                return true;
            case TradeCommand t:
                Teams ??= new TeamStore();
                TradeAct(netId, t);
                return true;
            case HitBuildingCommand h:
                HeroHitBuilding(netId, p, h.BuildingId);
                return true;
            case HitEnemyCommand h when Units?.Get(h.UnitId) is { } u && !CombatRules.IsHostile(u) && u.Team != TeamOf(netId):
                HeroHitPlayerUnit(netId, p, u);
                return true;
        }
        long building = OwnedBuildingOf(command);
        if (building == 0 || Buildings?.Get(building) is not { } b) return false;
        int mine = TeamOf(netId), owner = VillageRules.TeamOf(b);
        if (DiplomacyRules.MayUse(mine, owner)) return false;
        DiplomacyRefuse(netId, DiplomacyRules.TextNotYours, $"{command.GetType().Name} on #{b.Id} of team {owner}");
        return true;
    }

    /// <summary>The building a player command acts on (0 = none). Debug commands are left alone.</summary>
    static long OwnedBuildingOf(GameCommand command) => command switch
    {
        RemoveBuildingCommand c => c.Id,
        StorageTransferCommand c => c.BuildingId,
        MachineTransferCommand c => c.BuildingId,
        MachineRecipeCommand c => c.BuildingId,
        StationCraftCommand c => c.BuildingId,
        StationCancelCommand c => c.BuildingId,
        StationTakeCommand c => c.BuildingId,
        VillageDepositCommand c => c.BuildingId,
        TrainUnitCommand c => c.BuildingId,
        HeroBuildCommand c => c.BuildingId,
        ResearchCommand c => c.BuildingId,
        VillageWithdrawCommand c => c.BuildingId,
        TownDrinkCommand c => c.BuildingId,
        SetWorkAreaCommand c => c.BuildingId,
        HeroWorkCommand c => c.BuildingId,
        HerdCommand c => c.BuildingId,
        UpgradeBuildingCommand c => c.BuildingId,
        _ => 0,
    };

    void DiplomacyAct(int netId, Player p, DiplomacyCommand d)
    {
        string key = HeroKey(netId);
        int mine = TeamOf(netId);
        var own = Teams.Get(mine);
        switch (d.Op)
        {
            case "found":
            {
                string name = DiplomacyRules.CleanName(d.Name);
                if (own != null) { DiplomacyRefuse(netId, DiplomacyRules.TextAlreadyMember, "found"); return; }
                if (name.Length == 0) { DiplomacyRefuse(netId, DiplomacyRules.TextNoName, "found"); return; }
                if (name.Equals(DiplomacyRules.DefaultTeamName, StringComparison.OrdinalIgnoreCase)
                    || Teams.Teams.Any(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                { DiplomacyRefuse(netId, DiplomacyRules.TextNameTaken, "found"); return; }
                var team = new PlayerTeam { Id = Teams.NextId(), Name = name, Founder = key, Members = { key } };
                foreach (var t in Teams.Teams) t.Invites.Remove(key);
                Teams.Data.Teams.Add(team);
                Teams.Reindex();
                SetUpTeam(team.Id, p.X, p.Z);
                Sink?.Send(netId, new NoticeEvent($"Fraktion „{name}“ gegründet", false));
                PublishTeams($"#{netId} founded team {team.Id} '{name}'");
                return;
            }
            case "invite":
            {
                if (own == null) { DiplomacyRefuse(netId, DiplomacyRules.TextNotMember, "invite"); return; }
                if (!_players.ContainsKey(d.Player) || d.Player == netId) return;
                string other = HeroKey(d.Player);
                if (own.Members.Contains(other)) return;
                if (!own.Invites.Contains(other)) own.Invites.Add(other);
                Sink?.Send(d.Player, new NoticeEvent($"Einladung in die Fraktion „{own.Name}“", false));
                PublishTeams($"#{netId} invited #{d.Player} to team {own.Id}");
                return;
            }
            case "join":
            {
                var team = Teams.Get(d.Team);
                if (team == null || team.Id == mine) return;
                if (!team.Invites.Contains(key) && team.Members.Count > 0) { DiplomacyRefuse(netId, DiplomacyRules.TextNoInvite, "join"); return; }
                LeaveTeam(key);
                team.Invites.Remove(key);
                team.Members.Add(key);
                if (string.IsNullOrEmpty(team.Founder)) team.Founder = key;
                CancelTradesOf(netId);
                PublishTeams($"#{netId} joined team {team.Id}");
                return;
            }
            case "decline-invite":
            {
                if (Teams.Get(d.Team) is { } team && team.Invites.Remove(key)) PublishTeams($"#{netId} declined the invitation of team {team.Id}");
                return;
            }
            case "leave":
            {
                if (own == null) { DiplomacyRefuse(netId, DiplomacyRules.TextNotMember, "leave"); return; }
                LeaveTeam(key);
                CancelTradesOf(netId);
                PublishTeams($"#{netId} left team {own.Id}");
                return;
            }
        }

        // Stances: between the sender's team and d.Team.
        int other2 = d.Team;
        if (other2 <= 0 || !Teams.AllTeams().Contains(other2)) return;
        if (other2 == mine) { DiplomacyRefuse(netId, DiplomacyRules.TextSameTeam, d.Op); return; }
        var r = Teams.Relation(mine, other2);
        string pair = $"{mine}-{other2}";
        switch (d.Op)
        {
            case "alliance":
                if (r.Stance == DiplomacyStance.Alliance) return;
                if (r.Stance == DiplomacyStance.War) { DiplomacyRefuse(netId, DiplomacyRules.TextWarFirst, "alliance"); return; }
                if (r.Proposal == "alliance" && r.ProposedBy == other2) { SetStance(r, DiplomacyStance.Alliance); PublishTeams($"#{netId} accepted alliance {pair} stance=alliance"); return; }
                r.Proposal = "alliance";
                r.ProposedBy = mine;
                NoticeTeam(other2, $"„{Teams.NameOf(mine)}“ schlägt ein Bündnis vor");
                PublishTeams($"#{netId} proposed alliance {pair}");
                return;
            case "peace":
                if (r.Stance == DiplomacyStance.Alliance) { SetStance(r, DiplomacyStance.Neutral); NoticeTeam(other2, $"„{Teams.NameOf(mine)}“ hat das Bündnis beendet"); PublishTeams($"#{netId} ended alliance {pair} stance=neutral"); return; }
                if (r.Stance != DiplomacyStance.War) return;
                if (r.Proposal == "peace" && r.ProposedBy == other2) { SetStance(r, DiplomacyStance.Neutral); PublishTeams($"#{netId} accepted peace {pair} stance=neutral"); return; }
                r.Proposal = "peace";
                r.ProposedBy = mine;
                NoticeTeam(other2, $"„{Teams.NameOf(mine)}“ bietet Frieden an");
                PublishTeams($"#{netId} offered peace {pair}");
                return;
            case "war":
                if (r.Stance == DiplomacyStance.War) return;
                SetStance(r, DiplomacyStance.War);
                foreach (var t in Teams.Data.Trades.Where(t => (t.FromTeam == mine && t.ToTeam == other2) || (t.FromTeam == other2 && t.ToTeam == mine)).ToList())
                    Teams.Data.Trades.Remove(t);
                NoticeTeam(other2, $"„{Teams.NameOf(mine)}“ hat euch den Krieg erklärt");
                PublishTeams($"#{netId} declared war {pair} stance=war");
                return;
            case "accept":
                if (r.ProposedBy != other2 || r.Proposal == null) { DiplomacyRefuse(netId, DiplomacyRules.TextNoProposal, "accept"); return; }
                SetStance(r, r.Proposal == "alliance" ? DiplomacyStance.Alliance : DiplomacyStance.Neutral);
                NoticeTeam(other2, $"„{Teams.NameOf(mine)}“ hat angenommen: {DiplomacyRules.StanceText(r.Stance)}");
                PublishTeams($"#{netId} accepted {pair} stance={DiplomacyRules.StanceKey(r.Stance)}");
                return;
            case "decline":
                if (r.ProposedBy != other2 || r.Proposal == null) return;
                r.Proposal = null;
                r.ProposedBy = 0;
                PublishTeams($"#{netId} declined the proposal {pair}");
                return;
        }
    }

    static void SetStance(TeamRelation r, DiplomacyStance s)
    {
        r.Stance = s;
        r.Proposal = null;
        r.ProposedBy = 0;
    }

    /// <summary>Removes a player id from every faction (founder passes to the next member).</summary>
    void LeaveTeam(string key)
    {
        foreach (var t in Teams.Teams)
        {
            if (!t.Members.Remove(key)) continue;
            if (t.Founder == key) t.Founder = t.Members.FirstOrDefault() ?? "";
        }
        Teams.Reindex();
    }

    void NoticeTeam(int team, string text)
    {
        foreach (var id in _players.Keys)
            if (TeamOf(id) == team) Sink?.Send(id, new NoticeEvent(text, false));
    }

    /// <summary>A new faction gets what a new village gets: start stock, job priorities and a town centre near the founder.</summary>
    void SetUpTeam(int team, double x, double z)
    {
        if (Village != null)
        {
            SeedStartStock(team);
            EnsureStartWater(team);
            EnsureJobPriorities(team, Village.JobsOf(VillageRules.DefaultTeam) ?? JobRules.DefaultPriorities);
        }
        var tc = EnsureTownCenter(team, x, z);
        DiplomacyChanged?.Invoke(tc != null ? $"team {team} town centre #{tc.Id} at ({tc.X}, {tc.Z})" : $"team {team} has no room for a town centre");
    }

    // ---------------------------------------------------------------- PvP

    void HeroHitPlayerUnit(int netId, Player p, Unit u)
    {
        int mine = TeamOf(netId);
        string problem = DiplomacyRules.DamageProblem(PvpEnabled, StanceOf(mine, u.Team), mine, u.Team);
        if (problem != null) { DiplomacyRefuse(netId, problem, $"hit on unit #{u.Id} of team {u.Team}"); return; }
        if (p.Swimming || p.Vitals.Health <= 0 || HeroIsDown(netId)) return;
        var w = CombatRules.HeroWeapon(p.Inventory);
        if (Distance(p, u.X, u.Z) > PlayerRadius + w.Reach + CombatRules.RadiusOf(u) + ReachSlack) return;
        double now = Changes.Now;
        if (_lastHit.TryGetValue(netId, out double last) && now >= last && now - last < CombatRules.MinHitInterval * w.Seconds / HeroFactor(netId, HeroStats.AttackSpeed)) return;
        _lastHit[netId] = now;
        if (w.Slot >= 0 && WearHeroTool(netId, p, w.Slot)) SyncInventory(netId, p);
        HurtUnit(u, HeroDamage(netId, w.Damage), 0, netId);
        DiplomacyChanged?.Invoke($"#{netId} hit unit #{u.Id} of team {u.Team} (war)");
    }

    void HeroHitBuilding(int netId, Player p, long id)
    {
        var b = Buildings?.Get(id);
        if (b == null) return;
        int mine = TeamOf(netId), owner = VillageRules.TeamOf(b);
        string problem = DiplomacyRules.DamageProblem(PvpEnabled, StanceOf(mine, owner), mine, owner);
        if (problem != null) { DiplomacyRefuse(netId, problem, $"hit on building #{b.Id} of team {owner}"); return; }
        if (p.Swimming || p.Vitals.Health <= 0 || HeroIsDown(netId)) return;
        var w = CombatRules.HeroWeapon(p.Inventory);
        if (b.GetFootprint().DistanceTo(p.X, p.Z) > PlayerRadius + w.Reach + ReachSlack + 0.5) return;
        double now = Changes.Now;
        if (_lastHit.TryGetValue(netId, out double last) && now >= last && now - last < CombatRules.MinHitInterval * w.Seconds / HeroFactor(netId, HeroStats.AttackSpeed)) return;
        _lastHit[netId] = now;
        HurtBuilding(b, HeroDamage(netId, w.Damage), 0);
        DiplomacyChanged?.Invoke($"#{netId} hit building #{b.Id} of team {owner} (war)");
    }

    // ---------------------------------------------------------------- trade

    void TradeAct(int netId, TradeCommand c)
    {
        switch (c.Op)
        {
            case "offer":
            {
                if (!_players.ContainsKey(c.To) || c.To == netId) return;
                int from = TeamOf(netId), to = TeamOf(c.To);
                var give = DiplomacyRules.CleanLines(c.Give);
                var want = DiplomacyRules.CleanLines(c.Want);
                if (give == null || want == null || give.Concat(want).Any(l => !Tradeable(l.Item))) { DiplomacyRefuse(netId, DiplomacyRules.TextTradeEmpty, "trade offer"); return; }
                if (Teams.Data.Trades.Count(t => t.FromNet == netId) >= DiplomacyRules.MaxOpenTrades) { DiplomacyRefuse(netId, DiplomacyRules.TextTooMany, "trade offer"); return; }
                var offer = new TradeOffer { Id = _nextTrade++, FromNet = netId, ToNet = c.To, FromTeam = from, ToTeam = to, Give = give, Want = want };
                // The receiver's goods are checked when it accepts; the sender must hold what it gives now.
                var check = offer.Clone();
                check.Want.Clear();
                string problem = DiplomacyRules.TradeProblem(check, StanceOf(from, to), TradeCount, (_, _) => int.MaxValue);
                if (problem == DiplomacyRules.TextTradeEmpty && want.Count > 0) problem = null; // only asking is fine
                if (problem != null) { DiplomacyRefuse(netId, problem, "trade offer"); return; }
                Teams.Data.Trades.Add(offer);
                Sink?.Send(c.To, new NoticeEvent($"Handelsangebot von „{Teams.NameOf(from)}“: {DiplomacyRules.LinesText(give)} gegen {DiplomacyRules.LinesText(want)}", false));
                PublishTeams($"#{netId} offered trade {offer.Id} to #{c.To}: give {LinesKey(give)} want {LinesKey(want)}");
                return;
            }
            case "accept":
            {
                var o = Teams.Data.Trades.FirstOrDefault(t => t.Id == c.Id);
                if (o == null || o.ToNet != netId) { DiplomacyRefuse(netId, DiplomacyRules.TextTradeGone, "trade accept"); return; }
                if (TeamOf(o.FromNet) != o.FromTeam || TeamOf(o.ToNet) != o.ToTeam || Village == null)
                {
                    Teams.Data.Trades.Remove(o);
                    DiplomacyRefuse(netId, DiplomacyRules.TextTradeGone, "trade accept");
                    PublishTeams(null);
                    return;
                }
                string problem = DiplomacyRules.TradeProblem(o, StanceOf(o.FromTeam, o.ToTeam), TradeCount, (team, item) => FreeOf(team, item, fresh: true));
                if (problem != null) { DiplomacyRefuse(netId, problem, $"trade {o.Id}"); return; }
                var keys = DiplomacyRules.ApplyTrade(Village, o); // all or nothing: checked above, the authority runs on one thread
                Teams.Data.Trades.Remove(o);
                SyncVillage(o.FromTeam, keys);
                SyncVillage(o.ToTeam, keys);
                Sink?.Send(o.FromNet, new NoticeEvent($"{DiplomacyRules.TextTradeDone}: {DiplomacyRules.LinesText(o.Give)} gegen {DiplomacyRules.LinesText(o.Want)}", false));
                Sink?.Send(o.ToNet, new NoticeEvent($"{DiplomacyRules.TextTradeDone}: {DiplomacyRules.LinesText(o.Want)} gegen {DiplomacyRules.LinesText(o.Give)}", false));
                PublishTeams($"#{netId} accepted trade {o.Id}: team {o.FromTeam} gave {LinesKey(o.Give)}, team {o.ToTeam} gave {LinesKey(o.Want)}");
                return;
            }
            case "decline":
            case "cancel":
            {
                var o = Teams.Data.Trades.FirstOrDefault(t => t.Id == c.Id);
                if (o == null || (o.ToNet != netId && o.FromNet != netId)) return;
                Teams.Data.Trades.Remove(o);
                if (o.FromNet != netId) Sink?.Send(o.FromNet, new NoticeEvent("Handelsangebot abgelehnt", true));
                PublishTeams($"#{netId} {(o.FromNet == netId ? "cancelled" : "declined")} trade {o.Id}");
                return;
            }
        }
    }

    int TradeCount(int team, string item) => Village?.Count(team, item) ?? 0;

    static bool Tradeable(string item) => item == VillageRules.Water || (ItemDatabase.Get(item) != null && VillageRules.CanDeposit(item));

    static string LinesKey(IEnumerable<ItemStack> lines) => string.Join(",", lines.Select(l => $"{l.Item}={l.Count}"));

    void CancelTradesOf(int netId)
    {
        Teams.Data.Trades.RemoveAll(t => t.FromNet == netId || t.ToNet == netId);
    }

    /// <summary>A player left: its open trade offers end.</summary>
    void PlayerRemovedDiplomacy(int netId)
    {
        if (Teams == null || !Teams.Data.Trades.Any(t => t.FromNet == netId || t.ToNet == netId)) return;
        CancelTradesOf(netId);
        PublishTeams(null);
    }
}
