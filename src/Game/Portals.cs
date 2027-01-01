using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.37 portals ("Portal", building.portal, 3×3, 0.40: 6×3 with a walk-through gate, build menu "Dorf", age "Dorf"; authority: src/Net/PortalNetwork.cs).
//
// Travel: the hero clicks an own (or clan) portal; the window lists every other finished portal of the clan within the
// range (default 400 m, research raises it) sorted by distance, plus the portal's bound home portal ("Heimportal",
// reachable at ANY distance - that is what binding is for). A trip costs the fee from the village store of the portal's
// team (default 100 Nahrung by food value, 10 Stein, 50 Holz; research lowers it). The server checks everything
// (PortalCommand "travel") and moves the hero (PortalTravelEvent, also for guests: PlayerRespawned).
// Binding: "Als Heimportal binden" stores the target in Building.PortalHome (saved with the building; 0 = none), changeable
// any time ("bind" with Target 0 removes it).
// Other units: only by a manual order - selected workers or soldiers right-clicked onto the portal walk to it and step
// through to its Heimportal; each pays a quarter of the fee (UnitShare). Without a Heimportal the order is refused.
// Placement: never within EnemyRadius of an NPC settlement, a living bandit camp or a building of a clan at war with the
// builder. Portals can be destroyed (DefenseRules.Destructible); bandits within AttackRadius attack them, 0.38 also raiders
// of NPC factions hostile to the portal's team and wolves within AnimalAttackRadius (never neutral or friendly factions).
// 0.38: a unit's trip (Unit.PortalTrip) is saved; HomeProblem/UnitTripProblem name why units cannot travel.
// 0.40: PortalGate.cs (the gate, walking in, the warm-up before a hero's trip).
// 0.42: a portal has a name (Building.PortalName, PortalCommand "name"; empty = "Portal bei x / z"), its range grows with
// the building's level ("Ausbau", UpgradeRules: +RangePerLevel per step, own costs UpgradeCost), and the build preview
// shows how far the other portals are and whether they are in range (PlacementLinks).
public static class PortalRules
{
    public const string Portal = "building.portal";

    /// <summary>Range in metres without research (portals farther away cannot be chosen; the Heimportal always can).</summary>
    public const double BaseRange = 400;
    /// <summary>Research modifier: + % range ("portal.range").</summary>
    public const string KeyRange = "portal.range";
    /// <summary>Research modifier: % change of the fee ("portal.fee", negative = cheaper).</summary>
    public const string KeyFee = "portal.fee";
    /// <summary>The fee never drops below this share of the base fee.</summary>
    public const double MinFeeShare = 0.2;
    /// <summary>A worker or soldier sent through pays this share of the hero's fee (rounded up).</summary>
    public const double UnitShare = 0.25;
    /// <summary>No portal within this distance (m) of an NPC settlement, a bandit camp or a hostile clan's building.</summary>
    public const double EnemyRadius = 75;
    /// <summary>Bandits within this distance (m) of a portal attack it.</summary>
    public const double AttackRadius = 35;
    /// <summary>The hero may use a portal from this far from its footprint (m).</summary>
    public const double UseReach = 6;
    /// <summary>A unit sent through steps in when it is this close to the footprint (m).</summary>
    public const double UnitStepIn = 2.5;

