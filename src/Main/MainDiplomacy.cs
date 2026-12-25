using System;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.19 player factions and diplomacy in the game flow (roadmap stage 49): the authority side gets the saved teams
// (entities/teams.json) and the server setting PvP (world config "pvp",
// --pvp=on/off overrides; default off). Every game follows the local player's team (VillageRules.LocalTeam: resource
// bar, research, build menu, worker selection) and has the window "Clans und Diplomatie" (P).
public partial class Main
{
    TeamStore _teamsWatched;
    int _shownTeam = -1;

    /// <summary>Authority side (single player, host, dedicated server; from InitVillage).</summary>
    void InitDiplomacy(GameAuthority authority, WorldSession session, SaveInfo save)
    {
        session.Teams ??= new TeamStore();
        authority.Teams = session.Teams;
        if (ServerAiDifficulty() is { } ai) authority.VillageAi.SetDifficulty(ai); // 0.47.1: server.json also counts for the AI villages of the save
        TeamLook.Store = session.Teams; // 0.42: clan colours
        string arg = _args.Get("pvp");
        authority.PvpEnabled = arg is "on" or "true" or "1" || (arg is not ("off" or "false" or "0") && save.Config.Pvp == true);
        authority.DiplomacyChanged -= OnDiplomacyChanged;
        authority.DiplomacyChanged += OnDiplomacyChanged;
        authority.VillageAi.Changed -= OnAiRelations47;
        authority.VillageAi.Changed += OnAiRelations47; // 0.47 package E
        GD.Print($"[diplomacy] {session.Teams.Teams.Count} player factions{(session.Teams.FromFile ? "" : " (no teams.json: everybody team 1)")}, pvp {(authority.PvpEnabled ? "on" : "off")}");
    }

    static void OnDiplomacyChanged(string text) => GD.Print($"[diplomacy] {text}");

    /// <summary>0.47: what AI villages do towards their neighbours (trade, gifts, stances, attacks, help) in the log.</summary>
    static void OnAiRelations47(int team, string what, string detail)
    {
        if (what is "trade" or "gift" or "alliance" or "war" or "peace" or "attack-warn" or "attack" or "help" or "home") GD.Print($"[ai47] team {team} {what} {detail}");
    }

    /// <summary>A game started (BindVillage): window, local team.</summary>
    void BindDiplomacy()
    {
        if (_teamsWatched != null) _teamsWatched.Changed -= UpdateLocalTeam;
        if (_teamsWatched != null) _teamsWatched.Changed -= OnClansChanged;
        _teamsWatched = _session?.Teams;
        _shownTeam = -1;
        VillageRules.LocalTeam = VillageRules.DefaultTeam;
        if (_session == null) return;
        if (_teamsWatched != null) _teamsWatched.Changed += UpdateLocalTeam;
        var w = DiplomacyWindow.Ensure(_hud, _session);
        w.CanToggle = () => _state == State.Playing && _session != null && !_overlay.IsOpen;
        w.Players = () => (IPlayerDirectory)(_net == NetMode.Client ? _client : _server) is { } dir ? dir.Players : Array.Empty<PlayerInfo>();
        w.LocalNetId = () => _session?.Actions?.LocalNetId ?? NetConst.HostNetId;
        w.LocalPlayerId = GameSettings.Current.MyId;
        w.HeroPosition = () => _world?.Player is { } hero ? (hero.WorldX, hero.WorldZ) : null; // 0.31: trade goods of nearby workers
        // 0.30 clans: answer invitations / join requests at once, invite from the player list (Tab), clan tags.
        var prompt = ClanPrompt.Ensure(_hud, _session);
        prompt.Players = () => w.Players?.Invoke() ?? Array.Empty<PlayerInfo>();
        prompt.LocalPlayerId = GameSettings.Current.MyId;
        prompt.AtTheDoor = () => _chat?.JoinRequests; // 0.49: players who wait to be let in
        if (_chat != null) _chat.JoinRequestsChanged = prompt.Refresh;
        prompt.CanShow = () => _state == State.Playing && _session != null && !_overlay.IsOpen && !w.IsOpen;
        _hud.Players.ClanOf = ClanTagOf;
        _hud.Players.CanInvite = info => CanInviteToClan(info);
        _hud.Players.Invite = info => _session?.Actions?.Send(new DiplomacyCommand("invite", Player: info.NetId));
        RemotePlayer.ClanOf = info => ClanOfInfo(info);
        if (_teamsWatched != null) _teamsWatched.Changed += OnClansChanged;
        TeamLook.Store = _session.Teams; // 0.42: clan colours
        if (TownBanners.Ensure(_world, _session) is { } banners) banners.Multiplayer = () => _net != NetMode.Offline; // 0.42: whose town centre is whose
        UpdateLocalTeam();
        OnClansChanged();
    }

    /// <summary>Clan name and colour of a player (null = no own clan, team 1).</summary>
    (string Name, Color Color)? ClanOfInfo(PlayerInfo info)
    {
        var teams = _session?.Teams;
        if (teams == null || info == null) return null;
        string id = string.IsNullOrEmpty(info.PlayerId) && info.NetId == (_session.Actions?.LocalNetId ?? NetConst.HostNetId) ? GameSettings.Current.MyId : info.PlayerId;
        int team = teams.TeamOfNet(info.NetId, id);
        if (HomeClanRules.IsGuest(teams, id, team) && info.NetId != NetConst.HostNetId) return (HomeClanRules.GuestTitle, UiTheme.TextDim); // 0.49
        if (team == VillageRules.DefaultTeam) return null;
        return (teams.NameOf(team), MapDrawContext.TeamColor(team));
    }

    string ClanTagOf(PlayerInfo info) => ClanOfInfo(info) is { } c ? c.Name : null;

    /// <summary>The local player is in a clan (with the right to manage it) and the other player is not in it yet.</summary>
    bool CanInviteToClan(PlayerInfo info)
    {
        var teams = _session?.Teams;
        if (teams == null || info == null || info.NetId == (_session.Actions?.LocalNetId ?? NetConst.HostNetId)) return false;
        string me = GameSettings.Current.MyId;
        int mine = teams.TeamOfPlayer(me);
        var own = teams.Get(mine);
        return own != null && teams.TeamOfNet(info.NetId, info.PlayerId) != mine && !own.Invites.Contains(info.PlayerId ?? "")
            && TeamRules.CanControl(teams, me, mine, mine, ClanRight.Manage);
    }

    /// <summary>Clans changed: player list rows and the clan tags over the heroes follow.</summary>
    void OnClansChanged()
    {
        _hud.Players.MarkDirty();
        _world?.Remotes?.RefreshInfo();
    }

    /// <summary>The local player's team from the mirrored teams; on a change the HUD follows the new faction.</summary>
    void UpdateLocalTeam()
    {
        if (_session?.Teams == null) return;
        int team = _session.Teams.TeamOfPlayer(GameSettings.Current.MyId);
        if (team == _shownTeam) return;
        bool first = _shownTeam < 0;
        _shownTeam = team;
        VillageRules.LocalTeam = team;
        _world?.GetNodeOrNull<TownBanners>("TownBanners")?.MarkDirty(); // 0.42: "Dein Clan" follows
        _hud.Resources.Bind(_session.Village, team);
        if (!first || team != VillageRules.DefaultTeam) GD.Print($"[diplomacy] local team {team} '{_session.Teams.NameOf(team)}'");
    }
}
