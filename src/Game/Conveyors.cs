using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Game;

// Conveyor belts and inserters (roadmap stage 25). Godot-free rules shared by the authority
// (GameAuthority.Conveyors.cs) and the client view (ConveyorView interpolates with the same speed).

/// <summary>One item lying on a belt cell; Progress 0 = entry edge, 1 = front edge.</summary>
public sealed class BeltItem
{
    public string Item { get; set; }
    public float Progress { get; set; }

    public BeltItem Clone() => new() { Item = Item, Progress = Progress };
}

public static class ConveyorRules
{
    public const string Belt = "building.conveyor";
    public const string Inserter = "building.inserter";
    /// <summary>Belt cell with a filter: matching items leave to the left, others straight on.</summary>
    public const string Sorter = "building.sorter";
    /// <summary>Belt speed in cells per second (at full power).</summary>
    public const float Speed = 2f;
    /// <summary>Minimum distance between two items on a belt (cells); at most 1 / Spacing items per cell.</summary>
    public const float Spacing = 0.5f;
    public const int MaxItems = 2;
    /// <summary>Seconds per inserter move (at full power).</summary>
    public const float InserterSeconds = 1f;

    /// <summary>True for belts and sorters (both carry items).</summary>
    public static bool IsBelt(Building b) => b?.Def == Belt || b?.Def == Sorter;
    public static bool IsSorter(Building b) => b?.Def == Sorter;
    public static bool IsInserter(Building b) => b?.Def == Inserter;

    /// <summary>True when a new item can enter the belt at progress 0.</summary>
    public static bool HasRoomAtEntry(Building belt) =>
        (belt.Belt == null || belt.Belt.Count < MaxItems) && (belt.Belt == null || belt.Belt.All(i => i.Progress >= Spacing));

    /// <summary>
    /// Advances the items of one belt by <paramref name="step"/> cells (sorted front first), keeping the
    /// spacing; the front item stops at 1. Used by the authority and by the client interpolation.
    /// </summary>
    public static void Advance(List<BeltItem> items, float step)
    {
        if (items == null || items.Count == 0) return;
        items.Sort((a, b) => b.Progress.CompareTo(a.Progress));
        float limit = 1f;
        foreach (var it in items)
        {
            it.Progress = Math.Min(it.Progress + step, limit);
            if (it.Progress < 0f) it.Progress = 0f;
            limit = it.Progress - Spacing;
        }
    }
}
