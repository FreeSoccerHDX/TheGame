using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>0.49: the colours of Game.MapColors as Godot colours (maps, building previews and lines).</summary>
public static class MapPaint
{
    static Color Of((float R, float G, float B) c) => new(c.R, c.G, c.B);

    public static Color Fill(MapSide side) => Of(MapColors.Fill(side));
    public static Color Good => Of(MapColors.Good(MapColors.ColorHelp));
    public static Color Bad => Of(MapColors.Bad(MapColors.ColorHelp));
    public static Color Careful => Of(MapColors.Careful(MapColors.ColorHelp));

    /// <summary>The side of a team for the local player (<paramref name="teams"/> null = nobody else plays).</summary>
    public static MapSide SideOf(TeamStore teams, int team, int localTeam) =>
        MapColors.Of(team, localTeam, team == localTeam ? DiplomacyStance.Alliance : teams?.Stance(localTeam, team) ?? DiplomacyStance.Neutral);
}
