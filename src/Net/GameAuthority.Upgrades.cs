using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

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
            case CollectiveUpgradeCommand c: // 0.40 (GameAuthority.CollectiveUpgrades.cs)
                HandleCollective(netId, c);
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
        kind = UpgradeLines.Valid(kind); // 0.36: store upgrades, 0.40: focus
        string problem = b == null ? UpgradeRules.TextCannot : VillageRules.TeamOf(b) != team ? UpgradeRules.TextNotOwn
            : DemolishRules.Running(b) ? "Wird gerade abgerissen"
            : UpgradeLines.Problem(b, def, kind, StoreMaxLevel(team), Changes?.Seed ?? 0, Tech == null ? int.MaxValue : TechRules.AgeIndex(Tech.Of(team))); // 0.34; 0.45: the age of a house level
        if (problem != null)
        {
            if (netId != 0) Sink?.Send(netId, new NoticeEvent(problem, true));
            return false;
        }
        int to = UpgradeLines.ShownLevel(kind, UpgradeLines.Done(b, kind) + 1);
        var cost = UpgradeCost(b, def, kind);
        // 0.39: what lies in the building, then the stockpile, the rest from the backpack of the player (GameAuthority.Payments39.cs).
        if (!TryPay(netId, PlayerOf(netId), team, cost, out var paid, out string missing, own: b))
        {
            if (netId != 0) Sink?.Send(netId, new NoticeEvent(missing, true));
            return false;
        }
        if (Village != null)
        {
            // 0.36: the materials are reserved (gone from the free stock) and still have to be carried to the building.
            // 0.39: only those from the stockpile, and none for a store: its material is already there.
            var need = ToCarry(b, paid);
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
        EndUpgrade(b);
        BroadcastBuilding(b, netId);
    }

    static void EndUpgrade(Building b)
    {
        b.Upgrade = null;
        b.UpgradeKind = null;
        b.UpgradeMissing = b.UpgradeWait = null;
        b.UpgradeQueue = 0; // 0.40
    }

    /// <summary>True while an upgrade of the finished building runs.</summary>
    public static bool UpgradeRunning(Building b) => b != null && b.Construction == null && b.Upgrade != null;

    /// <summary>Job board: the upgrade wants builders.</summary>
    bool UpgradeJobOpen(Building b) => ConstructionSiteOverride == null && UpgradeRunning(b) && !UpgradeWaits(b) && !UpgradeSupplyRules.AnyMissing(b); // 0.36: builders once the materials are there

    /// <summary>
    /// Adds work to a running upgrade (workers, the hero, tests); true when it got finished by this call:
    /// the level goes up, the storage grows, the building goes out to everybody.
    /// </summary>
    public bool AddUpgradeWork(Building b, double workSeconds)
    {
        if (!UpgradeRunning(b) || !(workSeconds > 0) || !double.IsFinite(workSeconds)) return false;
        ReleaseUpgrade(b); // 0.40: work on a waiting one starts it
        if (UpgradeSupplyRules.AnyMissing(b)) return false; // 0.36: materials still on the way
        var def = BuildingDatabase.Get(b.Def);
        string kind = b.UpgradeKind;
        float total = UpgradeLines.Seconds(def, kind, UpgradeLines.Done(b, kind));
        workSeconds *= ModifierFactor(VillageRules.TeamOf(b), TechRules.KeyBuild);
        b.Upgrade = (float)Math.Min(total, b.Upgrade.Value + workSeconds);
        if (b.Upgrade.Value < total - 1e-4f)
        {
            MarkBuildingDirty(b);
            return false;
        }
        EndUpgrade(b);
        UpgradeLines.Raise(b, def, kind);
        _capCache.Clear(); // 0.36: a store holds more now
        if (HousingRules.HasLevels(def)) SyncPopulation(VillageRules.TeamOf(b), force: false); // 0.45: more places
        WonderRaised(b); // 0.46: notices, the record of a finished wonder (GameAuthority.Wonder46.cs)
        BroadcastBuilding(b, 0);
        UpgradeFinished?.Invoke(b, UpgradeLines.ShownLevel(kind, UpgradeLines.Done(b, kind)));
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
        if (!GoToDoor(u, j, b, f)) return; // 0.39: the entrance (GameAuthority.Entrances.cs)
        if (!SawmillCanSaw(b))
        {
            u.Activity = UnitActivity.Idle; // waits at the door for logs or for the carriers to take the planks
            if (Count(b, SawmillRules.Wood) < SawmillRules.WoodPerUnit && SmeltStock(b, SawmillRules.Wood) > 0 && StockFor(b, SawmillRules.Wood) <= 0)
                SetWaitReason(u, SmeltRules.TextReserve); // 0.42: the stockpile is down to the "Mindestbestand Holz"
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
