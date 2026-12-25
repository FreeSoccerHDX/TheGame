using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.43 clans (package C; rules in src/Game/Clans43.cs): start stock only for a player's first clan, a waiting time
// between two foundings, abandoned clans rest for their former members (strangers cannot join; GameAuthority.Diplomacy.cs
// calls these at found / join / request / leave / kick).
public sealed partial class GameAuthority
{
    /// <summary>
    /// 0.43: the id clan membership, former members and foundings are kept under. Today the stable player id
    /// (HeroKey); the one place to switch when the player identity changes.
    /// </summary>
    string ClanKey(int netId) => HeroKey(netId);

    /// <summary>0.43 hook (0.47 turns expired clans into villages of their own): joining state of a clan now.</summary>
    public ClanRest ClanRestOf(PlayerTeam team) => ClanRules.RestOf(team, Changes.Now);

    /// <summary>Null when the player may found a clan now, else the German reason (waiting time after the last one).</summary>
    string ClanFoundProblem(int netId)
    {
        double left = ClanRules.FoundWaitLeft(Teams, ClanKey(netId), Changes.Now);
        return left > 0 ? ClanRules.TextWait(left) : null;
    }

    /// <summary>The player founds a clan now; true when it is its first one (only that one gets the start stock).</summary>
    bool ClanFounded(int netId)
    {
        string key = ClanKey(netId);
        bool first = !ClanRules.FoundedBefore(Teams, key);
        Teams.MarkFounded(key, Changes.Now);
        return first;
    }

    /// <summary>Null when the player may join <paramref name="team"/> (invited, or a former member of a resting clan).</summary>
    string ClanJoinProblem(int netId, PlayerTeam team) =>
        ClanRules.JoinProblem(team, ClanKey(netId), Changes.Now, DiplomacyRules.TextNoInvite);

    void ClanMemberLeft(PlayerTeam team, int netId) => ClanRules.MemberLeft(team, ClanKey(netId), Changes.Now);

    /// <summary>Scripted runs (debug commands): the player's waiting time for the next founding is over.</summary>
    bool ClanDebug(int netId, DiplomacyCommand d)
    {
        if (AiDebug47(netId, d)) return true; // 0.47 AI villages (GameAuthority.VillageAiHost50.cs)
        if (d.Op != "debug-found-wait") return false;
        if (AllowDebugCommands && Teams.Founded.ContainsKey(ClanKey(netId)))
        {
            Teams.MarkFounded(ClanKey(netId), Changes.Now - ClanRules.FoundWaitSeconds - 1);
            DiplomacyChanged?.Invoke($"#{netId} founding wait cleared (debug)");
        }
        return true;
    }
}
