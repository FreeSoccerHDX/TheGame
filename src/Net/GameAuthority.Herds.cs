using System;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.14 animal husbandry (rules and numbers in src/Game/Herds.cs). Pasture and chicken coop are workplaces
// (job category food). TickHerds advances every finished herd once a second (grass, births, products while
// a herder or the hero works there) — time-driven, so the coarse far-away simulation needs nothing extra.
// The herder's tick (HerdWork) picks a task from the herd state: slaughter the surplus, feed grain, shear /
// collect eggs, or watch the herd; he walks to the animal (HerdRules.AnimalPose, the same function the
// clients draw with) or the trough and works there. Far from every player (coarse, dt ≈ 1 s) he does not
// walk: each task counts after its seconds plus HerdRules.CoarseWalk. Products go into the building's
// storage (carriers take them to the stockpile), grain comes in through "inputs" (carriers, optional).
// Network: the herd (Building.Food.Herd) goes out with BuildingUpsertEvent only when the count, the shown
// grass step, the switch or the storage change; the herder's task (Unit.Want) with UnitUpsertEvent.
// Commands: HerdCommand (switch "Überschuss schlachten", buy an animal for Nahrung), DebugHerdCommand (tests).
public sealed partial class GameAuthority
{
    /// <summary>The number of animals of a herd changed: building, before, after (tests, logs).</summary>
    public event Action<Building, int, int> HerdCountChanged;

    double _herdTimer;

    void RegisterHerdWorkplaces()
    {
        RegisterWorkplace(HerdRules.Pasture, (a, u, b, dt) => a.HerdWork(u, b, dt));
        RegisterWorkplace(HerdRules.Coop, (a, u, b, dt) => a.HerdWork(u, b, dt));
    }

    /// <summary>The herd of a finished pasture or coop (created with its start animals on first use), else null.</summary>
    public HerdState HerdOf(Building b)
    {
        if (b == null || b.Construction != null || HerdRules.KindOf(b.Def) is not { } k) return null;
        var s = b.Food ??= new FoodState();
        if (s.Herd == null)
        {
            s.Herd = HerdRules.Initial(k);
            MarkBuildingDirty(b);
        }
        return s.Herd;
    }

    // ---------------------------------------------------------------- commands

