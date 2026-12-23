using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

// 0.44 (plan43, package A): the lasting threat line under the title of the own town centre's window, on every tab:
// "Bedrohung: mittel (Bewohner)" as the server sends it (ThreatWatch44, GameAuthority.Threat44.cs). Coloured by level.
public partial class VillageWindow
{
    Label _threatLine;

    /// <summary>The threat line as shown ("" = hidden; tests).</summary>
    public string ThreatText => _threatLine != null && _threatLine.IsVisibleInTree() ? _threatLine.Text : "";

    static Label ThreatLine()
    {
        var l = CraftingStyle.Text("", 14, UiTheme.TextDim);
        l.Name = "Threat";
        l.TooltipText = "Wie stark Überfälle auf dein Dorf ausfallen können, und was sie vor allem anlockt";
        l.MouseFilter = MouseFilterEnum.Pass;
        CraftingStyle.Ellipsis(l);
        l.Visible = false;
        return l;
    }

    void RefreshThreat(Building b, BuildingDef def)
    {
        string text = ThreatWatch44.Find(GetParent())?.Text ?? "";
        bool show = VillageRules.Trains(def) && VillageRules.TeamOf(b) == Team && text.Length > 0;
        _threatLine.Visible = show;
        if (!show) return;
        _threatLine.Text = text;
        var color = text.Contains("sehr hoch") || text.Contains(": hoch") ? UiTheme.Danger
            : text.Contains(": mittel") ? UiTheme.Warning : UiTheme.TextDim;
        _threatLine.AddThemeColorOverride("font_color", color);
    }
}
