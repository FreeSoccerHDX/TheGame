using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.49: the small village behind the main menu (and on the loading pictures): the game's own building models on a flat
/// clearing, with gnomes felling trees, hoeing the fields and carrying goods. Scenery only: no session, no authority;
/// the figures follow fixed rounds over a walk grid. Added to the demo world by Main.EnterMenu.
/// </summary>
public partial class MenuVillage49 : Node3D
{
    /// <summary>A village of the first ages (main menu).</summary>
    public static readonly string[] Village =
    {
        "town_center", "storehouse", "well", "house", "house", "sawmill", "house", "mill", "field", "field", "gatherer", "house", "coop", "field", "woodcutter_hut", "watchtower", "workbench",
        "campfire", "deco_lantern", "deco_haybales", "deco_barrels", "deco_lantern", "deco_bench", "deco_flowerbed", "deco_signpost", "deco_lantern", "deco_flagpole", "deco_haybales",
    };
    /// <summary>A town of the later ages (second loading picture).</summary>
    public static readonly string[] Town =
    {
        "town_center", "deco_fountain", "storehouse", "stone_house", "tenement", "school", "laboratory", "smelter", "stone_house", "mechanics_workshop", "steam_engine", "blast_furnace", "weapon_smith", "stone_house",
        "factory", "mill", "field", "field", "tenement", "stone_tower", "stone_tower", "brickworks",
        "deco_statue", "deco_lantern", "deco_lantern", "deco_bench", "deco_flowerbed", "deco_lantern", "deco_barrels", "deco_flagpole", "deco_lantern", "deco_flowerbed",
    };

    /// <summary>Half the edge of the walk grid (m) and metres around the outermost building without trees.</summary>
    const int Half = 52;
    const float Clearing = 5f;
    /// <summary>Free metres between two buildings, so that gnomes pass.</summary>
    const int Gap = 2;
    const float WalkSpeed = 1.5f;

    sealed record Placed(BuildingDef Def, Footprint Area, int Rotation, Node3D Node);
    /// <summary>One stop of a round: where, what it looks at, the tool, how long, and the load carried on from there.</summary>
    readonly record struct Stop(Vector2 At, Vector2 LookAt, string Tool, float Seconds, string Load);
    sealed class Figure
    {
        public WorkerModel Model;
        public Stop[] Round;
        public int Next;
        public Vector2 At;
        public Vector2[] Path = Array.Empty<Vector2>();
        public int Step;
        public float Work, Facing;
        public bool Working;
    }

    readonly List<Placed> _buildings = new();
    readonly List<Figure> _figures = new();
    readonly AStarGrid2D _grid = new() { Region = new Rect2I(-Half, -Half, 2 * Half, 2 * Half), DiagonalMode = AStarGrid2D.DiagonalModeEnum.OnlyIfNoObstacles };
    WorldView _view;
    int _x, _z;

    /// <summary>World position of the village centre.</summary>
    public (double X, double Z) Centre => (_x, _z);
    /// <summary>Buildings and gnomes shown (tests).</summary>
    public int BuildingCount => _buildings.Count;
    public int GnomeCount => _figures.Count;
    /// <summary>Gnomes walking or working right now (tests).</summary>
    public int Busy => _figures.Count(f => f.Working || f.Step < f.Path.Length);
    /// <summary>Metres walked by all gnomes (tests).</summary>
    public double Walked { get; private set; }

    /// <summary>The flattest dry clearing near (<paramref name="nearX"/>, <paramref name="nearZ"/>): the smallest height difference on rings up to 26 m.</summary>
    public static (int X, int Z) FindSite(WorldGenerator gen, double nearX, double nearZ)
    {
        (int X, int Z) best = ((int)nearX, (int)nearZ);
        double bestScore = double.MaxValue;
        for (int dz = -240; dz <= 240; dz += 24)
        for (int dx = -240; dx <= 240; dx += 24)
        {
            int x = (int)nearX + dx, z = (int)nearZ + dz;
            float lo = float.MaxValue, hi = float.MinValue;
            for (int i = 0; i < 17; i++)
            {
                double a = i * Math.Tau / 8, r = i == 16 ? 0 : i < 8 ? 13 : 26;
                float h = gen.Height(x + Math.Cos(a) * r, z + Math.Sin(a) * r);
                lo = Math.Min(lo, h);
                hi = Math.Max(hi, h);
            }
            if (lo < 1f) continue;
            double score = hi - lo + Math.Sqrt(dx * dx + dz * dz) * 0.004;
            if (score < bestScore) (best, bestScore) = ((x, z), score);
        }
        return best;
    }

