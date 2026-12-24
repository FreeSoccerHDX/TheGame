using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks;

// 0.49: what a tour step makes ready for itself instead of relying on the steps before it: ground that also meets a condition of
// the step (level, away from other power poles), a known amount in the stockpile, room in the hero's backpack.
public partial class Main
{
    /// <summary>
    /// Like OpenGround (free of buildings, trees and units within ±<paramref name="half"/> m), and <paramref name="also"/> holds
    /// for the centre cell. Null if there is none within <paramref name="maxR"/> m.
    /// </summary>
    (double X, double Z)? GroundWhere(BuildingDef def, double x, double z, int half, double maxR, Func<int, int, bool> also)
    {
        for (double r = 0; r <= maxR; r += 6)
        {
            int n = r == 0 ? 1 : Math.Max(6, (int)(2 * Math.PI * r / 6));
            for (int i = 0; i < n; i++)
            {
                double a = 2 * Math.PI * i / n;
                int cx = (int)Math.Floor(x + r * Math.Cos(a)), cz = (int)Math.Floor(z + r * Math.Sin(a));
                if (also(cx, cz) && OpenGround(def, cx, cz, half, 0, noUnits: true) is { } spot) return spot;
            }
        }
        return null;
    }

    /// <summary>No building that joins power networks within <paramref name="reach"/> m: what a step builds there forms a network of its own.</summary>
    bool NoPowerNear(int x, int z, double reach) =>
        !_session.Buildings.All.Any(b => PowerRules.IsPowerNode(BuildingDatabase.Get(b.Def)) && b.GetFootprint().DistanceTo(x, z) < reach);

    /// <summary>
    /// Brings the own stockpile to <paramref name="count"/> of an item, or to what still leaves <paramref name="room"/> free. An
    /// overfull store takes nothing: refunds then lie beside the site as a pile and workers keep what they made. Returns the amount.
    /// </summary>
    int StockAt(string item, int count, int room = 0)
    {
        const int team = VillageRules.DefaultTeam;
        int cap = _authority.StorageCapacity(team, item);
        if (cap != int.MaxValue) count = Math.Min(count, Math.Max(0, cap - room));
        int have = _authority.VillageCount(team, item);
        if (have > count) _authority.Village.Take(team, item, have - count);
        else if (have < count) _authority.Village.Add(team, item, count - have);
        return count;
    }

    /// <summary>Takes everything that stacks out of the hero's backpack (tools stay); returns the whole content for LoadData at the step's end.</summary>
    static List<SlotData> EmptyPackOfGoods(Inventory inv)
    {
        var all = inv.ToData();
        for (int i = 0; i < inv.SlotCount; i++)
            if (inv[i].Count > 0 && ItemDatabase.StackSizeOf(inv[i].Item) > 1) inv.TakeSlot(i);
        return all;
    }
}
