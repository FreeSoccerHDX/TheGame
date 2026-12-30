using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// 0.31 (agent U): the one shared tooltip helper. Godot shows a control's TooltipText in a Label (theme type
/// "TooltipLabel") inside a PopupPanel it adds as the control's child and sizes right after that. A hook on
/// SceneTree.NodeAdded catches that label before the sizing and wraps its text to <see cref="TextWrap.TooltipWidth"/>
/// (scaled with the UI), so every tooltip – build menu, menus, windows – is multi-line with a maximum width
/// instead of one line across the screen. Line breaks written into a text stay. Installed once by Main.
/// </summary>
public static class TooltipStyler
{
    static bool _installed;

    /// <summary>Wraps texts wider than this (UI pixels at scale 1).</summary>
    public static float MaxWidth { get; set; } = TextWrap.TooltipWidth;

    /// <summary>Last tooltip text wrapped (tests).</summary>
    public static string LastWrapped { get; private set; } = "";

    public static void Install(SceneTree tree)
    {
        if (_installed || tree == null) return;
        _installed = true;
        tree.NodeAdded += OnNodeAdded;
    }

    static void OnNodeAdded(Node node)
    {
        if (node is not Label label || label.GetParent() is not PopupPanel) return;
        if (label.ThemeTypeVariation != "TooltipLabel") return;
        string text = label.Text;
        if (string.IsNullOrEmpty(text)) return;
        if (L.Translated) // 0.49: translated here, because the line breaks added below would hide the text from the dictionary
        {
            if (label.CanAutoTranslate()) text = L.T(text);
            label.Raw().Text = text;
        }
        var font = label.GetThemeFont("font");
        int size = label.GetThemeFontSize("font_size");
        if (font == null) return;
        if (UiTables.IsRich(text)) // 0.36 (agent D): coloured cost/effect lines; lines without colour still wrap
        {
            var lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
                if (!UiTables.IsRich(lines[i])) lines[i] = Wrap(lines[i], font, size);
            string rich = string.Join("\n", lines);
            UiTables.MakeRich(label, rich, font, size);
            LastWrapped = UiTables.Strip(rich);
            return;
        }
        string wrapped = Wrap(text, font, size);
        LastWrapped = wrapped;
        if (wrapped != text) label.Text = wrapped;
    }

    /// <summary>Wraps a text as a tooltip with this font would be (also for custom tooltips).</summary>
    public static string Wrap(string text, Font font, int size) =>
        TextWrap.Wrap(text, s => font.GetStringSize(s, HorizontalAlignment.Left, -1, size).X, MaxWidth);
}
