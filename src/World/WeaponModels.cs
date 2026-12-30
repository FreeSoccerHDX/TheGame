using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.34: the Waffenwerkbank and the forge of the Waffenschmiede (drawn by Look48.WeaponSmithRise), which glows while the
// smith works (Refresh, from UpgradeDecor.Refresh like the sawmill blade).
public static class WeaponModels
{
    public const string FireName = "ForgeFire";

    static StandardMaterial3D _ember, _emberOff;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f, float metal = 0f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };

    static StandardMaterial3D Ember => _ember ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(1f, 0.45f, 0.1f), EmissionEnabled = true, Emission = new Color(1f, 0.42f, 0.08f), EmissionEnergyMultiplier = 2.5f,
    };
    static StandardMaterial3D EmberOff => Mat(ref _emberOff, new Color(0.16f, 0.12f, 0.1f), 1f);

    /// <summary>0.52.1: the forge without fire, for the models of Look48.WeaponSmithLevels.</summary>
    internal static Material ColdFire => EmberOff;

    /// <summary>Model of the Waffenwerkbank, or null for other ids.</summary>
    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        WeaponRules.Bench or "weapon_bench" => Look48.WeaponBench(),
        _ => null,
    };

    /// <summary>The forge glows while the smith works.</summary>
    public static void Refresh(Node3D model, Building b)
    {
        if (b?.Def != WeaponRules.Smith || model?.GetNodeOrNull<MeshInstance3D>(FireName) is not { } fire) return;
        bool on = b.Food?.Working == true;
        fire.MaterialOverride = on ? Ember : EmberOff;
        if (model.GetNodeOrNull<OmniLight3D>("ForgeLight") is { } light) light.Visible = on;
    }

    /// <summary>True while the forge of a building node glows (tests).</summary>
    public static bool FireOn(Node3D buildingNode) =>
        buildingNode?.GetNodeOrNull<Node3D>("Model")?.GetNodeOrNull<MeshInstance3D>(FireName)?.MaterialOverride == _ember && _ember != null;
}