    /// <summary>Builds the village at (<paramref name="x"/>, <paramref name="z"/>) in <paramref name="view"/> (already in the tree) and clears the trees.</summary>
    public static MenuVillage49 Build(WorldView view, int x, int z, IEnumerable<string> buildings)
    {
        var v = new MenuVillage49 { Name = "MenuVillage", _view = view, _x = x, _z = z };
        view.AddChild(v);
        v.Follow();
        v._grid.Update();
        foreach (string id in buildings)
            if (BuildingDatabase.Get("building." + id) is { } def) v.Place(def);
        var trees = v.ClearTrees();
        v.Populate(trees);
        return v;
    }

    /// <summary>The world shifts its origin in steps: the village keeps its place.</summary>
    void Follow() => Position = new Vector3((float)(_x - _view.OriginX), 0f, (float)(_z - _view.OriginZ));

    float Ground(double x, double z) => Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, x, z), 0f);

    // ---------------------------------------------------------------- buildings

    /// <summary>Puts a building on the free place nearest to the centre, its front towards the centre.</summary>
    void Place(BuildingDef def)
    {
        bool small = def.SizeX * def.SizeZ <= 2;
        int gap = small ? 1 : Gap;
        double start = _buildings.Count == 0 ? 0 : small ? 5.5 : 9;
        for (double r = start; r < Half - 8; r += 1)
        for (int i = 0; i < 24; i++)
        {
            // Every building starts its search at another angle, so the village grows evenly to all sides.
            double a = (i + _buildings.Count * 7) * Math.Tau / 24;
            double cx = Math.Cos(a) * r, cz = Math.Sin(a) * r;
            int rot = Math.Abs(cx) > Math.Abs(cz) ? cx > 0 ? 3 : 1 : cz > 0 ? 0 : 2; // front (−Z at 0, clockwise) to the centre
            var size = Footprint.Of(def, 0, 0, rot);
            var area = new Footprint((int)Math.Round(cx - size.W * 0.5), (int)Math.Round(cz - size.D * 0.5), size.W, size.D);
            var wide = new Footprint(area.X0 - gap, area.Z0 - gap, area.W + 2 * gap, area.D + 2 * gap);
            if (_buildings.Any(b => b.Area.Overlaps(wide))) continue;
            Add(def, area, rot);
            return;
        }
    }

    void Add(BuildingDef def, Footprint area, int rot)
    {
        var world = new Footprint(area.X0 + _x, area.Z0 + _z, area.W, area.D);
        var (floor, bottom) = Foundations.Extent(world, (x, z) => Ground(x, z));
        var node = new Node3D { Name = $"B{_buildings.Count}", Position = new Vector3((float)area.CenterX, floor, (float)area.CenterZ), Rotation = new Vector3(0f, -Mathf.DegToRad(BuildAngle.Degrees(rot)), 0f) };
        AddChild(node);
        var model = BuildingModels.Create(def, def.Id == VillageRules.House ? _buildings.Count % 2 : def.Id == VillageRules.TownCenter ? 2 : 0);
        if (model != null)
        {
            node.AddChild(model);
            FoodModels.Refresh(node, new Building { Def = def.Id, Food = new FoodState { Stage = 2 + _buildings.Count % 2, Working = true } });
        }
        bool field = def.Id == FoodRules.Field;
        if (!field && floor - bottom > Foundations.Sink + 0.03f)
        {
            var under = BuildingView.CreateFoundation(def, floor - bottom);
            node.AddChild(under);
            StaticBatch.Bake(under);
        }
        if (field) node.Position = new Vector3(node.Position.X, Ground(world.CenterX, world.CenterZ), node.Position.Z);
        _buildings.Add(new Placed(def, area, rot, node));
        if (field) return; // gnomes walk on their fields
        foreach (var (x, z) in area.Cells()) _grid.SetPointSolid(new Vector2I(x, z));
    }

    /// <summary>Removes trees and rocks between the buildings (stumps too); returns the trees at the edge.</summary>
    List<Vector2> ClearTrees()
    {
        var gen = _view.Generator;
        var changes = new WorldChanges(gen.Seed);
        var edge = new List<Vector2>();
        foreach (var n in new ResourceField(gen, changes).Near(_x, _z, Half * 1.4))
        {
            var at = new Vector2((float)(n.X - _x), (float)(n.Z - _z));
            if (_buildings.Any(b => Distance(b.Area, at) < Clearing + n.Scale) || at.Length() < 14f)
                changes.ApplyState(n.Id, new ResourceState(0, n.MaxUnits, NodeStatus.Depleted, 0) { Cleared = true });
            else if (_grid.IsInBoundsv(Cell(at)))
            {
                _grid.SetPointSolid(Cell(at));
                if (n.Id.Kind == ResourceKind.Tree) edge.Add(at);
            }
        }
        _view.Terrain.AttachChanges(changes);
        return edge.OrderBy(t => t.LengthSquared()).ToList();
    }

    static float Distance(Footprint f, Vector2 p)
    {
        float dx = Math.Max(Math.Max(f.X0 - p.X, p.X - f.X1), 0f), dz = Math.Max(Math.Max(f.Z0 - p.Y, p.Y - f.Z1), 0f);
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    static Vector2I Cell(Vector2 p) => new(Mathf.FloorToInt(p.X), Mathf.FloorToInt(p.Y));

    // ---------------------------------------------------------------- gnomes

    /// <summary>In front of a building's door, <paramref name="side"/> metres to one side.</summary>
    static Vector2 Door(Placed b, float side = 0f)
    {
        var (fx, fz) = b.Rotation switch { 0 => (0, -1), 1 => (1, 0), 2 => (0, 1), _ => (-1, 0) };
        float reach = (fx != 0 ? b.Area.W : b.Area.D) * 0.5f + 0.9f;
        return new Vector2((float)b.Area.CenterX + fx * reach - fz * side, (float)b.Area.CenterZ + fz * reach + fx * side);
    }

    static Vector2 Middle(Placed b) => new((float)b.Area.CenterX, (float)b.Area.CenterZ);

    Placed Find(string id, int index = 0) => _buildings.Where(b => b.Def.Id == "building." + id).ElementAtOrDefault(index);

    void Populate(List<Vector2> trees)
    {
        var rng = new Random(49);
        var store = Find("storehouse") ?? _buildings.FirstOrDefault();
        if (store == null) return;
        Stop Deliver(float side) => new(Door(store, side), Middle(store), null, 1.2f, null);

        // Woodcutters: a tree at the edge each, the logs to the storehouse.
        for (int i = 0; i < 4 && i * 3 < trees.Count; i++)
        {
            var tree = trees[i * 3];
            var stand = tree + (Vector2.Zero - tree).Normalized() * 1.1f;
            Send(new[] { new Stop(stand, tree, "axe", 9f + i, "item.wood"), Deliver(i * 0.8f - 1.2f) }, i % 2);
        }
        // The fields: hoeing at three places, now and then a sack to the storehouse.
        foreach (var (field, i) in _buildings.Where(b => b.Def.Id == FoodRules.Field).Select((b, i) => (b, i)))
        {
            var m = Middle(field);
            Send(new[]
            {
                new Stop(m + new Vector2(-1.2f, -1f), m + new Vector2(-1.2f, 1f), "hoe", 7f, null),
                new Stop(m + new Vector2(1.1f, 0.8f), m + new Vector2(1.1f, -1f), "hoe", 8f, null),
                new Stop(m + new Vector2(0f, 1.3f), m, "basket", 3f, "item.wheat"),
                Deliver(1.6f),
            }, i);
        }
        // Carriers between the workplaces and the storehouse, a smith at the workbench and two strollers.
        foreach (var (id, load) in new[] { ("mill", "item.bread"), ("sawmill", "item.wood"), ("gatherer", "item.apple"), ("smelter", "item.iron_ore"), ("factory", "item.gear") })
            if (Find(id) is { } b) Send(new[] { new Stop(Door(b, 0.5f), Middle(b), null, 2.5f, load), Deliver(-1.8f) }, 0);
        foreach (string id in new[] { "workbench", "sawmill", "weapon_smith" })
            if (Find(id) is { } bench) Send(new[] { new Stop(Door(bench, -0.6f), Middle(bench), "hammer", 14f, null), new Stop(Door(bench, 2f), Vector2.Zero, null, 2f, null) }, 0);
        var doors = _buildings.Where(b => b.Def.Id is "building.house" or "building.stone_house" or "building.well" or "building.deco_fountain" or "building.town_center").ToList();
        for (int i = 0; i < 4 && doors.Count > 2; i++)
            Send(doors.OrderBy(_ => rng.Next()).Take(4).Select(d => new Stop(Door(d, 0.4f * i), i % 2 == 0 ? Middle(d) : Vector2.Zero, null, 3f + i, null)).ToArray(), 0);
    }

    void Send(Stop[] round, int first)
    {
        var f = new Figure { Model = new WorkerModel { Name = $"Gnome{_figures.Count}" }, Round = round, Next = first % round.Length };
        AddChild(f.Model);
        f.Model.SetTeamColor(_figures.Count % 5 == 4 ? new Color(0.2f, 0.42f, 0.7f) : new Color(0.75f, 0.16f, 0.14f));
        f.At = round[f.Next].At;
        Arrive(f);
        f.Work *= 0.2f + 0.16f * (_figures.Count % 5); // not all in step
        _figures.Add(f);
        Show(f);
    }

    void Arrive(Figure f)
    {
        var s = f.Round[f.Next];
        (f.Working, f.Work) = (true, s.Seconds);
        f.Path = Array.Empty<Vector2>();
        f.Step = 0;
        f.Model.SetLoad(null);
        f.Model.SetTool(s.Tool);
        f.Facing = Towards(s.LookAt - f.At, f.Facing);
    }

    void Leave(Figure f)
    {
        f.Working = false;
        f.Model.SetLoad(f.Round[f.Next].Load);
        f.Next = (f.Next + 1) % f.Round.Length;
        var goal = f.Round[f.Next].At;
        var (from, to) = (Cell(f.At), Cell(goal));
        // A solid start or goal cell (a tree's own cell) does not hold anybody up: the grid takes the nearest free way.
        f.Path = _grid.IsInBoundsv(from) && _grid.IsInBoundsv(to)
            ? _grid.GetPointPath(from, to, allowPartialPath: true).Skip(1).SkipLast(1).Select(p => p + new Vector2(0.5f, 0.5f)).Append(goal).ToArray()
            : new[] { goal };
        f.Step = 0;
    }

    static float Towards(Vector2 d, float old) => d.LengthSquared() < 1e-4f ? old : Mathf.Atan2(-d.X, -d.Y);

    public override void _Process(double delta)
    {
        if (!IsInstanceValid(_view)) return;
        Follow();
        float dt = Mathf.Min((float)delta, 0.1f);
        foreach (var b in _buildings)
            if (b.Node.GetNodeOrNull<Node3D>("Model") is { } model) SteamModels.Animate(model, true, dt);
        foreach (var f in _figures)
        {
            bool atWork = f.Working;
            if (atWork)
            {
                if ((f.Work -= dt) <= 0f) Leave(f);
            }
            else
            {
                float way = WalkSpeed * dt;
                while (way > 0f && f.Step < f.Path.Length)
                {
                    var d = f.Path[f.Step] - f.At;
                    float len = d.Length();
                    float go = Mathf.Min(way, len);
                    if (len > 1e-3f)
                    {
                        f.At += d / len * go;
                        f.Facing = Mathf.LerpAngle(f.Facing, Towards(d, f.Facing), 1f - Mathf.Exp(-dt * 9f));
                    }
                    Walked += go;
                    way -= go;
                    if (go >= len - 1e-3f) f.Step++;
                }
                if (f.Step >= f.Path.Length) Arrive(f);
            }
            f.Model.Animate(dt, atWork ? 0f : WalkSpeed, atWork && f.Model.Tool != null, 1.1f);
            Show(f);
        }
    }

    void Show(Figure f)
    {
        f.Model.Position = new Vector3(f.At.X, Ground(_x + (double)f.At.X, _z + (double)f.At.Y), f.At.Y);
        f.Model.Rotation = new Vector3(0f, f.Facing, 0f);
    }
}
