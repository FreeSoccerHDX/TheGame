using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.46 (plan43, package C) Bohrturm and finite deposits, rules in src/Game/Drill46.cs. The drill runs as a mine
// (GameAuthority.Mine.cs: workers inside, loads, storage, distant simulation); here: where it may stand, its speed
// (research, electricity from the Dampfzeit on), what is left in the ground (OreDug, shared by mines and drills), the
// refresh research, and the explored area each player needs for the build preview (OreSeenEvent).
public sealed partial class GameAuthority
{
    /// <summary>What was dug out of each area (authority only; saved in entities/oredug.json).</summary>
    public OreDug OreDug { get; set; } = new();
    /// <summary>World option "Vorkommen" (WorldConfig.OreDeposits; DepositRules).</summary>
    public int OreDeposits { get; set; } = DepositRules.DefaultOption;

    double _drillScan, _depositScan;
    /// <summary>Seconds between two looks at which drills run, and between two steps of the refresh research.</summary>
    const double DrillScanSeconds = 1, DepositScanSeconds = 60;

    /// <summary>The site of a drill for this clan (DrillRules.Site with the clan's research, explored area and gold finds).</summary>
    public DrillSite DrillSiteAt(int team, Footprint f) => DrillRules.Site(Changes?.Seed ?? 0, f, GroundAt,
        OreExplored.IsExplored(team, f.CenterX, f.CenterZ), NearGold(f), Modifier(team, DrillRules.KeySurvey) > 0, Modifier(team, DrillRules.KeyGold) > 0);

    /// <summary>Gold deposits of the chunks around a footprint (Site asks for the explored one under it only).</summary>
    IEnumerable<OreSpot> NearGold(Footprint f)
    {
        var (cx, cz) = OreMapRules.ChunkOf(f.CenterX, f.CenterZ);
        return OreDepositIn(cx, cz) is { } s ? new[] { s } : Array.Empty<OreSpot>();
    }

    /// <summary>Why this clan may not put a drill there; null = it may, or it is no drill.</summary>
    string DrillPlacementProblem(BuildingDef def, Footprint f, int team)
    {
        if (!DrillRules.IsDrill(def)) return null;
        var site = DrillSiteAt(team, f);
        return site.Problem ?? (OreDug.Left(f.CenterX, f.CenterZ, VeinRules.ItemOf(site.Kind), OreDeposits) < 1 ? DrillRules.TextEmpty : null);
    }

    /// <summary>The ore of a mine or drill is used up in its area.</summary>
    bool OreEmpty(Building b, BuildingDef def, VeinKind kind)
    {
        if (VeinRules.ItemOf(kind) is not { } item) return false;
        var f = b.GetFootprint(def);
        return OreDug.Left(f.CenterX, f.CenterZ, item, OreDeposits) < 1;
    }

    /// <summary>A drill whose deposit is used up.</summary>
    bool DrillEmpty(Building b, BuildingDef def) => DrillRules.IsDrill(def) && MineVein(b).Kind == VeinKind.None;

    /// <summary>A load leaves the ground: how many of <paramref name="n"/> were still there (stone never ends); notes what is left for the window.</summary>
    int TakeOre(Building b, BuildingDef def, string item, int n)
    {
        var f = b.GetFootprint(def);
        int got = OreDug.Take(f.CenterX, f.CenterZ, item, n, OreDeposits);
        ShowOreLeft(b, def);
        return got;
    }

    void ShowOreLeft(Building b, BuildingDef def)
    {
        var f = b.GetFootprint(def);
        int? left = OreDug.Percent(f.CenterX, f.CenterZ, VeinRules.ItemOf(MineRules.Vein(def.Mine, Changes?.Seed ?? 0, b, def).Kind), OreDeposits);
        if (left == b.OreLeft) return;
        b.OreLeft = left;
        MarkBuildingDirty(b);
    }

    /// <summary>Speed of a drill over its basic rate: research, and electricity from the Dampfzeit on; 1 for mines.</summary>
    public double DrillSpeed(Building b, BuildingDef def) =>
        !DrillRules.IsDrill(def) ? 1 : ModifierFactor(VillageRules.TeamOf(b), DrillRules.KeySpeed) * (DrillPowered(VillageRules.TeamOf(b)) ? PowerSpeed(b) : 1);

    bool DrillPowered(int team) => TechRules.AgeIndex(Tech?.Of(team)) >= TechDatabase.AgeIndex(DrillRules.PowerAge);

    /// <summary>Items one trip of a miner brings out.</summary>
    int MineLoad(BuildingDef def, int team) => DrillRules.IsDrill(def) ? DrillRules.Load : WorkerCarryCapacity(team);

    void TickDrill46(double dt)
    {
        _drillScan -= dt;
        _depositScan -= dt;
        if (_drillScan <= 0 && Buildings != null)
        {
            _drillScan = DrillScanSeconds;
            HashSet<long> busy = null;
            foreach (var b in Buildings.All)
            {
                var def = BuildingDatabase.Get(b.Def);
                if (!DrillRules.IsDrill(def) || b.Construction != null) continue;
                busy ??= Units == null ? new() : Units.All.Where(u => u.Activity == UnitActivity.Inside && u.Order == UnitOrder.Work && u.Home == 0).Select(u => u.Target).ToHashSet();
                bool runs = busy.Contains(b.Id), power = runs && DrillPowered(VillageRules.TeamOf(b));
                if (runs == b.Drilling && power == (b.Food?.Working == true)) continue;
                b.Drilling = runs;
                (b.Food ??= new FoodState()).Working = power; // only then it draws power (PowerRules.ConsumerActive)
                MarkBuildingDirty(b);
            }
        }
        if (_depositScan <= 0)
        {
            RefreshDeposits(DepositScanSeconds);
            _depositScan = DepositScanSeconds;
        }
    }

    /// <summary>"Vorkommen auffrischen": the dug areas a clan with the research has explored fill up again (<paramref name="seconds"/> of game time).</summary>
    public void RefreshDeposits(double seconds)
    {
        if (OreDug.Count == 0 || Tech == null || Buildings == null) return;
        bool any = false;
        foreach (int team in OreExplored.Teams.ToList())
        {
            double percent = Modifier(team, DepositRules.KeyRefresh);
            if (percent > 0) any |= OreDug.Refresh(percent / 100 * seconds / 3600, OreDeposits, chunk => OreExplored.Has(team, chunk));
        }
        if (!any) return;
        foreach (var b in Buildings.All)
            if (b.OreLeft != null && BuildingDatabase.Get(b.Def) is { Mine: not null } def) ShowOreLeft(b, def);
    }

    // ---------------------------------------------------------------- the explored area for the build preview

    /// <summary>What each connected player already knows of his clan's explored area: clan, its list (OreExplored.Log) and how much of it.</summary>
    readonly Dictionary<int, (int Team, object Log, int Count)> _oreSeenSent = new();

    /// <summary>Sends a player the chunks his clan has explored since the last time (everything after joining or changing clan).</summary>
    void SendOreSeen(int netId, int team)
    {
        var log = OreExplored.Log(team);
        bool same = _oreSeenSent.TryGetValue(netId, out var sent) && sent.Team == team && ReferenceEquals(sent.Log, log);
        int from = same ? sent.Count : 0;
        if (same && from == log.Count) return;
        _oreSeenSent[netId] = (team, log, log.Count);
        Sink.Send(netId, new OreSeenEvent(!same, OreExplored.Pack(log.Skip(from))));
    }
}
