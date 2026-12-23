namespace Gnomeworks.Game;

/// <summary>0.49: how the local player's clan stands to what a map shows.</summary>
public enum MapSide { Own, Ally, Neutral, Enemy }

/// <summary>
/// 0.49: the colours of maps and building lines. Red belongs to enemies alone: the own village is blue whatever colour the clan
/// chose. <see cref="ColorHelp"/> (option "Farben für Rot-Grün-Schwäche") uses blue and orange instead of green and red.
/// Godot-free (CoreTests); UI.MapPaint turns them into Godot colours.
/// </summary>
public static class MapColors
{
    /// <summary>The option (GameSettings.ColorHelp, set by Apply).</summary>
    public static bool ColorHelp { get; set; }

    /// <summary>Fill of a building, unit or ship on a map.</summary>
    public static (float R, float G, float B) Fill(MapSide side, bool help) => side switch
    {
        MapSide.Own => (0.25f, 0.55f, 1f),
        MapSide.Ally => help ? (0.62f, 0.90f, 1f) : (0.38f, 0.80f, 0.36f),
        MapSide.Enemy => help ? (1f, 0.56f, 0f) : (0.92f, 0.18f, 0.13f),
        _ => help ? (0.62f, 0.62f, 0.62f) : (0.80f, 0.74f, 0.58f),
    };

    public static (float R, float G, float B) Fill(MapSide side) => Fill(side, ColorHelp);

    /// <summary>Building lines and previews: allowed.</summary>
    public static (float R, float G, float B) Good(bool help) => help ? (0.25f, 0.62f, 1f) : (0.30f, 0.92f, 0.42f);
    /// <summary>Building lines and previews: not possible here.</summary>
    public static (float R, float G, float B) Bad(bool help) => help ? (1f, 0.50f, 0f) : (1f, 0.24f, 0.18f);
    /// <summary>Building lines and previews: possible, but trees fall or it gets steep.</summary>
    public static (float R, float G, float B) Careful(bool help) => help ? (1f, 0.95f, 0.45f) : (1f, 0.62f, 0.15f);

    /// <summary>The side of a stance between clans.</summary>
    public static MapSide Of(int team, int localTeam, DiplomacyStance stance) =>
        team == localTeam ? MapSide.Own
        : stance == DiplomacyStance.Alliance ? MapSide.Ally
        : stance == DiplomacyStance.War ? MapSide.Enemy
        : MapSide.Neutral;
}