    public const string TextNear = "Zu nah an einem fremden Dorf oder Lager – Portale brauchen {0} m Abstand ({1})";
    public const string TextNoHome = "Dieses Portal hat kein Heimportal – im Portalfenster „Als Heimportal binden“ wählen";
    public const string TextTooFar = "Das Ziel liegt außerhalb der Reichweite ({0} m)";
    public const string TextNotReady = "Das Portal ist noch nicht fertig";
    public const string TextGone = "Dieses Portal gibt es nicht mehr";
    public const string TextNotOwn = "Nur Portale deines Dorfes oder Clans";
    public const string TextMissing = "Dem Dorf fehlt für die Reise: {0}";
    public const string TextWalkCloser = "Geh näher an das Portal";
    /// <summary>0.38: the bound Heimportal was destroyed or removed.</summary>
    public const string TextHomeGone = "Das Heimportal gibt es nicht mehr – im Portalfenster ein anderes binden";
    /// <summary>0.38: the bound Heimportal is still a construction site.</summary>
    public const string TextHomeNotReady = "Das Heimportal ist noch nicht fertig";
    /// <summary>0.38: the units' way to the portal is blocked.</summary>
    public const string TextNoWay = "Kein Weg zum Portal – die Einheiten bleiben stehen";
    /// <summary>0.38: what the unit panel shows while a unit walks to a portal.</summary>
    public const string TextUnitTrip = "Geht durchs Portal";
    /// <summary>0.38: wild animals (wolves) attack a portal only this close (m; bandits: AttackRadius).</summary>
    public const double AnimalAttackRadius = 18;

    /// <summary>The base fee of one trip (Nahrung counts every food item by its food value).</summary>
    public static readonly IReadOnlyList<BuildCost> BaseFee = new List<BuildCost>
    {
        new() { Item = VillageRules.Food, Amount = 100 },
        new() { Item = "item.stone", Amount = 10 },
        new() { Item = "item.wood", Amount = 50 },
    };

    public static bool IsPortal(BuildingDef def) => def?.Id == Portal;
    public static bool IsPortal(Building b) => b != null && b.Def == Portal;

    /// <summary>Why a portal that is not Ready cannot be used: still a site, or wrecked.</summary>
    public static string NotReadyText(Building b) =>
        b.Construction == null && DefenseRules.Wrecked(b) ? string.Format(DefenseRules.TextWreckedRefused, "Das Portal") : TextNotReady;

    /// <summary>A finished portal that works (not a site, not below 20 %).</summary>
    public static bool Ready(Building b) => IsPortal(b) && b.Construction == null && !DefenseRules.Wrecked(b);

    /// <summary>
    /// Range in metres with the team's "portal.range" bonus (+ % of the base range) and, 0.42, the level of the portal
    /// (<see cref="RangePerLevel"/> per upgrade step; null = level 1).
    /// </summary>
    public static double Range(double rangeBonus, Building portal = null) =>
        BaseRange * Math.Max(0.1, 1 + rangeBonus / 100.0) + UpgradeRules.Tier(portal) * RangePerLevel;

    /// <summary>0.42: metres of range each upgrade step ("Ausbau") adds.</summary>
    public const double RangePerLevel = 250;

    /// <summary>0.42: materials of the upgrade to <paramref name="toLevel"/> (2 or 3): a portal is dear, level 3 takes iron.</summary>
    public static List<BuildCost> UpgradeCost(int toLevel)
    {
        var list = toLevel <= 2
            ? new List<BuildCost> { new() { Item = "item.planks", Amount = 40 }, new() { Item = "item.stone", Amount = 60 } }
            : new List<BuildCost> { new() { Item = "item.planks", Amount = 60 }, new() { Item = "item.stone", Amount = 90 }, new() { Item = IronRules.Bar, Amount = UpgradeBars } };
        return list;
    }

    /// <summary>0.42: iron bars of the upgrade to level 3.</summary>
    public const int UpgradeBars = 10;

    /// <summary>0.42: seconds of work of the upgrade to <paramref name="toLevel"/>.</summary>
    public static float UpgradeSeconds(int toLevel) => toLevel <= 2 ? 30f : 45f;

    /// <summary>0.42: "Reichweite +250 m" (the upgrade table: what the next level brings).</summary>
    public static string UpgradeEffect => $"Reichweite +{RangePerLevel:0} m";

    /// <summary>Factor of the fee with the team's "portal.fee" change (% , negative = cheaper), at least <see cref="MinFeeShare"/>.</summary>
    public static double FeeFactor(double feeChange) => Math.Max(MinFeeShare, 1 + feeChange / 100.0);

