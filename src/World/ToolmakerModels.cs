using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.39: the window of the Werkzeugmacher (drawn by Look48.ToolmakerRise) is lit while he works inside.
public static class ToolmakerModels
{
    static StandardMaterial3D _dark, _lit;

    const string WindowName = "WorkWindow";

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough };

    static StandardMaterial3D Dark => Mat(ref _dark, new Color(0.1f, 0.08f, 0.07f), 1f);
    static StandardMaterial3D Lit => _lit ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(1f, 0.78f, 0.4f), EmissionEnabled = true, Emission = new Color(1f, 0.68f, 0.3f), EmissionEnergyMultiplier = 1.4f,
    };

    /// <summary>0.39: the window is lit while the toolmaker works inside.</summary>
    public static void Refresh(Node3D model, Building b)
    {
        if (b?.Def != ToolMakingRules.Toolmaker || model?.GetNodeOrNull<MeshInstance3D>(WindowName) is not { } window) return;
        window.MaterialOverride = b.Food?.Working == true ? Lit : Dark;
    }
}
