using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.34 conquest: sieges of bandit camps and NPC settlements (GameAuthority.Conquest.cs runs them).
//
// Bandit camps (BanditCamp, saved in entities/factions.json "camps"): a palisade ring with tents and a campfire where
// the bandits of the camp live (their Unit.AnchorX/Z). A camp has CampHealth hit points: the Rammbock beats it with its
// BuildingDamage, soldiers with TroopCampFactor of their blow. At 0 it is destroyed for good: the remaining bandits
// flee (vanish), the camp leaves loot (CampLoot, an item pile at the fire) and stays as a burnt ruin; no new camp
// appears within CampSpacing of a ruin, and none at all for CampRespawnBlock world seconds after a destruction.
//
// NPC settlements: only a team at war with the faction (stance "feindlich"; FactionAction.War declares it) may ram
// their buildings (hall, store, houses; BuildingHealth each, lost health in FactionState.Damage by layout index).
// When every standing building is broken the settlement surrenders: it pays a tribute at once (SurrenderTribute),
// gets the stance "unterworfen" for that team (FactionState.Subjugated): no raids, trade as with friends, a tribute
// every TributeEveryTicks strategy ticks (TickTribute). The settlement is never removed; its buildings mend slowly.
//
// Siege target ids (Unit.Target of an order UnitOrder.Build): negative numbers that never clash with building ids.

/// <summary>0.34: a bandit camp (saved; the clients mirror it through the snapshot, CampsEvent and SiegeHitEvent).</summary>
public sealed class BanditCamp
{
    public int Id { get; set; }
    /// <summary>Centre of the camp (the campfire; the camp bandits' anchor).</summary>
    public double X { get; set; }
    public double Z { get; set; }
    /// <summary>Lost hit points (0 = whole).</summary>
    public float Damage { get; set; }
    /// <summary>Destroyed for good: a burnt ruin.</summary>
    public bool Destroyed { get; set; }
    /// <summary>World seconds of the destruction.</summary>
    public double DestroyedAt { get; set; }
    /// <summary>World seconds of the last blow (it mends only after a quiet while).</summary>
    public double LastHitAt { get; set; } = -1e9;
    /// <summary>World seconds from which the camp may raid (again).</summary>
    public double RaidAt { get; set; }

    public BanditCamp Clone() => (BanditCamp)MemberwiseClone();
}

/// <summary>0.34: rules, numbers and German texts of camp and settlement sieges.</summary>
public static class ConquestRules
{
    /// <summary>Hit points of a bandit camp (a ram needs about 50 s alone).</summary>
    public const float CampHealth = 900f;
    /// <summary>Radius of the camp's palisade ring (m); the camp's footprint for sieges is CampHalf around the fire.</summary>
    public const double CampRadius = 6.5;
    public const int CampHalf = 5;
    /// <summary>Soldiers (not rams) beat a camp with this share of their blow.</summary>
    public const float TroopCampFactor = 0.5f;
    /// <summary>Archers shoot at a camp from this share of their range.</summary>
    public const double ArcherCampRange = 0.6;
    /// <summary>No new bandit camp for this long (world seconds) after one was destroyed.</summary>
    public const double CampRespawnBlock = 3600;
    /// <summary>No new bandit camp within this distance of a camp or a ruin (as between living camps).</summary>
    public const double CampSpacing = 250;
    /// <summary>Camp bandits are the bandits whose home lies within this of the camp's centre.</summary>
    public const double CampMembers = 5;
    /// <summary>Camps and settlement buildings mend this share of their health every MendSeconds after MendDelay without blows.</summary>
    public const double MendDelay = 60, MendSeconds = 10;
    public const float MendShare = 0.02f;
    /// <summary>A subjugated settlement pays a tribute every this many strategy ticks (one tick a minute).</summary>
    public const int TributeEveryTicks = 5;
    /// <summary>Relation set by a declaration of war (feindlich).</summary>
    public const double WarRelation = -60;

    // ---------------------------------------------------------------- texts

    public const string TextCampGone = "Dieses Banditenlager ist bereits zerstört";
    public const string TextCampDestroyed = "Banditenlager zerstört! Die übrigen Banditen fliehen – die Beute liegt am Lagerfeuer.";
    public const string TextRamOnly = "Nur der Rammbock kann die Häuser einer Siedlung beschädigen";
    public const string TextNoHouse = "Hier steht kein Gebäude der Siedlung mehr";
    public const string TextWarButton = "Krieg erklären";
    public const string TextWarTooltip = "Erklärt dieser Siedlung den Krieg (Beziehung feindlich).\nDanach können eure Rammböcke ihre Häuser belagern;\nsind alle Gebäude zerstört, ergibt sich die Siedlung und zahlt Tribut.\nAchtung: feindliche Fraktionen handeln nicht und können euer Dorf überfallen.";

