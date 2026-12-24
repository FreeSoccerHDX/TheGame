using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks;

// 0.49: room in the hero's bag for tour steps that put things into it (runes, clothing, trades). Earlier steps leave it full.
public partial class Main
{
    /// <summary>
    /// Empties bag slots until <paramref name="slots"/> are free: goods first, tools and weapons stay. Returns what it took;
    /// <see cref="GiveBack49"/> puts it back at the end of the step.
    /// </summary>
    static List<ItemStack> MakeBagRoom49(Inventory inv, int slots)
    {
        var taken = new List<ItemStack>();
        int free = Enumerable.Range(0, inv.SlotCount).Count(i => inv[i].IsEmpty);
        for (int i = inv.SlotCount - 1; i >= 0 && free < slots; i--)
        {
            if (inv[i].IsEmpty || ItemDatabase.Get(inv[i].Item) is { IsTool: true } or { Damage: > 0 }) continue;
            taken.Add(inv.TakeSlot(i));
            free++;
        }
        return taken;
    }

    /// <summary>The goods of <see cref="MakeBagRoom49"/> back into the bag (what no longer fits is gone).</summary>
    static void GiveBack49(Inventory inv, List<ItemStack> taken)
    {
        foreach (var s in taken) inv.Add(s.Item, s.Count);
        taken.Clear();
    }
}
