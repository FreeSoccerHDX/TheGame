using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// Conveyor belts and inserters (roadmap stage 25). Owner: conveyors agent.
// Belt items live in Building.Belt (saved and sent with the building). Items only cause a broadcast
// when they enter or leave a belt (MarkBuildingDirty, batched at FlushInterval); clients move them
// in between with the same deterministic speed (ConveyorRules.Advance).
public sealed partial class GameAuthority
{
    public const string TextFilterSet = "Filter gesetzt";
    public const string TextFilterCleared = "Filter entfernt";

    readonly Dictionary<long, double> _inserterTimers = new();
    readonly Dictionary<(int Level, int X, int Z), Building> _cellIndex = new();

    /// <summary>Conveyor commands; false = not handled.</summary>
    bool HandleConveyors(int netId, Player p, GameCommand command)
    {
        if (command is not ConveyorFilterCommand c) return false;
        var b = Buildings?.Get(c.BuildingId);
        if (b == null || !(ConveyorRules.IsInserter(b) || ConveyorRules.IsSorter(b))) return true;
        if (!BuildRules.InReach(b.GetFootprint(), p.X, p.Z, ReachSlack))
        {
            Sink?.Send(netId, new NoticeEvent(BuildRules.TextTooFar, true));
            return true;
        }
        b.Filter = string.IsNullOrEmpty(c.Item) ? null : c.Item;
        MarkBuildingDirty(b);
        Sink?.Send(netId, new NoticeEvent(b.Filter == null ? TextFilterCleared : TextFilterSet, false));
        return true;
    }

    /// <summary>Moves items on belts and through inserters (InsertInto / ExtractFrom). Runs after TickMachines.</summary>
    void TickConveyors(double dt)
    {
        if (Buildings == null || dt <= 0) return;
        List<Building> belts = null, inserters = null;
        _cellIndex.Clear();
        foreach (var b in Buildings.All)
        {
            if (b.Construction != null) continue; // 0.11: sites do not work
            if (ConveyorRules.IsBelt(b)) (belts ??= new()).Add(b);
            else if (ConveyorRules.IsInserter(b)) (inserters ??= new()).Add(b);
        }
        if (belts == null && inserters == null) return;
        foreach (var b in Buildings.All)
        {
            var f = b.GetFootprint();
            for (int x = f.X0; x < f.X1; x++)
            for (int z = f.Z0; z < f.Z1; z++)
                _cellIndex[(b.Level, x, z)] = b;
        }
        if (belts != null)
            foreach (var belt in belts) TickBelt(belt, (float)dt);
        if (inserters != null)
            foreach (var ins in inserters) TickInserter(ins, dt);
        if (_inserterTimers.Count > (inserters?.Count ?? 0) * 2 + 16)
            foreach (var id in _inserterTimers.Keys.ToList())
                if (Buildings.Get(id) == null) _inserterTimers.Remove(id);
    }

    Building BuildingAt(int level, int x, int z) => _cellIndex.TryGetValue((level, x, z), out var b) ? b : null;

    /// <summary>The building in front of (dir = +1) or behind (dir = -1) a 1×1 building.</summary>
    Building Neighbour(Building b, int dir)
    {
        var (fx, fz) = LevelRules.Front(b.Rotation);
        return BuildingAt(b.Level, b.X + fx * dir, b.Z + fz * dir);
    }

    void TickBelt(Building belt, float dt)
    {
        if (belt.Belt == null || belt.Belt.Count == 0) return;
        float step = ConveyorRules.Speed * PowerSatisfaction(belt) * dt;
        ConveyorRules.Advance(belt.Belt, step);
        var front = belt.Belt[0];
        if (front.Progress < 1f) return;
        var next = Neighbour(belt, 1);
        if (ConveyorRules.IsSorter(belt) && belt.Filter != null && front.Item == belt.Filter)
        {
            // Sorter: matching items leave to the left (a quarter turn counter-clockwise).
            var (lx, lz) = LevelRules.Front(belt.Rotation + 3);
            next = BuildingAt(belt.Level, belt.X + lx, belt.Z + lz);
        }
        if (next == null || next == belt) return;
        if (ConveyorRules.IsBelt(next))
        {
            if (!ConveyorRules.HasRoomAtEntry(next)) return;
            (next.Belt ??= new List<BeltItem>()).Add(new BeltItem { Item = front.Item, Progress = 0f });
            MarkBuildingDirty(next);
        }
        else if (ConveyorRules.IsInserter(next) || InsertInto(next, front.Item, 1) != 1) return;
        belt.Belt.RemoveAt(0);
        MarkBuildingDirty(belt);
    }

    void TickInserter(Building ins, double dt)
    {
        double t = _inserterTimers.GetValueOrDefault(ins.Id) + dt * PowerSatisfaction(ins);
        if (t < ConveyorRules.InserterSeconds)
        {
            _inserterTimers[ins.Id] = t;
            return;
        }
        var from = Neighbour(ins, -1);
        var to = Neighbour(ins, 1);
        if (from == null || to == null || from == to || ConveyorRules.IsInserter(to) || ConveyorRules.IsInserter(from))
        {
            _inserterTimers[ins.Id] = ConveyorRules.InserterSeconds; // ready, waits for a source and a target
            return;
        }
        if (ConveyorRules.IsBelt(to) && !ConveyorRules.HasRoomAtEntry(to))
        {
            _inserterTimers[ins.Id] = ConveyorRules.InserterSeconds;
            return;
        }
        string filter = ins.Filter;
        bool Accept(string item) => filter == null || item == filter;
        string item = null;
        if (ConveyorRules.IsBelt(from))
        {
            // Takes the item nearest to the belt's end once it is past the middle.
            var take = from.Belt?.Where(i => i.Progress >= ConveyorRules.Spacing && Accept(i.Item)).OrderByDescending(i => i.Progress).FirstOrDefault();
            if (take != null)
            {
                from.Belt.Remove(take);
                MarkBuildingDirty(from);
                item = take.Item;
            }
        }
        else item = ExtractFrom(from, Accept, 1).Item;
        if (item == null)
        {
            _inserterTimers[ins.Id] = ConveyorRules.InserterSeconds;
            return;
        }
        bool placed;
        if (ConveyorRules.IsBelt(to))
        {
            (to.Belt ??= new List<BeltItem>()).Add(new BeltItem { Item = item, Progress = 0f });
            MarkBuildingDirty(to);
            placed = true;
        }
        else placed = InsertInto(to, item, 1) == 1;
        if (!placed)
        {
            // Target full: give the item back.
            if (ConveyorRules.IsBelt(from)) (from.Belt ??= new List<BeltItem>()).Add(new BeltItem { Item = item, Progress = 1f });
            else InsertInto(from, item, 1);
            _inserterTimers[ins.Id] = ConveyorRules.InserterSeconds;
            return;
        }
        _inserterTimers[ins.Id] = 0;
        // The inserter shows the item it just moved (clients animate one swing per change).
        ins.Belt = new List<BeltItem> { new() { Item = item, Progress = 0f } };
        MarkBuildingDirty(ins);
    }
}
