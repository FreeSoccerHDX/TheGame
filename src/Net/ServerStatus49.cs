using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Gnomeworks.Net;

// 0.49 (package L) what a client learns before it logs in (docs/MULTIPLAYER.md, "Protokoll"). Godot-free (CoreTests).
//  * StatusAskMsg / StatusMsg: a server answers without a login: players, slots, version, password – for the server list
//    (ServerProbe) and as the first step of every join.
//  * The server's fixed id: keys and player ids are kept per server, not per address (ClientSecrets.Servers). A new
//    address or port of the same server finds the old hero again.
//  * Anybody could copy such an id, so nothing secret goes out on its word alone. Player and server share a token since the
//    player's last welcome; both prove it with a challenge (ServerProof). The secret key is only sent to a server the
//    client does not know yet.
//  * JoinFit: may these two games play together, and who has to update?

/// <summary>Client → server before the login: who are you? <paramref name="PlayerId"/> = my id there (the answer carries the server's proof).</summary>
public sealed record StatusAskMsg(string Nonce, string PlayerId = null) : NetMessage;

/// <summary>Server → client: the state for everybody. <paramref name="Nonce"/> = the server's own challenge, <paramref name="Proof"/> only when the ask named a player.</summary>
public sealed record StatusMsg(string ServerId, string World, string GameVersion, int Protocol, string Data, int Generator,
    int Players, int MaxPlayers, bool Password, string Access, string Nonce, string Proof = null) : NetMessage;

/// <summary>Part of the welcome: the server's id, the token this player proves himself with from now on, the real number of slots.</summary>
/// <param name="NameKnown">A new player, but somebody else was here under this name before (another computer, lost settings).</param>
public sealed record ServerSession(string ServerId, string Token, int MaxPlayers, bool NameKnown = false);

/// <summary>Server → clients: the host changed the number of slots.</summary>
public sealed record SlotsMsg(int MaxPlayers) : NetMessage;

/// <summary>Server → client during the handshake: somebody has to let this player in first (ServerAccess.Ask).</summary>
public sealed record JoinWaitMsg(int Seconds) : NetMessage;

/// <summary>How a connection was ended on purpose (<see cref="ByeMsg.Kind"/>): title and "Erneut verbinden" of the client.</summary>
public static class ByeKinds
{
    public const string Kicked = "kicked", Closed = "closed", Restart = "restart", Replaced = "replaced", Rejoin = "rejoin";
}

/// <summary>Who may join: everybody, after the host's yes, or only players who were let in before (server.json "access").</summary>
public static class ServerAccess
{
    public const string Open = "open", Ask = "ask", List = "list";
    /// <summary>Seconds a player waits for the host's answer.</summary>
    public const double AskSeconds = 120;

    public const string TextDenied = "Der Host hat dich nicht hereingelassen.";
    public const string TextTimeout = "Der Host hat nicht geantwortet.";
    public const string TextList = "Hier dürfen nur Spieler herein, die der Host schon zugelassen hat.";

    public static string Clean(string key) => (key ?? "").Trim().ToLowerInvariant() switch { Ask => Ask, List => List, _ => Open };

    /// <summary>German names of the host's choice, in the order of <see cref="Keys"/>.</summary>
    public static readonly string[] Names = { "Jeder", "Nur nach meiner Bestätigung", "Nur bereits zugelassene Spieler" };
    public static readonly string[] Keys = { Open, Ask, List };
}

/// <summary>Challenge and answer over the token that player and server share.</summary>
public static class ServerProof
{
    public static string NewNonce() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    public static bool IsNonce(string s) => s is { Length: 32 } && s.All(char.IsAsciiHexDigit);

