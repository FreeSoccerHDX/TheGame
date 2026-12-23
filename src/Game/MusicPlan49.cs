using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

/// <summary>What the calm music goes with.</summary>
public enum MusicScene { Menu, Day, Night, Late }

/// <summary>
/// 0.49: the calm music is a row of pieces with silence between them (only the surroundings are heard), not one endless loop:
/// others by day, by night and in the late ages. Godot-free, tested in tools/CoreTests; played by AudioManager.Music49.cs.
/// The pieces come from tools/generate_audio_music49.py ("explore" from generate_audio.py).
/// </summary>
public static class MusicPlan
{
    public const string Explore = "explore";

    /// <summary>File name of a piece in assets/audio/music.</summary>
    public static string File(string piece) => piece == Explore ? "explore.wav" : piece + ".ogg";

    static readonly string[] MenuPieces = { Explore, "music_day_1", "music_day_3" };
    static readonly string[] DayPieces = { "music_day_1", "music_day_2", "music_day_3", Explore };
    static readonly string[] NightPieces = { "music_night_1", "music_night_2", "music_day_3" };
    static readonly string[] LatePieces = { "music_late_1", "music_late_2", "music_day_1", "music_day_2" };

    /// <summary>From this age on the clockwork of the late pieces fits (Mechanikzeit).</summary>
    public const string LateAge = "age.mechanics";

    public static IReadOnlyList<string> Pieces(MusicScene scene) => scene switch
    {
        MusicScene.Menu => MenuPieces,
        MusicScene.Night => NightPieces,
        MusicScene.Late => LatePieces,
        _ => DayPieces,
    };

    /// <summary><paramref name="night"/> 0 day .. 1 night (WorldClock.Night).</summary>
    public static MusicScene Scene(bool inGame, double night, bool lateAge) =>
        !inGame ? MusicScene.Menu : night > 0.5 ? MusicScene.Night : lateAge ? MusicScene.Late : MusicScene.Day;

    /// <summary>Seconds of silence after a piece; <paramref name="roll"/> 0..1.</summary>
    public static double Pause(MusicScene scene, double roll) => scene == MusicScene.Menu ? 8 + 12 * roll : 30 + 60 * roll;

    /// <summary>Seconds until calm music comes back after danger or a cave.</summary>
    public const double PauseAfterDanger = 12;

    /// <summary>A piece of the scene by chance, none of the last two heard (<paramref name="heard"/>, newest last).</summary>
    public static string Next(MusicScene scene, IReadOnlyList<string> heard, double roll)
    {
        var free = new List<string>();
        foreach (string p in Pieces(scene))
        {
            bool recent = false;
            for (int i = Math.Max(0, heard.Count - 2); i < heard.Count; i++) recent |= heard[i] == p;
            if (!recent) free.Add(p);
        }
        return free[Math.Clamp((int)(roll * free.Count), 0, free.Count - 1)];
    }

    /// <summary>Level (dB) of a music file: all of them play at about -25 dB(A) on average.</summary>
    public static float Db(string piece) => piece switch { Explore => -2f, "music_danger" => 3f, "music_cave" => 3f, _ => 2f };
}
