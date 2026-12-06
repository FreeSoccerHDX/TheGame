using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ModularSandbox.Net;

// 0.31 rich chat (chat/admin feedback): a chat line is a list of parts (text, colour, bold, italic), each optionally with
// a hover text and a click action. The server builds them (ChatBuilder; mods through game.chat), ChatEvent.Parts carries
// them, ChatEvent.Text keeps the plain text for old code, logs and tests. Godot-free (compiled into tools/CoreTests).
//
// Click actions: OpenUrl (http/https only; the client asks before opening), Run (the client sends the command as its own
// chat line – the server checks the permission as usual), Suggest (puts the text into the chat line), Copy (clipboard),
// RunAsServer (Value is a one-time token the server issued after checking that the SENDER of the message had the right
// to run the command; a click runs it with server rights only for the players the line was sent to, before it expires).

/// <summary>What a click on a chat part does.</summary>
public enum ChatClick : byte { None = 0, OpenUrl = 1, Run = 2, Suggest = 3, Copy = 4, RunAsServer = 5 }

/// <summary>
/// One part of a rich chat line. <paramref name="Color"/> is "#rrggbb" or null (kind colour); <paramref name="Value"/>
/// is the URL, command, text to copy, or the server token (RunAsServer).
/// </summary>
public sealed record ChatPart(string Text, string Color = null, bool Bold = false, bool Italic = false, string Hover = null,
    ChatClick Click = ChatClick.None, string Value = null);

/// <summary>Limits and checks of rich chat lines (the server cleans every line before sending, the client again before use).</summary>
public static class ChatParts
{
    public const int MaxParts = 40;
    public const int MaxText = 1200;
    public const int MaxHover = 300;
    public const int MaxValue = 400;

    /// <summary>The plain text of the parts (ChatEvent.Text, logs).</summary>
    public static string PlainText(IEnumerable<ChatPart> parts) => string.Concat((parts ?? Enumerable.Empty<ChatPart>()).Select(p => p?.Text ?? ""));