    /// <summary>HerdCommand / DebugHerdCommand; false = not one of them.</summary>
    bool HandleHerds(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case HerdCommand c:
                HerdOrder(netId, c);
                return true;
            case DebugHerdCommand c:
                if (AllowDebugCommands) DebugHerd(c.BuildingId, c.Advance, c.SetCount);
                return true;
            default:
                return false;
        }
    }

    void HerdOrder(int netId, HerdCommand c)
    {
        var b = Buildings?.Get(c.BuildingId);
        var k = HerdRules.KindOf(b?.Def);
        if (b == null || k == null || b.Construction != null || VillageRules.TeamOf(b) != TeamOf(netId)) return;
        var h = HerdOf(b);
        if (c.Slaughter is bool on && on != h.Slaughter)
        {
            h.Slaughter = on;
            if (h.Count >= HerdRules.Limit(h, k)) h.Growth = 0;
            MarkBuildingDirty(b);
        }
        if (!c.Buy) return;
        int team = VillageRules.TeamOf(b);
        if (h.Count >= k.Capacity)
        {
            Sink?.Send(netId, new NoticeEvent($"Kein Platz für weitere {k.Animals}", true));
            return;
        }
        if (Village == null || Village.Count(team, VillageRules.Food) < k.BuyCost)
        {
            Sink?.Send(netId, new NoticeEvent($"Nicht genug Nahrung ({k.BuyCost} für ein {k.Animal})", true));
            return;
        }
        Village.Take(team, VillageRules.Food, k.BuyCost);
        SyncVillage(team, VillageRules.Food);
        SetHerdCount(b, h, h.Count + 1);
    }

    /// <summary>Tests: SetCount ≥ 0 sets the number of animals (up to one above the capacity); Advance runs the herd that many seconds as tended.</summary>
    public void DebugHerd(long buildingId, double advance, int setCount = -1)
    {
        var b = Buildings?.Get(buildingId);
        var k = HerdRules.KindOf(b?.Def);
        var h = HerdOf(b);
        if (h == null) return;
        if (setCount >= 0) SetHerdCount(b, h, Math.Min(setCount, k.Capacity + 1));
        if (!(advance > 0) || !double.IsFinite(advance)) return;
        int before = h.Count;
        for (double t = 0; t < Math.Min(advance, 86400); t += 1) HerdRules.Step(h, k, Math.Min(1, advance - t), true);
        if (h.Count != before) HerdCountChanged?.Invoke(b, before, h.Count);
        MarkBuildingDirty(b);
    }

    void SetHerdCount(Building b, HerdState h, int count)
    {
        if (count == h.Count) return;
        int before = h.Count;
        h.Count = Math.Max(0, count);
        MarkBuildingDirty(b);
        HerdCountChanged?.Invoke(b, before, h.Count);
    }

    // ---------------------------------------------------------------- tick

    /// <summary>Once a second: grass, births and products of every finished herd (see the header).</summary>
    void TickHerds(double dt)
    {
        if (Buildings == null || !(dt > 0)) return;
        _herdTimer += dt;
        if (_herdTimer < 1.0) return;
        double step = Math.Min(_herdTimer, 5);
        _herdTimer = 0;
        foreach (var b in Buildings.All)
        {
            var k = HerdRules.KindOf(b.Def);
            if (k == null || b.Construction != null) continue;
            var h = HerdOf(b);
            int before = h.Count;
            if (HerdRules.Step(h, k, step, FoodCanWork(b), SeasonRules.HerdBirth(Season)) != HerdRules.Changes.None) MarkBuildingDirty(b);
            if (h.Count != before) HerdCountChanged?.Invoke(b, before, h.Count);
        }
    }

    // ---------------------------------------------------------------- the herder

    void HerdWork(Unit u, Building b, double dt)
    {
        if (!FoodCanWork(b)) return;
        var k = HerdRules.KindOf(b.Def);
        var h = HerdOf(b);
        if (k == null || h == null) return;
        var j = FoodJobOf(u, b);
        var f = b.GetFootprint();
        double now = Changes.Now;
        if (!j.HasTarget || !HerdRules.IsTask(u.Want)) PickHerdTask(u, b, k, h, j, f, now);
        if (Brain(u).Coarse)
        {
            // No walking detail far away: the herder stays where he is and the tasks count by time.
            j.Moving = false;
            u.Activity = u.Want == HerdRules.Watch ? UnitActivity.Idle : UnitActivity.Work;
            j.Timer += dt;
            if (j.Timer < HerdRules.TaskSeconds(u.Want) + HerdRules.CoarseWalk) return;
            j.Timer = 0;
            ApplyHerdTask(b, k, h, u.Want);
            j.HasTarget = false;
            return;
        }
        if (!GoTo(u, j, j.GoX, j.GoZ))
        {
            j.Timer = 0;
            return;
        }
        if (u.Want == HerdRules.Watch)
        {
            u.Activity = UnitActivity.Idle;
            FoodFace(u, j.TX - u.X, j.TZ - u.Z);
            j.Timer += dt;
            if (j.Timer < HerdRules.TaskSeconds(HerdRules.Watch)) return;
            j.Timer = 0;
            j.HasTarget = false;
            return;
        }
        if (!WorkFor(u, j, HerdRules.TaskSeconds(u.Want), dt, j.TX, j.TZ)) return;
        ApplyHerdTask(b, k, h, u.Want);
        j.HasTarget = false; // the next task on the next tick
    }

    string NextHerdTask(Building b, HerdKind k, HerdState h) =>
        HerdRules.NextTask(h, k, Room(b, HerdRules.Meat), Room(b, k.Product), Count(b, FoodRules.Grain) > 0);

    /// <summary>Chooses the task and where to stand: next to an animal, at the trough, or somewhere in the pen to watch.</summary>
    void PickHerdTask(Unit u, Building b, HerdKind k, HerdState h, FoodJob j, Footprint f, double now)
    {
        string task = NextHerdTask(b, k, h);
        SetCareTask(u, task); // Unit.Want + UnitUpsertEvent (GameAuthority.FieldCare.cs)
        var rng = new Random(unchecked((int)(u.Id * 7919 + (long)(now * 10) * 31 + b.Id)));
        double lx, lz; // the point he works at / looks at, model coordinates
        if (task == HerdRules.Feed)
            (lx, lz) = (k.TroughX, k.TroughZ);
        else if (task == HerdRules.Watch || h.Count <= 0)
            (lx, lz) = (k.PenX0 + rng.NextDouble() * (k.PenX1 - k.PenX0), k.PenZ0 + rng.NextDouble() * (k.PenZ1 - k.PenZ0));
        else
        {
            var pose = HerdRules.AnimalPose(k, b.Id, rng.Next(h.Count), now);
            (lx, lz) = (pose.X, pose.Z);
        }
        var (tx, tz) = HerdRules.ToWorld(f, b.Rotation, lx, lz);
        double gx, gz;
        if (k.WalkIn)
        {
            // Stand next to the spot, on the side of the pen's centre (a watcher stands on the spot and looks at the centre).
            double cx = (k.PenX0 + k.PenX1) / 2, cz = (k.PenZ0 + k.PenZ1) / 2;
            double dx = cx - lx, dz = cz - lz, d = Math.Sqrt(dx * dx + dz * dz);
            if (task == HerdRules.Watch)
            {
                (gx, gz) = (tx, tz);
                (tx, tz) = HerdRules.ToWorld(f, b.Rotation, cx, cz);
            }
            else
            {
                if (d < 1e-3) (dx, dz, d) = (0, -1, 1);
                (gx, gz) = HerdRules.ToWorld(f, b.Rotation, lx + dx / d * HerdRules.WorkDistance, lz + dz / d * HerdRules.WorkDistance);
            }
        }
        else
        {
            // Small coop: he works from outside the front fence, opposite the spot.
            var def = BuildingDatabase.Get(b.Def);
            double front = -(def?.SizeZ ?? 3) * 0.5 - UnitRules.Radius - 0.3;
            (gx, gz) = HerdRules.ToWorld(f, b.Rotation, Math.Clamp(lx, k.PenX0, k.PenX1), front);
        }
        SetTarget(j, gx, gz, tx, tz);
        j.Timer = 0;
    }

    /// <summary>Finishes a task (herder or hero); true when it changed something.</summary>
    bool ApplyHerdTask(Building b, HerdKind k, HerdState h, string task)
    {
        switch (task)
        {
            case HerdRules.Butcher:
            {
                if (!h.Slaughter || h.Count <= k.Capacity || Room(b, HerdRules.Meat) < k.MeatPerAnimal) return false;
                SetHerdCount(b, h, h.Count - 1);
                h.Slaughtered++;
                int put = InsertInto(b, HerdRules.Meat, k.MeatPerAnimal);
                if (put > 0) FoodProduced?.Invoke(b, HerdRules.Meat, put);
                return true;
            }
            case HerdRules.Feed:
            {
                if (h.Grass >= k.GrassMax * HerdRules.FeedBelow) return false;
                var (item, n) = ExtractFrom(b, it => it == FoodRules.Grain, 1);
                if (item == null || n <= 0) return false;
                h.Grass = Math.Min(k.GrassMax, h.Grass + HerdRules.GrainFeed * n);
                MarkBuildingDirty(b);
                return true;
            }
            case HerdRules.Shear:
            case HerdRules.Eggs:
            {
                int n = HerdRules.CollectAmount(h, k, Room(b, k.Product));
                if (n <= 0) return false;
                int put = InsertInto(b, k.Product, n);
                h.Product = Math.Max(0, h.Product - put);
                if (put > 0) FoodProduced?.Invoke(b, k.Product, put);
                return put > 0;
            }
            default:
                return false;
        }
    }

    /// <summary>One tick of the hero's work at a pasture or coop (GameAuthority.HeroWork.cs); true while he works (false = waiting).</summary>
    bool HeroHerdStep(ref double timer, Building b, double dt)
    {
        var k = HerdRules.KindOf(b.Def);
        var h = HerdOf(b);
        if (k == null || h == null) return false;
        string task = NextHerdTask(b, k, h);
        if (!HerdRules.IsWork(task))
        {
            timer = 0;
            return false; // nothing to collect yet: the hero waits (the herd is tended meanwhile)
        }
        timer += dt;
        if (timer < HerdRules.TaskSeconds(task)) return true;
        timer = 0;
        if (ApplyHerdTask(b, k, h, task)) HeroWorkDone++;
        return true;
    }
}
