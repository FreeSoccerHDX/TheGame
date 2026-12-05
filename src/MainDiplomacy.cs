using System;
using System.Linq;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.19 player factions and diplomacy in the game flow (roadmap stage 49): the authority side gets the saved teams
// (entities/teams.json; older worlds have none = everybody team 1) and the server setting PvP (world config "pvp",
// --pvp=on/off overrides; default off). Every game follows the local player's team (VillageRules.LocalTeam: resource
// bar, research, build menu, worker selection) and has the window "Fraktionen und Diplomatie" (P).
public partial class Main
{
    TeamStore _teamsWatched;
    int _shownTeam = -1;

    /// <summary>Authority side (single player, host, dedicated server; from InitVillage).</summary>
    void InitDiplomacy(GameAuthority authority, WorldSession session, SaveInfo save)
    {
        session.Teams ??= new TeamStore();
        authority.Teams = session.Teams;
        string arg = _args.Get("pvp");
        authority.PvpEnabled = arg is "on" or "true" or "1" || (arg is not ("off" or "false" or "0") && save.Config.Pvp == true);
        authority.DiplomacyChanged -= OnDiplomacyChanged;
        authority.DiplomacyChanged += OnDiplomacyChanged;
        GD.Print($"[diplomacy] {session.Teams.Teams.Count} player factions{(session.Teams.FromFile ? "" : " (no teams.json: everybody team 1)")}, pvp {(authority.PvpEnabled ? "on" : "off")}");
    }

    static void OnDiplomacyChanged(string text) => GD.Print($"[diplomacy] {text}");

    /// <summary>A game started (BindVillage): window, local team.</summary>
    void BindDiplomacy()
    {
        if (_teamsWatched != null) _teamsWatched.Changed -= UpdateLocalTeam;
        _teamsWatched = _session?.Teams;
        _shownTeam = -1;
        VillageRules.LocalTeam = VillageRules.DefaultTeam;
        if (_session == null) return;
        if (_teamsWatched != null) _teamsWatched.Changed += UpdateLocalTeam;
        var w = DiplomacyWindow.Ensure(_hud, _session);
        w.CanToggle = () => _state == State.Playing && _session != null && !_overlay.IsOpen;
        w.Players = () => (IPlayerDirectory)(_net == NetMode.Client ? _client : _server) is { } dir ? dir.Players : Array.Empty<PlayerInfo>();
        w.LocalNetId = () => _session?.Actions?.LocalNetId ?? NetConst.HostNetId;
        w.LocalPlayerId = GameSettings.Current.PlayerId;
        UpdateLocalTeam();
    }

    /// <summary>The local player's team from the mirrored teams; on a change the HUD follows the new faction.</summary>
    void UpdateLocalTeam()
    {
        if (_session?.Teams == null) return;
        int team = _session.Teams.TeamOfPlayer(GameSettings.Current.PlayerId);
        if (team == _shownTeam) return;
        bool first = _shownTeam < 0;
        _shownTeam = team;
        VillageRules.LocalTeam = team;
        _hud.Resources.Bind(_session.Village, team);
        if (!first || team != VillageRules.DefaultTeam) GD.Print($"[diplomacy] local team {team} '{_session.Teams.NameOf(team)}'");
    }
}
