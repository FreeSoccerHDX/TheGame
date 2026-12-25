using System;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.34 hero gear (agent D; rules in src/Game/HeroGear.cs). The hero's weapon slot and three tool slots live in his
// Inventory object (saved in the player file, sent with every InventorySyncEvent.Gear); only the authority changes them:
// - EquipCommand with a bag slot holding a weapon or tool puts it into its gear slot (the old one goes back into the bag),
//   UnequipGearCommand takes it out again (the slot then stays empty until the player equips something there).
// - Every inventory sync first fills empty gear slots from the bag (AutoEquipGear): a new hero's start kit,
//   a crafted, bought or picked-up tool, the spare after a tool broke.
// - Gathering uses the tool of the matching slot (Strike → HeroGearTool), wear goes to that slot (WearHeroGear).
// - Fighting uses CombatRules.HeroWeapon (weapon slot; without one the axe or pickaxe at 70 %); a bow shot takes one
//   arrow from the bag (UseArrow) and flies as a TroopArrowEvent with Unit 0 from the hero to the target.
public sealed partial class GameAuthority
{
    /// <summary>A hero's gear changed: net id, gear slot (-1 = several, auto), item (null = emptied) – tests, logs.</summary>
    public event Action<int, int, string> GearChanged;
    /// <summary>A hero shot an arrow: net id, target unit (0 = a building), arrows left – tests, logs.</summary>
    public event Action<int, long, int> HeroShot;

