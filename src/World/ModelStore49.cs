using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.49: every kind of building is modelled once and copied from then on. A building is made of up to some hundred parts that
/// are merged into a few meshes: 10–110 ms for each house of a town, 100–900 ms for the first of its kind, in one frame. A
/// copy costs less than 1 ms, and the originals are made on a worker thread while the main menu is shown.
/// Not copied: models with moving parts of their own (scripts, MultiMeshes), mines (fitted to their cliff), houses with levels
/// (BuildingView.CopyOf) and everything when asset packs are active (their models are loaded on the main thread).
/// </summary>
public static class ModelStore
{
    /// <summary>The finished originals, never in the tree. Null = this kind cannot be copied. Main thread only.</summary>
    static readonly Dictionary<BuildingDef, Node3D> Originals = new();
    static readonly ConcurrentQueue<(int Round, BuildingDef Def, Node3D Model)> Finished = new();
    static object _packs, _buildings;
    static int _round;
    static Task _work;

    /// <summary>Originals made on the worker thread and on the main thread, copies made (tests, bench).</summary>
    public static int Prepared, MadeHere, Copies;
    /// <summary>All originals are there.</summary>
    public static bool Ready { get { Collect(); return _work is not { IsCompleted: false }; } }

    static bool Suits(BuildingDef def) => def != null && !MineRules.IsMine(def) && !HousingRules.HasLevels(def) && !DrillRules.IsDrill(def) && !WonderRules.Is(def)
        && !RampRules.IsRamp(def) && !WayRules.IsLevelSite(def);

    /// <summary>A model of this kind of building with its parts merged, or null: the caller makes its own.</summary>
    public static Node3D Copy(BuildingDef def)
    {
        if (!Suits(def) || !StaticBatch.Enabled || ModAssets.Count > 0) return null;
        Collect();
        if (!Originals.TryGetValue(def, out var original))
        {
            MadeHere++;
            Originals[def] = original = Make(def);
        }
        if (original == null) return null;
        Copies++;
        return (Node3D)original.Duplicate();
    }

    /// <summary>0.52.1: this kind is known not to be copied (its model has moving parts or changes).</summary>
    public static bool NeedsOwn(BuildingDef def)
    {
        Collect();
        return !Suits(def) || Originals.TryGetValue(def, out var original) && original == null;
    }

    /// <summary>Makes all originals that are missing on a worker thread. Call it again whenever the buildings may have changed.</summary>
    public static void Prepare()
    {
        Collect();
        if (_work is { IsCompleted: false } || !StaticBatch.Enabled || ModAssets.Count > 0) return;
        if (DisplayServer.GetName() == "headless") return; // a server shows nothing, and the stand-in renderer takes meshes from one thread only
        var missing = BuildingDatabase.All.Where(d => Suits(d) && !Originals.ContainsKey(d)).ToList();
        if (missing.Count == 0) return;
        int round = _round;
        _work = Task.Factory.StartNew(() =>
        {
            var thread = Thread.CurrentThread;
            thread.Priority = ThreadPriority.BelowNormal;
            foreach (var def in missing)
            {
                if (Volatile.Read(ref _round) != round) return;
                try
                {
                    Finished.Enqueue((round, def, Make(def)));
                }
                catch (Exception e)
                {
                    GD.PushWarning($"[models] {def.Id}: {e.Message}"); // made on the main thread when it is needed
                }
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    /// <summary>Takes over what the worker thread has finished; forgets everything after the buildings or asset packs changed.</summary>
    static void Collect()
    {
        object packs = ModAssets.Version, buildings = BuildingDatabase.All;
        if (!ReferenceEquals(packs, _packs) || !ReferenceEquals(buildings, _buildings))
        {
            (_packs, _buildings) = (packs, buildings);
            Clear();
        }
        while (Finished.TryDequeue(out var f))
        {
            if (f.Round == _round && Originals.TryAdd(f.Def, f.Model)) Prepared++;
            else f.Model?.Free();
        }
    }

    /// <summary>The end of the game: waits for the model being made, then frees all.</summary>
    public static void Release()
    {
        Interlocked.Increment(ref _round);
        _work?.Wait(2000);
        Clear();
        while (Finished.TryDequeue(out var f)) f.Model?.Free();
    }

    static void Clear()
    {
        Interlocked.Increment(ref _round);
        foreach (var model in Originals.Values) model?.Free();
        Originals.Clear();
    }

    static Node3D Make(BuildingDef def)
    {
        var model = BuildingModels.Create(def);
        if (model == null) return null;
        if (Copyable(model)) StaticBatch.BakeCopied(model);
        else StaticBatch.Bake(model);
        if (Copyable(model)) return model;
        model.Free();
        return null;
    }

    internal static bool Copyable(Node node)
    {
        if (node is MultiMeshInstance3D || node.GetScript().VariantType != Variant.Type.Nil) return false;
        foreach (var child in node.GetChildren())
            if (!Copyable(child)) return false;
        return true;
    }
}
