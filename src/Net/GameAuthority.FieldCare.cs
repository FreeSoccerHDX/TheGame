using System;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.13 field care (rules and numbers in src/Game/FieldCare.cs). While the grain of a field grows, its
// farmer does not wait at the edge: FieldWork (GameAuthority.Food.cs) calls TendField, which walks the
// worker to a random spot on the field, lets it water / weed / loosen the soil there for a few seconds and
// then moves the growth timer (FoodState.Sown) ahead. Far from every player (coarse simulation, dt ≈ 1 s)
// the worker stays put and only the speed-up is applied, one action per FieldCareRules.CoarseCycleSeconds.
// Network: Sown changes go out with the usual BuildingUpsertEvent (one per action), the action shown by
// the worker (Unit.Want) with UnitUpsertEvent when it changes; walking uses the normal unit sync.
public sealed partial class GameAuthority
{
    /// <summary>A care action on a field finished: field, worker, action, growth seconds added (tests, logs).</summary>
    public event Action<Building, Unit, string, double> FieldTended;

    /// <summary>Tests: false = the 0.12 behaviour (the farmer waits at the edge while the grain grows).</summary>
    public bool FieldCareEnabled { get; set; } = true;

    void TendField(Unit u, Building b, FoodJob j, FoodState s, Footprint f, double dt)
    {
        if (!FieldCareEnabled)
        {
            EndFieldCare(u, j);
            Rest(u, j, f);
            return;
        }
        double now = Changes.Now;
        if (Brain(u).Coarse)
        {
            // No walking detail far away: the worker stays where it is and the actions count by time.
            if (!FieldCareRules.IsTask(u.Want)) SetCareTask(u, NextCareTask(u, now));
            j.HasTarget = false;
            j.Moving = false;
            u.Activity = UnitActivity.Work;
            j.Timer += dt * RestFactor(u); // 0.45
            double cycle = FieldCareRules.CoarseCycleSeconds * FieldToolTime(u); // 0.15: rake
            if (j.Timer < cycle) return;
            j.Timer -= cycle;
            ApplyFieldCare(b, u, s, now);
            WearFieldTool(u); // 0.15
            SetCareTask(u, NextCareTask(u, now));
            return;
        }
        if (!j.HasTarget || !FieldCareRules.IsTask(u.Want)) PickCareSpot(u, j, f, now);
        if (!GoTo(u, j, j.GoX, j.GoZ))
        {
            j.Timer = 0;
            return;
        }
        if (!WorkFor(u, j, FieldCareRules.TendSeconds * FieldToolTime(u), dt, j.TX, j.TZ)) return; // 0.15: rake
        ApplyFieldCare(b, u, s, now);
        WearFieldTool(u); // 0.15
        j.HasTarget = false; // the next spot on the next tick
    }

    /// <summary>The field is sown or harvested now (or waits for room): the care action ends.</summary>
    void EndFieldCare(Unit u, FoodJob j)
    {
        if (!FieldCareRules.IsTask(u.Want)) return;
        SetCareTask(u, null);
        j.HasTarget = false;
        j.Moving = false;
        j.Timer = 0;
    }

    void ApplyFieldCare(Building b, Unit u, FoodState s, double now)
    {
        double add = FieldCareRules.BoostFor(s, now, FieldCareRules.BoostSeconds);
        if (add <= 0) return;
        s.Sown -= add;
        if (s.Sown == 0) s.Sown = -1e-3; // 0 means bare
        int stage = FoodRules.FieldStage(s, now);
        if (stage != s.Stage) s.Stage = stage;
        MarkBuildingDirty(b); // clients see the new growth share (status text) and stage
        FieldTended?.Invoke(b, u, u.Want, add);
    }

    /// <summary>A random spot on the field (away from the edges, at least MinStep from the worker), a random direction to face and the next action.</summary>
    void PickCareSpot(Unit u, FoodJob j, Footprint f, double now)
    {
        var rng = new Random(unchecked((int)(u.Id * 7919 + (long)(now * 10) * 31)));
        double m = FieldCareRules.SpotMargin, x = f.CenterX, z = f.CenterZ;
        for (int i = 0; i < 8; i++)
        {
            x = f.X0 + (m + rng.NextDouble() * (1 - 2 * m)) * f.W;
            z = f.Z0 + (m + rng.NextDouble() * (1 - 2 * m)) * f.D;
            if (FoodDist(u.X, u.Z, x, z) >= FieldCareRules.MinStep) break;
        }
        double a = rng.NextDouble() * Math.PI * 2;
        SetTarget(j, x, z, x + Math.Cos(a) * 0.8, z + Math.Sin(a) * 0.8);
        j.Timer = 0;
        SetCareTask(u, NextCareTask(u, now));
    }

    /// <summary>Another action than the current one (random).</summary>
    static string NextCareTask(Unit u, double now)
    {
        var tasks = FieldCareRules.Tasks;
        int cur = Array.IndexOf(tasks, u.Want);
        int pick = (int)(unchecked((ulong)(u.Id * 2654435761L + (long)(now * 7))) % (ulong)tasks.Length);
        if (pick == cur) pick = (pick + 1) % tasks.Length;
        return tasks[pick];
    }

    void SetCareTask(Unit u, string task)
    {
        if (u.Want == task) return;
        Mark(u, () => u.Want = task); // UnitUpsertEvent: job text and tool on the clients
    }
}
