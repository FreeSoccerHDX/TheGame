using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace Gnomeworks.Game;

// 0.52 trading ships, Godot-free: the hold (Boat.Hold), the trade trip (Boat.Trip), their numbers and texts, and the search
// for landing places at a settlement (DockSearch). The authority sails the trips in GameAuthority.ShipTrade.cs, the window is
// UI/ShipTradeWindow.cs. A trip trades by the rules of the hero (FactionRules.TradeRefusal, the same stock and price); it
// costs the time of the voyage and of the settlement's carriers between the shore and the hall.

/// <summary>What a trading ship does now.</summary>
public enum TripStage : byte
{
    /// <summary>Sails to its harbour.</summary>
    Home = 0,
    /// <summary>Lies at the harbour: cargo into the store, then it takes the goods of the next trip.</summary>
    Harbour = 1,
    /// <summary>Taking goods aboard (Left seconds).</summary>
    Loading = 2,
    /// <summary>Under way to the settlement.</summary>
    Out = 3,
    /// <summary>At the settlement's shore; the carriers are on their way (Left seconds).</summary>
    Trading = 4,
}

/// <summary>Order of a trading ship (Boat.Trip; saved and sent with the boat to its own clan).</summary>
public sealed class ShipTrip
{
    /// <summary>Settlement (-1 = none: only bring the cargo to the harbour).</summary>
    public int Faction { get; set; } = -1;
    /// <summary>Index of the offer and what it swaps (an offer that changed meanwhile ends the trip).</summary>
    public int Offer { get; set; }
    public string Give { get; set; } = "";
    public string Get { get; set; } = "";
    /// <summary>How often the offer is swapped per trip.</summary>
    public int Count { get; set; } = 1;
    /// <summary>A standing route: leaves again when it is back.</summary>
    public bool Repeat { get; set; }
    public TripStage Stage { get; set; }
    /// <summary>No further trip after this one (the settlement does not trade any more).</summary>
    public bool Ending { get; set; }
    /// <summary>Harbour (building id) and the water in front of it.</summary>
    public long Harbour { get; set; }
    public double HomeX { get; set; }
    public double HomeZ { get; set; }
    /// <summary>Landing place at the settlement.</summary>
    public double DockX { get; set; }
    public double DockZ { get; set; }
    /// <summary>Metres between the landing place and the hall.</summary>
    public double Shore { get; set; }
    /// <summary>On the way home from the settlement (or with cargo to unload), and what it got there.</summary>
    public bool Back { get; set; }
    public int Brought { get; set; }
    /// <summary>Length of the voyage one way (m; 0 = to be searched again).</summary>
    public double Length { get; set; }
    /// <summary>Seconds left of loading or trading.</summary>
    public double Left { get; set; }
    /// <summary>Seconds until the ship is back at its harbour (estimate; 0 = waits there).</summary>
    public double Eta { get; set; }
    /// <summary>"" or why it waits (German).</summary>
    public string Wait { get; set; } = "";
    /// <summary>Finished trips.</summary>
    public int Runs { get; set; }

    public ShipTrip Clone() => (ShipTrip)MemberwiseClone();
}

/// <summary>A settlement as the ships of one harbour see it (ShipReachEvent).</summary>
/// <param name="Known">The search is finished; false = still looking.</param>
/// <param name="Reached">There is a way over the water to (X, Z).</param>
/// <param name="Shore">Metres between the landing place and the hall.</param>
/// <param name="Length">Metres of the voyage one way.</param>
public sealed record ShipReach(int Faction, bool Known, bool Reached, double X, double Z, double Shore, double Length);

/// <summary>Numbers and German texts of the trading ships.</summary>
public static class ShipTradeRules
{
    /// <summary>Within this distance (m) of the launch point or landing place a ship lies there.</summary>
    public const double Near = 40;
    /// <summary>Seconds to take aboard: a basis and per piece.</summary>
    public const double LoadBase = 6, LoadPerPiece = 0.1;
    /// <summary>Seconds at the settlement: a basis and per metre between shore and hall (its carriers, there and back).</summary>
    public const double TradeBase = 15, TradePerMetre = 0.25;
    /// <summary>Seconds between two looks for missing goods, and between two tries when there is no way over the water.</summary>
    public const double LookEvery = 1, RetryEvery = 30;

