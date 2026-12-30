using Godot;
using Gnomeworks.Core;

namespace Gnomeworks.UI;

/// <summary>Whether a script runs the game (0.52.1: the debug window itself opens with F2 for everybody).</summary>
public static class DebugAccess49
{
    /// <summary>A tour or a multiplayer test (settable: a tour step looks at the player's side).</summary>
    public static bool Scripted { get; set; } = new CmdArgs(OS.GetCmdlineUserArgs()) is var a && (a.Has("shots") || a.Has("mp-test"));
}
