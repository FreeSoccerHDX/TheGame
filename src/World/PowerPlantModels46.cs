using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

// 0.46: what moves and glows on the Kraftwerk (drawn by Look48.PowerPlantRise): PowerView animates gear, fire, smoke and
// coils while Building.Power is up.
public static class PowerPlantModels
{
    public const string GearName = "Gear", GlowName = "Glow", CoilsName = "Coils", Line2Name = "Line2"; // 0.52.1: drawn by Look48.PowerPlantRise

    static StandardMaterial3D _coilOn, _coilOff;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.85f, float metal = 0f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };

    public static StandardMaterial3D CoilOff => Mat(ref _coilOff, new Color(0.30f, 0.42f, 0.46f), 0.3f, 0.3f);
    static StandardMaterial3D CoilOn => _coilOn ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(0.55f, 0.95f, 1f), EmissionEnabled = true, Emission = new Color(0.30f, 0.85f, 1f), EmissionEnergyMultiplier = 2.2f,
    };

    /// <summary>Every frame (PowerView): gear, fire, smoke and glow coils follow the plant's state.</summary>
    public static void Animate(Node3D model, bool running, double delta)
    {
        if (model == null) return;
        SteamModels.Animate(model, running, delta); // fire and smoke
        SteamModels.Animate(model.Part<Node3D>(Line2Name), running, delta); // 0.52.1: those of the second boiler
        if (running && model.Part<Node3D>(GearName) is { } gear) gear.RotateZ((float)delta * 0.9f);
        foreach (string level in new[] { CoilsName, "Base" })
            if (model.Part<Node3D>(level) is { } part)
                foreach (var child in part.GetChildren())
                    if (child is MeshInstance3D mi && mi.HasMeta(GlowName)) mi.MaterialOverride = running ? CoilOn : CoilOff;
    }
}
