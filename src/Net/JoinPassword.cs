using System;

namespace Gnomeworks.Net;

// 0.42 join password asked while joining (docs/MULTIPLAYER.md, "Protokoll"): a server with a password (server.json
// "password") does not refuse a Hello without or with a wrong password any more. It answers with a PasswordAskMsg and
// waits (AskSeconds, at most MaxTries wrong answers); the client shows a dialog and sends the Hello again with the
// password. Godot-free (CoreTests).

/// <summary>
/// Server → client during the handshake: this server needs a password. <paramref name="Wrong"/> = the last one sent was
/// wrong; <paramref name="Seconds"/> = time left to answer; <paramref name="TriesLeft"/> = wrong answers still allowed.
/// The client answers with a new <see cref="HelloMsg"/> carrying the password.
/// </summary>
public sealed record PasswordAskMsg(bool Wrong, int Seconds, int TriesLeft) : NetMessage;

public static class JoinPassword
{
    /// <summary>Seconds a server waits for the password after asking (each wrong answer starts them again).</summary>
    public const double AskSeconds = 60;
    /// <summary>Wrong passwords before the server refuses the join.</summary>
    public const int MaxTries = 5;

    public const string TextTimeout = "Zeit für das Passwort abgelaufen.";
    public const string TextTooMany = "Zu oft ein falsches Passwort eingegeben.";

    /// <summary>What the server does with the password of a Hello.</summary>
    public enum Verdict { Accept, Ask, Refuse }

    /// <summary>
    /// <paramref name="needed"/> = the server's password ("" = none), <paramref name="given"/> = the one of the Hello,
    /// <paramref name="wrongBefore"/> = wrong ones of this connection so far. A wrong non-empty password counts as a try.
    /// </summary>
    public static Verdict Check(string needed, string given, int wrongBefore, out bool wrong)
    {
        wrong = false;
        if (string.IsNullOrEmpty(needed) || string.Equals(needed, given ?? "", StringComparison.Ordinal)) return Verdict.Accept;
        wrong = !string.IsNullOrEmpty(given);
        int wrongNow = wrongBefore + (wrong ? 1 : 0);
        return wrongNow >= MaxTries ? Verdict.Refuse : Verdict.Ask;
    }

    /// <summary>Key of a server for the saved passwords: "host:port", lower case ("[ipv6]:port" for IPv6).</summary>
    public static string Key(string host, int port)
    {
        string h = (host ?? "").Trim().ToLowerInvariant();
        if (h.Contains(':') && !h.StartsWith('[')) h = $"[{h}]";
        return $"{h}:{port}";
    }

    /// <summary>German title line of the dialog.</summary>
    public static string Prompt(bool wrong, bool savedWasWrong) =>
        savedWasWrong ? "Das gespeicherte Passwort stimmt nicht mehr." : wrong ? "Falsches Passwort – bitte erneut eingeben." : "Dieser Server braucht ein Passwort.";
}