    public static string TextNotAtWar(string name) => $"Ihr seid nicht im Krieg mit {name} – erkläre im Siedlungsfenster den Krieg";
    public static string TextAlreadyWar(string name) => $"Ihr seid bereits im Krieg mit {name}";
    public static string TextSubjugated(string name) => $"{name} ist euch bereits unterworfen";
    public static string TextWarDeclared(string name) => $"Ihr habt {name} den Krieg erklärt – eure Rammböcke können die Siedlung jetzt belagern";
    public static string TextHouseBroken(string name) => $"Ein Gebäude von {name} ist zerstört";
    public static string TextSurrender(string name, string tribute) => $"{name} ergibt sich! Die Siedlung ist euch jetzt unterworfen und zahlt Tribut: {tribute}";
    public static string TextSurrenderOthers(string name, string team) => $"{name} hat sich {team} unterworfen";
    public static string TextTribute(string name, string tribute) => $"Tribut von {name}: {tribute}";

    // ---------------------------------------------------------------- target ids

    const long Base = 1_000_000_000_000L;

    /// <summary>Unit.Target of an order on camp <paramref name="camp"/>.</summary>
    public static long CampTarget(int camp) => -(Base + camp);

    /// <summary>Unit.Target of an order on building <paramref name="index"/> (of SettlementSite.Buildings) of settlement <paramref name="site"/>.</summary>
    public static long HouseTarget(int site, int index) => -(2 * Base + site * 1000L + index);

    /// <summary>True for a camp or settlement target id.</summary>
    public static bool IsSiegeTarget(long target) => target <= -Base;

    public static bool IsCampTarget(long target, out int camp)
    {
        long v = -target - Base;
        camp = (int)v;
        return target <= -Base && v < Base && v >= 0;
    }

    public static bool IsHouseTarget(long target, out int site, out int index)
    {
        long v = -target - 2 * Base;
        site = (int)(v / 1000);
        index = (int)(v % 1000);
        return target <= -2 * Base && v >= 0 && v < Base;
    }

    // ---------------------------------------------------------------- camps

    /// <summary>The camp's footprint for sieges (2 × CampHalf around the fire).</summary>
    public static Footprint CampFootprint(BanditCamp c) =>
        new((int)Math.Round(c.X) - CampHalf, (int)Math.Round(c.Z) - CampHalf, CampHalf * 2, CampHalf * 2);

    public static float CampLeft(BanditCamp c) => c == null ? 0f : Math.Max(0f, CampHealth - c.Damage);

    /// <summary>Look of a camp: 0 whole, 1 damaged, 2 badly damaged, 3 destroyed (ruin).</summary>
    public static int CampStage(BanditCamp c)
    {
        if (c == null || c.Destroyed) return 3;
        float share = c.Damage / CampHealth;
        return share < 1f / 3f ? 0 : share < 2f / 3f ? 1 : 2;
    }

    /// <summary>Tents of a camp (2 or 3, from its id).</summary>
    public static int Tents(BanditCamp c) => 2 + (c?.Id ?? 0) % 2;

    /// <summary>What a destroyed camp leaves (deterministic per camp and world seed).</summary>
    public static List<ItemStack> CampLoot(int campId, int seed)
    {
        var rng = new Random(unchecked(seed * 7349 + campId * 911 + 17));
        var list = new List<ItemStack>
        {
            new("item.gold_nugget", 4 + rng.Next(5)),
            new("item.hide", 2 + rng.Next(3)),
            new("item.flint", 3 + rng.Next(4)),
            new("item.bread", 3 + rng.Next(4)),
        };
        if (rng.NextDouble() < 0.5) list.Add(new ItemStack("item.iron_ore", 2 + rng.Next(3)));
        return list;
    }

    /// <summary>May a new camp appear at (x, z)? Not within CampSpacing of a camp or ruin, not within CampRespawnBlock of a destruction.</summary>
    public static bool CampAllowed(IEnumerable<BanditCamp> camps, double x, double z, double now)
    {
        foreach (var c in camps ?? Enumerable.Empty<BanditCamp>())
        {
            if (c.Destroyed && now - c.DestroyedAt < CampRespawnBlock && now >= c.DestroyedAt) return false;
            double dx = c.X - x, dz = c.Z - z;
            if (dx * dx + dz * dz < CampSpacing * CampSpacing) return false;
        }
        return true;
    }

