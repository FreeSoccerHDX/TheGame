using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.16 attributes and runes (roadmap stages 35-36). The authority keeps the rune slots of every hero in
// Heroes (HeroStore, by stable player id, saved as entities/heroes.json), validates SocketRuneCommand /
// UnsocketRuneCommand (the item must be a rune in the sender's own inventory; clients never send values),
// and answers with HeroRunesEvent to the owner (slots + the totals it computed). The hero's numbers go
// through the modifier pipeline here: HeroValue(netId, attribute) with research, runes and the sources of
// HeroSourceProviders (stage 38/39: skill trees and equipment add a provider, nothing else changes).
// Killed wolves and bandits may drop a rune (data/runes.json "drops"; RuneRules.RollLoot for caves later).
public sealed partial class GameAuthority
{
    /// <summary>Saved hero state by player id (the session's store on a host; set by the owner of the world).</summary>
    public HeroStore Heroes { get; set; } = new();

    /// <summary>
    /// Further modifier sources of a hero by net id (stage 38: skill tree, stage 39: equipment). Every provider is asked
    /// whenever a hero attribute is evaluated; return an empty list when nothing applies.
    /// </summary>
    public List<Func<int, IEnumerable<ModifierSource>>> HeroSourceProviders { get; } = new();

    /// <summary>Factor on the rune drop chances of data/runes.json (tests: 0 = never, large = always).</summary>
    public double RuneDropScale { get; set; } = 1.0;

    /// <summary>A hero's rune slots changed (net id); the owner of the world logs and saves.</summary>
    public event Action<int> RunesChanged;

    /// <summary>Stable id the hero state is saved under (PlayerInfo.PlayerId, else "net:&lt;id&gt;").</summary>
    public string HeroKey(int netId) => _buildOwnerIds.TryGetValue(netId, out var id) && !string.IsNullOrEmpty(id) ? id : $"net:{netId}";

    /// <summary>The rune slots of a hero (live object of the store).</summary>
    public HeroRunes RunesOf(int netId) => (Heroes ??= new HeroStore()).RunesOf(HeroKey(netId));

    IEnumerable<ModifierSource> HeroExtraSources(int netId)
    {
        var own = HeroProgressSources(netId); // 0.16 stages 38-39: learned skills and worn equipment (GameAuthority.HeroSkills.cs)
        if (HeroSourceProviders.Count == 0) return own;
        return own.Concat(HeroSourceProviders.SelectMany(p => p?.Invoke(netId) ?? Enumerable.Empty<ModifierSource>())).ToList();
    }

    /// <summary>One attribute of a hero through the pipeline (<paramref name="baseValue"/> null = the schema's base).</summary>
    public AttributeValue HeroValue(int netId, string attribute, double? baseValue = null) =>
        HeroStats.Evaluate(attribute, Tech?.Of(TeamOf(netId)), RunesOf(netId).Slots, baseValue, HeroExtraSources(netId));

    /// <summary>Total / base of a hero attribute (1 = unchanged).</summary>
    public double HeroFactor(int netId, string attribute) => HeroValue(netId, attribute).Factor;

    /// <summary>Damage a hero really takes ("Leben" and "Rüstung"); unchanged without runes.</summary>
    public float HeroDamageTaken(int netId, float amount) =>
        HeroStats.DamageTaken(amount, Tech?.Of(TeamOf(netId)), RunesOf(netId).Slots, HeroExtraSources(netId));

    /// <summary>Every hero attribute's total of a connected hero (logs, HeroRunesEvent).</summary>
    public Dictionary<string, double> HeroTotals(int netId)
    {
        _players.TryGetValue(netId, out var p);
        return HeroStats.Totals(Tech?.Of(TeamOf(netId)), RunesOf(netId).Slots, CombatRules.HeroWeapon(p?.Inventory).Damage, HeroExtraSources(netId));
    }

    // ---------------------------------------------------------------- commands

