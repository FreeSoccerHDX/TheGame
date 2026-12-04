using System.Threading.Tasks;
using Godot;

namespace ModularSandbox;

// Automated tour (--shots): the debug window (F2).
public partial class Main
{
    async Task DebugWindowTest(string dir)
    {
        bool before = _hud.Debug.IsOpen;
        _hud.ToggleDebug();
        await Wait(0.4);
        await Shot(dir, "21d_debug");
        GD.Print($"[auto] debug window: open {before} -> {_hud.Debug.IsOpen}\n{_hud.Debug.Dump()}");
        _hud.ToggleDebug();
        await Wait(0.1);
        GD.Print($"[auto] debug window closed again: {!_hud.Debug.IsOpen}");
    }
}