    // ---------------------------------------------------------------- settlements

    /// <summary>Hit points of a settlement building ("hall", "store", "house").</summary>
    public static float BuildingHealth(string kind) => kind switch { "hall" => 500f, "store" => 300f, _ => 250f };

    /// <summary>Lost health of building <paramref name="index"/> of a settlement.</summary>
    public static float DamageOf(FactionState s, int index) => s?.Damage != null && s.Damage.TryGetValue(index, out float d) ? d : 0f;

    /// <summary>Health left of building <paramref name="index"/> (0 = broken).</summary>
    public static float Left(FactionState s, SettlementSite site, int index) =>
        site == null || index < 0 || index >= site.Buildings.Count ? 0f : Math.Max(0f, BuildingHealth(site.Buildings[index].Kind) - DamageOf(s, index));

    public static bool Broken(FactionState s, SettlementSite site, int index) => Left(s, site, index) <= 0.01f;

    /// <summary>Indexes (of SettlementSite.Buildings) of the buildings standing at the faction's level.</summary>
    public static IEnumerable<int> StandingIndexes(SettlementSite site, FactionState s)
    {
        if (site == null) yield break;
        int houses = FactionRules.LevelOf(s).Houses;
        for (int i = 0; i < site.Buildings.Count; i++)
        {
            var b = site.Buildings[i];
            if (b.Kind != "house" || b.MinHouses < houses) yield return i;
        }
    }

    public static bool IsStanding(SettlementSite site, FactionState s, int index) => StandingIndexes(site, s).Contains(index);

    /// <summary>Health of all standing buildings together, and their maximum.</summary>
    public static (float Left, float Max) SettlementHealth(SettlementSite site, FactionState s)
    {
        float left = 0f, max = 0f;
        foreach (int i in StandingIndexes(site, s))
        {
            max += BuildingHealth(site.Buildings[i].Kind);
            left += Left(s, site, i);
        }
        return (left, max);
    }

    /// <summary>Look of a settlement building: 0 whole, 1 damaged, 2 badly damaged, 3 broken.</summary>
    public static int BuildingStage(FactionState s, SettlementSite site, int index)
    {
        if (site == null || index < 0 || index >= site.Buildings.Count) return 0;
        float max = BuildingHealth(site.Buildings[index].Kind), left = Left(s, site, index);
        if (left <= 0.01f) return 3;
        float share = 1f - left / max;
        return share < 1f / 3f ? 0 : share < 2f / 3f ? 1 : 2;
    }

    /// <summary>The unbroken standing building of a settlement nearest to (x, z), or -1.</summary>
    public static int NearestStanding(SettlementSite site, FactionState s, double x, double z)
    {
        int best = -1;
        double bestD = double.MaxValue;
        foreach (int i in StandingIndexes(site, s))
        {
            if (Broken(s, site, i)) continue;
            double d = site.Buildings[i].Footprint.DistanceTo(x, z);
            if (d < bestD)
            {
                bestD = d;
                best = i;
            }
        }
        return best;
    }

    public static bool IsSubjugated(FactionState s, int team) => s?.Subjugated != null && s.Subjugated.ContainsKey(team);

    /// <summary>The tribute a settlement pays at once when it surrenders: gold by its level and two loads of its first offer's goods.</summary>
    public static List<ItemStack> SurrenderTribute(FactionState s)
    {
        var list = new List<ItemStack> { new("item.gold_nugget", 5 + 5 * Math.Max(0, s?.Level ?? 0)) };
        var o = FactionDatabase.Archetype(s?.Archetype)?.Offers?.FirstOrDefault();
        if (o != null)
        {
            if (o.Get == "item.gold_nugget") list[0] = new ItemStack(o.Get, list[0].Count + o.GetCount * 2);
            else list.Add(new ItemStack(o.Get, o.GetCount * 2));
        }
        return list;
    }

    /// <summary>The tribute a subjugated settlement pays every TributeEveryTicks ticks: one load of its first offer's goods (more per level).</summary>
    public static ItemStack? TickTribute(FactionState s)
    {
        var o = FactionDatabase.Archetype(s?.Archetype)?.Offers?.FirstOrDefault();
        if (o == null) return null;
        return new ItemStack(o.Get, o.GetCount * (1 + Math.Max(0, s.Level)));
    }

    /// <summary>"4 Brot, 10 Goldnuggets".</summary>
    public static string Text(IEnumerable<ItemStack> items) =>
        string.Join(", ", (items ?? Enumerable.Empty<ItemStack>()).Where(i => i.Count > 0).Select(i => FactionRules.Amount(i.Item, i.Count)));
}
