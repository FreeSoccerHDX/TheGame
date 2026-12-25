using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.49 the host's clan: members and guests of the shared village (rules in src/Game/HomeClan49.cs). Decided only here, on
// the authority; clients read TeamsData.Home to show it. Also told here: who tears down what (chat line to the clan).
public sealed partial class GameAuthority
{
    /// <summary>
    /// The world opens to others. <paramref name="hostNet"/> = the host's own player (0 = dedicated server, nobody leads).
    /// A host who lives in a clan of his own leaves the shared village to everybody as before.
    /// </summary>
    public void OpenHome(int hostNet, bool newAreMembers)
    {
        Teams ??= new TeamStore();
        string leader = hostNet != 0 ? HeroKey(hostNet) : "";
        if (hostNet != 0 && TeamOf(hostNet) != VillageRules.DefaultTeam && Teams.SavedHome == null) return;
        if (hostNet != 0 && TeamOf(hostNet) != VillageRules.DefaultTeam) leader = Teams.SavedHome.Founder;
        var home = Teams.OpenHome(leader, newAreMembers);
        if (hostNet != 0) home.Names[HeroKey(hostNet)] = NameOfNet(hostNet);
        foreach (var id in _players.Keys)
            if (id != hostNet) MeetHome(id);
        PublishTeams($"home clan open: leader={(hostNet != 0 ? "#" + hostNet : "-")} members={home.Members.Count} new={(newAreMembers ? "members" : "guests")}");
    }

    /// <summary>The world is closed again: in single player nobody is a guest.</summary>
    public void CloseHome()
    {
        if (Teams?.Home == null) return;
        Teams.CloseHome();
        PublishTeams("home clan closed");
    }

    /// <summary>Host setting "Neue Spieler sind: Mitglieder / Gäste" (players who were here before keep what they are).</summary>
    public void SetNewPlayers(bool members)
    {
        if (Teams?.Home is not { } home || home.NewAreMembers == members) return;
        home.NewAreMembers = members;
        PublishTeams($"new players are {(members ? "members" : "guests")}");
    }

    /// <summary>A player with a known id is here: the first visit decides member or guest; admins of a dedicated server are members.</summary>
    bool MeetHome(int netId)
    {
        if (Teams?.Home is not { } home) return false;
        string key = HeroKey(netId), name = NameOfNet(netId);
        bool first = !home.Names.TryGetValue(key, out var old);
        home.Names[key] = name;
        bool joins = (first && home.NewAreMembers || home.Founder.Length == 0 && Chat.IsAdmin(netId)) && !home.Members.Contains(key);
        if (joins) home.Members.Add(key);
        return first || joins || old != name;
    }

    /// <summary>The refusal for a player who may not manage his clan: guests hear how to become a member.</summary>
    string ManageRefusal(int netId) =>
        HomeClanRules.IsGuest(Teams, HeroKey(netId), TeamOf(netId)) ? HomeClanRules.TextGuest : TeamRules.TextLeaderOnly;

    /// <summary>A site the player placed himself and nobody has worked on: taking it back is no managing.</summary>
    bool OwnFreshSite(int netId, Building b) => b?.Construction is <= 0f && b.Owner == OwnerIdOf(netId);

    /// <summary>What a player's clan owns (question before he gives it up).</summary>
    ClanCountEvent CountClan(int team)
    {
        var units = Units?.All.Where(u => u.Team == team && !CombatRules.IsHostile(u)).ToList() ?? new List<Unit>();
        int soldiers = units.Count(MilitaryRules.IsSoldier);
        return new ClanCountEvent(Buildings?.All.Count(b => VillageRules.TeamOf(b) == team) ?? 0, units.Count - soldiers, soldiers,
            Village?.Of(team)?.Where(kv => kv.Value > 0).Sum(kv => kv.Value) ?? 0);
    }

    /// <summary>The home clan takes a player of its own village in at once (nothing moves, so nobody has to be asked).</summary>
    void TakeIn(int by, string key)
    {
        var home = Teams.Home;
        home.Requests.Remove(key);
        home.Invites.Remove(key);
        if (home.Members.Contains(key)) return;
        home.Members.Add(key);
        if (NetOfKey(key) is int to)
        {
            home.Names[key] = NameOfNet(to);
            Sink?.Send(to, new NoticeEvent($"{NameOfNet(by)} hat dich als Mitglied aufgenommen – du darfst jetzt alles im Dorf", false));
        }
        PublishTeams($"#{by} took {(NetOfKey(key) is int n ? $"#{n}" : key)} into the home clan");
    }

    /// <summary>Null when the player may build at this spot, else the German reason (land around foreign town centres).</summary>
    string LandProblem(int netId, double x, double z) => HomeClanRules.LandProblem(Teams, Buildings, TeamOf(netId), x, z);

    /// <summary>
    /// Several players in the village: a chat line to all of them says who tears down what (<paramref name="count"/> pieces;
    /// 1 = the building by name, with <paramref name="stops"/> when he called it off).
    /// </summary>
    void TellTearDown(int netId, int team, Building one, int count, bool stops = false)
    {
        if (count <= 0 || netId == 0 || !_players.ContainsKey(netId)) return;
        var mates = _players.Keys.Where(id => TeamOf(id) == team).ToList();
        if (mates.Count < 2) return;
        string who = NameOfNet(netId), what = one == null ? "" : BuildingDatabase.Get(one.Def)?.Name ?? one.Def;
        string text = one == null
            ? stops ? $"{who} hat {count} Abrisse abgebrochen." : $"{who} reißt {count} Bauten ab."
            : stops ? $"{who} hat den Abriss abgebrochen: {what}" : $"{who} reißt ab: {what}";
        Chat.Log($"[chat] team {team}: {text}");
        foreach (int id in mates) Sink?.Send(id, new ChatEvent(ChatDesk.ConsoleNetId, "Dorf", text, ChatKind.Server));
    }
}
