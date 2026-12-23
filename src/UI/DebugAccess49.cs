using Godot;
using Gnomeworks.Core;

namespace Gnomeworks.UI;

/// <summary>
/// 0.49: the debug window and the profiler overlays (F2, F2+F, F2+T) are tools for tracking down errors, not part of the
/// game: they open only with the option "Debug-Fenster" (<see cref="GameSettings.DebugWindow"/>, off by default).
/// Scripted runs always have them.
/// </summary>
public static class DebugAccess49
{
    /// <summary>A tour or a multiplayer test (settable: a tour step looks at the player's side).</summary>
    public static bool Scripted { get; set; } = new CmdArgs(OS.GetCmdlineUserArgs()) is var a && (a.Has("shots") || a.Has("mp-test"));

    public static bool Allowed => Scripted || GameSettings.Current.DebugWindow;
}
