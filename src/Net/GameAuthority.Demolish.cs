using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.34 timed tear-down (rules and texts in src/Game/Demolish.cs). RemoveBuildingCommand on a finished building starts
// Building.Demolish at 0 (a running upgrade is cancelled with its refund first); the building goes out with
// BuildingUpsertEvent, so every client shows the bar "Abreißen 0 … 100 %" and the hero of the player who started it
// hammers on it (HeroBuildCommand → AddDemolishWork). Workers take it as a "Bauen" job (job board: DemolishJobOpen,
// BuildStep → DemolishStep). Only at 100 % the building is removed; 0.40: its goods go to whoever did the work, a hero or
// the workers (GameAuthority.DemolishGoods.cs). RemoveBuildingCommand with Cancel stops it, nothing is
// lost. Sites are still removed at once. TimedDemolish = false (scripted test runs: their cleanups expect the old instant
// tear-down) keeps the old behaviour unless the command asks for Timed = true. Building.Demolish is saved; who started
// it is not.
public sealed partial class GameAuthority
{
    /// <summary>A finished building is torn down over time (default for RemoveBuildingCommand without Timed); false = at once.</summary>
    public bool TimedDemolish { get; set; }

    /// <summary>A tear-down started (true) / was cancelled (false) (tests, logs).</summary>
    public event Action<Building, bool> DemolishStarted;
    /// <summary>A tear-down reached 100 % and the building is gone: building id, def (tests, logs).</summary>
    public event Action<long, string> DemolishFinished;
    /// <summary>Tear-downs finished so far (tests).</summary>
    public int DemolishesFinished { get; private set; }

    readonly Dictionary<long, int> _demolishBy = new();

    void StartDemolish(int netId, Building b)
    {
        if (b == null || b.Construction != null) return;
        if (b.Demolish != null) return; // already running: the hero helps (his client starts hammering)
        if (b.Upgrade != null) CancelUpgrade(netId, b.Id); // the materials of the upgrade go back first
        b.Demolish = 0f;
        _demolishBy[b.Id] = netId;
        BroadcastBuilding(b, netId);
        if (netId != 0) Sink?.Send(netId, new NoticeEvent(DemolishRules.TextStarted, false));
        DemolishStarted?.Invoke(b, true);
    }

    void CancelDemolish(int netId, Building b)
    {
        if (b?.Demolish == null) return;
        b.Demolish = null;
        _demolishBy.Remove(b.Id);
        _demolishWork.Remove(b.Id);
        BroadcastBuilding(b, netId);
        if (netId != 0) Sink?.Send(netId, new NoticeEvent(DemolishRules.TextCancelled, false));
        DemolishStarted?.Invoke(b, false);
    }

    /// <summary>Job board: the tear-down wants builders.</summary>
    bool DemolishJobOpen(Building b) => ConstructionSiteOverride == null && DemolishRules.Running(b);

    /// <summary>One second of a worker's tear-down work (BuildStep): true when the building is gone.</summary>
    bool DemolishStep(Unit u, Building b) => AddDemolishWork(b, UnitRules.BuildWorkPerSecond, worker: u);

    /// <summary>
    /// Adds work to a running tear-down (workers, the hero, tests); true when it reached 100 % with this call: the building
    /// is removed, its goods go to the hero or the workers who did it (0.40: <paramref name="hero"/> = net id, 0 = none).
    /// </summary>
    public bool AddDemolishWork(Building b, double workSeconds, int hero = 0, Unit worker = null)
    {
        if (!DemolishRules.Running(b) || !(workSeconds > 0) || !double.IsFinite(workSeconds) || Buildings.Get(b.Id) != b) return false;
        var def = BuildingDatabase.Get(b.Def);
        float total = DemolishRules.Seconds(def);
        workSeconds *= ModifierFactor(VillageRules.TeamOf(b), TechRules.KeyBuild);
        CountDemolishWork(b, workSeconds, hero);
        b.Demolish = (float)Math.Min(total, b.Demolish.Value + workSeconds);
        if (b.Demolish.Value < total - 1e-4f)
        {
            MarkBuildingDirty(b);
            return false;
        }
        int by = _demolishBy.TryGetValue(b.Id, out int n) ? n : 0;
        long id = b.Id;
        var f = b.GetFootprint(def);
        int taker = GoodsHero(b, f); // 0.40
        var pile = FinishRemoval(taker, taker != 0 ? PlayerOf(taker) : null, b, def, f);
        bool carried = GoodsToWorkers(worker, id, pile);
        DemolishesFinished++;
        string goods = taker != 0 || pile == null ? "" : carried ? DemolishRules.TextCarried : DemolishRules.TextLies;
        foreach (int to in new[] { by, taker }.Distinct())
            if (to != 0 && PlayerOf(to) != null) Sink?.Send(to, new NoticeEvent($"{def?.Name ?? b.Def} {DemolishRules.TextDone}{goods}", false));
        DemolishGoods?.Invoke(id, taker != 0 ? "hero" : carried ? "workers" : "pile");
        DemolishFinished?.Invoke(id, b.Def);
        return true;
    }
}
