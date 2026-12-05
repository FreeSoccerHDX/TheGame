using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// Research 0.15 (roadmap stage 37): research costs are paid from the village stockpile first and the
// rest from the inventory of the player who starts the research (refunds go into the stockpile), the
// age advances can be shortened for the automated tests (AgeTimeScale), and the effect hooks of the new
// modifier keys (TechRules.Key*): production speed of mill and machines, tool durability, tower range
// and damage, effective hit points of walls/gates/towers, the hero's weapon damage, training speed.
public sealed partial class GameAuthority
{
    /// <summary>Speed factor of age advances only (tests: the tours and MP tests set 12 so a 5-minute age takes 25 s). 1 in a real game.</summary>
    public double AgeTimeScale { get; set; } = 1.0;

    readonly Dictionary<int, double> _toolWearCarry = new();

    // ---------------------------------------------------------------- costs

    /// <summary>
    /// Takes a research cost: per entry first from the team's stockpile, the rest from the sender's
    /// inventory (TechRules.PaymentPlan); nothing is taken if anything is missing. No stockpile (rule tests
    /// without a village) = free, like before.
    /// </summary>
    bool ResearchTrySpend(int netId, int team, IReadOnlyCollection<BuildCost> cost)
    {
        if (Village == null) return true;
        _players.TryGetValue(netId, out var p);
        var plan = TechRules.PaymentPlan(cost, item => Village.Count(team, item), item => p?.Inventory.Count(item) ?? 0);
        if (plan == null) return false;
        bool fromHero = false;
        foreach (var (item, fromStock, hero) in plan)
        {
            if (fromStock > 0) Village.Take(team, item, fromStock);
            if (hero > 0 && p != null)
            {
                p.Inventory.Remove(item, hero);
                fromHero = true;
            }
        }
        if (plan.Count > 0) SyncVillage(team, plan.Select(x => x.Item).ToArray());
        if (fromHero) SyncInventory(netId, p);
        return true;
    }

    /// <summary>DebugHeroItemsCommand (tests): items into or out of the sender's inventory.</summary>
    void DebugHeroItems(int netId, DebugHeroItemsCommand c)
    {
        if (!_players.TryGetValue(netId, out var p) || string.IsNullOrEmpty(c.Item) || ItemDatabase.Get(c.Item) == null || c.Count == 0 || Math.Abs(c.Count) > 10000) return;
        if (c.Count > 0) p.Inventory.Add(c.Item, Math.Min(c.Count, p.Inventory.SpaceFor(c.Item)));
        else p.Inventory.Remove(c.Item, -c.Count);
        SyncInventory(netId, p);
    }

    // ---------------------------------------------------------------- effect hooks

    /// <summary>Work speed factor of a production building of its team ("production.speed": mill, saw, furnace …).</summary>
    public double ProductionFactor(Building b) => b == null ? 1.0 : ModifierFactor(VillageRules.TeamOf(b), TechRules.KeyProduction) * WorkAuraOf(b); // 0.16: hero auras

    /// <summary>
    /// Strikes that really wear a tool ("tool.durability"): strikes / factor; the fraction carries over per
    /// team, so +50 % makes every tool of the team last 1.5 times as long on average. Same strikes without research.
    /// </summary>
    public int ToolStrikes(int team, int strikes)
    {
        if (strikes <= 0) return strikes;
        double f = ModifierFactor(team, TechRules.KeyToolDurability);
        if (Math.Abs(f - 1.0) < 1e-9) return strikes;
        double acc = _toolWearCarry.GetValueOrDefault(team) + strikes / f;
        int n = (int)Math.Floor(acc + 1e-9);
        _toolWearCarry[team] = acc - n;
        return n;
    }

    /// <summary>Range of a watchtower of the team ("tower.range").</summary>
    public double TowerRange(Building tower, double baseRange) => baseRange * ModifierFactor(VillageRules.TeamOf(tower), TechRules.KeyTowerRange);

    /// <summary>Arrow damage of a watchtower of the team ("tower.damage").</summary>
    public float TowerDamage(Building tower, float baseDamage) => (float)(baseDamage * ModifierFactor(VillageRules.TeamOf(tower), TechRules.KeyTowerDamage));

    /// <summary>Damage a wall, gate or tower really takes ("wall.health": more effective hit points); other buildings unchanged.</summary>
    public float WallDamage(Building b, BuildingDef def, float amount) =>
        def?.Defense == null ? amount : (float)(amount / ModifierFactor(VillageRules.TeamOf(b), TechRules.KeyWallHealth));

    /// <summary>Weapon damage of a hero ("hero.damage" of the player's team).</summary>
    public float HeroDamage(int netId, float baseDamage) => (float)HeroValue(netId, HeroStats.Damage, baseDamage).Total; // 0.16: modifier pipeline (research + runes)
}
