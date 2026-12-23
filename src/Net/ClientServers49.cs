using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Net;

/// <summary>0.49: this player on one server: his id there, the shared token and the secret key (both protected like the passwords).</summary>
public sealed class KnownServer
{
    public string PlayerId { get; set; } = "";
    public string Token { get; set; } = "";
    public string Key { get; set; } = "";
    /// <summary>World name at the last join (only for people reading the file).</summary>
    public string World { get; set; } = "";
    public DateTime LastUtc { get; set; }
}

// 0.49 keys belong to a server, not to an address (ServerStatus49.cs): a changed host, port or DynDNS name keeps the hero.
// Keys of 0.43–0.48 ("host:port") move over with the first join at their address.
public sealed partial class ClientSecrets
{
    /// <summary>What to log in with: the token on a known server, else a key.</summary>
    public readonly record struct Login(string PlayerId, string Token, string Key);

    /// <summary>The id of the server met last at this address (null = none yet).</summary>
    public string ServerAt(string host, int port) => Addresses.TryGetValue(JoinPassword.Key(host, port), out var id) ? id : null;

    /// <summary>The player's id and token on a server (null = never joined there).</summary>
    public Login? Known(string serverId) =>
        serverId != null && Servers.TryGetValue(serverId, out var s) && Unprotect(s.Token) is { Length: > 0 } token && NetRules.IsValidPlayerId(s.PlayerId)
            ? new Login(s.PlayerId, token, null) : null;

    /// <summary>
    /// The key for a server that is new to this player or could not prove who it is. The key kept for the address counts
    /// only as long as no other server was met there: a stranger at an old address does not get it.
    /// </summary>
    public string KeyForServer(string serverId, string host, int port)
    {
        string address = JoinPassword.Key(host, port), at = ServerAt(host, port);
        if (at == null || at == serverId && !Servers.ContainsKey(at)) return KeyFor(host, port);
        string slot = "id:" + serverId;
        if (Keys.TryGetValue(slot, out var stored) && Unprotect(stored) is { } key && PlayerIdentities.IsValidKey(key)) return key;
        key = PlayerIdentities.NewKey();
        Keys[slot] = Protect(key);
        Save();
        return key;
    }

    /// <summary>After a welcome: the server, my id and token there, and the address; saved at once.</summary>
    public string Remember(ServerSession session, string playerId, string key, string world, string host, int port, DateTime utc)
    {
        if (session?.ServerId is not { Length: > 0 } id || string.IsNullOrEmpty(session.Token)) return null;
        if (!Servers.TryGetValue(id, out var s)) Servers[id] = s = new KnownServer();
        s.PlayerId = playerId;
        s.Token = Protect(session.Token);
        if (!string.IsNullOrEmpty(key)) s.Key = Protect(key);
        s.World = world ?? "";
        s.LastUtc = utc;
        Addresses[JoinPassword.Key(host, port)] = id;
        return Save();
    }

    /// <summary>The password kept for another address of the same server (null = none).</summary>
    public string PasswordForServer(string serverId) =>
        serverId == null ? null : Addresses.Where(a => a.Value == serverId).Select(a => Passwords.TryGetValue(a.Key, out var p) ? Unprotect(p) : null).FirstOrDefault(p => !string.IsNullOrEmpty(p));

    /// <summary>
    /// The address of a server list entry was changed by hand: it is the same server for the player, so its key and password
    /// go along (never over those of the new address).
    /// </summary>
    public void MoveAddress(string oldHost, int oldPort, string newHost, int newPort)
    {
        string from = JoinPassword.Key(oldHost, oldPort), to = JoinPassword.Key(newHost, newPort);
        if (from == to) return;
        bool changed = false;
        foreach (var map in new[] { Keys, Passwords })
            if (map.TryGetValue(from, out var value) && !map.ContainsKey(to) && !Addresses.ContainsKey(from) && !Addresses.ContainsKey(to))
            {
                map[to] = value;
                changed = true;
            }
        if (changed) Save();
    }
}
