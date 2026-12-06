using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// Building upgrades (0.15, rules in src/Game/Upgrades.cs) and the sawmill workers (src/Game/Sawmill.cs).
// UpgradeBuildingCommand: at an own finished work building the raw materials of the next level are taken from
// the team's stockpile and Building.Upgrade starts at 0 (Cancel gives them back). Workers take it as a "Bauen"
// job (job board: UpgradeJobOpen, BuildStep → UpgradeStep) and the hero helps with HeroBuildCommand; when the
// work is done Tier goes up, the storage grows and the building goes out with BuildingUpsertEvent (Tier and
// Upgrade are saved and synced with the building). DebugUpgradeCommand adds work (tests).
public sealed partial class GameAuthority
{
    /// <summary>An upgrade started (building, new level) / finished (building, reached level) (tests, logs).</summary>
    public event Action<Building, int> UpgradeStarted, UpgradeFinished;
    /// <summary>A sawmill put planks into its storage: building, planks (tests, logs).</summary>
    public event Action<Building, int> PlanksSawn;

    readonly Dictionary<long, double> _sawWorked = new();
    double _sawTimer;

    // ---------------------------------------------------------------- commands

    /// <summary>UpgradeBuildingCommand / DebugUpgradeCommand; false = not one of them.</summary>
    bool HandleUpgrades(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case UpgradeBuildingCommand c:
                if (c.Cancel) CancelUpgrade(netId, c.BuildingId);
                else StartUpgrade(netId, c.BuildingId);
                return true;
            case DebugUpgradeCommand c:
                if (AllowDebugCommands && Buildings?.Get(c.BuildingId) is { } b && double.IsFinite(c.Work) && c.Work > 0) AddUpgradeWork(b, c.Work);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Starts the upgrade of a building for the team of <paramref name="netId"/> (0 = the default team, tests); true = started.</summary>
    public bool StartUpgrade(int netId, long buildingId)
    {
        var b = Buildings?.Get(buildingId);
        var def = BuildingDatabase.Get(b?.Def);
        int team = netId == 0 ? VillageRules.DefaultTeam : TeamOf(netId);
        string problem = b == null ? UpgradeRules.TextCannot : VillageRules.TeamOf(b) != team ? UpgradeRules.TextNotOwn : UpgradeRules.Problem(b, def);
        if (problem != null)
        {
            if (netId != 0) Sink?.Send(netId, new NoticeEvent(problem, true));
            return false;
        }
        int to = UpgradeRules.Level(b) + 1;
        var cost = UpgradeRules.Cost(def, to);
        if (Village != null && cost.Any(c => Village.Count(team, c.Item) < c.Amount))
        {
            string missing = string.Join(", ", cost.Where(c => Village.Count(team, c.Item) < c.Amount)
                .Select(c => $"{c.Amount - Village.Count(team, c.Item)} {VillageRules.NameOf(c.Item)}"));
            if (netId != 0) Sink?.Send(netId, new NoticeEvent($"Dem Dorf fehlen: {missing}", true));
            return false;
        }
        if (Village != null)
        {
            foreach (var c in cost) Village.Take(team, c.Item, c.Amount);
            SyncVillage(team, cost.Select(c => c.Item).ToArray());
        }
        b.Upgrade = 0f;
        BroadcastBuilding(b, netId);
        UpgradeStarted?.Invoke(b, to);
        return true;
    }

    void CancelUpgrade(int netId, long buildingId)
    {
        var b = Buildings?.Get(buildingId);
        var def = BuildingDatabase.Get(b?.Def);
        if (b?.Upgrade == null || def == null || VillageRules.TeamOf(b) != TeamOf(netId)) return;
        int team = VillageRules.TeamOf(b);
        var cost = UpgradeRules.Cost(def, UpgradeRules.Level(b) + 1);
        if (Village != null)
        {
            foreach (var c in cost) Village.Add(team, c.Item, c.Amount);
            SyncVillage(team, cost.Select(c => c.Item).ToArray());
        }
        b.Upgrade = null;
        BroadcastBuilding(b, netId);
    }

    /// <summary>True while an upgrade of the finished building runs.</summary>
    public static bool UpgradeRunning(Building b) => b != null && b.Construction == null && b.Upgrade != null;

    /// <summary>Job board: the upgrade wants builders.</summary>
    bool UpgradeJobOpen(Building b) => ConstructionSiteOverride == null && UpgradeRunning(b);

    /// <summary>
    /// Adds work to a running upgrade (workers, the hero, tests); true when it got finished by this call:
    /// the level goes up, the storage grows, the building goes out to everybody.
    /// </summary>
    public bool AddUpgradeWork(Building b, double workSeconds)
    {
        if (!UpgradeRunning(b) || !(workSeconds > 0) || !double.IsFinite(workSeconds)) return false;
        var def = BuildingDatabase.Get(b.Def);
        int to = UpgradeRules.Level(b) + 1;
        float total = UpgradeRules.Seconds(def, to);
        workSeconds *= ModifierFactor(VillageRules.TeamOf(b), TechRules.KeyBuild);
        b.Upgrade = (float)Math.Min(total, b.Upgrade.Value + workSeconds);
        if (b.Upgrade.Value < total - 1e-4f)
        {
            MarkBuildingDirty(b);
            return false;
        }
        b.Upgrade = null;
        b.Tier = Math.Min(UpgradeRules.MaxLevel - 1, UpgradeRules.Tier(b) + 1);
        UpgradeRules.GrowStorage(b, def);
        BroadcastBuilding(b, 0);
        UpgradeFinished?.Invoke(b, UpgradeRules.Level(b));
        return true;
    }

    /// <summary>One second of a worker's upgrade work (BuildStep): true when done.</summary>
    bool UpgradeStep(Unit u, Building b) => AddUpgradeWork(b, UnitRules.BuildWorkPerSecond);

    // ---------------------------------------------------------------- sawmill

    void RegisterSawmillWorkplace() => RegisterWorkplace(SawmillRules.Sawmill, (a, u, b, dt) => a.SawmillWork(u, b, dt));

    /// <summary>The sawyer stands at the front, saws while there are logs and room for planks (like the miller).</summary>
    void SawmillWork(Unit u, Building b, double dt)
    {
        if (b == null || b.Construction != null) return;
        var j = FoodJobOf(u, b);
        var s = b.Food ??= new FoodState();
        var f = b.GetFootprint();
        var (dx, dz) = FoodStandAt(u, f);
        if (!GoTo(u, j, dx, dz)) return;
        bool can = Count(b, SawmillRules.Wood) >= SawmillRules.WoodPerUnit && Room(b, SawmillRules.Planks) >= SawmillRules.PlanksPerUnit;
        if (!can)
        {
            u.Activity = UnitActivity.Idle;
            return;
        }
        _sawWorked[b.Id] = Changes.Now;
        if (!s.Working)
        {
            s.Working = true;
            MarkBuildingDirty(b);
        }
        u.Activity = UnitActivity.Work;
        FoodFace(u, f.CenterX - u.X, f.CenterZ - u.Z);
        s.Progress += dt * PowerSpeed(b); // 0.16: powered sawmill saws faster (GameAuthority.Industry.cs)
        if (s.Progress < SawmillRules.SawSeconds) return;
        s.Progress = Math.Clamp(s.Progress - SawmillRules.SawSeconds, 0, SawmillRules.SawSeconds * 0.5); // 0.30: the overshoot of a coarse (1 s) step counts for the next unit
        var (item, taken) = ExtractFrom(b, it => it == SawmillRules.Wood, SawmillRules.WoodPerUnit);
        if (item == null || taken < SawmillRules.WoodPerUnit)
        {
            if (taken > 0) InsertInto(b, SawmillRules.Wood, taken);
            return;
        }
        int put = InsertInto(b, SawmillRules.Planks, SawmillRules.PlanksPerUnit);
        if (put > 0) PlanksSawn?.Invoke(b, put);
    }

    /// <summary>Once a second: a sawmill nobody worked at for a while stops its blade (shown on every client).</summary>
    void TickUpgrades(double dt)
    {
        if (Buildings == null) return;
        _sawTimer += dt;
        if (_sawTimer < 1.0) return;
        _sawTimer = 0;
        double now = Changes.Now;
        foreach (var b in Buildings.All)
        {
            if (b.Def != SawmillRules.Sawmill || b.Food?.Working != true) continue;
            if (_sawWorked.TryGetValue(b.Id, out double t) && now - t <= 1.5 + UnitLod.CoarseInterval) continue;
            b.Food.Working = false;
            MarkBuildingDirty(b);
        }
    }
}