    public const string TextUnknown = "Dein Held muss diese Siedlung erst besuchen";
    public const string TextGone = "Diese Siedlung gibt es nicht mehr";
    public const string TextNoHarbour = "Kein Hafen: die Ware bleibt an Bord";
    public const string TextNoReach = "Diese Siedlung ist mit dem Schiff nicht erreichbar";
    public const string TextTooMuch = "So viel passt nicht in den Laderaum";
    public const string TextNoCargo = "Der Laderaum ist leer";
    public const string TextStopped = "{0}: Handelsfahrt beendet, die Ware bleibt an Bord";
    public const string TextStoppedEmpty = "{0}: Handelsfahrt beendet";
    public const string TextScrapFull = "Erst die Ware ausladen: im Lager ist nicht genug Platz";
    public const string TextNoWay = "Kein Wasserweg";
    public const string TextNone = "Von deinem Hafen aus ist keine Siedlung mit dem Schiff erreichbar. Bau einen Hafen an einem anderen Gewässer oder handle mit deinem Helden.";
    public const string TextSearching = "Sucht Wasserwege zu den Siedlungen …";

    public static double LoadSeconds(int pieces) => LoadBase + Math.Max(0, pieces) * LoadPerPiece;
    public static double TradeSeconds(double shore) => TradeBase + Math.Max(0, shore) * TradePerMetre;
    public static double SailSeconds(BoatSpec s, double metres) => Math.Max(0, metres) / Math.Max(0.1, s.Speed);

    /// <summary>A whole trip in seconds: loading, there, trading, back.</summary>
    public static double TripSeconds(BoatSpec s, int pieces, double length, double shore) => LoadSeconds(pieces) + 2 * SailSeconds(s, length) + TradeSeconds(shore);

    /// <summary>Pieces in the hold.</summary>
    public static int Cargo(Boat b) => b?.Hold?.Sum(h => h.Count) ?? 0;

    /// <summary>Most swaps per trip: what goes there and what comes back (at a friend's price) must fit into the hold.</summary>
    public static int MostSwaps(BoatSpec s, FactionOffer o) =>
        o == null ? 0 : s.Hold / Math.Max(1, Math.Max(o.GiveCount, FactionRules.GetCount(o, FactionStance.Friendly)));

    /// <summary>Swaps that can be chosen for a trip: hold and the most the settlement ever has in stock at its level.</summary>
    public static int MostSwaps(BoatSpec s, FactionOffer o, FactionState f) => Math.Min(MostSwaps(s, o), FactionRules.MaxStock(o, f?.Level ?? 0));

    /// <summary>Why this clan's ships never trade there now, whatever the stock (null = they may): unknown, gone, hostile.</summary>
    public static string Refusal(FactionState s, int offer, int team)
    {
        if (s == null || s.Abandoned) return TextGone;
        if (s.Contacted?.Contains(team) != true) return TextUnknown;
        string why = FactionRules.TradeRefusal(s, offer, team);
        return why == FactionRules.TextNoStock ? null : why;
    }

    public static void Put(Boat b, string item, int count)
    {
        if (count <= 0) return;
        b.Hold ??= new List<ItemStack>();
        int i = b.Hold.FindIndex(h => h.Item == item);
        if (i < 0) b.Hold.Add(new ItemStack(item, count));
        else b.Hold[i] = new ItemStack(item, b.Hold[i].Count + count);
    }

    /// <summary>Takes up to <paramref name="count"/> out of the hold; returns how many.</summary>
    public static int Take(Boat b, string item, int count)
    {
        int i = b.Hold?.FindIndex(h => h.Item == item) ?? -1;
        if (i < 0 || count <= 0) return 0;
        int n = Math.Min(count, b.Hold[i].Count);
        if (n >= b.Hold[i].Count) b.Hold.RemoveAt(i);
        else b.Hold[i] = new ItemStack(item, b.Hold[i].Count - n);
        if (b.Hold.Count == 0) b.Hold = null;
        return n;
    }

    public static string CargoText(Boat b) => b?.Hold is { Count: > 0 } h ? string.Join(", ", h.Select(i => FactionRules.Amount(i.Item, i.Count))) : "leer";

    /// <summary>"1:05 min".</summary>
    public static string TimeText(double seconds)
    {
        int s = (int)Math.Ceiling(Math.Max(0, seconds));
        return $"{s / 60}:{s % 60:00} min";
    }

    /// <summary>What the ship does, for its panel ("Fährt nach Goldfurt"); <paramref name="site"/> = the settlement's name.</summary>
    public static string StageText(ShipTrip t, bool cargo, string site)
    {
        if (t == null) return "";
        if (t.Faction < 0) return "Bringt die Ware zum Hafen";
        return t.Stage switch
        {
            TripStage.Home => cargo ? $"Kommt aus {site} zurück" : "Fährt zum Hafen",
            TripStage.Harbour => $"Im Hafen, nächstes Ziel {site}",
            TripStage.Loading => $"Lädt Ware für {site}",
            TripStage.Out => $"Fährt nach {site}",
            _ => $"Handelt mit {site}",
        };
    }
}

