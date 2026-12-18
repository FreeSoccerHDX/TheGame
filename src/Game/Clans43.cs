using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.43 clans (package C): founding and abandoned clans.
//
// - Start stock only for the FIRST clan a player founds; every player waits ClanFoundWaitDays in-game days
//   (balancing.json) between two foundings. The founding times are kept per player id in entities/teams.json
//   ("founded"; only on the authority, not sent to the clients).
// - A clan whose last member left rests (PlayerTeam.AbandonedSince): its former members (left of their own accord,
//   PlayerTeam.FormerMembers) may return, nobody else may join (old invitations and requests end). After ClanRestDays
//   the rest is over (ClanRest.Expired): nobody joins any more. 0.47 turns expired clans into villages of their own
//   (ClanRules.RestOf / GameAuthority.ClanRestOf is the hook).

/// <summary>State of a clan for joining (0.43).</summary>
public enum ClanRest
{
    /// <summary>Somebody is in the clan: joining needs an invitation.</summary>
    Active = 0,
    /// <summary>Everybody left: only former members may return.</summary>
    Resting = 1,
    /// <summary>Abandoned for longer than ClanRestDays: nobody joins (0.47: becomes a village of its own).</summary>
    Expired = 2,
}

public sealed partial class TeamStore
{
    readonly Dictionary<string, double> _founded = new(StringComparer.Ordinal);

    /// <summary>0.43: world clock of the last clan founding by player id (authority only; saved, not mirrored).</summary>
    public IReadOnlyDictionary<string, double> Founded => _founded;

    /// <summary>0.43: the player founded a clan at <paramref name="now"/>.</summary>
    public void MarkFounded(string playerId, double now)
    {
        if (!string.IsNullOrEmpty(playerId)) _founded[playerId] = now;
    }
}

/// <summary>0.43 rules and German texts of founding and abandoned clans.</summary>
public static class ClanRules
{
    public const string TextAbandoned = "Dieser Clan ist verlassen – nur frühere Mitglieder können zurück";
    public const string TextExpired = "Dieser Clan ruht zu lange – er nimmt niemanden mehr auf";
    public const string TextNoStartStock = "Kein Startlager: das gibt es nur für deinen ersten Clan";

    /// <summary>World-clock seconds of one in-game day (balancing dayMinutes; the clock runs with the simulation).</summary>
    public static double DaySeconds => Math.Max(0.1, Balancing.Current.DayMinutes) * 60.0;

    public static double FoundWaitSeconds => Math.Max(0, Balancing.Current.ClanFoundWaitDays) * DaySeconds;
    public static double RestSeconds => Math.Max(0, Balancing.Current.ClanRestDays) * DaySeconds;

    /// <summary>Has the player founded a clan before (then the next one gets no start stock)?</summary>
    public static bool FoundedBefore(TeamStore teams, string playerId) =>
        teams != null && !string.IsNullOrEmpty(playerId) && teams.Founded.ContainsKey(playerId);

    /// <summary>Seconds the player still waits before founding again (0 = may found now).</summary>
    public static double FoundWaitLeft(TeamStore teams, string playerId, double now)
    {
        if (teams == null || string.IsNullOrEmpty(playerId) || !teams.Founded.TryGetValue(playerId, out double at)) return 0;
        double left = at + FoundWaitSeconds - now;
        return left > 0 && now >= at ? left : 0; // a clock that ran backwards (other save) does not block
    }

    /// <summary>"Einen neuen Clan kannst du erst in etwa 12 Min. gründen" (real minutes of play).</summary>
    public static string TextWait(double seconds) =>
        $"Einen neuen Clan kannst du erst in etwa {Math.Max(1, (int)Math.Ceiling(seconds / 60.0))} Min. gründen";

    /// <summary>Joining state of a clan at <paramref name="now"/>.</summary>
    public static ClanRest RestOf(PlayerTeam team, double now)
    {
        if (team == null || team.Members.Count > 0 || team.AbandonedSince is not double since) return ClanRest.Active;
        return now - since >= RestSeconds ? ClanRest.Expired : ClanRest.Resting;
    }

    /// <summary>Is <paramref name="playerId"/> one who left <paramref name="team"/> of its own accord?</summary>
    public static bool IsFormerMember(PlayerTeam team, string playerId) =>
        team?.FormerMembers != null && !string.IsNullOrEmpty(playerId) && team.FormerMembers.Contains(playerId);

    /// <summary>
    /// Null when <paramref name="playerId"/> may join <paramref name="team"/> now, else the German reason. An active clan
    /// needs an invitation (<paramref name="invitationText"/>); a resting one takes only former members; an expired one nobody.
    /// </summary>
    public static string JoinProblem(PlayerTeam team, string playerId, double now, string invitationText)
    {
        if (team == null) return invitationText;
        return RestOf(team, now) switch
        {
            ClanRest.Resting => IsFormerMember(team, playerId) ? null : TextAbandoned,
            ClanRest.Expired => TextExpired,
            _ => team.Invites.Contains(playerId) ? null : invitationText,
        };
    }

    /// <summary>A member left of its own accord: it may come back; the last one leaves the clan resting.</summary>
    public static void MemberLeft(PlayerTeam team, string playerId, double now)
    {
        if (team == null || string.IsNullOrEmpty(playerId)) return;
        team.FormerMembers ??= new List<string>();
        if (!team.FormerMembers.Contains(playerId)) team.FormerMembers.Add(playerId);
        if (team.Members.Count > 0 || team.AbandonedSince != null) return;
        team.AbandonedSince = now;
        team.Invites.Clear(); // nobody but former members comes in now
        team.Requests.Clear();
    }

    /// <summary>A kicked player is no former member (it may not return alone).</summary>
    public static void MemberKicked(PlayerTeam team, string playerId) => team?.FormerMembers?.Remove(playerId);

    /// <summary>Somebody joined: the clan is active again.</summary>
    public static void MemberJoined(PlayerTeam team, string playerId)
    {
        if (team == null) return;
        team.FormerMembers?.Remove(playerId);
        team.AbandonedSince = null;
    }

    /// <summary>Nobody is in the clan (clients: the clan window offers "Zurückkehren" to former members only).</summary>
    public static bool IsAbandoned(PlayerTeam team) => team != null && team.Members.Count == 0;
}
