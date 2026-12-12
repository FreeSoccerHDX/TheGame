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
                else StartUpgrade(netId, c.BuildingId, c.Kind);
                return true;
            case BuildingSettingsCommand c: // 0.36 (GameAuthority.Economy36.cs)
                ApplyBuildingSettings(netId, c);
                return true;
            case DebugUpgradeCommand c:
                if (AllowDebugCommands && Buildings?.Get(c.BuildingId) is { } b && double.IsFinite(c.Work) && c.Work > 0)
                {
                    SupplyUpgradeNow(b); // 0.36: debug work brings the reserved materials too
                    AddUpgradeWork(b, c.Work);
                }
                return true;
            default:
                return false;
        }
    }

    /// <summary>Starts the upgrade of a building for the team of <paramref name="netId"/> (0 = the default team, tests); true = started.</summary>
    public bool StartUpgrade(int netId, long buildingId, string kind = null)
    {
        var b = Buildings?.Get(buildingId);
        var def = BuildingDatabase.Get(b?.Def);
        int team = netId == 0 ? VillageRules.DefaultTeam : TeamOf(netId);
        if (kind != StoreRules.KindCapacity && kind != StoreRules.KindSpeed) kind = null; // 0.36: store upgrades
        string problem = b == null ? UpgradeRules.TextCannot : VillageRules.TeamOf(b) != team ? UpgradeRules.TextNotOwn
            : DemolishRules.Running(b) ? "Wird gerade abgerissen"
            : kind != null ? StoreRules.Problem(b, def, kind, StoreMaxLevel(team)) : UpgradeRules.Problem(b, def); // 0.34
        if (problem != null)
        {
            if (netId != 0) Sink?.Send(netId, new NoticeEvent(problem, true));
            return false;
        }
        int to = kind != null ? StoreRules.LevelOf(b, kind) + 1 : UpgradeRules.Level(b) + 1;
        var cost = UpgradeCost(b, def, kind);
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
            // 0.36: the materials are reserved (gone from the free stock) and still have to be carried to the building.
            var need = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var c in cost) need[c.Item] = need.GetValueOrDefault(c.Item) + c.Amount;
            b.UpgradeMissing = UpgradeSupplyRules.Clean(need);
            b.UpgradeWait = UpgradeSupplyRules.Clean(new Dictionary<string, int>(need, StringComparer.Ordinal));
        }
        b.UpgradeKind = kind;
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
        var cost = UpgradeCost(b, def, b.UpgradeKind);
        if (Village != null)
        {
            // 0.36: everything back but what carriers hold right now (they bring that to the store themselves)
            foreach (var c in cost) Village.Add(team, c.Item, c.Amount - UpgradeSupplyRules.InTransit(b, c.Item));
            SyncVillage(team, cost.Select(c => c.Item).ToArray());
        }
        b.Upgrade = null;
        b.UpgradeKind = null;
        b.UpgradeMissing = b.UpgradeWait = null;
        BroadcastBuilding(b, netId);
    }

    /// <summary>True while an upgrade of the finished building runs.</summary>
    public static bool UpgradeRunning(Building b) => b != null && b.Construction == null && b.Upgrade != null;

    /// <summary>Job board: the upgrade wants builders.</summary>
    bool UpgradeJobOpen(Building b) => ConstructionSiteOverride == null && UpgradeRunning(b) && !UpgradeSupplyRules.AnyMissing(b); // 0.36: builders once the materials are there

    /// <summary>
    /// Adds work to a running upgrade (workers, the hero, tests); true when it got finished by this call:
    /// the level goes up, the storage grows, the building goes out to everybody.
    /// </summary>
    public bool AddUpgradeWork(Building b, double workSeconds)
    {
        if (!UpgradeRunning(b) || !(workSeconds > 0) || !double.IsFinite(workSeconds)) return false;
        if (UpgradeSupplyRules.AnyMissing(b)) return false; // 0.36: materials still on the way
        var def = BuildingDatabase.Get(b.Def);
        string kind = b.UpgradeKind;
        int to = kind != null ? StoreRules.LevelOf(b, kind) + 1 : UpgradeRules.Level(b) + 1;
        float total = kind != null ? StoreRules.Seconds(kind, to) : UpgradeRules.Seconds(def, to);
        workSeconds *= ModifierFactor(VillageRules.TeamOf(b), TechRules.KeyBuild);
        b.Upgrade = (float)Math.Min(total, b.Upgrade.Value + workSeconds);
        if (b.Upgrade.Value < total - 1e-4f)
        {
            MarkBuildingDirty(b);
            return false;
        }
        b.Upgrade = null;
        b.UpgradeKind = null;
        b.UpgradeMissing = b.UpgradeWait = null;
        if (kind == StoreRules.KindCapacity) b.StoreLevel = Math.Min(StoreRules.MaxCapacityLevel, StoreRules.CapacityLevel(b) + 1); // 0.36
        else if (kind == StoreRules.KindSpeed) b.SpeedLevel = Math.Min(StoreRules.MaxSpeedLevel, StoreRules.SpeedLevel(b) + 1);
        else
        {
            b.Tier = Math.Min(UpgradeRules.MaxLevel - 1, UpgradeRules.Tier(b) + 1);
            UpgradeRules.GrowStorage(b, def);
        }
        _capCache.Clear(); // 0.36: a store holds more now
        BroadcastBuilding(b, 0);
        UpgradeFinished?.Invoke(b, kind != null ? StoreRules.LevelOf(b, kind) : UpgradeRules.Level(b));
        return true;
    }

    /// <summary>One second of a worker's upgrade work (BuildStep): true when done.</summary>
    bool UpgradeStep(Unit u, Building b) => AddUpgradeWork(b, UnitRules.BuildWorkPerSecond);

    // ---------------------------------------------------------------- sawmill

    void RegisterSawmillWorkplace()
    {
        RegisterWorkplace(SawmillRules.Sawmill, (a, u, b, dt) => a.SawmillWork(u, b, dt));
        RegisterInsideWork(SawmillRules.Sawmill, (a, u, b, dt) => a.SawmillInside(u, b, dt), (u, b) => SawmillEventIn(u, b)); // 0.34: the sawyers work inside (GameAuthority.Inside.cs)
    }

    /// <summary>The sawyer walks to the door and goes inside while there are logs and room for planks (0.34, like the miller).</summary>
    void SawmillWork(Unit u, Building b, double dt)
    {
        if (b == null || b.Construction != null) return;
        var j = FoodJobOf(u, b);
        var f = b.GetFootprint();
        var (dx, dz) = DoorStand(b, f); // 0.38: the door of the model, also for a turned sawmill
        if (!GoTo(u, j, dx, dz)) return;
        if (!SawmillCanSaw(b))
        {
            u.Activity = UnitActivity.Idle; // waits at the door for logs or for the carriers to take the planks
            return;
        }
        EnterWorkplace(u, b); // 0.34: inside the shed (SawmillInside counts the batch)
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
