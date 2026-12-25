using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.19 player factions and diplomacy in multiplayer (roadmap stage 49, concept 14.6; rules in src/Game/Diplomacy.cs).
//
// - Team of a player: TeamStore by the stable player id (HeroKey); without a faction team 1 (co-op, as before 0.19).
//   Everything that was already per team (stockpile, buildings, workers, research, job board, NPC faction relations)
//   now simply works per faction.
// - DiplomacyCommand: found (new faction with town centre and start stock near the hero; 0.43: start stock only for a
//   player's first clan, waiting time between foundings, resting abandoned clans: GameAuthority.Clans43.cs), invite, join, leave,
//   alliance (propose / accept), peace, war, accept, decline. Every change goes to everybody as TeamsEvent.
// - Ownership: commands on a building of another team are refused (TextNotYours) before any other rule runs; unit
//   orders were already limited to the own team (GameAuthority.Units.cs).
// - PvP: a hero hit on a worker of another team (HitEnemyCommand) or on a building (HitBuildingCommand) needs war
//   between the teams AND PvpEnabled (server setting, default off); otherwise it is refused with a notice.
// - TradeCommand: offer (to a player of another team, not at war), accept (the receiver; validated and applied in one
//   step: either all goods move or none), decline, cancel. Open offers are part of TeamsData but not saved.
//   0.31: goods come only from what the trading heroes have with them (inventory + loads of their team's workers
//   within 10 m, TradeGoods) and go into the hero inventories; checked on offer and again on accept.
// - 0.30 clans (co-control): every permission goes through TeamRules.CanControl (src/Game/Diplomacy.cs) — team
//   membership only, never the founder or the building's Owner. Members are equal; the optional clan setting
//   "Mitglieder dürfen alles" (off) reserves ClanRight.Manage for the leader. Invite (also from the player list), accept
//   or decline, join request that any member accepts, leave, kick, hand over the leadership. Joining moves the hero to
//   the clan's town centre (unless "hier bleiben"); when the joiner was the last member of an own clan, that clan
//   merges into the new one (buildings, workers and the whole stockpile move over; its research is dropped).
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

    /// <summary>Team of a connected player (by the stable player id; no faction = team 1; 0.47: the actor of an AI village, GameAuthority.VillageAiHost50.cs).</summary>
    int TeamOfNet(long netId) => AiTeamOfNet(netId) is int ai ? ai : Teams == null || Teams.Teams.Count == 0 ? VillageRules.TeamOfPlayer(netId) : Teams.TeamOfPlayer(HeroKey((int)netId));

    /// <summary>Stance between two teams (same team = alliance).</summary>
    public DiplomacyStance StanceOf(int a, int b) => Teams?.Stance(a, b) ?? (a == b ? DiplomacyStance.Alliance : DiplomacyStance.Neutral);

    void AddDiplomacy(WorldSnapshot snapshot)
    {
        if (Teams != null) RefreshNetTeams();
        snapshot.Teams = Teams?.ToData();
    }

    /// <summary>0.30: connected clan members by net id (the clients cannot always map net ids to player ids).</summary>
    void RefreshNetTeams()
    {
        var map = Teams.Data.NetTeams ??= new Dictionary<int, int>();
        map.Clear();
        if (Teams.Teams.Count == 0) return;
        foreach (var id in _players.Keys)
        {
            int t = TeamOf(id);
            if (t != VillageRules.DefaultTeam) map[id] = t;
        }
    }

    /// <summary>0.30: a player got its stable id (joined): its clan tag shows for everybody.</summary>
    void PlayerIdSetDiplomacy(int netId)
    {
        if (Teams != null && _players.ContainsKey(netId) && MeetHome(netId) && Teams.Teams.Count == 0) PublishTeams(null); // 0.49 (GameAuthority.HomeClan49.cs)
        if (Teams == null || Teams.Teams.Count == 0 || !_players.ContainsKey(netId)) return;
        if (Teams.Get(TeamOf(netId)) is { } t) t.Names[HeroKey(netId)] = NameOfNet(netId);
        if (Teams.Home != null || TeamOf(netId) != VillageRules.DefaultTeam || Teams.Data.NetTeams?.ContainsKey(netId) == true) PublishTeams(null);
    }

    void PublishTeams(string log)
    {
        Teams.Reindex();
        RefreshNetTeams();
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
                if (!ClanManages(netId, "trade")) return true;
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
        if (building != 0 && Buildings?.Get(building) is { } b)
        {
            int mine = TeamOf(netId), owner = VillageRules.TeamOf(b);
            if (!TeamRules.CanControl(mine, owner))
            {
                DiplomacyRefuse(netId, DiplomacyRules.TextNotYours, $"{command.GetType().Name} on #{b.Id} of team {owner}");
                return true;
            }
        }
        // 0.30 ranks: managing the clan needs ClanRight.Manage (every member while "Mitglieder dürfen alles" is on).
        if (RightOf(command) == ClanRight.Manage && !(command is RemoveBuildingCommand && OwnFreshSite(netId, Buildings?.Get(building))) // 0.49: the own site just placed
            && !ClanManages(netId, command.GetType().Name)) return true;
        return false;
    }

    /// <summary>
    /// 0.30: may the player <paramref name="netId"/> do <paramref name="right"/> on something of team
    /// <paramref name="ownerTeam"/>? Team membership only (TeamRules.CanControl); for troops, buildings, stock.
    /// </summary>
    public bool CanControl(int netId, int ownerTeam, ClanRight right = ClanRight.Use) =>
        TeamRules.CanControl(Teams, HeroKey(netId), TeamOf(netId), ownerTeam, right);

    /// <summary>The player may manage its own clan; otherwise refused with the German reason (true = allowed).</summary>
    bool ClanManages(int netId, string what)
    {
        if (CanControl(netId, TeamOf(netId), ClanRight.Manage)) return true;
        DiplomacyRefuse(netId, ManageRefusal(netId), what);
        return false;
    }

    /// <summary>The right a player command needs: managing the clan, or just playing with its things.</summary>
    static ClanRight RightOf(GameCommand command) => command switch
    {
        RemoveBuildingCommand or UpgradeBuildingCommand or CollectiveUpgradeCommand or VillageWithdrawCommand or ResearchCommand or CancelResearchCommand
            or JobPriorityCommand or SetWorkerRulesCommand or NightRestCommand or TradeCommand or FactionCommand or BuildingSettingsCommand => ClanRight.Manage, // 0.36: building settings
        RuinCommand { Rebuild: false } or EventChoiceCommand or BoatCommand { Op: "scrap" } or ShipTradeCommand { Op: "start" } => ClanRight.Manage, // 0.49: gone for good, or decided for all
        _ => ClanRight.Use,
    };

    /// <summary>The building a player command acts on (0 = none). Debug commands are left alone.</summary>
    static long OwnedBuildingOf(GameCommand command) => command switch
    {
        RemoveBuildingCommand c => c.Id,
        StorageTransferCommand c => c.BuildingId,
        StorageBulkCommand c => c.BuildingId, // 0.49
        MachineTransferCommand c => c.BuildingId,
        MachineRecipeCommand c => c.BuildingId,
        StationCraftCommand c => c.BuildingId,
        StationCancelCommand c => c.BuildingId,
        StationTakeCommand c => c.BuildingId,
        VillageDepositCommand c => c.BuildingId,
        TrainUnitCommand c => c.BuildingId,
        HeroBuildCommand c => c.BuildingId,
        BuildingSettingsCommand c => c.BuildingId, // 0.36
        ResearchCommand c => c.BuildingId,
        VillageWithdrawCommand c => c.BuildingId,
        TownDrinkCommand c => c.BuildingId,
        SetWorkAreaCommand c => c.BuildingId,
        SetWorkRadiusCommand c => c.BuildingId, // 0.38
        HeroWorkCommand c => c.BuildingId,
        HerdCommand c => c.BuildingId,
        UpgradeBuildingCommand c => c.BuildingId,
        _ => 0,
    };

    void DiplomacyAct(int netId, Player p, DiplomacyCommand d)
    {
        string key = HeroKey(netId);
        int mine = TeamOf(netId);
        var own = Teams.ClanOf(mine); // 0.49: in team 1 the home clan, for its members
        if (own != null && !own.Members.Contains(key)) own = null;
        bool home = own != null && own == Teams.Home, leads = home && TeamRules.IsLeader(own, key);
        if (ClanDebug(netId, d)) return; // 0.43
        switch (d.Op)
        {
            case "found":
            {
                string name = DiplomacyRules.CleanName(d.Name);
                if (leads) { DiplomacyRefuse(netId, HomeClanRules.TextHostLeads, "found"); return; } // 0.49
                if (own != null && !home) { DiplomacyRefuse(netId, DiplomacyRules.TextAlreadyMember, "found"); return; }
                foreach (var t in Teams.AllClans()) t.Requests.Remove(key);
                if (name.Length == 0) { DiplomacyRefuse(netId, DiplomacyRules.TextNoName, "found"); return; }
                if (name.Equals(DiplomacyRules.DefaultTeamName, StringComparison.OrdinalIgnoreCase)
                    || Teams.Teams.Any(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                { DiplomacyRefuse(netId, DiplomacyRules.TextNameTaken, "found"); return; }
                if (ClanFoundProblem(netId) is { } wait) { DiplomacyRefuse(netId, wait, "found"); return; } // 0.43
                bool firstClan = ClanFounded(netId); // 0.43: only the first clan gets the start stock
                int id = Teams.NextId();
                if (home) LeaveTeam(key); // 0.49: a member of the shared village goes his own way
                var team = new PlayerTeam { Id = id, Name = name, Founder = key, Members = { key }, Color = TeamLook.FreeColor(Teams, id) }; // 0.42: a colour of its own
                team.Names[key] = NameOfNet(netId);
                foreach (var t in Teams.AllClans()) t.Invites.Remove(key);
                Teams.Data.Teams.Add(team);
                Teams.Reindex();
                SetUpTeam(team.Id, p.X, p.Z, firstClan);
                // 0.42: say where the clan's town centre stands; the old one stays with everybody without a clan.
                var tc = Buildings?.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team.Id);
                string where = tc == null ? "" : $" – dein Clanhaus steht {ClanHouseDirection(p.X, p.Z, tc)}; das alte Dorfzentrum gehört weiter der {DiplomacyRules.DefaultTeamName}";
                Sink?.Send(netId, new NoticeEvent($"Clan „{name}“ gegründet – du bist Anführer{where}", false));
                if (!firstClan) Sink?.Send(netId, new NoticeEvent(ClanRules.TextNoStartStock, false));
                PublishTeams($"#{netId} founded team {team.Id} '{name}' colour {team.Color} start stock={firstClan}");
                return;
            }
            case "color": // 0.42: Name = palette index; no two clans share a colour
            {
                if (own == null) { DiplomacyRefuse(netId, DiplomacyRules.TextNotMember, "color"); return; }
                if (!ClanManages(netId, "color")) return;
                if (!int.TryParse(d.Name, out int c) || !TeamLook.Valid(c)) return;
                int holder = Teams.AllTeams().FirstOrDefault(t => t != own.Id && TeamLook.PaletteIndex(t, Teams) == c);
                if (holder != 0) { DiplomacyRefuse(netId, $"Diese Farbe trägt schon „{Teams.NameOf(holder)}“", "color"); return; }
                own.Color = c;
                NoticeTeam(own.Id, $"Clanfarbe: {TeamLook.ColorNames[c]}");
                PublishTeams($"#{netId} set the colour of team {own.Id} to {c}");
                return;
            }
            case "invite":
            {
                if (own == null) { DiplomacyRefuse(netId, DiplomacyRules.TextNotMember, "invite"); return; }
                if (!ClanManages(netId, "invite")) return;
                string other = d.Target ?? (_players.ContainsKey(d.Player) && d.Player != netId ? HeroKey(d.Player) : null);
                if (string.IsNullOrEmpty(other) || other == key || own.Members.Contains(other)) return;
                if (home && Teams.TeamOfPlayer(other) == mine) { TakeIn(netId, other); return; } // 0.49: a guest of this village
                if (own.Requests.Contains(other) && NetOfKey(other) is int asked && _players.TryGetValue(asked, out var ap))
                {
                    JoinClan(asked, ap, own, travel: true, $"#{netId} accepted the request of #{asked} (invite)");
                    return;
                }
                if (!own.Invites.Contains(other)) own.Invites.Add(other);
                if (NetOfKey(other) is int to) Sink?.Send(to, new NoticeEvent($"Einladung in den Clan „{own.Name}“ – annehmen oder ablehnen (Taste {{key:toggle_diplomacy}})", false));
                PublishTeams($"#{netId} invited {(NetOfKey(other) is int n ? $"#{n}" : other)} to team {own.Id}");
                return;
            }
            case "join":
            {
                var team = Teams.ClanOf(d.Team);
                if (team == null || team.Members.Contains(key)) return;
                if (leads) { DiplomacyRefuse(netId, HomeClanRules.TextHostLeads, "join"); return; } // 0.49
                if (ClanJoinProblem(netId, team) is { } problem) { DiplomacyRefuse(netId, problem, "join"); return; } // 0.43: resting clans
                JoinClan(netId, p, team, d.Travel, $"#{netId} joined team {team.Id}");
                return;
            }
            case "count": // 0.49 (GameAuthority.HomeClan49.cs)
                Sink?.Send(netId, CountClan(mine));
                return;
            case "decline-invite":
            {
                if (Teams.ClanOf(d.Team) is { } team && team.Invites.Remove(key))
                {
                    NoticeTeam(team.Id, $"{NameOfNet(netId)} hat die Einladung abgelehnt");
                    PublishTeams($"#{netId} declined the invitation of team {team.Id}");
                }
                return;
            }
            case "request":
            {
                var team = Teams.ClanOf(d.Team);
                if (team == null || team.Members.Contains(key) || team.Requests.Contains(key)) return;
                if (leads) { DiplomacyRefuse(netId, HomeClanRules.TextHostLeads, "request"); return; } // 0.49
                if (ClanJoinProblem(netId, team) == null) { JoinClan(netId, p, team, d.Travel, $"#{netId} joined team {team.Id}"); return; }
                if (team.Members.Count == 0 && team != Teams.Home) { DiplomacyRefuse(netId, ClanJoinProblem(netId, team), "request"); return; } // 0.43: nobody to ask
                team.Requests.Add(key);
                Sink?.Send(netId, new NoticeEvent($"Beitrittsanfrage an „{team.Name}“ gesendet", false));
                NoticeTeam(team.Id, $"{NameOfNet(netId)} möchte deinem Clan beitreten (Taste {{key:toggle_diplomacy}})");
                PublishTeams($"#{netId} asked to join team {team.Id}");
                return;
            }
            case "accept-request":
            case "decline-request":
            {
                if (own == null) { DiplomacyRefuse(netId, DiplomacyRules.TextNotMember, d.Op); return; }
                if (!ClanManages(netId, d.Op)) return;
                string who = d.Target;
                if (string.IsNullOrEmpty(who) || !own.Requests.Contains(who)) { DiplomacyRefuse(netId, TeamRules.TextNoRequest, d.Op); return; }
                if (d.Op == "decline-request")
                {
                    own.Requests.Remove(who);
                    if (NetOfKey(who) is int to) Sink?.Send(to, new NoticeEvent($"„{own.Name}“ hat deine Beitrittsanfrage abgelehnt", true));
                    PublishTeams($"#{netId} declined the request of {who} to team {own.Id}");
                    return;
                }
                if (home && Teams.TeamOfPlayer(who) == mine) { TakeIn(netId, who); return; } // 0.49
                if (NetOfKey(who) is int asker && _players.TryGetValue(asker, out var ap))
                    JoinClan(asker, ap, own, travel: true, $"#{netId} accepted the request of #{asker} to team {own.Id}");
                else
                {
                    // Offline: the request turns into an invitation (accepted with one click on the next visit).
                    own.Requests.Remove(who);
                    if (!own.Invites.Contains(who)) own.Invites.Add(who);
                    PublishTeams($"#{netId} accepted the request of {who} (offline: invited) to team {own.Id}");
                }
                return;
            }
            case "leave":
            {
                if (own == null) { DiplomacyRefuse(netId, DiplomacyRules.TextNotMember, "leave"); return; }
                if (leads) { DiplomacyRefuse(netId, HomeClanRules.TextHostLeads, "leave"); return; } // 0.49
                LeaveTeam(key);
                if (home) // 0.49: he stays in the village as a guest
                {
                    NoticeTeam(own.Id, $"{NameOfNet(netId)} ist jetzt Gast im Dorf");
                    PublishTeams($"#{netId} left the home clan");
                    return;
                }
                ClanMemberLeft(own, netId); // 0.43: may return; the last one leaves the clan resting
                CancelTradesOf(netId);
                if (own.Members.Count == 0) Sink?.Send(netId, new NoticeEvent($"„{own.Name}“ ruht jetzt – nur frühere Mitglieder können zurück", false));
                NoticeTeam(own.Id, $"{NameOfNet(netId)} hat den Clan verlassen{(own.Members.Count > 0 && Teams.Get(own.Id)?.Founder is { Length: > 0 } l ? $" – Anführer ist jetzt {NameOfKey(l)}" : "")}");
                PublishTeams($"#{netId} left team {own.Id} leader={own.Founder}");
                return;
            }
            case "kick":
            {
                if (own == null) { DiplomacyRefuse(netId, DiplomacyRules.TextNotMember, "kick"); return; }
                if (!ClanManages(netId, "kick")) return;
                string who = d.Target;
                if (string.IsNullOrEmpty(who) || !own.Members.Contains(who) || who == key) { DiplomacyRefuse(netId, TeamRules.TextNotInClan, "kick"); return; }
                if (TeamRules.IsLeader(own, who)) { DiplomacyRefuse(netId, TeamRules.TextKickLeader, "kick"); return; }
                LeaveTeam(who);
                ClanRules.MemberKicked(own, who); // 0.43: no way back alone
                if (NetOfKey(who) is int gone)
                {
                    CancelTradesOf(gone);
                    Sink?.Send(gone, new NoticeEvent(home ? "Du bist in diesem Dorf jetzt Gast" : $"Du wurdest aus dem Clan „{own.Name}“ entfernt", true));
                }
                NoticeTeam(own.Id, home ? $"{NameOfKey(who)} ist jetzt Gast im Dorf" : $"{NameOfKey(who)} wurde aus dem Clan entfernt");
                PublishTeams($"#{netId} kicked {(NetOfKey(who) is int k ? $"#{k}" : who)} from team {own.Id}");
                return;
            }
            case "leader":
            {
                if (own == null) { DiplomacyRefuse(netId, DiplomacyRules.TextNotMember, "leader"); return; }
                if (!TeamRules.IsLeader(own, key)) { DiplomacyRefuse(netId, TeamRules.TextOnlyLeader, "leader"); return; }
                if (home) { DiplomacyRefuse(netId, HomeClanRules.TextHostStays, "leader"); return; } // 0.49
                if (!TeamRules.HandOver(own, d.Target)) { DiplomacyRefuse(netId, TeamRules.TextNotInClan, "leader"); return; }
                NoticeTeam(own.Id, $"{NameOfKey(d.Target)} ist jetzt Anführer von „{own.Name}“");
                PublishTeams($"#{netId} handed the leadership of team {own.Id} to {(NetOfKey(d.Target) is int l2 ? $"#{l2}" : d.Target)}");
                return;
            }
            case "setting":
            {
                if (own == null) { DiplomacyRefuse(netId, DiplomacyRules.TextNotMember, "setting"); return; }
                if (!TeamRules.IsLeader(own, key)) { DiplomacyRefuse(netId, TeamRules.TextOnlyLeader, "setting"); return; }
                if (home && d.Name is "new-members" or "new-guests") { SetNewPlayers(d.Name == "new-members"); return; } // 0.49
                bool on = d.Name != "all-off";
                if (own.MembersMayAll == on) return;
                own.MembersMayAll = on;
                NoticeTeam(own.Id, on ? "Clan-Einstellung: Mitglieder dürfen alles" : "Clan-Einstellung: nur der Anführer verwaltet den Clan");
                PublishTeams($"#{netId} set team {own.Id} members-may-all={(on ? "on" : "off")}");
                return;
            }
            case "travel":
            {
                if (!TravelToClan(netId, p, mine)) DiplomacyRefuse(netId, TeamRules.TextNoCentre, "travel");
                else DiplomacyChanged?.Invoke($"#{netId} travelled to the town centre of team {mine}");
                return;
            }
        }

        // 0.30 ranks: stances belong to managing the clan.
        if (d.Op is "alliance" or "peace" or "war" or "accept" or "decline" && !ClanManages(netId, d.Op)) return;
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
                NoticeTeam(other2, $"„{Teams.NameOf(mine)}“ hat deinem Clan den Krieg erklärt");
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

    /// <summary>Removes a player id from every faction (the leadership passes to the next member).</summary>
    void LeaveTeam(string key)
    {
        foreach (var t in Teams.AllClans()) TeamRules.RemoveMember(t, key);
        Teams.Reindex();
    }

    /// <summary>Net id of a connected player by its stable id (null = not connected).</summary>
    int? NetOfKey(string key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        foreach (var id in _players.Keys)
            if (HeroKey(id) == key) return id;
        return null;
    }

    string NameOfKey(string key) => NetOfKey(key) is int n ? NameOfNet(n) : "Ein Mitglied";

    /// <summary>
    /// 0.30: the player joins <paramref name="team"/> (invitation accepted, request accepted, empty clan). Its own clan,
    /// when it was the last member there, merges into the new one; the hero travels to the clan's town centre on request.
    /// </summary>
    void JoinClan(int netId, Player p, PlayerTeam team, bool travel, string log)
    {
        string key = HeroKey(netId);
        int old = TeamOf(netId);
        var oldTeam = Teams.Get(old);
        LeaveTeam(key);
        if (oldTeam != null && oldTeam.Members.Count > 0) ClanMemberLeft(oldTeam, netId); // 0.43 (an emptied clan merges below)
        foreach (var t in Teams.AllClans())
        {
            t.Invites.Remove(key);
            t.Requests.Remove(key);
        }
        ClanRules.MemberJoined(team, key); // 0.43: active again
        team.Members.Add(key);
        team.Names[key] = NameOfNet(netId);
        if (string.IsNullOrEmpty(team.Founder)) team.Founder = key;
        CancelTradesOf(netId);
        Teams.Reindex();
        string merged = "";
        if (oldTeam != null && oldTeam.Members.Count == 0 && old != team.Id) merged = " " + MergeTeam(old, team.Id);
        if (travel && old != team.Id && TravelToClan(netId, p, team.Id)) merged += " travelled";
        Sink?.Send(netId, new NoticeEvent($"Du bist jetzt im Clan „{team.Name}“ – alles im Clan steuerst du wie der Anführer", false));
        foreach (var id in _players.Keys)
            if (id != netId && TeamOf(id) == team.Id) Sink?.Send(id, new NoticeEvent($"{NameOfNet(netId)} ist dem Clan beigetreten", false));
        PublishTeams(log + merged);
    }

    /// <summary>
    /// 0.30: an abandoned clan (its last member joined another) hands everything over: buildings, workers and the whole
    /// stockpile go to <paramref name="to"/>; its research is dropped (the clan keeps its own), relations and offers end.
    /// </summary>
    string MergeTeam(int from, int to)
    {
        int buildings = 0, workers = 0;
        if (Buildings != null)
            foreach (var b in Buildings.All.Where(b => VillageRules.TeamOf(b) == from).ToList())
            {
                b.Team = to;
                BroadcastBuilding(b, 0);
                buildings++;
            }
        if (Units != null)
            foreach (var u in Units.All.Where(u => u.Team == from && !CombatRules.IsHostile(u)).ToList())
            {
                { u.Team = to; Mark(u); }
                SetIdle(u); // the new clan's job board picks it up
                workers++;
            }
        MergeClearMarks(from, to); // 0.39
        MergeShips(from, to); // 0.40
        var keys = new List<string>();
        int goods = 0;
        if (Village?.Of(from) is { } stock)
            foreach (var (item, count) in stock.ToList())
            {
                if (count <= 0) continue;
                Village.Take(from, item, count);
                Village.Add(to, item, count);
                keys.Add(item);
                goods += count;
            }
        if (keys.Count > 0)
        {
            SyncVillage(from, keys.ToArray());
            SyncVillage(to, keys.ToArray());
        }
        SyncPopulation(from, true);
        SyncPopulation(to, true);
        CaveStates?.Finds.Merge(from, to); // 0.49
        OreExplored.Merge(from, to); // 0.45: its finds too; a later clan may get this id
        Teams.Data.Teams.RemoveAll(t => t.Id == from);
        Teams.Data.Relations.RemoveAll(r => r.A == from || r.B == from);
        Teams.Data.Trades.RemoveAll(t => t.FromTeam == from || t.ToTeam == from);
        Teams.Reindex();
        return $"merged team {from} into {to}: buildings={buildings} workers={workers} goods={goods}";
    }

    /// <summary>0.30: the hero jumps next to the clan's town centre (the one nearest to the hero); false = none.</summary>
    bool TravelToClan(int netId, Player p, int team)
    {
        if (HeroIsDown(netId)) return false;
        var tc = NearestTownCentre(team, p.X, p.Z);
        if (tc == null) return false;
        var f = tc.GetFootprint();
        var (x, z) = FreeSpot(f.CenterX, f.Z1 + 5.0);
        p.X = x;
        p.Z = z;
        p.Swimming = false;
        foreach (var cs in _combat.Values)
            if (cs.TargetNet == netId) cs.TargetNet = 0;
        Sink?.Send(netId, new FactionTravelEvent(x, z));
        PlayerRespawned?.Invoke(netId, x, z); // NetServer: the jump is no implausible move; 0.20 interest follows
        return true;
    }

    /// <summary>0.42: "38 m nordöstlich von dir" for the founding notice.</summary>
    static string ClanHouseDirection(double x, double z, Building tc)
    {
        var f = tc.GetFootprint();
        double dx = f.CenterX - x, dz = f.CenterZ - z;
        double dist = Math.Sqrt(dx * dx + dz * dz);
        string[] dirs = { "nördlich", "nordöstlich", "östlich", "südöstlich", "südlich", "südwestlich", "westlich", "nordwestlich" };
        int i = (int)Math.Round((Math.Atan2(dx, -dz) / (Math.PI * 2) + 1) * 8) % 8; // -Z = north
        return $"{dist:0} m {dirs[i]} von dir";
    }

    void NoticeTeam(int team, string text)
    {
        foreach (var id in _players.Keys)
            if (TeamOf(id) == team) Sink?.Send(id, new NoticeEvent(text, false));
    }

    /// <summary>A new faction gets what a new village gets: start stock (0.43: only a player's first clan), job priorities
    /// and a town centre near the founder.</summary>
    void SetUpTeam(int team, double x, double z, bool startStock)
    {
        if (Village != null)
        {
            if (startStock) SeedPlayerStock(team);
            EnsureJobPriorities(team, Village.JobsOf(VillageRules.DefaultTeam) ?? JobRules.DefaultPriorities);
        }
        var tc = EnsureTownCenter(team, x, z);
        DiplomacyChanged?.Invoke(tc != null ? $"team {team} town centre #{tc.Id} at ({tc.X}, {tc.Z})" : $"team {team} has no room for a town centre");
    }

    // ---------------------------------------------------------------- PvP

    void HeroHitPlayerUnit(int netId, Player p, Unit u)
    {
        int mine = TeamOf(netId);
        string problem = DiplomacyRules.DamageProblem(PvpWith47(mine, u.Team), StanceOf(mine, u.Team), mine, u.Team); // 0.47: AI villages need no PvP
        if (problem != null) { DiplomacyRefuse(netId, problem, $"hit on unit #{u.Id} of team {u.Team}"); return; }
        if (p.Swimming || p.Vitals.Health <= 0 || HeroIsDown(netId)) return;
        var w = CombatRules.HeroWeapon(p.Inventory);
        if (Distance(p, u.X, u.Z) > PlayerRadius + w.Reach + CombatRules.RadiusOf(u) + ReachSlack) return;
        double now = Changes.Now;
        if (_lastHit.TryGetValue(netId, out double last) && now >= last && now - last < CombatRules.MinHitInterval * w.Seconds / HeroFactor(netId, HeroStats.AttackSpeed)) return;
        bool ranged = HeroRanged(w);
        if (!ranged && TooHigh(netId, u)) return; // 0.46
        if (ranged && !FlightRules.Flies(u) && ShotBlocked(p.X, p.Z, u.X, u.Z, p.Up, u.Up)) { CountBlocked(netId); return; } // 0.36
        _lastHit[netId] = now;
        var (ax, az, flight) = ranged ? AimAtUnit(p.X, p.Z, u) : (u.X, u.Z, 0.0);
        if (!UseArrow(netId, p, w, ax, az, u.Id)) return; // 0.34
        if (w.Slot >= 0 && WearHeroGear(netId, p, w.Slot)) SyncInventory(netId, p);
        float dmg = HeroDamage(netId, w.Damage);
        if (ranged) LaunchAtUnit(u, ax, az, flight, hit => HurtUnit(hit, dmg, 0, netId)); // 0.36: hurts when the arrow arrives
        else HurtUnit(u, dmg, 0, netId);
        DiplomacyChanged?.Invoke($"#{netId} hit unit #{u.Id} of team {u.Team} (war)");
    }

    void HeroHitBuilding(int netId, Player p, long id)
    {
        var b = Buildings?.Get(id);
        if (b == null) return;
        int mine = TeamOf(netId), owner = VillageRules.TeamOf(b);
        string problem = DiplomacyRules.DamageProblem(PvpWith47(mine, owner), StanceOf(mine, owner), mine, owner); // 0.47
        if (problem != null) { DiplomacyRefuse(netId, problem, $"hit on building #{b.Id} of team {owner}"); return; }
        if (p.Swimming || p.Vitals.Health <= 0 || HeroIsDown(netId)) return;
        var w = CombatRules.HeroWeapon(p.Inventory);
        if (b.GetFootprint().DistanceTo(p.X, p.Z) > PlayerRadius + w.Reach + ReachSlack + 0.5) return;
        double now = Changes.Now;
        if (_lastHit.TryGetValue(netId, out double last) && now >= last && now - last < CombatRules.MinHitInterval * w.Seconds / HeroFactor(netId, HeroStats.AttackSpeed)) return;
        _lastHit[netId] = now;
        if (!UseArrow(netId, p, w, b.GetFootprint().CenterX, b.GetFootprint().CenterZ, 0)) return; // 0.34
        float dmg = HeroDamage(netId, w.Damage);
        if (HeroRanged(w)) LaunchAtBuilding(b, ProjectileRules.FlightSeconds(Dist(p.X, p.Z, b.GetFootprint().CenterX, b.GetFootprint().CenterZ)), hit => HurtBuilding(hit, dmg, 0)); // 0.36
        else HurtBuilding(b, dmg, 0);
        VillageAi.BuildingHit(owner, mine); // 0.47: "Plünderung" lowers the relation of an AI village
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
                // 0.31: "hold" = the hero's inventory plus the loads of the team's workers near the hero (TradeGoods), not the stockpile.
                var check = offer.Clone();
                check.Want.Clear();
                string problem = DiplomacyRules.TradeProblem(check, StanceOf(from, to), (_, _) => int.MaxValue, (_, _) => int.MaxValue);
                if (problem == DiplomacyRules.TextTradeEmpty && want.Count > 0) problem = null; // only asking is fine
                if (problem == null) TradePlan(netId, give, out problem);
                if (problem != null) { DiplomacyRefuse(netId, problem, "trade offer"); return; }
                Teams.Data.Trades.Add(offer);
                Sink?.Send(c.To, new NoticeEvent($"Handelsangebot von „{Teams.NameOf(from)}“: {DiplomacyRules.LinesText(give)} gegen {DiplomacyRules.LinesText(want)}", false));
                PublishTeams($"#{netId} offered trade {offer.Id} to #{c.To}: give {LinesKey(give)} want {LinesKey(want)}");
                return;
            }
            case "accept":
            {
                var o = Teams.Data.Trades.FirstOrDefault(t => t.Id == c.Id);
                // 0.30: any member of the receiving clan accepts (team membership, not the addressed player).
                if (o == null || !TeamRules.CanControl(TeamOf(netId), o.ToTeam)) { DiplomacyRefuse(netId, DiplomacyRules.TextTradeGone, "trade accept"); return; }
                if (TeamOf(o.FromNet) != o.FromTeam || !_players.ContainsKey(o.FromNet))
                {
                    Teams.Data.Trades.Remove(o);
                    DiplomacyRefuse(netId, DiplomacyRules.TextTradeGone, "trade accept");
                    PublishTeams(null);
                    return;
                }
                string problem = DiplomacyRules.TradeProblem(o, StanceOf(o.FromTeam, o.ToTeam), (_, _) => int.MaxValue, (_, _) => int.MaxValue);
                if (problem != null) { DiplomacyRefuse(netId, problem, $"trade {o.Id}"); return; }
                // 0.31: both sides pay from what their hero has with him (inventory + nearby workers' loads), checked
                // together before anything moves (all or nothing; the authority runs on one thread).
                var senderPlan = TradePlan(o.FromNet, o.Give, out string senderProblem);
                if (senderPlan == null)
                {
                    Teams.Data.Trades.Remove(o); // the offered goods are gone: the offer fails for good
                    string text = $"{TradeGoods.TextGoneFailed} ({senderProblem.Replace(TradeGoods.TextMissing + ": ", "")} fehlt bei {Teams.NameOf(o.FromTeam)})";
                    Sink?.Send(o.FromNet, new NoticeEvent(text, true));
                    DiplomacyRefuse(netId, text, $"trade {o.Id}");
                    PublishTeams(null);
                    return;
                }
                var takerPlan = TradePlan(netId, o.Want, out problem);
                _players.TryGetValue(o.FromNet, out var giver);
                _players.TryGetValue(netId, out var taker);
                problem ??= TradeGoods.RoomProblem(taker?.Inventory, takerPlan, o.Give);
                if (problem == null && TradeGoods.RoomProblem(giver?.Inventory, senderPlan, o.Want) is { } room) problem = room + " (beim Anbieter)";
                if (problem != null) { DiplomacyRefuse(netId, problem, $"trade {o.Id}"); return; }
                var moved = TradeGoods.Apply(giver.Inventory, senderPlan);
                moved.AddRange(TradeGoods.Apply(taker.Inventory, takerPlan));
                foreach (var g in o.Give) taker.Inventory.Add(g.Item, g.Count);
                foreach (var w in o.Want) giver.Inventory.Add(w.Item, w.Count);
                foreach (var u in moved) _unitsDirty.Add(u.Id);
                Teams.Data.Trades.Remove(o);
                SyncInventory(o.FromNet, giver);
                SyncInventory(netId, taker);
                Sink?.Send(o.FromNet, new NoticeEvent($"{DiplomacyRules.TextTradeDone}: {DiplomacyRules.LinesText(o.Give)} gegen {DiplomacyRules.LinesText(o.Want)}", false));
                Sink?.Send(netId, new NoticeEvent($"{DiplomacyRules.TextTradeDone}: {DiplomacyRules.LinesText(o.Want)} gegen {DiplomacyRules.LinesText(o.Give)}", false));
                PublishTeams($"#{netId} accepted trade {o.Id}: team {o.FromTeam} gave {LinesKey(o.Give)}, team {o.ToTeam} gave {LinesKey(o.Want)}");
                return;
            }
            case "decline":
            case "cancel":
            {
                var o = Teams.Data.Trades.FirstOrDefault(t => t.Id == c.Id);
                int team = TeamOf(netId);
                bool sender = TeamRules.CanControl(team, o?.FromTeam ?? -1), receiver = TeamRules.CanControl(team, o?.ToTeam ?? -1);
                if (o == null || (!sender && !receiver)) return; // 0.30: any member of either clan
                Teams.Data.Trades.Remove(o);
                if (!sender) Sink?.Send(o.FromNet, new NoticeEvent("Handelsangebot abgelehnt", true));
                PublishTeams($"#{netId} {(sender ? "cancelled" : "declined")} trade {o.Id}");
                return;
            }
        }
    }

    /// <summary>
    /// 0.31: how a player pays trade lines from what the hero has with him (inventory, then the loads of the team's
    /// workers within TradeGoods.EscortRadius); null and the German reason when anything is short or the player is gone.
    /// </summary>
    List<TradeGoods.Take> TradePlan(int netId, IEnumerable<ItemStack> lines, out string problem)
    {
        if (!_players.TryGetValue(netId, out var p))
        {
            problem = DiplomacyRules.TextTradeGone;
            return null;
        }
        var escorts = TradeGoods.Escorts(Units?.All, TeamOf(netId), p.X, p.Z);
        return TradeGoods.Plan(lines, p.Inventory, escorts, out problem);
    }

    static bool Tradeable(string item) => TradeGoods.Tradeable(item); // 0.31: only real items a hero or worker can carry

    static string LinesKey(IEnumerable<ItemStack> lines) => string.Join(",", lines.Select(l => $"{l.Item}={l.Count}"));

    void CancelTradesOf(int netId)
    {
        Teams.Data.Trades.RemoveAll(t => t.FromNet == netId || t.ToNet == netId);
    }

    /// <summary>A player left: its open trade offers end.</summary>
    void PlayerRemovedDiplomacy(int netId)
    {
        if (Teams == null) return;
        bool tagged = Teams.Data.NetTeams?.ContainsKey(netId) == true; // 0.30: the clan tag of a gone player goes too
        if (!tagged && !Teams.Data.Trades.Any(t => t.FromNet == netId || t.ToNet == netId)) return;
        CancelTradesOf(netId);
        PublishTeams(null);
    }
}