    static string Hmac(string secret, string text) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret ?? ""), Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    /// <summary>The server proves that it knows the token of this player (both challenges are part of it: nothing can be replayed).</summary>
    public static string Server(string token, string clientNonce, string serverNonce) => Hmac(token, $"server:{clientNonce}:{serverNonce}");

    /// <summary>The player proves the same; no text of one side fits the other.</summary>
    public static string Client(string token, string clientNonce, string serverNonce) => Hmac(token, $"client:{clientNonce}:{serverNonce}");

    public static bool Same(string a, string b) =>
        !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}

/// <summary>Do the games of client and server fit together?</summary>
public enum FitKind { Ok, ClientOlder, HostOlder, Different }

public readonly record struct Fit(FitKind Kind, string Text)
{
    public bool Ok => Kind == FitKind.Ok;
}

public static class JoinFit
{
    /// <summary>
    /// The one rule for the join and the server list: protocol, world generator and base data must be the same (the version
    /// number alone does not matter). Unknown parts (null, 0) are not compared.
    /// </summary>
    public static Fit Check(string myVersion, int myProtocol, int myGenerator, string myData, string version, int protocol, int generator, string data)
    {
        bool sameData = string.IsNullOrEmpty(myData) || string.IsNullOrEmpty(data) || string.Equals(myData, data, StringComparison.OrdinalIgnoreCase);
        bool sameGenerator = myGenerator <= 0 || generator <= 0 || myGenerator == generator;
        if (myProtocol == protocol && sameData && sameGenerator) return new Fit(FitKind.Ok, null);
        int order = Compare(myVersion, version);
        if (order == 0) order = myProtocol.CompareTo(protocol);
        if (order == 0 && !sameGenerator) order = myGenerator.CompareTo(generator);
        if (order < 0) return new Fit(FitKind.ClientOlder, $"Dein Spiel ist älter: Du hast {Shown(myVersion)}, der Host {Shown(version)}. Aktualisiere dein Spiel, dann kannst du beitreten.");
        if (order > 0) return new Fit(FitKind.HostOlder, $"Der Host muss aktualisieren: Er hat {Shown(version)}, du hast schon {Shown(myVersion)}.");
        return new Fit(FitKind.Different, $"Ihr habt beide {Shown(version)}, aber verschiedene Spieldaten (Ordner „data“). Ladet das Spiel beide neu herunter.");
    }

    static string Shown(string version) => string.IsNullOrWhiteSpace(version) ? "eine unbekannte Version" : "Version " + version.Trim();

    /// <summary>Compares "0.49.0" and "0.48.1" (a suffix does not count); 0 when one of them is unreadable.</summary>
    public static int Compare(string a, string b) => Parse(a) is { } x && Parse(b) is { } y ? x.CompareTo(y) : 0;

    static Version Parse(string text)
    {
        text = (text ?? "").Trim();
        int cut = text.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut > 0) text = text[..cut];
        return Version.TryParse(text, out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null;
    }

    /// <summary>Checksum of the base data files (name → text): the rules both sides compute with. Line ends do not count.</summary>
    public static string DataHash(IEnumerable<KeyValuePair<string, string>> files)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (name, text) in files.OrderBy(f => f.Key, StringComparer.Ordinal))
            sha.AppendData(Encoding.UTF8.GetBytes(name + "\n" + ServerConfig.StripBom(text ?? "").Replace("\r\n", "\n") + "\0"));
        return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant()[..16];
    }

    /// <summary>Data files without rules (help texts, task list): they may differ.</summary>
    public static readonly string[] TextOnly = { "wiki.json", "tasks.json" };

    /// <summary>Checksum of this game's base data (set by Main at start; null = unknown).</summary>
    public static string LocalData { get; set; }
}

/// <summary>German texts about players who left, by <see cref="LeaveReasons"/>.</summary>
public static class LeaveText
{
    public static string Of(string name, string reason) => reason switch
    {
        LeaveReasons.Kicked => $"{name} wurde entfernt",
        LeaveReasons.Lost => $"{name} hat die Verbindung verloren",
        _ => $"{name} hat die Welt verlassen",
    };
}
