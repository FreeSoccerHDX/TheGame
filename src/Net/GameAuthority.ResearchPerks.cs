using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.34 research perks (src/Game/ResearchPerks.cs): "Gedankenlenkung" lifts the hero's reach for placing, tearing down
// and upgrading buildings and for starting research, per team (clan). PlaceBuilding, RemoveBuilding and PlaceWall ask
// NoReachLimit before their reach (and water) check; upgrades and research never had a reach check on the authority.
// The clan rights (GameAuthority.Diplomacy.cs: tearing down and upgrading need ClanRight.Manage) still apply.
// DebugTechCommand grants or takes a tech in scripted runs (tests).
public sealed partial class GameAuthority
{
    /// <summary>0.34: the team researched "Gedankenlenkung": no reach limit for building commands.</summary>
    public bool NoReachLimit(int team) => ResearchPerks.NoReachLimit(Tech?.Of(team));

    /// <summary>0.34: the team knows the weather forecast ("Wetterkunde").</summary>
    public bool KnowsForecast(int team) => ResearchPerks.HasForecast(Tech?.Of(team));

    /// <summary>0.34 tests: a tech was granted or taken by DebugTechCommand: (net id, team, tech, researched).</summary>
    public event System.Action<int, int, string, bool> TechDebugged;

    /// <summary>DebugTechCommand (debug runs only); false = not one.</summary>
    bool HandleResearchPerks(int netId, GameCommand command)
    {
        if (command is not DebugTechCommand d) return false;
        if (!AllowDebugCommands || Tech == null || TechDatabase.Get(d.Id) == null) return true;
        int team = TeamOf(netId);
        var t = Tech.Team(team);
        bool changed = d.Researched ? !t.Researched.Contains(d.Id) : t.Researched.Contains(d.Id);
        if (d.Researched && changed) t.Researched.Add(d.Id);
        else if (!d.Researched) t.Researched.Remove(d.Id);
        if (changed)
        {
            Tech.Raise(team);
            BroadcastTech(team);
        }
        TechDebugged?.Invoke(netId, team, d.Id, d.Researched);
        return true;
    }
}
