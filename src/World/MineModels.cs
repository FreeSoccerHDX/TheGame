using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 3D model of the mine (0.13, src/Game/Mine.cs). 0.38 (agent D): drawn anew by MineExterior (rock mass with the timbered
// portal, dark tunnel, rails, cart, ore and spoil heaps, lean-to, lanterns, rubble). Two uses:
// - Create: the model of the def (build preview, open ground): the exterior on flat ground (no terrain known).
// - Fit: a placed mine gets its exterior fitted to the real terrain ("CliffSet": the rock mass hugs the wall behind it,
//   fills the strip up to it = the solid MineBodyRules boxes) and the plain model is hidden. Rebuilt only when the
//   footprint, base, level, vein, construction stage or ground change. Same conventions as BuildingModels: origin at the
//   footprint centre on the ground, front towards −Z. Hooked into BuildingModels.Create and BuildingView.PlaceBuilding.
public static class MineModels
{
    /// <summary>Model of a mine id (or any def with a "mine" block), or null.</summary>
    public static Node3D Create(string id, BuildingDef def) =>
        id == MineRules.Mine || id == "mine" || MineRules.IsWallMine(def) ? Mine(def) : null;

    static Node3D Mine(BuildingDef def) => MineExterior.Commit(PlainOf(def).Value, "Mine");

    static Lazy<MineExterior.Shape> PlainOf(BuildingDef def)
    {
        float w = def?.SizeX > 0 ? def.SizeX : 5, d = def?.SizeZ > 0 ? def.SizeZ : 4;
        return Plain.GetOrAdd((w, d), static s => new Lazy<MineExterior.Shape>(() => PlainShape(s.W, s.D)));
    }

    /// <summary>
    /// 0.51: the plain exterior of each size, computed once. Every placed mine computed its own, only to hide it behind the one
    /// fitted to its cliff.
    /// </summary>
    static readonly System.Collections.Concurrent.ConcurrentDictionary<(float W, float D), Lazy<MineExterior.Shape>> Plain = new();

    static MineExterior.Shape PlainShape(float w, float d)
    {
        var spec = new MineExterior.Spec
        {
            W = w,
            D = d,
            Rise = 4f,
            Behind = 1.5f,
            Beside = 0.5f,
            Seed = 7,
        };
        spec.Body.Add((-w / 2, -d / 2, w / 2, d / 2));
        return MineExterior.Compute(spec);
    }

    const string SetName = "CliffSet";

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<WorldGenerator, Func<double, double, float>> FillGrounds = new();

    /// <summary>
    /// 0.44: the ground every client-side user of the rock fill (MineBodyRules) asks: the generator's heights, as the
    /// authority's GroundAt. The drawn surface (TileBuilder.SurfaceHeight) differs at the cell centres the fill samples, so
    /// the client blocked the hero and drew rock where the server let workers walk (M5 mine38). One delegate per generator
    /// (MineBodyRules caches per delegate).
    /// </summary>
    public static Func<double, double, float> FillGround(WorldGenerator gen) => gen == null ? null : FillGrounds.GetValue(gen, g => g.Height);

    /// <summary>0.38: the fitted exterior shown (tests).</summary>
    public static bool Fitted(Node3D buildingNode) => buildingNode?.GetNodeOrNull<Node3D>(SetName) != null;

    /// <summary>
    /// 0.38: builds (or keeps) the terrain-fitted exterior of a placed mine under its building node and hides the plain model
    /// (and the construction scaffold: the exterior shows the stages itself). <paramref name="baseY"/> = the node's height.
    /// </summary>
    public static void Fit(Node3D node, Building b, BuildingDef def, WorldGenerator gen, float baseY)
    {
        if (node == null || b == null || def == null || gen == null) return;
        int stage = StageOf(b, def);
        var (key, make) = Plan(b, def, gen, baseY, stage);
        var old = node.GetNodeOrNull<Node3D>(SetName);
        if (old != null && old.HasMeta("key") && (string)old.GetMeta("key") == key)
        {
            HideModel(node);
            return;
        }
        if (old != null)
        {
            node.RemoveChild(old);
            old.QueueFree();
        }
        // 0.49: usually computed ahead (Prepare); a task that is still at it is nearer the end than a new start.
        var shape = Ahead.Remove(key, out var task) && !task.IsFaulted ? task.GetAwaiter().GetResult() : make();
        var set = MineExterior.Commit(shape, SetName);
        MineExterior.Dress(set, gen.Biomes.At(b.X + 0.5, b.Z + 0.5));
        set.SetMeta("key", key);
        set.SetMeta("rise", shape.Rise);
        // The node is turned (and scaled in y for stairs only): the set lives in its local frame.
        node.AddChild(set);
        HideModel(node);
        if (stage < 3) Prepare(b, def, gen, baseY, stage + 1); // the next stage of the building work
    }

    static int StageOf(Building b, BuildingDef def) => b.Construction == null ? 3 : Math.Clamp((int)(VillageRules.Progress(b, def) * 3f), 0, 2);

    /// <summary>0.49: exteriors computed on worker threads before they are shown, by key (main thread only; the oldest go first).</summary>
    static readonly Dictionary<string, Task<MineExterior.Shape>> Ahead = new();
    static readonly Queue<string> AheadOrder = new();
    const int AheadKept = 12;

    /// <summary>0.49: exteriors waiting to be shown (tests).</summary>
    public static int Prepared => Ahead.Count;

    /// <summary>
    /// 0.49: computes the exterior of a mine that will probably be shown soon (the preview rests at this spot, the next stage of
    /// the building work) off the main thread. Asking again for the same one costs only its key.
    /// </summary>
    public static void Prepare(Building b, BuildingDef def, WorldGenerator gen, float baseY, int stage) => Start(b, def, gen, baseY, stage);

    /// <summary>
    /// 0.51: the same for the stage a building is in now; the task ends when its exterior can be shown without a wait. The first of
    /// a size also computes the plain exterior there (it cost 50 ms of the picture in which the mine appeared).
    /// </summary>
    public static Task PrepareNow(Building b, BuildingDef def, WorldGenerator gen, float baseY)
    {
        var fitted = Start(b, def, gen, baseY, StageOf(b, def));
        var plain = PlainOf(def);
        return plain.IsValueCreated ? fitted : Task.WhenAll(fitted, Task.Run(() => plain.Value));
    }

    static Task Start(Building b, BuildingDef def, WorldGenerator gen, float baseY, int stage)
    {
        if (b == null || def == null || gen == null) return Task.CompletedTask;
        var (key, make) = Plan(b.Clone(), def, gen, baseY, stage);
        if (Ahead.TryGetValue(key, out var known)) return known;
        var task = Ahead[key] = Task.Run(make);
        AheadOrder.Enqueue(key);
        while (Ahead.Count > AheadKept && AheadOrder.TryDequeue(out string oldest)) Ahead.Remove(oldest);
        while (AheadOrder.Count > AheadKept * 4) AheadOrder.Dequeue();
        return task;
    }

    /// <summary>What an exterior depends on, as a key, and the work that computes it (any thread; <paramref name="b"/> must not change meanwhile).</summary>
    static (string Key, Func<MineExterior.Shape> Make) Plan(Building b, BuildingDef def, WorldGenerator gen, float baseY, int stage)
    {
        var f = b.GetFootprint(def);
        Func<double, double, float> G = new SurfaceMemo(gen).Height; // 0.40: the same few metres are asked thousands of times (a mine took 170 ms)
        int tier = b.Construction == null && UpgradeRules.CanUpgrade(def) ? UpgradeRules.Tier(b) : 0;
        var ore = b.Ore ?? VeinKind.None;
        if (ore != VeinKind.None && b.OreShare <= 0) ore = VeinKind.None;
        float yaw = -Mathf.DegToRad(BuildAngle.Degrees(b.Rotation));
        var basis = new Basis(Vector3.Up, yaw);
        // Terrain signature: a few heights around (levelling nearby rebuilds it).
        float sig = 0f;
        for (int k = 0; k < 9; k++)
        {
            var o = basis * new Vector3((k % 3 - 1) * 3f, 0, (k / 3 - 1) * 3f + 2f);
            sig += G(f.CenterX + o.X, f.CenterZ + o.Z) * (k + 1);
        }
        var fill = MineBodyRules.Boxes(f, b.Rotation, FillGround(gen)); // 0.44: as the server and the hitbox
        string key = FormattableString.Invariant($"{gen.Seed}:{f.X0},{f.Z0},{b.Rotation},{baseY:0.00},{tier},{ore},{stage},{sig:0.0}");
        foreach (var box in fill) key += FormattableString.Invariant($"|{box.X0},{box.Z0},{box.W},{box.D}"); // 0.38: a terrain edit changing the fill rebuilds
        return (key, Make);

        MineExterior.Shape Make()
        {
            var inv = basis.Inverse();
            Vector3 Local(double wx, double wz) => inv * new Vector3((float)(wx - f.CenterX), 0, (float)(wz - f.CenterZ));
            float w = def.SizeX, d = def.SizeZ;
            var spec = new MineExterior.Spec
            {
                W = w,
                D = d,
                T = (lx, lz) =>
                {
                    var o = basis * new Vector3(lx, 0, lz);
                    return G(f.CenterX + o.X, f.CenterZ + o.Z) - baseY;
                },
                Rise = MineRules.FaceRise(b, def, G) - (baseY - G(f.CenterX, f.CenterZ)),
                Tier = tier,
                Ore = ore,
                Stage = stage,
                Seed = (int)((uint)(b.X * 73856093) ^ (uint)(b.Z * 19349663)) & 0xFFFF,
            };
            spec.Body.Add((-w / 2, -d / 2, w / 2, d / 2));
            foreach (var box in fill)
            {
                var a = Local(box.X0, box.Z0);
                var c = Local(box.X1, box.Z1);
                spec.Body.Add((Mathf.Min(a.X, c.X), Mathf.Min(a.Z, c.Z), Mathf.Max(a.X, c.X), Mathf.Max(a.Z, c.Z)));
            }
            return MineExterior.Compute(spec);
        }
    }

    static void HideModel(Node3D node)
    {
        foreach (var name in new[] { "Model", VillageModels.SiteName, "Fallback", "Foundation" }) // the exterior stands on the ground itself
            if (node.GetNodeOrNull<Node3D>(name) is { } m && m.Visible) m.Visible = false;
    }
}