/// <summary>
/// 0.52: where a ship can lie to trade with a settlement: navigable water around its hall. A lake beside the town and the
/// sea behind the hill are two places, so every water within <see cref="Radius"/> gives one (its point nearest to the hall),
/// the nearest first; which of them the ships of a harbour reach is the business of the route search. Runs in slices
/// (<see cref="Step"/>), as sampling the ground costs time.
/// </summary>
public sealed class DockSearch
{
    /// <summary>
    /// Farthest a landing place lies from the hall (m); carriers of the settlement bring the goods there, which takes its time
    /// (ShipTradeRules.TradePerMetre). Measured with MapPreview --trade: settlements lie on flat land away from the coast.
    /// </summary>
    public const double Radius = 1000;
    /// <summary>Waters smaller than this (m²) are ponds, unless they go on beyond the radius.</summary>
    public const double Pond = 8000;
    /// <summary>Most places kept per settlement.</summary>
    public const int Most = 4;
    /// <summary>Every second lattice point is looked at (m).</summary>
    const int Step2 = 2, CellSize = Step2 * WaterMap.Cell;

    readonly WaterMap _map;
    readonly double _x, _z;
    readonly float _depth;
    readonly int _n, _cx, _cz;
    readonly bool[] _open;
    int _at;

    /// <summary>Landing places, the nearest to the hall first (complete when <see cref="Done"/>).</summary>
    public List<(double X, double Z)> Docks { get; } = new();
    public bool Done { get; private set; }

    public DockSearch(WaterMap map, double x, double z, float minDepth, double radius = Radius)
    {
        (_map, _x, _z, _depth) = (map, x, z, minDepth);
        _n = (int)(radius / CellSize);
        (_cx, _cz) = (WaterMap.Index(x), WaterMap.Index(z));
        _open = new bool[(2 * _n + 1) * (2 * _n + 1)];
    }

    /// <summary>Looks at up to <paramref name="points"/> points; true when finished.</summary>
    public bool Step(int points)
    {
        int side = 2 * _n + 1;
        for (; _at < _open.Length && points > 0; _at++)
        {
            int i = _at % side - _n, j = _at / side - _n;
            if (i * i + j * j > _n * _n) continue;
            points--;
            _open[_at] = _map.Depth(_cx + i * Step2, _cz + j * Step2) >= _depth;
        }
        if (_at < _open.Length || Done) return Done;
        Collect(side);
        return Done = true;
    }

    public static List<(double X, double Z)> Run(WaterMap map, double x, double z, float minDepth, double radius = Radius)
    {
        var s = new DockSearch(map, x, z, minDepth, radius);
        while (!s.Step(4096)) { }
        return s.Docks;
    }

    void Collect(int side)
    {
        var seen = new bool[_open.Length];
        var found = new List<(double D, double X, double Z)>();
        var queue = new Queue<int>();
        for (int k = 0; k < _open.Length; k++)
        {
            if (!_open[k] || seen[k]) continue;
            seen[k] = true;
            queue.Enqueue(k);
            int cells = 0;
            bool edge = false;
            (double D, double X, double Z) near = (double.MaxValue, 0, 0);
            while (queue.Count > 0)
            {
                int q = queue.Dequeue(), i = q % side - _n, j = q / side - _n;
                cells++;
                double px = WaterMap.At(_cx + i * Step2), pz = WaterMap.At(_cz + j * Step2), d = Math.Sqrt((px - _x) * (px - _x) + (pz - _z) * (pz - _z));
                if (d < near.D && _map.Open(_cx + i * Step2, _cz + j * Step2, _depth)) near = (d, px, pz);
                if ((i * i + j * j) >= (_n - 1) * (_n - 1)) edge = true;
                for (int s = 0; s < 4; s++)
                {
                    int di = s == 0 ? 1 : s == 1 ? -1 : 0, dj = s == 2 ? 1 : s == 3 ? -1 : 0;
                    if (Math.Abs(i + di) > _n || Math.Abs(j + dj) > _n) continue;
                    int o = (j + dj + _n) * side + i + di + _n;
                    if (!_open[o] || seen[o] || _map.Depth(_cx + i * Step2 + di, _cz + j * Step2 + dj) < _depth) continue;
                    seen[o] = true;
                    queue.Enqueue(o);
                }
            }
            if (near.D < double.MaxValue && (edge || cells * (double)(CellSize * CellSize) >= Pond)) found.Add(near);
        }
        found.Sort((a, b) => a.D.CompareTo(b.D));
        for (int i = 0; i < found.Count && i < Most; i++) Docks.Add((found[i].X, found[i].Z));
    }
}
