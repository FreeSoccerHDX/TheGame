namespace Gnomeworks.Game;

// 0.45 (player decision: no old worlds after the new age split): the format number of a save, metadata.json "schemaVersion".
// Saves up to 0.44 carry 1. A world of another format is listed but never loaded, changed or backed up; the player gets
// Problem() as the reason (world list, loading, dedicated server log). Raise Current when saves stop being compatible again.
// Godot-free (also compiled into tools/CoreTests).

/// <summary>Which saves this game version can load.</summary>
public static class WorldFormat
{
    /// <summary>Format written by this version: 2 = seven ages (0.45), 3 = ten ages (0.46).</summary>
    public const int Current = 3;
    public const string Title = "Neue Welt nötig";

    public static bool Loadable(int format) => format == Current;

    /// <summary>Why a save cannot be loaded (German, for the player), or null when it can.</summary>
    public static string Problem(int format, string worldName, string gameVersion)
    {
        if (Loadable(format)) return null;
        string version = string.IsNullOrWhiteSpace(gameVersion) ? "" : $" ({gameVersion.Trim()})";
        return format < Current
            ? $"„{worldName}“ stammt aus einer älteren Spielversion{version} und lässt sich nicht mehr laden. Bitte lege eine neue Welt an. Der alte Spielstand bleibt unverändert."
            : $"„{worldName}“ stammt aus einer neueren Spielversion{version}. Bitte aktualisiere das Spiel. Der Spielstand bleibt unverändert.";
    }
}
