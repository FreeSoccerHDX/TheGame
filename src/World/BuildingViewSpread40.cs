using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.40 (agent L): a wall line puts up to some hundred buildings into the store at once; creating all their models in one
// frame froze the game (40 palisade sites: 70 ms). The first few are shown at once (a single placed building as always),
// the rest a fixed number per frame: a line of 40 stands after about twenty frames. Counts, not times, so tests see the same.
public partial class BuildingView
{
    /// <summary>New building models per frame when many are placed at once.</summary>
    public const int AddsPerFrame = 2;

    readonly Queue<long> _later = new();
    readonly HashSet<long> _laterIds = new();
    int _addedNow;

    /// <summary>Placed buildings whose model follows on the next frames (tests).</summary>
    public int AddsWaiting => _later.Count + _minesComing.Count;

    /// <summary>Notes a new building for one of the next frames when this frame already created its share.</summary>
    bool AddLater(Building b)
    {
        if (_toShow.Count > 0) return false; // still loading: ShowQueued limits by time
        if (_laterIds.Contains(b.Id)) return true; // changed while it waits: created from the store later
        if (_addedNow < AddsPerFrame)
        {
            _addedNow++;
            return false;
        }
        _later.Enqueue(b.Id);
        _laterIds.Add(b.Id);
        return true;
    }

    readonly Dictionary<long, System.Threading.Tasks.Task> _minesComing = new();

    /// <summary>
    /// 0.51: a new mine appears once its exterior is computed (a few frames, on a worker thread; at once when the preview had
    /// prepared it). Only the preview of the own hand did that: mines of other players and AI clans stopped the picture.
    /// </summary>
    bool MineLater(Building b)
    {
        if (_toShow.Count > 0 || _view?.Generator is not { } gen || BuildingDatabase.Get(b.Def) is not { } def || !MineRules.IsWallMine(def)) return false;
        if (!_minesComing.TryGetValue(b.Id, out var work)) work = MineModels.PrepareNow(b, def, gen, BaseHeight(b, def, out _));
        if (work.IsCompleted)
        {
            _minesComing.Remove(b.Id);
            return false;
        }
        _minesComing[b.Id] = work;
        return true;
    }

    /// <summary>Once a frame: creates the next waiting models.</summary>
    void ShowLater()
    {
        _addedNow = 0;
        if (_minesComing.Count > 0)
            foreach (var (id, work) in _minesComing)
            {
                if (!work.IsCompleted) continue;
                if (!_nodes.ContainsKey(id) && _store.Get(id) is { } mine) Add(mine);
                _minesComing.Remove(id);
                break; // one a frame
            }
        while (_addedNow < AddsPerFrame && _later.TryDequeue(out long id))
        {
            _laterIds.Remove(id);
            if (!_nodes.ContainsKey(id) && _store.Get(id) is { } b) Add(b);
        }
    }

    readonly Dictionary<string, Node3D> _prototypes = new();

    /// <summary>Builds the scaffold of a type while it is still in the hand (the first one took 7 ms in the frame of the click).</summary>
    public void WarmSite(BuildingDef def)
    {
        if (def != null && !RampRules.IsRamp(def) && !WayRules.IsLevelSite(def) && _prototypes.TryAdd("site:" + def.Id, null)) _prototypes["site:" + def.Id] = SitePrototype(def);
    }

    (string Def, int X, int Z, int Rotation) _mineSpot;
    int _mineRest;

    /// <summary>
    /// 0.49: a mine in the hand that rests at a spot where it may stand gets its exterior computed ahead (MineModels.Prepare):
    /// the click showed it only after 20–100 ms of work in one frame.
    /// </summary>
    public void WarmMine(BuildingDef def, int x, int z, int rotation)
    {
        if (!MineRules.IsWallMine(def) || _view?.Generator is not { } gen) return;
        var spot = (def.Id, x, z, rotation);
        if (spot != _mineSpot) (_mineSpot, _mineRest) = (spot, 0);
        if (++_mineRest != 3) return; // not for every cell the pointer passes
        var b = new Building { Def = def.Id, X = x, Z = z, Rotation = rotation, Construction = 0f };
        if (def.Mine?.Veins == true && _view.Session?.Changes is { } ch)
        {
            var (kind, share) = MineRules.Vein(def.Mine, ch.Seed, b.GetFootprint(def)); // as GameAuthority.Mine.cs at placing
            (b.Ore, b.OreShare) = (kind, share);
        }
        MineModels.Prepare(b, def, gen, BaseHeight(b, def, out _), 0);
    }

    static Node3D SitePrototype(BuildingDef def)
    {
        var m = VillageModels.Site(def, 0f);
        StaticBatch.Bake(m);
        return m;
    }

    /// <summary>A copy of a model that is built only once per <paramref name="key"/> (the copies share its meshes and materials).</summary>
    Node3D CopyOf(string key, System.Func<Node3D> build)
    {
        if (!_prototypes.TryGetValue(key, out var proto)) _prototypes[key] = proto = build();
        return (Node3D)proto.Duplicate();
    }

    void FreePrototypes()
    {
        foreach (var p in _prototypes.Values) p.Free();
        _prototypes.Clear();
    }

    /// <summary>Stairs and buildings on platforms: their height follows from the buildings around them.</summary>
    static bool HeightDependsOnOthers(Building b) => b.Level != 0 || LevelRules.IsConnector(BuildingDatabase.Get(b.Def));
}
