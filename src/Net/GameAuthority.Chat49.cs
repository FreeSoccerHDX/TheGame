using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.49 chat to the own clan and to one player; letting waiting players in (server.json "access"); giving a player his
// earlier hero back ("/zuordnen", PlayerIdentities.Assign). Called by GameAuthority.Admin.cs.
public sealed partial class GameAuthority
{
    /// <summary>A plain line only for the players of the sender's clan (or village).</summary>
    string ClanChat(int netId, string name, string text)
    {
        int team = TeamOf(netId);
        AdminLog?.Invoke($"[chat] {name} (team {team}): {text}");
        foreach (int id in _players.Keys.Where(id => TeamOf(id) == team).ToList()) Sink?.Send(id, new ChatEvent(netId, name, text, ChatKind.Clan));
        return "";
    }

    /// <summary>"/w Name Text": to one player; the sender sees his own line with the receiver's name.</summary>
    (string Reply, bool Error) Whisper(int netId, string name, List<string> t, IReadOnlyList<PlayerInfo> players)
    {
        var (target, problem) = AdminCommands.FindPlayer(players, t.Count > 1 ? t[1] : "");
        if (target == null) return (problem, true);
        if (target.NetId == netId) return ("Das wärst du selbst.", true);
        string text = AdminCommands.Rest(t, 2);
        if (text.Length == 0) return ("Was soll geflüstert werden? /w <Spieler> <Text>", true);
        Sink?.Send(target.NetId, new ChatEvent(netId, name, text, ChatKind.Whisper));
        if (netId != ConsoleNetId) Sink?.Send(netId, new ChatEvent(netId, "an " + target.Name, text, ChatKind.Whisper));
        return ("", false);
    }

    /// <summary>Who may let players in sees who waits (sent on every change and with the command lists).</summary>
    public void SendJoinRequests()
    {
        var waiting = (Control?.Waiting ?? Array.Empty<PlayerInfo>()).Select(p => new JoinRequestInfo(p.NetId, p.Name)).ToList();
        var allow = Commands.Find("allow");
        foreach (int id in _players.Keys.ToList())
            if (allow != null && CommandRegistry.May(PermissionsOf(id), allow)) Sink?.Send(id, new JoinRequestsEvent(waiting));
    }

    (string Reply, bool Error) AnswerJoinCommand(bool allow, string spec)
    {
        if (Admin == null || Control == null) return ("Das geht nur in einer offenen Welt.", true);
        var (who, problem) = AdminCommands.FindPlayer(Control.Waiting, spec);
        if (who != null)
        {
            if (allow) Allow(who.PlayerId);
            Control.AnswerJoin(who.NetId, allow);
            return (allow ? $"{who.Name} darf herein." : $"{who.Name} wurde abgewiesen.", false);
        }
        // Not at the door: the list itself (a player of an earlier visit, by name or id).
        if (Admin.OfflineId(spec) is not { } id || !Admin.Identities.Players.ContainsKey(id)) return (problem, true);
        if (allow) Allow(id);
        else if (!Admin.Config.Allowed.Contains(id, StringComparer.OrdinalIgnoreCase)) return ($"„{spec}“ war nicht zugelassen.", true);
        else Admin.Change(c => c.Allowed.RemoveAll(a => string.Equals(a, id, StringComparison.OrdinalIgnoreCase)));
        return (allow ? $"„{spec}“ darf ab jetzt herein." : $"„{spec}“ muss ab jetzt wieder fragen.", false);
    }

    void Allow(string id) => Admin.Change(c =>
    {
        if (!c.Allowed.Contains(id, StringComparer.OrdinalIgnoreCase)) c.Allowed.Add(id);
    });

    /// <summary>"/zuordnen Anna" or "/zuordnen Anna Anna_alt": the connected player becomes the earlier one and joins again as him.</summary>
    (string Reply, bool Error) IdentityCommand(List<string> t, IReadOnlyList<PlayerInfo> players)
    {
        if (Admin == null || Control == null) return ("Das geht nur in einer offenen Welt.", true);
        var (target, problem) = AdminCommands.FindPlayer(players, t.Count > 1 ? t[1] : "");
        if (target == null) return (problem, true);
        if (target.NetId == NetConst.HostNetId && !Control.IsDedicated) return ("Der Host behält seinen Helden.", true);
        string spec = AdminCommands.Rest(t, 2);
        if (spec.Length == 0) spec = target.Name;
        string old = Admin.Identities.Players.ContainsKey(spec) ? spec : null;
        if (old == null)
        {
            var hits = Admin.Identities.AllByName(spec, target.PlayerId);
            if (hits.Count == 0) return ($"Unter dem Namen „{spec}“ war sonst noch niemand hier.", true);
            old = hits[0];
        }
        if (players.Any(p => string.Equals(p.PlayerId, old, StringComparison.OrdinalIgnoreCase) && p.NetId != target.NetId)) return ($"„{spec}“ spielt gerade selbst mit.", true);
        if (Admin.Bans.Find(old) != null) return ($"„{spec}“ ist gesperrt.", true);
        if (Admin.Identities.Assign(target.PlayerId, old) is { } wrong) return (wrong, true);
        if (Admin.IsAllowed(target.PlayerId) && !Admin.IsAdminId(target.PlayerId)) Allow(old);
        Control.Rejoin(target.NetId, "Dein früherer Held gehört wieder dir. Er kommt mit der nächsten Verbindung.");
        return ($"{target.Name} bekommt den Helden von „{spec}“, sobald er sich neu verbindet.", false);
    }
}
