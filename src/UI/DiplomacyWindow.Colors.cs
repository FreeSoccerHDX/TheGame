using System;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.UI;

// 0.42 clan colour in the clan window: a row of the palette colours before "Clan gründen" (the new clan starts with it)
// and under "Dein Clan" (members with the right "Verwalten" change it; DiplomacyCommand "color"). Colours other clans
// wear are greyed out. The colour shows on the flag of the town centre, the workers, soldiers, ships and the map.
public partial class DiplomacyWindow
{
    /// <summary>Colour chosen for a clan still to be founded (-1 = the first free one).</summary>
    int _newColor = -1;

    /// <summary>Clicked colour buttons send this (tests read the row's text).</summary>
    void ColorRow(string label, int selected, int ownTeam, Action<int> pick, bool enabled)
    {
        var row = Row();
        row.AddChild(Text(label, 15, UiTheme.TextDim));
        for (int i = 0; i < NetConst.ColorCount; i++)
        {
            int c = i;
            int holder = _teams.AllTeams().FirstOrDefault(t => t != ownTeam && TeamLook.PaletteIndex(t, _teams) == c);
            var (r, g, b) = PlayerPalette.Rgb(c);
            var color = new Color(r, g, b);
            var swatch = new Button
            {
                Name = $"Color{c}",
                CustomMinimumSize = new Vector2(30, 30),
                FocusMode = FocusModeEnum.None,
                Disabled = !enabled || holder != 0,
                MouseDefaultCursorShape = CursorShape.PointingHand,
                TooltipText = holder != 0 ? $"{TeamLook.ColorNames[c]} – trägt schon „{_teams.NameOf(holder)}“" : TeamLook.ColorNames[c],
            };
            var border = c == selected ? UiTheme.Text : new Color(0, 0, 0, 0.5f);
            int width = c == selected ? 3 : 1;
            var fill = holder != 0 ? color.Darkened(0.55f) : color;
            swatch.AddThemeStyleboxOverride("normal", UiTheme.Box(fill, 6, border, width, 0, 0));
            swatch.AddThemeStyleboxOverride("hover", UiTheme.Box(fill.Lightened(0.15f), 6, UiTheme.Text, width, 0, 0));
            swatch.AddThemeStyleboxOverride("pressed", UiTheme.Box(fill.Darkened(0.1f), 6, UiTheme.Text, 3, 0, 0));
            swatch.AddThemeStyleboxOverride("disabled", UiTheme.Box(fill, 6, border, width, 0, 0));
            swatch.Pressed += () => pick(c);
            row.AddChild(swatch);
        }
        if (selected >= 0) row.AddChild(Text(TeamLook.ColorNames[selected], 15, UiTheme.Text));
    }

    /// <summary>Founds the clan with the name typed and the colour chosen (tests call it like the button).</summary>
    void Found()
    {
        NameField?.ReleaseFocus(); // the window may show the new clan now
        Send(new DiplomacyCommand("found", Name: _newName));
        if (_newColor >= 0) Send(new DiplomacyCommand("color", Name: _newColor.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>Tests: types a clan name and a colour and presses "Clan gründen".</summary>
    public void FoundForTest(string name, int color)
    {
        _newName = name;
        _newColor = color;
        Found();
    }

    /// <summary>Tests: the window wants to be built again (as on a change of stock or clans).</summary>
    public void MarkDirtyForTest() => _dirty = true;

    /// <summary>The name field of "Clan gründen" (tests), null = not shown.</summary>
    public LineEdit NameField => _body?.FindChild("ClanName", true, false) as LineEdit;
}