    bool HandleRunes(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case SocketRuneCommand c:
                SocketRune(netId, p, c);
                return true;
            case UnsocketRuneCommand c:
                UnsocketRune(netId, p, c.RuneSlot);
                return true;
            case DebugRuneCommand c:
                if (AllowDebugCommands) DebugRune(netId, p, c);
                return true;
            default:
                return false;
        }
    }

    void SocketRune(int netId, Player p, SocketRuneCommand c)
    {
        var stack = p.Inventory[c.InventorySlot];
        var runes = RunesOf(netId);
        if (stack.IsEmpty || !RuneRules.IsRune(stack.Item))
        {
            Sink?.Send(netId, new NoticeEvent(RuneRules.TextNotARune, true));
            SendRunes(netId);
            return;
        }
        int slot = c.RuneSlot < 0 ? runes.FirstFree() : c.RuneSlot;
        if (slot < 0)
        {
            Sink?.Send(netId, new NoticeEvent(RuneRules.TextNoFreeSlot, true));
            return;
        }
        if (slot >= runes.Count) return;
        string old = runes[slot];
        if (old == stack.Item) return;
        if (old != null && stack.Count > 1 && p.Inventory.SpaceFor(old) < 1)
        {
            Sink?.Send(netId, new NoticeEvent(TextInventoryFull, true));
            return;
        }
        p.Inventory.TakeOne(c.InventorySlot);
        if (old != null) p.Inventory.Add(old, 1);
        runes.SetSlot(slot, stack.Item);
        SyncInventory(netId, p);
        SendRunes(netId);
        Sink?.Send(netId, new NoticeEvent($"{RuneRules.TextSocketed}: {ItemDatabase.NameOf(stack.Item)}", false));
    }

    void UnsocketRune(int netId, Player p, int slot)
    {
        var runes = RunesOf(netId);
        string item = runes[slot];
        if (item == null) return;
        if (p.Inventory.SpaceFor(item) < 1)
        {
            Sink?.Send(netId, new NoticeEvent(RuneRules.TextInventoryFull, true));
            return;
        }
        p.Inventory.Add(item, 1);
        runes.SetSlot(slot, null);
        SyncInventory(netId, p);
        SendRunes(netId);
        Sink?.Send(netId, new NoticeEvent($"{RuneRules.TextRemoved}: {ItemDatabase.NameOf(item)}", false));
    }

    void DebugRune(int netId, Player p, DebugRuneCommand c)
    {
        string item = c.Item ?? RuneRules.RollLoot(CombatRng, Math.Clamp(c.Tier, 1, 10));
        if (!RuneRules.IsRune(item) || p.Inventory.Add(item, 1) > 0) return;
        SyncInventory(netId, p);
        Sink?.Send(netId, new ItemsGainedEvent(item, 1, null));
    }

    /// <summary>Sends the hero's slots and totals to its owner and raises <see cref="RunesChanged"/>.</summary>
    public void SendRunes(int netId)
    {
        if (!_players.ContainsKey(netId)) return;
        Sink?.Send(netId, new HeroRunesEvent(netId, RunesOf(netId).ToList(), HeroTotals(netId)));
        RunesChanged?.Invoke(netId);
    }

    void AddHeroes(WorldSnapshot snapshot) =>
        snapshot.Heroes = _players.Keys.OrderBy(id => id).Select(id => new HeroRunesEntry(id, RunesOf(id).ToList())).ToList();

    /// <summary>Tests: an enemy dies at once as if <paramref name="byNet"/> had slain it (loot and rune drop included). False if it is no enemy.</summary>
    public bool DebugKillEnemy(long unitId, int byNet)
    {
        var u = Units.Get(unitId);
        if (u == null || !CombatRules.IsHostile(u)) return false;
        KillUnit(u, 0, byNet);
        return true;
    }

    /// <summary>A rune a killed enemy drops (chance and tier from data/runes.json), or null. Deterministic per unit and world.</summary>
    string RuneDrop(Unit u)
    {
        if (u == null || !CombatRules.IsHostile(u) || RuneDropScale <= 0) return null;
        var rng = new Random(unchecked((int)(u.Id * 104729) ^ Changes.Seed ^ 0x52554e45));
        return RuneRules.RollDrop(u.Kind, rng, RuneDropScale);
    }
}
