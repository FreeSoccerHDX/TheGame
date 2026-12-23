using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.39 payments (Godot-free; used by the authority, every window and the tests): what a building, an upgrade, a worker
// or a soldier costs is paid from the village stockpile first, the rest from the BACKPACK of the player who orders it
// (the bag slots; never the weapon and tool slots, Inventory.Gear). An upgrade also counts what already lies in the
// building's own storage. One place for "can it be paid", "who pays what" and the text of what is missing, so a button,
// its table and the authority always say the same: "Es fehlt: 2 Bogen (0 im Lager, 1 im Rucksack)".

/// <summary>0.39: one item of a payment and where it comes from (Own = the upgraded building's storage).</summary>
public readonly record struct PayPart(string Item, int Amount, int FromOwn, int FromStock, int FromPack);

/// <summary>0.39: the places a payment may use; each function gives the count of an item there (null = place not used).</summary>
public sealed class PaySource
{
    readonly Func<string, int> _stock, _pack, _own;

    public PaySource(Func<string, int> stock, Func<string, int> pack, Func<string, int> own = null) => (_stock, _pack, _own) = (stock, pack, own);

    /// <summary>The stockpile of a team, the backpack of a player and (upgrades) the building's own storage.</summary>
    public static PaySource Of(VillageStore village, int team, Inventory backpack, Building own = null) => new(
        item => village?.Count(team, item) ?? 0,
        backpack == null ? null : item => PayRules.PackCount(backpack, item),
        own == null ? null : item => PayRules.OwnCount(own, item));

    public int Stock(string item) => Math.Max(0, _stock?.Invoke(item) ?? 0);
    public int Pack(string item) => Math.Max(0, _pack?.Invoke(item) ?? 0);
    public int Own(string item) => Math.Max(0, _own?.Invoke(item) ?? 0);

    /// <summary>Everything that may be used for the payment (cost tables).</summary>
    public int Have(string item) => (int)Math.Min(int.MaxValue, (long)Stock(item) + Pack(item) + Own(item));

    /// <summary>"0 im Lager, 1 im Rucksack" (the building's storage only when something lies there).</summary>
    public string Places(string item)
    {
        string text = $"{Stock(item)} im Lager";
        if (Own(item) > 0) text += $", {Own(item)} im Gebäude";
        return _pack == null ? text : text + $", {Pack(item)} im Rucksack";
    }
}

/// <summary>0.39: payment rules (see the file header).</summary>
public static class PayRules
{
    /// <summary>First words of every "something is missing" message.</summary>
    public const string TextMissing = "Es fehlt";
    /// <summary>Where the costs come from (windows, tooltips).</summary>
    public const string TextSources = "zuerst aus dem Dorflager, der Rest aus deinem Rucksack";

    /// <summary>Count of an item in the bag slots (never the gear slots); Nahrung = the points of the food in the bag.</summary>
    public static int PackCount(Inventory bag, string item)
    {
        if (bag == null || string.IsNullOrEmpty(item)) return 0;
        if (item != VillageRules.Food) return bag.Count(item);
        long sum = 0;
        for (int i = 0; i < bag.SlotCount; i++)
            if (!bag[i].IsEmpty) sum += (long)VillageRules.FoodValue(bag[i].Item) * bag[i].Count;
        return (int)Math.Min(sum, int.MaxValue);
    }

    /// <summary>Count of an item in a building's own storage slots (0 for buildings without).</summary>
    public static int OwnCount(Building b, string item)
    {
        if (b?.Storage == null || string.IsNullOrEmpty(item) || BuildingDatabase.Get(b.Def) is not { StorageSlots: > 0 }) return 0;
        return b.Storage.Where(s => s != null && s.Item == item && s.Count > 0).Sum(s => s.Count);
    }

    /// <summary>A cost with every item once (amounts added up), without empty entries.</summary>
    static List<(string Item, int Amount)> Sum(IEnumerable<BuildCost> cost)
    {
        var list = new List<(string Item, int Amount)>();
        foreach (var c in cost ?? Enumerable.Empty<BuildCost>())
        {
            if (c == null || string.IsNullOrEmpty(c.Item) || c.Amount <= 0) continue;
            int i = list.FindIndex(x => x.Item == c.Item);
            if (i < 0) list.Add((c.Item, c.Amount));
            else list[i] = (c.Item, list[i].Amount + c.Amount);
        }
        return list;
    }

    /// <summary>Who pays what: the building's own storage, the stockpile, then the backpack; null when anything is missing (all or nothing).</summary>
    public static List<PayPart> Plan(IEnumerable<BuildCost> cost, PaySource from)
    {
        var plan = new List<PayPart>();
        foreach (var (item, amount) in Sum(cost))
        {
            int own = Math.Min(from?.Own(item) ?? 0, amount);
            int stock = Math.Min(from?.Stock(item) ?? 0, amount - own);
            int pack = amount - own - stock;
            if (pack > (from?.Pack(item) ?? 0)) return null;
            plan.Add(new PayPart(item, amount, own, stock, pack));
        }
        return plan;
    }

    public static bool CanPay(IEnumerable<BuildCost> cost, PaySource from) => Sum(cost).All(c => (from?.Have(c.Item) ?? 0) >= c.Amount);

    /// <summary>How often the cost can be paid in a row (at most <paramref name="max"/>).</summary>
    public static int Times(IEnumerable<BuildCost> cost, PaySource from, int max)
    {
        int n = Math.Max(0, max);
        foreach (var (item, amount) in Sum(cost)) n = Math.Min(n, (from?.Have(item) ?? 0) / amount);
        return n;
    }