    /// <summary>The fee of one trip: the hero's (unit = false) or one worker's or soldier's (unit = true).</summary>
    public static List<BuildCost> Fee(double feeChange, bool unit = false)
    {
        double f = FeeFactor(feeChange) * (unit ? UnitShare : 1.0);
        return BaseFee.Select(c => new BuildCost { Item = c.Item, Amount = Math.Max(1, (int)Math.Ceiling(c.Amount * f - 1e-9)) }).ToList();
    }

    /// <summary>"100 Nahrung, 10 Stein, 50 Holz".</summary>
    public static string FeeText(IEnumerable<BuildCost> fee) => string.Join(", ", fee.Select(c => $"{VillageRules.Amount(c.Item, c.Amount)}"));

    /// <summary>What the store lacks of a fee ("40 Nahrung, 5 Stein"; empty = enough). <paramref name="count"/>(key) = the store.</summary>
    public static string Missing(IEnumerable<BuildCost> fee, Func<string, int> count) =>
        string.Join(", ", fee.Where(c => count(c.Item) < c.Amount).Select(c => $"{VillageRules.Amount(c.Item, c.Amount - count(c.Item))}"));

    public static double Distance(Building a, Building b)
    {
        var fa = a.GetFootprint();
        var fb = b.GetFootprint();
        double dx = fa.CenterX - fb.CenterX, dz = fa.CenterZ - fb.CenterZ;
        return Math.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>
    /// Why the portal <paramref name="from"/> cannot take the traveller to <paramref name="to"/> (null = it can).
    /// <paramref name="mayUse"/>(team) = the traveller may use things of that team. The bound Heimportal ignores the range.
    /// </summary>
    public static string TargetProblem(Building from, Building to, double range, Func<int, bool> mayUse)
    {
        if (from == null || to == null || !IsPortal(to) || !IsPortal(from)) return TextGone;
        if (to.Id == from.Id) return TextGone;
        if (!mayUse(VillageRules.TeamOf(to))) return TextNotOwn;
        if (!Ready(to)) return to.Construction == null && DefenseRules.Wrecked(to) ? string.Format(DefenseRules.TextWreckedRefused, "Das Zielportal") : TextNotReady; // 0.38
        if (from.PortalHome != to.Id && Distance(from, to) > range + 1e-6) return string.Format(TextTooFar, Math.Round(range));
        return null;
    }

    /// <summary>
    /// The choosable targets of a portal, nearest first: every other working portal the traveller may use within
    /// <paramref name="range"/>, and the bound Heimportal at any distance.
    /// </summary>
    public static List<(Building Portal, double Distance, bool Home)> Targets(Building from, IEnumerable<Building> all, double range, Func<int, bool> mayUse)
    {
        var list = new List<(Building, double, bool)>();
        if (from == null) return list;
        foreach (var b in all)
        {
            if (!IsPortal(b) || b.Id == from.Id) continue;
            if (TargetProblem(from, b, range, mayUse) != null) continue;
            list.Add((b, Distance(from, b), from.PortalHome == b.Id));
        }
        return list.OrderBy(t => t.Item2).ThenBy(t => t.Item1.Id).ToList();
    }

    /// <summary>The bound Heimportal if it still exists and works for the traveller, else null.</summary>
    public static Building Home(Building from, Func<long, Building> get, Func<int, bool> mayUse)
    {
        if (from == null || from.PortalHome == 0) return null;
        var home = get(from.PortalHome);
        return TargetProblem(from, home, double.MaxValue, mayUse) == null ? home : null;
    }

    /// <summary>
    /// 0.38: why units sent onto <paramref name="from"/> cannot travel to its Heimportal (null = they can): none bound, gone,
    /// not usable for the team, a site, below 20 %.
    /// </summary>
    public static string HomeProblem(Building from, Func<long, Building> get, Func<int, bool> mayUse)
    {
        if (from == null || from.PortalHome == 0) return TextNoHome;
        var home = get(from.PortalHome);
        if (!IsPortal(home) || home.Id == from.Id) return TextHomeGone;
        if (!mayUse(VillageRules.TeamOf(home))) return TextNotOwn;
        if (home.Construction != null) return TextHomeNotReady;
        if (DefenseRules.Wrecked(home)) return string.Format(DefenseRules.TextWreckedRefused, "Das Heimportal");
        return null;
    }

    /// <summary>
    /// 0.38: why units cannot step through <paramref name="portal"/> right now (null = they can): the portal is gone, a
    /// site or below 20 %, or its Heimportal does not work (<see cref="HomeProblem"/>).
    /// </summary>
    public static string UnitTripProblem(Building portal, Func<long, Building> get, Func<int, bool> mayUse)
    {
        if (!IsPortal(portal)) return TextGone;
        if (portal.Construction != null) return TextNotReady;
        if (DefenseRules.Wrecked(portal)) return string.Format(DefenseRules.TextWreckedRefused, "Das Portal");
        return HomeProblem(portal, get, mayUse);
    }

    /// <summary>Places in front of a portal where travellers arrive: five side by side, three rows.</summary>
    public const int ArrivalSlots = 15;
    /// <summary>0.40: places beside the middle of the gate, the middle itself first (before 0.40 the first one was 1.8 m aside).</summary>
    static readonly int[] ArrivalLanes = { 0, 1, -1, 2, -2 };

    /// <summary>
    /// Where a traveller arrives: in front of the portal (0.39: its front side, turned with it; <paramref name="rotation"/> =
    /// the side used instead when the front is covered). 0.40: slot 0 is exactly before the middle of the gate, the
    /// next ones beside it, then the rows behind.
    /// </summary>
    public static (double X, double Z) Arrival(Building to, int slot = 0, int rotation = -1)
    {
        var f = to.GetFootprint();
        var (dx, dz) = MineRules.Front(rotation >= 0 ? rotation : to.Rotation);
        int i = Math.Max(0, slot) % ArrivalSlots;
        double side = ArrivalLanes[i % ArrivalLanes.Length] * 0.9;
        double o = (dx != 0 ? f.W : f.D) * 0.5 + 1.2 + (i / ArrivalLanes.Length) * 0.9;
        return (f.CenterX + dx * o - dz * side, f.CenterZ + dz * o + dx * side);
    }

    /// <summary>
    /// Why a portal of <paramref name="team"/> may not stand on footprint <paramref name="f"/> (null = it may): an NPC
    /// settlement (not abandoned), a living bandit camp or a building of a clan at war with the team within
    /// <see cref="EnemyRadius"/>. Shared by the authority and the build preview.
    /// </summary>
    public static string NearProblem(Footprint f, int team, IEnumerable<SettlementSite> sites, Func<int, bool> abandoned,
        IEnumerable<BanditCamp> camps, IEnumerable<Building> buildings, Func<int, int, bool> atWar, Func<int, string> teamName)
    {
        double r = EnemyRadius;
        string Near(string what) => string.Format(TextNear, Math.Round(r), what);
        foreach (var site in sites ?? Enumerable.Empty<SettlementSite>())
        {
            if (abandoned != null && abandoned(site.Id)) continue;
            if (f.DistanceTo(site.X, site.Z) < site.Radius + r) return Near(site.Name);
        }
        foreach (var camp in camps ?? Enumerable.Empty<BanditCamp>())
            if (!camp.Destroyed && f.DistanceTo(camp.X, camp.Z) < r) return Near("Banditenlager");
        if (atWar != null)
            foreach (var b in buildings ?? Enumerable.Empty<Building>())
            {
                int other = VillageRules.TeamOf(b);
                if (other == team || !atWar(team, other)) continue;
                if (b.GetFootprint().DistanceTo(f.CenterX, f.CenterZ) < r) return Near($"Clan „{teamName?.Invoke(other) ?? other.ToString()}“");
            }
        return null;
    }

    /// <summary>Short name of a portal for lists: its name (0.42), else "Portal bei 120 / -40".</summary>
    public static string Label(Building b)
    {
        if (!string.IsNullOrEmpty(b?.PortalName)) return b.PortalName;
        return PlaceLabel(b);
    }

    /// <summary>0.42: "Portal bei 120 / -40" (the default name, also the hint under a given name).</summary>
    public static string PlaceLabel(Building b)
    {
        var f = b.GetFootprint();
        return $"Portal bei {Math.Round(f.CenterX):0} / {Math.Round(f.CenterZ):0}";
    }

    // ---------------------------------------------------------------- 0.42 names

    /// <summary>0.42: longest portal name.</summary>
    public const int MaxNameLength = 24;
    public const string TextNameHint = "Name des Portals";

    /// <summary>0.42: trimmed name without control characters, at most <see cref="MaxNameLength"/> characters; "" = no name.</summary>
    public static string CleanName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var s = new string(name.Where(ch => !GameJson.IsInvisible(ch)).ToArray()).Trim();
        while (s.Contains("  ")) s = s.Replace("  ", " ");
        return s.Length > MaxNameLength ? s[..MaxNameLength].TrimEnd() : s;
    }

