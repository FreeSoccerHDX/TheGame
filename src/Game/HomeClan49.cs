using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.49 the host is a clan of its own (user decision 2026-12-23): while a world is open to others, the shared village
// (team 1) belongs to the "home clan". The host leads it, players the host takes in are members, everybody else in team 1
// is a guest: guests help (build, order workers, use chests and machines; ClanRight.Use) but do not manage (tear down,
// upgrade, research, take from the store, trade, diplomacy; ClanRight.Manage).
//
// - TeamsData.Home holds it only while the world is open (TeamStore.OpenHome / CloseHome): single player and worlds without
//   it know no guests, everybody in team 1 is equal as before. Team ids and all other world data stay as they were.
// - It is saved in entities/teams.json ("home", optional; file version unchanged): older games ignore it, older worlds
//   start with the host alone.
// - Names keeps everybody who was ever here: "new players are members" is for those who are not in it yet.
public sealed partial class TeamStore
{
    PlayerTeam _savedHome;

    /// <summary>The home clan of team 1 while the world is open; null = everybody in team 1 is equal.</summary>
    public PlayerTeam Home => _data.Home;

    PlayerTeam HomeToSave => _data.Home ?? _savedHome;

    /// <summary>A player's clan by id: a founded one or, for team 1, the home clan (null = none).</summary>
    public PlayerTeam ClanOf(int team) => team == VillageRules.DefaultTeam ? _data.Home : Get(team);

    /// <summary>The founded clans and the home clan.</summary>
    public IEnumerable<PlayerTeam> AllClans() => _data.Home == null ? _data.Teams : _data.Teams.Append(_data.Home);

    /// <summary>The world opens: <paramref name="leader"/> (the host's player id; empty = a dedicated server) leads the home clan.</summary>
    public PlayerTeam OpenHome(string leader, bool newAreMembers)
    {
        var home = _savedHome ?? new PlayerTeam { Id = VillageRules.DefaultTeam, Name = DiplomacyRules.DefaultTeamName };
        _savedHome = null;
        home.Founder = leader ?? "";
        if (home.Founder.Length > 0 && !home.Members.Contains(home.Founder)) home.Members.Insert(0, home.Founder);
        home.NewAreMembers = newAreMembers;
        _data.Home = home;
        return home;
    }

    /// <summary>The world closes (single player again): nobody is a guest, the members are kept for the next time.</summary>
    public void CloseHome()
    {
        _savedHome = HomeToSave;
        _data.Home = null;
    }

    /// <summary>The members the world remembers from the last time it was open (null = never).</summary>
    public PlayerTeam SavedHome => HomeToSave;

    static PlayerTeam CleanHome(PlayerTeam home)
    {
        if (home == null) return null;
        var c = home.Clone();
        c.Id = VillageRules.DefaultTeam;
        c.Name = DiplomacyRules.DefaultTeamName;
        c.Members = c.Members.Where(m => !string.IsNullOrEmpty(m)).Distinct().ToList();
        c.AbandonedSince = null;
        c.Ai = null;
        return c;
    }
}

/// <summary>0.49 rules and German texts of members and guests of the host's village, and of land around foreign town centres.</summary>
public static class HomeClanRules
{
    public const string TextGuest = "Du bist hier Gast: Das dürfen nur Mitglieder des Dorfes. Im Clanfenster kannst du um Aufnahme bitten.";
    public const string TextHostLeads = "Du führst dieses Dorf – solange die Welt offen ist, kannst du es nicht verlassen.";
    public const string TextHostStays = "Dieses Dorf führt immer der Host";
    public const string TextForeignCentre = "Zu nah am Dorfzentrum eines anderen Clans – nur Verbündete dürfen hier bauen";
    public const string GuestTitle = "Gast";

    /// <summary>Metres around a foreign town centre where only its clan and allies build.</summary>
    public const double CentreRadius = 30;

    /// <summary>May this player manage the village? Its leader, and its members while "Mitglieder dürfen alles" is on.</summary>
    public static bool Manages(PlayerTeam home, string playerId) =>
        TeamRules.IsLeader(home, playerId) || home.MembersMayAll && IsMember(home, playerId);

    public static bool IsMember(PlayerTeam home, string playerId) =>
        home != null && !string.IsNullOrEmpty(playerId) && home.Members.Contains(playerId);

    /// <summary>In team 1 of an open world without being a member.</summary>
    public static bool IsGuest(TeamStore teams, string playerId, int team) =>
        team == VillageRules.DefaultTeam && teams?.Home is { } home && !IsMember(home, playerId);

    /// <summary>
    /// Null when <paramref name="team"/> may build at (x, z), else the German reason: within <see cref="CentreRadius"/> of the
    /// town centre of another player clan that is no ally, unless an own town centre stands at least as near (villages that
    /// already grew side by side go on building). Villages of the game itself (AI clans) set no such border.
    /// </summary>
    public static string LandProblem(TeamStore teams, BuildingStore buildings, int team, double x, double z)
    {
        if (teams == null || teams.Teams.Count == 0 || buildings == null || teams.Get(team)?.Ai != null) return null;
        double own = double.MaxValue, foreign = double.MaxValue;
        foreach (var b in buildings.Near(x, z, CentreRadius))
        {
            if (b.Def != VillageRules.TownCenter) continue;
            int owner = VillageRules.TeamOf(b);
            var f = b.GetFootprint();
            double dx = f.CenterX - x, dz = f.CenterZ - z, d = Math.Sqrt(dx * dx + dz * dz);
            if (owner == team) own = Math.Min(own, d);
            else if (teams.Get(owner)?.Ai == null && teams.Stance(team, owner) != DiplomacyStance.Alliance) foreign = Math.Min(foreign, d);
        }
        return foreign < CentreRadius && foreign < own ? TextForeignCentre : null;
    }
}
