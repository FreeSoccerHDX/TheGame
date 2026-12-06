using System;
using System.Collections.Generic;
using System.Text;

namespace ModularSandbox.Game;

/// <summary>
/// 0.31 (agent U): word wrap of tooltip texts to a maximum width (TooltipStyler: every Godot tooltip at most
/// ~360 px wide instead of one line across the screen). Existing line breaks stay; a word longer than the
/// width gets a line of its own. Godot-free: the width of a string comes from <c>measure</c> (CoreTests: chars).
/// </summary>
public static class TextWrap
{
    /// <summary>Default maximum tooltip width in UI pixels.</summary>
    public const float TooltipWidth = 360f;

    public static string Wrap(string text, Func<string, float> measure, float maxWidth)
    {
        if (string.IsNullOrEmpty(text) || measure == null || !(maxWidth > 0)) return text ?? "";
        var sb = new StringBuilder(text.Length + 16);
        var paragraphs = text.Replace("\r\n", "\n").Split('\n');
        for (int p = 0; p < paragraphs.Length; p++)
        {
            if (p > 0) sb.Append('\n');
            string para = paragraphs[p];
            if (measure(para) <= maxWidth)
            {
                sb.Append(para);
                continue;
            }
            // Keep leading spaces (indented lines); wrap the rest at spaces.
            int lead = 0;
            while (lead < para.Length && para[lead] == ' ') lead++;
            string indent = para.Substring(0, lead);
            var words = para.Substring(lead).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var line = new StringBuilder(indent);
            bool empty = true;
            foreach (var w in words)
            {
                string candidate = empty ? line + w : line + " " + w;
                if (!empty && measure(candidate) > maxWidth)
                {
                    sb.Append(line).Append('\n');
                    line.Clear().Append(indent).Append(w);
                }
                else
                {
                    line.Clear().Append(candidate);
                }
                empty = false;
            }
            sb.Append(line);
        }
        return sb.ToString();
    }

    /// <summary>The lines of a wrapped text (tests).</summary>
    public static IReadOnlyList<string> Lines(string text) => (text ?? "").Split('\n');
}