    /// <summary>An http(s) URL without spaces or control characters.</summary>
    public static bool IsSafeUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Length > MaxValue) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
        return !url.Any(c => char.IsControl(c) || char.IsWhiteSpace(c));
    }

    /// <summary>"#rgb" or "#rrggbb" (also without "#"), normalised to "#rrggbb"; null otherwise.</summary>
    public static string CleanColor(string color)
    {
        if (string.IsNullOrWhiteSpace(color)) return null;
        string c = color.Trim().TrimStart('#').ToLowerInvariant();
        if (c.Length == 3) c = string.Concat(c.Select(ch => $"{ch}{ch}"));
        if (c.Length != 6 || !c.All(Uri.IsHexDigit)) return NamedColor(color.Trim().ToLowerInvariant());
        return "#" + c;
    }

    static string NamedColor(string name) => name switch
    {
        "red" or "rot" => "#e06060",
        "green" or "grün" or "gruen" => "#6cc070",
        "blue" or "blau" => "#6aa8e8",
        "yellow" or "gelb" => "#e8c860",
        "gold" => "#e0b040",
        "orange" => "#e89a50",
        "gray" or "grey" or "grau" => "#9aa4aa",
        "white" or "weiß" or "weiss" => "#f0f0f0",
        "aqua" or "türkis" or "tuerkis" => "#60d0d0",
        "purple" or "lila" => "#b080e0",
        _ => null,
    };

    static string Clip(string s, int max)
    {
        if (s == null) return null;
        var sb = new StringBuilder(Math.Min(s.Length, max));
        foreach (char c in s)
        {
            if (sb.Length >= max) break;
            sb.Append(c is '\n' or '\r' or '\t' ? ' ' : char.IsControl(c) ? '\0' : c);
        }
        return sb.ToString().Replace("\0", "");
    }

    /// <summary>
    /// A clean copy: at most <see cref="MaxParts"/> parts and <see cref="MaxText"/> characters, no control characters,
    /// colours normalised, unsafe URLs and empty actions dropped. RunAsServer stays only when <paramref name="allowServerRun"/>.
    /// </summary>
    public static List<ChatPart> Clean(IEnumerable<ChatPart> parts, bool allowServerRun = false)
    {
        var list = new List<ChatPart>();
        int total = 0;
        foreach (var p in parts ?? Enumerable.Empty<ChatPart>())
        {
            if (p == null || list.Count >= MaxParts || total >= MaxText) break;
            string text = Clip(p.Text ?? "", MaxText - total);
            if (text.Length == 0) continue;
            total += text.Length;
            var click = p.Click;
            string value = Clip(p.Value, MaxValue);
            if (click == ChatClick.OpenUrl && !IsSafeUrl(value)) click = ChatClick.None;
            if (click is ChatClick.Run && (value == null || !value.StartsWith("/"))) click = ChatClick.None;
            if (click is ChatClick.Suggest or ChatClick.Copy && string.IsNullOrEmpty(value)) click = ChatClick.None;
            if (click == ChatClick.RunAsServer && (!allowServerRun || string.IsNullOrEmpty(value))) click = ChatClick.None;
            if (!Enum.IsDefined(click)) click = ChatClick.None;
            if (click == ChatClick.None) value = null;
            string hover = Clip(p.Hover, MaxHover);
            list.Add(new ChatPart(text, CleanColor(p.Color), p.Bold, p.Italic, string.IsNullOrWhiteSpace(hover) ? null : hover, click, value));
        }
        return list;
    }

    /// <summary>The German hint a click part shows under its own hover text.</summary>
    public static string ClickHint(ChatPart p) => p.Click switch
    {
        ChatClick.OpenUrl => $"Klicken: Link öffnen ({p.Value})",
        ChatClick.Run => $"Klicken: {p.Value} ausführen",
        ChatClick.Suggest => $"Klicken: {p.Value} in die Chatzeile",
        ChatClick.Copy => "Klicken: in die Zwischenablage kopieren",
        ChatClick.RunAsServer => "Klicken: ausführen",
        _ => null,
    };
}

/// <summary>
/// Builds a rich chat line on the server (commands, mods): <c>new ChatBuilder().Text("Seite 1/3 ").Run("Weiter »", "/hilfe 2")</c>.
/// RunAsServer parts are added by GameAuthority.ServerRunPart (needs the sender's permission check).
/// </summary>
public sealed class ChatBuilder
{
    readonly List<ChatPart> _parts = new();

    public IReadOnlyList<ChatPart> Parts => _parts;

    public ChatBuilder Add(ChatPart part)
    {
        if (part != null) _parts.Add(part);
        return this;
    }

    public ChatBuilder Text(string text, string color = null, bool bold = false, string hover = null, bool italic = false) =>
        Add(new ChatPart(text, color, bold, italic, hover));

    public ChatBuilder Url(string text, string url, string hover = null, string color = "#6aa8e8") =>
        Add(new ChatPart(text, color, false, false, hover, ChatClick.OpenUrl, url));

    public ChatBuilder Run(string text, string command, string hover = null, string color = "#e8c860", bool bold = false) =>
        Add(new ChatPart(text, color, bold, false, hover, ChatClick.Run, command));

    public ChatBuilder Suggest(string text, string command, string hover = null, string color = "#60d0d0") =>
        Add(new ChatPart(text, color, false, false, hover, ChatClick.Suggest, command));

    public ChatBuilder Copy(string text, string value, string hover = null, string color = "#b080e0") =>
        Add(new ChatPart(text, color, false, false, hover, ChatClick.Copy, value));

    /// <summary>A clean list (see <see cref="ChatParts.Clean"/>); RunAsServer parts stay (SendChat accepts only live server tokens).</summary>
    public List<ChatPart> Build(bool allowServerRun = true) => ChatParts.Clean(_parts, allowServerRun);
}