    bool HandleGear(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case EquipCommand c when p.Inventory[c.InventorySlot] is { IsEmpty: false } s && GearRules.SlotFor(s.Item) >= 0:
                EquipGear(netId, p, c.InventorySlot);
                return true;
            case UnequipGearCommand c:
                UnequipGear(netId, p, c.Slot);
                return true;
            case DebugGearCommand c:
                if (AllowDebugCommands) DebugGear(netId, p, c);
                return true;
            default:
                return false;
        }
    }

    void EquipGear(int netId, Player p, int invSlot)
    {
        if (!p.Inventory.EquipFromSlot(invSlot, out int slot, out string old))
        {
            Sink?.Send(netId, new NoticeEvent(slot < 0 ? GearRules.TextNotGear : GearRules.TextBagFull, true));
            SyncInventory(netId, p);
            return;
        }
        string item = p.Inventory.Gear(slot).Item;
        SyncInventory(netId, p);
        SendRunes(netId); // the damage shown in the character window follows the weapon
        Sink?.Send(netId, new NoticeEvent($"{GearRules.TextEquipped}: {ItemDatabase.NameOf(item)} ({GearRules.SlotName(slot)})"
            + (old != null ? $" – {ItemDatabase.NameOf(old)} liegt im Inventar" : ""), false));
        Sink?.Send(netId, new HeroGearEvent(GearChange.On, item));
        if (slot == GearRules.Weapon) HintNoArrows(netId, p, always: true); // 0.40: a bow alone does nothing
        GearChanged?.Invoke(netId, slot, item);
    }

    void UnequipGear(int netId, Player p, int slot)
    {
        var s = p.Inventory.Gear(slot);
        if (s.IsEmpty)
        {
            Sink?.Send(netId, new NoticeEvent(GearRules.TextEmptySlot, true));
            return;
        }
        if (!p.Inventory.UnequipGear(slot))
        {
            Sink?.Send(netId, new NoticeEvent(GearRules.TextBagFull, true));
            return;
        }
        SyncInventory(netId, p);
        SendRunes(netId);
        Sink?.Send(netId, new NoticeEvent($"{GearRules.TextRemoved}: {ItemDatabase.NameOf(s.Item)}", false));
        Sink?.Send(netId, new HeroGearEvent(GearChange.Off, s.Item));
        GearChanged?.Invoke(netId, slot, null);
    }

    void DebugGear(int netId, Player p, DebugGearCommand c)
    {
        if (c.Slot < 0 || c.Slot >= GearRules.SlotCount) return;
        if (c.Item != null && GearRules.SlotFor(c.Item) != c.Slot) return;
        p.Inventory.SetGear(c.Slot, c.Item == null ? ItemStack.Empty : new ItemStack(c.Item, 1) { Wear = Math.Clamp(c.Wear, 0, Math.Max(0, ToolWear.Max(c.Item) - 1)) });
        SyncInventory(netId, p);
        SendRunes(netId);
        GearChanged?.Invoke(netId, c.Slot, c.Item);
    }

    /// <summary>Fills the hero's empty gear slots from his bag (not those he emptied himself); called by every inventory sync.</summary>
    void AutoEquipGear(int netId, Player p)
    {
        if (p.Inventory.AutoEquip() <= 0) return;
        GearChanged?.Invoke(netId, -1, null);
        HintNoArrows(netId, p); // 0.40: a freshly made bow went into the slot
    }

    /// <summary>The hero's tool of a class (gear slot only); an empty slot is filled from the bag first.</summary>
    ItemDef HeroGearTool(int netId, Player p, string toolClass)
    {
        if (string.IsNullOrEmpty(toolClass)) return null;
        var tool = p.Inventory.GearTool(toolClass);
        if (tool == null && p.Inventory.Gear(GearRules.SlotOfClass(toolClass)).IsEmpty && p.Inventory.AutoEquip() > 0)
        {
            GearChanged?.Invoke(netId, -1, null);
            SyncInventory(netId, p);
            tool = p.Inventory.GearTool(toolClass);
        }
        return tool;
    }

    /// <summary>The item in a gear slot wears by one strike or blow; a broken one is announced. True when the inventory changed (sync it).</summary>
    bool WearHeroGear(int netId, Player p, int slot)
    {
        if (slot < 0 || ToolStrikes(TeamOf(netId), 1) <= 0 || !p.Inventory.WearGear(slot, 1, out string broken)) return false; // 0.15: "tool.durability"
        if (broken != null)
        {
            Sink?.Send(netId, new NoticeEvent(ToolWear.BrokenText(broken), true));
            Sink?.Send(netId, new HeroGearEvent(GearChange.Broken, broken));
            HeroToolBroke?.Invoke(netId, broken);
            GearChanged?.Invoke(netId, slot, null);
        }
        return true;
    }

    /// <summary>0.40: net id → time of the last "no arrows" hint (the hero fights with a bow in the slot but no arrows; at most once a minute).</summary>
    readonly System.Collections.Generic.Dictionary<int, double> _arrowHints = new();

    void HintNoArrows(int netId, Player p, bool always = false)
    {
        var bow = p.Inventory.Gear(GearRules.Weapon);
        if (bow.IsEmpty || !GearRules.IsRanged(ItemDatabase.Get(bow.Item)) || p.Inventory.Count(GearRules.Arrows) > 0) return;
        if (!always && _arrowHints.TryGetValue(netId, out double last) && Changes.Now - last < 60 && Changes.Now >= last) return;
        _arrowHints[netId] = Changes.Now;
        Sink?.Send(netId, new NoticeEvent(CraftSources.NoArrows(Tech?.Of(TeamOf(netId))), true));
    }

    /// <summary>
    /// A hit with a bow takes one arrow from the bag and sends the arrow to the players nearby; false = no arrow (the hit
    /// does not count). Other weapons: true, nothing happens.
    /// </summary>
    bool UseArrow(int netId, Player p, HeroWeapon w, double tx, double tz, long target)
    {
        if (w.Slot != GearRules.Weapon) HintNoArrows(netId, p); // 0.40
        if (w.Slot != GearRules.Weapon || !GearRules.IsRanged(ItemDatabase.Get(w.Item))) return true;
        if (p.Inventory.Remove(GearRules.Arrows, 1) < 1) return false;
        int left = p.Inventory.Count(GearRules.Arrows);
        SyncInventory(netId, p);
        if (left == 0) Sink?.Send(netId, new NoticeEvent($"{GearRules.TextNoArrows}. Neue Pfeile: {CraftSources.Short(GearRules.Arrows, Tech?.Of(TeamOf(netId)))}", true)); // 0.40
        if (Sink != null)
        {
            var e = new TroopArrowEvent(0, target, Math.Round(p.X, 2), Math.Round(p.Z, 2), Math.Round(tx, 2), Math.Round(tz, 2), GearRules.Reloads(ItemDatabase.Get(w.Item))); // 0.52: a bolt looks and sounds different
            double r2 = DefenseRules.EventRadius * DefenseRules.EventRadius;
            foreach (var (id, other) in _players)
            {
                double dx = other.X - p.X, dz = other.Z - p.Z;
                if (dx * dx + dz * dz <= r2 && InInterest(id, p.X, p.Z)) Sink.Send(id, e);
            }
        }
        HeroShot?.Invoke(netId, target, left);
        return true;
    }
}
