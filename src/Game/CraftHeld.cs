using System.Collections.Generic;

namespace ModularSandbox.Game;

// 0.36 (agent G, playtest): handcrafting takes the ingredients of a unit when the unit STARTS (they can not be thrown
// away while it runs); cancelling gives them back. Crafting queues are not saved, so the held ingredients are added
// back into the saved inventory (ToSaveData) – nothing is lost when the game is saved or left mid-craft.
public sealed partial class Inventory
{
    /// <summary>Ingredients of the running handcraft unit (taken from the slots; authority side).</summary>
    public List<ItemStack> CraftHeld { get; } = new();

    /// <summary>The slots plus <see cref="CraftHeld"/> (what a save writes: the queue itself is not saved).</summary>
    public List<SlotData> ToSaveData()
    {
        if (CraftHeld.Count == 0) return ToData();
        var copy = new Inventory(SlotCount);
        copy.LoadData(ToData());
        foreach (var s in CraftHeld) copy.Add(s.Item, s.Count);
        return copy.ToData();
    }
}
