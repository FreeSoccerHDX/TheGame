using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gnomeworks.Net;

// 0.43 player identity (docs/MULTIPLAYER.md, "Spieler-Identität"): the PlayerId is public (PlayerInfo, /players), so it
// must not be enough to log in as somebody. Every client keeps a random secret key per server (ClientSecrets) and sends
// it with the Hello. The server keeps only a salted hash of that key per PlayerId (identities.json beside server.json):
//  * an id the server has never seen is bound to the key of its first join;
//  * a known id with the right key is that player again (inventory, clan, admin rights, bans);
//  * a known id with another key - somebody who copied a public id, or a player who lost his key - gets a new identity
//    of his own (an id derived from his key), never the other player's.
// Godot-free (CoreTests).

/// <summary>One bound player: the salted hash of his key and the name of his last join (for offline /op, /ban by name).</summary>
public sealed class IdentityEntry
{
    public string Hash { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime FirstUtc { get; set; }
    public DateTime LastUtc { get; set; }
}

/// <summary>Result of <see cref="PlayerIdentities.Resolve"/>: the identity the join gets (null = refused).</summary>
/// <param name="Known">The identity was seen before (its player file, clan and rights apply).</param>
/// <param name="Foreign">The id the client named belongs to another key (or the host): the join got a new identity.</param>
public sealed record IdentityResolution(string PlayerId, bool Known, bool Foreign);

/// <summary>identities.json of a server: salt and the key hash of every PlayerId that ever joined.</summary>
public sealed class PlayerIdentities
{
    public const string FileName = "identities.json";
    /// <summary>Length range of a client key (hex or base64url characters; the game sends 64 hex characters = 256 bits).</summary>
    public const int MinKeyLength = 32, MaxKeyLength = 128;

    /// <summary>Random server salt (hex, 32 bytes); created with the file.</summary>
    public string Salt { get; set; } = "";
    public Dictionary<string, IdentityEntry> Players { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Where the file is written (null = only in memory, tests and servers without server.json).</summary>
    [JsonIgnore] public string FilePath { get; private set; }
    /// <summary>The file could not be read: no named id is trusted (every join gets the identity of its key) until it is fixed.</summary>
    [JsonIgnore] public bool Broken { get; private set; }

    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public PlayerIdentities() => Salt = NewSalt();

    static string NewSalt() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

    /// <summary>A key as the client sends it: <see cref="MinKeyLength"/>..<see cref="MaxKeyLength"/> of [A-Za-z0-9_-].</summary>
    public static bool IsValidKey(string key)
    {
        if (string.IsNullOrEmpty(key) || key.Length < MinKeyLength || key.Length > MaxKeyLength) return false;
        foreach (char c in key)
            if (!(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-')) return false;
        return true;
    }

    /// <summary>A new client key: 32 random bytes (CSPRNG) as 64 lower-case hex characters.</summary>
    public static string NewKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

    /// <summary>SHA-256 of salt and key (hex): what the file keeps instead of the key.</summary>
    public string Hash(string key) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Salt + ":" + (key ?? "")))).ToLowerInvariant();

    /// <summary>The own identity of a key whose named id was taken: 32 hex characters (HMAC-SHA-256 with the salt).</summary>
    public string DerivedId(string key) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Salt), Encoding.UTF8.GetBytes("id:" + (key ?? "")))).ToLowerInvariant()[..32];

    bool Matches(IdentityEntry e, string key) =>
        e != null && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(e.Hash ?? ""), Encoding.ASCII.GetBytes(Hash(key)));

    /// <summary>
    /// The identity of a join that names <paramref name="claimedId"/> and proves <paramref name="key"/>. Changes nothing
    /// (<see cref="Bind"/> once the join is accepted). <paramref name="reserved"/> = ids nobody may take (the host's own).
    /// </summary>
    public IdentityResolution Resolve(string claimedId, string key, IEnumerable<string> reserved = null)
    {
        if (!IsValidKey(key)) return new IdentityResolution(null, false, false);
        bool taken = reserved?.Any(r => !string.IsNullOrEmpty(r) && string.Equals(r, claimedId, StringComparison.OrdinalIgnoreCase)) == true;
        if (NetRules.IsValidPlayerId(claimedId) && !taken && !Broken)
        {
            if (!Players.TryGetValue(claimedId, out var e)) return new IdentityResolution(claimedId, false, false);
            if (Matches(e, key)) return new IdentityResolution(claimedId, true, false);
        }
        string own = DerivedId(key);
        if (Players.TryGetValue(own, out var mine) && !Matches(mine, key)) return new IdentityResolution(null, false, true); // never in practice
        return new IdentityResolution(own, mine != null, true);
    }

    /// <summary>Binds (or refreshes) an accepted join: the key hash, the name and the time; written at once.</summary>
    public string Bind(string playerId, string key, string name, DateTime utc)
    {
        if (!NetRules.IsValidPlayerId(playerId) || !IsValidKey(key)) return "invalid id or key";
        if (!Players.TryGetValue(playerId, out var e))
        {
            e = new IdentityEntry { Hash = Hash(key), FirstUtc = utc };
            Players[playerId] = e;
        }
        else if (!Matches(e, key)) return "the id belongs to another key";
        e.Name = name ?? "";
        e.LastUtc = utc;
        return Save();
    }

    /// <summary>The id of a player who joined before under this name (exactly one, case-insensitive), else null.</summary>
    public string FindByName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var hits = Players.Where(kv => string.Equals(kv.Value?.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToList();
        return hits.Count == 1 ? hits[0] : null;
    }

    /// <summary>Reads the file (missing = a new one with a fresh salt, written at once). Error text when unreadable.</summary>
    public static PlayerIdentities Load(string path, out string error)
    {
        error = null;
        PlayerIdentities ids = null;
        try
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                ids = JsonSerializer.Deserialize<PlayerIdentities>(ServerConfig.StripBom(File.ReadAllText(path)), Json);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            // Not replaced: a new salt would give every player a new identity. The server runs without saving it.
            error = $"{Path.GetFileName(path)} unreadable ({e.Message.Split('\n')[0]}); identities are not saved until it is fixed";
            return new PlayerIdentities { Broken = true };
        }
        bool fresh = ids == null;
        ids ??= new PlayerIdentities();
        ids.Players = new Dictionary<string, IdentityEntry>((ids.Players ?? new()).Where(kv => NetRules.IsValidPlayerId(kv.Key) && kv.Value != null && (kv.Value.Hash?.Length ?? 0) == 64),
            StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(ids.Salt) || ids.Salt.Length < 32) ids.Salt = NewSalt();
        ids.FilePath = string.IsNullOrEmpty(path) ? null : Path.GetFullPath(path);
        if (fresh && ids.FilePath != null) error = ids.Save();
        return ids;
    }

    /// <summary>Writes the file atomically; null = done (or nothing to write), else the problem.</summary>
    public string Save()
    {
        if (FilePath == null) return null;
        try
        {
            ServerConfig.WriteAtomic(FilePath, JsonSerializer.Serialize(this, Json));
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"{FileName} not written: {e.Message}";
        }
    }
}
