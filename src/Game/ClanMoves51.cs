namespace Gnomeworks.Game;

/// <summary>0.51: what a player gives up who accepts an invitation.</summary>
public enum ClanMove
{
    /// <summary>Nothing (no member of a clan, a guest, or already there).</summary>
    Free,
    /// <summary>The last member: the whole village goes along.</summary>
    HandsOver,
    /// <summary>The village stays with its clan (others are left, or it is the home clan of the world).</summary>
    LeavesOthers,
}

/// <summary>0.51: the question before a change of clans (src/UI/ClanMoveAsk49.cs).</summary>
public static class ClanMoves
{
    public static ClanMove Of(PlayerTeam own, PlayerTeam home, string me, PlayerTeam target)
    {
        if (own == null || own.Id == target?.Id || !own.Members.Contains(me)) return ClanMove.Free;
        return own.Members.Count == 1 && own.Id != home?.Id ? ClanMove.HandsOver : ClanMove.LeavesOthers;
    }

    public static string LeavesText(Net.ClanCountEvent c, PlayerTeam own, string me) =>
        $"{ClanCount.Stays(c)} Du nimmst nur mit, was dein Held bei sich trägt."
        + (own.Founder == me && own.Members.Count > 1 ? "\nDie Führung geht an ein anderes Mitglied über." : "");
}