    // ---------------------------------------------------------------- 0.42 placement preview

    /// <summary>0.42: how a portal about to be placed relates to an existing one.</summary>
    public enum LinkState { Both, OnlyThere, TooFar }

    /// <summary>0.42: one existing portal seen from a portal about to be placed.</summary>
    public readonly record struct PlacementLink(Building Portal, double Distance, LinkState State);

    /// <summary>
    /// 0.42: the other portals the traveller may use, nearest first (at most <paramref name="max"/>), seen from a new portal
    /// on <paramref name="f"/> with range <paramref name="newRange"/> (level 1): Both = in range both ways, OnlyThere = only
    /// the other (upgraded) one reaches this far, TooFar = neither. <paramref name="rangeOf"/> = the range of an existing portal.
    /// </summary>
    public static List<PlacementLink> PlacementLinks(Footprint f, IEnumerable<Building> all, double newRange, Func<Building, double> rangeOf,
        Func<int, bool> mayUse, int max = 4)
    {
        var list = new List<PlacementLink>();
        foreach (var b in all ?? Enumerable.Empty<Building>())
        {
            if (!IsPortal(b) || !mayUse(VillageRules.TeamOf(b))) continue;
            var bf = b.GetFootprint();
            double dx = bf.CenterX - f.CenterX, dz = bf.CenterZ - f.CenterZ, d = Math.Sqrt(dx * dx + dz * dz);
            var state = d <= newRange + 1e-6 ? LinkState.Both : d <= rangeOf(b) + 1e-6 ? LinkState.OnlyThere : LinkState.TooFar;
            list.Add(new PlacementLink(b, d, state));
        }
        return list.OrderBy(l => l.Distance).ThenBy(l => l.Portal.Id).Take(Math.Max(0, max)).ToList();
    }

    public const string TextLinkBoth = "in Reichweite";
    public const string TextLinkThere = "nur von dort erreichbar";
    public const string TextLinkFar = "zu weit";

    public static string LinkText(LinkState s) => s switch { LinkState.Both => TextLinkBoth, LinkState.OnlyThere => TextLinkThere, _ => TextLinkFar };

    /// <summary>
    /// 0.42: the text at the cursor while placing a portal: "Reichweite 400 m" and one line per nearest portal
    /// ("Waldsee: 320 m – in Reichweite"); with none "Erstes Portal – Reichweite 400 m".
    /// </summary>
    public static string PlacementText(IReadOnlyList<PlacementLink> links, double newRange)
    {
        if (links == null || links.Count == 0) return $"Erstes Portal – Reichweite {Math.Round(newRange):0} m";
        var lines = new List<string> { $"Portal-Reichweite {Math.Round(newRange):0} m (Ausbau: mehr)" };
        foreach (var l in links) lines.Add($"{Label(l.Portal)}: {Math.Round(l.Distance):0} m – {LinkText(l.State)}");
        return string.Join("\n", lines);
    }
}
