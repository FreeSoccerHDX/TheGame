using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Gnomeworks.Game;

/// <summary>
/// 0.43: key placeholders in game texts. "{key:troop_stance}" becomes the current binding of that input action
/// ("V", "Umschalt", "Rechtsklick"), so wiki pages, loading tips and tooltips stay right after the player rebinds keys.
/// The game sets <see cref="Describer"/> (Core.InputSetup.Register → InputSetup.DescribeAction, short form);
/// without one (CoreTests, dedicated server) a placeholder shows its action name in brackets.
/// </summary>
public static class KeyText
{
    /// <summary>Shown for an action without a binding.</summary>
    public const string Unbound = "(nicht belegt)";

    /// <summary>Display name of an action's primary binding ("" = unbound); null = no input system.</summary>
    public static Func<string, string> Describer { get; set; }

    static readonly Regex Placeholder = new(@"\{key:([A-Za-z0-9_]+)\}", RegexOptions.CultureInvariant);

    /// <summary>The text with every "{key:action}" replaced by the current binding.</summary>
    public static string Resolve(string text) => Resolve(text, Describer);

    /// <summary>The text with every "{key:action}" replaced by <paramref name="describe"/>(action).</summary>
    public static string Resolve(string text, Func<string, string> describe)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("{key:", StringComparison.Ordinal)) return text ?? "";
        return Placeholder.Replace(text, m =>
        {
            string action = m.Groups[1].Value;
            if (describe == null) return "[" + action + "]";
            string name = action == Move ? MoveKeys(describe) : describe(action);
            return string.IsNullOrEmpty(name) ? Unbound : name;
        });
    }

    /// <summary>Pseudo action "{key:move}": the four movement keys ("WASD"; longer names joined with "/").</summary>
    public const string Move = "move";

    static readonly string[] MoveActions = { "move_forward", "move_left", "move_back", "move_right" };

    static string MoveKeys(Func<string, string> describe)
    {
        var keys = Array.ConvertAll(MoveActions, a => describe(a) ?? "");
        if (Array.TrueForAll(keys, k => k.Length == 0)) return "";
        for (int i = 0; i < keys.Length; i++) if (keys[i].Length == 0) keys[i] = "–";
        return Array.TrueForAll(keys, k => k.Length == 1) ? string.Concat(keys) : string.Join("/", keys);
    }

    /// <summary>True if the text still holds a "{key:…}" placeholder (also a malformed one).</summary>
    public static bool HasPlaceholder(string text) => text != null && text.Contains("{key:", StringComparison.Ordinal);

    /// <summary>The action names used by the placeholders of a text, in order (tests: all must exist).</summary>
    public static List<string> Actions(string text)
    {
        var list = new List<string>();
        if (string.IsNullOrEmpty(text)) return list;
        foreach (Match m in Placeholder.Matches(text)) list.Add(m.Groups[1].Value);
        return list;
    }
}
