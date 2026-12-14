namespace Gnomeworks.Game;

/// <summary>What happened to a piece of the hero's gear (HeroGearEvent): put on, taken off or broken.</summary>
public enum GearChange { On, Off, Broken }

/// <summary>The sound of a change of the own hero's gear (tools/generate_audio_gear.py). Godot-free.</summary>
public static class GearSounds
{
    public const string Break = "gear_break", EquipWood = "equip_wood", EquipMetal = "equip_metal", EquipCloth = "equip_cloth", Unequip = "unequip";
    public static readonly string[] All = { Break, EquipWood, EquipMetal, EquipCloth, Unequip };

    /// <summary>Sound id: worn things rustle, a sword rings, every other tool or weapon has a wooden handle.</summary>
    public static string Of(GearChange change, string item) => change switch
    {
        GearChange.Broken => Break,
        GearChange.Off => Unequip,
        _ => EquipmentRules.IsEquipment(item) ? EquipCloth : ItemDatabase.Get(item)?.ToolClass == "sword" ? EquipMetal : EquipWood,
    };
}