    /// <summary>"2 Bogen (0 im Lager, 1 im Rucksack), 10 Holz (5 im Lager, 0 im Rucksack)" of what is missing; empty = nothing.</summary>
    public static string MissingList(IEnumerable<BuildCost> cost, PaySource from) => string.Join(", ", Sum(cost)
        .Where(c => from.Have(c.Item) < c.Amount)
        .Select(c => $"{c.Amount - from.Have(c.Item)} {VillageRules.NameOf(c.Item)} ({from.Places(c.Item)})"));

    /// <summary>0.49: "14 Äste (0 im Lager, 1 im Rucksack)": what is missing to pay a cost <paramref name="times"/> times (a drawn line); null = nothing.</summary>
    public static string ShortText(IEnumerable<BuildCost> cost, PaySource from, int times)
    {
        string list = MissingList(Sum(cost).Select(c => new BuildCost { Item = c.Item, Amount = c.Amount * times }), from);
        return list.Length == 0 ? null : list;
    }

    /// <summary>"Es fehlt: 2 Bogen (0 im Lager, 1 im Rucksack)", or null when the cost can be paid.</summary>
    public static string Missing(IEnumerable<BuildCost> cost, PaySource from)
    {
        string list = MissingList(cost, from);
        return list.Length == 0 ? null : $"{TextMissing}: {list}";
    }

    /// <summary>Adds the parts of one payment to a running sum, every item once.</summary>
    public static void Merge(List<PayPart> sum, IEnumerable<PayPart> parts)
    {
        foreach (var p in parts ?? Enumerable.Empty<PayPart>())
        {
            int i = sum.FindIndex(x => x.Item == p.Item);
            if (i < 0) sum.Add(p);
            else sum[i] = new PayPart(p.Item, sum[i].Amount + p.Amount, sum[i].FromOwn + p.FromOwn, sum[i].FromStock + p.FromStock, sum[i].FromPack + p.FromPack);
        }
    }

    /// <summary>"3 Äste je Meter · aus Lager: 75 · Rucksack: 0" of a building to be placed (<paramref name="per"/> = "Meter", "Feld" of something drawn, null = the whole building); several items one after another.</summary>
    public static string SourceText(IEnumerable<BuildCost> cost, PaySource from, string per = null)
    {
        var items = Sum(cost);
        string unit = per != null ? $" je {per}" : "";
        if (items.Count == 0) return "Kostet nichts";
        if (items.Count == 1) return $"{items[0].Amount} {VillageRules.NameOf(items[0].Item)}{unit} · aus Lager: {from.Stock(items[0].Item)} · Rucksack: {from.Pack(items[0].Item)}";
        return (per != null ? $"Je {per}: " : "") + string.Join(" · ", items.Select(c => $"{c.Amount} {VillageRules.NameOf(c.Item)} (Lager {from.Stock(c.Item)}, Rucksack {from.Pack(c.Item)})"));
    }

    /// <summary>"12 Äste aus dem Lager, 3 Äste aus dem Rucksack" for a cost paid <paramref name="times"/> times (as far as it can be paid).</summary>
    public static string PaidText(IEnumerable<BuildCost> cost, PaySource from, int times)
    {
        var parts = new List<string>();
        foreach (var (item, amount) in Sum(cost))
        {
            int all = amount * times, stock = Math.Min(all, from.Stock(item)), pack = all - stock;
            if (stock > 0) parts.Add($"{stock} {VillageRules.NameOf(item)} {TextFromStock}");
            if (pack > 0) parts.Add($"{pack} {VillageRules.NameOf(item)} {TextFromPack}");
        }
        return string.Join(", ", parts);
    }

    public const string TextFromStock = "aus dem Lager", TextFromPack = "aus dem Rucksack";

    /// <summary>
    /// Takes a part out of the backpack. Nahrung takes whole food items, the cheapest first; what the last one is worth
    /// more than needed is <paramref name="change"/> (the caller puts it into the stockpile). Returns the amount covered.
    /// </summary>
    public static int TakeFromPack(Inventory bag, string item, int amount, out int change)
    {
        change = 0;
        if (bag == null || amount <= 0 || string.IsNullOrEmpty(item)) return 0;
        if (item != VillageRules.Food) return bag.Remove(item, amount);
        int left = amount;
        var foods = Enumerable.Range(0, bag.SlotCount).Where(i => !bag[i].IsEmpty && VillageRules.IsFood(bag[i].Item))
            .Select(i => bag[i].Item).Distinct().OrderBy(VillageRules.FoodValue).ThenBy(i => i, StringComparer.Ordinal).ToList();
        foreach (var food in foods)
        {
            if (left <= 0) break;
            int value = VillageRules.FoodValue(food);
            left -= bag.Remove(food, (left + value - 1) / value) * value;
        }
        if (left < 0) change = -left;
        return amount - Math.Max(0, left);
    }
}

/// <summary>0.39: what a worker sent to a site by hand does with the load in his hands (GameAuthority.Builders39.cs).</summary>
public static class BuilderLoadRules
{
    /// <summary>The store is "near" when the way over it is at most this much longer than the straight way to the site (m).</summary>
    public const double MaxDetour = 25;

    /// <summary>True: first to the store (near, room for the whole load); false: the load is put down beside the site.</summary>
    public static bool StoreFirst(double toStore, double storeToSite, double direct, int free, int load) =>
        free >= load && toStore + storeToSite - direct <= MaxDetour;
}
