using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.40 z-fighting check over all buildings (tour step "zfight"). A second BuildingView with a store of its own shows every
// building type in every look (construction stages, upgrade levels, rotations, 45° gates), walls in every joint (next to
// gates, towers, stairs and paths, over a slope) and mines at real cliffs on the real terrain, exactly as in the game; the
// drawn triangles of each scene go through CoplanarScan. Nothing reaches the authority. Then a wall, a mine and a town centre
// are filmed near and far with a camera moved by a hair: hardly any pixel may change (flicker).
public partial class Main
{
    /// <summary>One scene: buildings (world cells), a name.</summary>
    sealed record ZScene(string Name, List<Building> Buildings);

    static Building ZB(string def, int x, int z, int rotation = 0, int tier = 0, float? construction = null, int level = 0) =>
        new() { Def = def, X = x, Z = z, Rotation = rotation, Tier = tier, Construction = construction, Level = level, Team = VillageRules.DefaultTeam, Owner = "zfight" };

    async Task TourZFight(string dir)
    {
        var gen = _world?.Generator;
        var p = _world?.Player;
        if (gen == null || p == null || _authority == null)
        {
            GD.Print("[auto] zfight: setup ok=False");
            return;
        }
        double hx0 = p.WorldX, hz0 = p.WorldZ;
        var rig = _world.Rig;
        var store = new BuildingStore();
        var view = new BuildingView { Name = "ZFightView" };
        view.Init(_world, store);
        _world.AddChild(view);
        bool hid = _world.Buildings.Visible;
        try
        {
            var lager = BuildingDatabase.Get(VillageRules.Storehouse);
            float Span(int x, int z, int half)
            {
                var (lo, hi) = Foundations.GroundSpan(new Footprint(x - half, z - half, 2 * half, 2 * half), (gx, gz) => TileBuilder.SurfaceHeight(gen, gx, gz));
                return hi - lo;
            }
            // 0.49: the first pass needs really level ground. Where the hero stood after other steps the free place could fall by a
            // few centimetres: neighbouring pieces then stood at different heights and met in one plane by chance, as on the slope.
            float H(int x, int z) => TileBuilder.SurfaceHeight(gen, x, z);
            bool Level(int x, int z, float most) => Math.Abs(H(x, z) - H(x + 6, z)) < most && Math.Abs(H(x, z) - H(x, z + 6)) < most && Span(x, z, 7) < most;
            (double X, double Z)? open = null;
            // The plain of the start is level; where the hero was left there may be none for hundreds of metres.
            var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter)?.GetFootprint();
            double fromX = tc?.CenterX ?? p.WorldX, fromZ = tc?.CenterZ ?? p.WorldZ;
            foreach (float most in new[] { 0.001f, 0.003f, 0.005f }) // the most level one there is
                open ??= GroundWhere(lager, fromX, fromZ, 12, 900, (x, z) => H(x, z) > 1.5f && Level(x, z, most));
            if (open == null)
            {
                float least = float.MaxValue;
                for (int r = 0; r <= 300; r += 12)
                    for (int k = 0; k < 16; k++)
                        least = Math.Min(least, Span((int)(fromX + r * Math.Cos(k * Math.PI / 8)), (int)(fromZ + r * Math.Sin(k * Math.PI / 8)), 7));
                GD.Print(Inv($"[auto] zfight: no level open ground (5 mm) within 900 m of ({fromX:0}, {fromZ:0}), least span there {least:0.0000} m ok=False"));
                return;
            }
            int ox = (int)Math.Floor(open.Value.X), oz = (int)Math.Floor(open.Value.Z);
            // A slope for the second pass: 0.5–0.8 m over 8 m (0.49: no steeper than the game lets anybody build).
            (int X, int Z) slope = (ox, oz);
            for (int r = 8; r < 600 && slope == (ox, oz); r += 6)
                for (int k = 0; k < 48 && slope == (ox, oz); k++)
                {
                    int x = ox + (int)(r * Math.Cos(k * Math.PI / 24)), z = oz + (int)(r * Math.Sin(k * Math.PI / 24));
                    if (TileBuilder.SurfaceHeight(gen, x, z) > 1.5f && Span(x, z, 4) is > 0.5f and < BuildRules.MaxSlope) slope = (x, z);
                }
            // The edge of a level place: a third of the footprint or more at the highest ground, the rest falling off.
            (int X, int Z)? edge = null;
            bool IsEdge(int x, int z)
            {
                float hi = float.MinValue, lo = float.MaxValue;
                var hs = new List<float>();
                for (int dz = -3; dz <= 3; dz++)
                for (int dx = -3; dx <= 3; dx++)
                {
                    float h = TileBuilder.SurfaceHeight(gen, x + dx, z + dz);
                    hs.Add(h);
                    hi = Math.Max(hi, h);
                    lo = Math.Min(lo, h);
                }
                return lo > 0.5f && hi - lo is > 0.3f and < 1.6f && hs.Count(h => hi - h < 0.002f) >= 16;
            }
            for (int r = 4; r < 300 && edge == null; r += 3)
                for (int k = 0; k < 24 && edge == null; k++)
                {
                    int x = ox + (int)(r * Math.Cos(k * Math.PI / 12)), z = oz + (int)(r * Math.Sin(k * Math.PI / 12));
                    if (IsEdge(x, z)) edge = (x, z);
                }
            GD.Print(Inv($"[auto] zfight: edge of a level place {(edge is { } ep ? $"({ep.X}, {ep.Z})" : "none")}"));
            if (slope == (ox, oz)) // 0.49: said aloud, the second pass silently ran on the level place
            {
                GD.Print("[auto] zfight: no slope within 600 m of the level place ok=False");
                return;
            }
            GD.Print(Inv($"[auto] zfight: flat place ({ox}, {oz}) span {Span(ox, oz, 7):0.0000} m, slope ({slope.X}, {slope.Z}) span {Span(slope.X, slope.Z, 4):0.00} m"));

            var scenes = new List<ZScene>();
            foreach (var def in BuildingDatabase.All)
            {
                if (MineRules.IsWallMine(def) || WayRules.IsPath(def)) continue; // at cliffs and in the wall scenes below
                var looks = new List<(string Name, int Tier, float? Site, int Rot)> { ("fertig", 0, null, 0) };
                if (def.Role == null) looks.Add(("gedreht", 0, null, 1));
                float build = VillageRules.BuildSeconds(def);
                foreach (float s in new[] { 0f, 0.5f, 0.97f }) looks.Add(($"Bau {s * 100:0} %", 0, build * s, 0));
                if (UpgradeRules.CanUpgrade(def))
                    for (int t = 1; t < UpgradeRules.MaxLevelOf(def); t++) looks.Add(($"Stufe {t + 1}", t, null, 0));
                if (BuildAngle.AllowsDiagonal(def)) looks.Add(("45 Grad", 0, null, 4));
                if (edge is { } e)
                    foreach (var (name, tier, site, rot) in new[] { looks[0], looks.First(l => l.Site != null) })
                        scenes.Add(new ZScene($"{def.Id} {name} Kante", new List<Building> { ZB(def.Id, e.X - def.SizeX / 2, e.Z - def.SizeZ / 2, rot, tier, site, LevelRules.IsPlatform(def) ? 1 : 0) }));
                foreach (var (name, tier, site, rot) in looks)
                    foreach (bool hill in new[] { false, true })
                    {
                        var (bx, bz) = hill ? slope : (ox, oz);
                        scenes.Add(new ZScene($"{def.Id} {name}{(hill ? " Hang" : "")}", new List<Building> { ZB(def.Id, bx - def.SizeX / 2, bz - def.SizeZ / 2, rot, tier, site, LevelRules.IsPlatform(def) ? 1 : 0) }));
                    }
            }
            foreach (bool hill in new[] { false, true })
            {
                var (bx, bz) = hill ? slope : (ox, oz);
                string h = hill ? " Hang" : "";
                foreach (var wall in BuildingDatabase.All.Where(DefenseRules.IsWall)) scenes.AddRange(ZWallScenes(wall.Id, bx, bz, h));
                // Paths crossing and beside a house.
                var path = new List<Building>();
                for (int i = -5; i <= 5; i++) path.Add(ZB(WayRules.Path, bx + i, bz + 3));
                for (int i = -4; i <= 2; i++) path.Add(ZB(WayRules.Path, bx + 3, bz + i));
                path.Add(ZB(VillageRules.House, bx - 2, bz - 2));
                scenes.Add(new ZScene("Wege am Haus" + h, path));
                scenes.Add(new ZScene("Plattformen mit Treppe" + h, new List<Building>
                {
                    ZB("building.platform", bx, bz, level: 1), ZB("building.platform", bx + BuildingDatabase.Get("building.platform").SizeX, bz, level: 1),
                    ZB("building.stairs", bx, bz + BuildingDatabase.Get("building.platform").SizeZ), ZB("building.campfire", bx, bz, level: 1),
                }));
            }
            // Mines at real walls: levels, stages, veins as they come.
            var mdef = BuildingDatabase.Get(MineRules.Mine);
            var skip = new HashSet<(int, int)>();
            foreach (var c in mdef.Cost) _authority.VillageDeposit(VillageRules.DefaultTeam, c.Item, c.Amount * 2);
            var mines = new List<WallSpot>();
            while (mines.Count < 4 && MineWallSpot(hx0, hz0, 420, (x, z, r) => MineCheckNoReach(mdef, x, z, r), skip: skip) is { } s)
            {
                mines.Add(s);
                for (int dx = -12; dx <= 12; dx += 4)
                for (int dz = -12; dz <= 12; dz += 4)
                    skip.Add((s.X + dx, s.Z + dz));
                float build = VillageRules.BuildSeconds(mdef);
                foreach (var (name, tier, site) in new (string, int, float?)[] { ("Stufe 1", 0, null), ("Stufe 2", 1, null), ("Stufe 3", 2, null), ("Bau 10 %", 0, build * 0.1f), ("Bau 50 %", 0, build * 0.5f), ("Bau 90 %", 0, build * 0.9f) })
                    foreach (var ore in name == "Stufe 1" ? new[] { VeinKind.None, VeinKind.Iron, VeinKind.Coal } : new[] { s.Kind })
                    {
                        var b = ZB(mdef.Id, s.X, s.Z, s.Rotation, tier, site);
                        b.Ore = ore;
                        b.OreShare = 0.5f;
                        scenes.Add(new ZScene($"Mine {mines.Count} {name} {ore}", new List<Building> { b }));
                    }
            }

            // The scan.
            int bad = 0, total = 0, tris = 0, chance = 0;
            var perDef = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var scene in scenes)
            {
                store.ReplaceAll(Array.Empty<Building>());
                foreach (var b in scene.Buildings) store.Add(b);
                await WaitUntil(() => view.AddsWaiting == 0, 5); // many models come in over some frames, the joints after them
                await Frames(scene.Buildings.Count > 1 ? 3 : 2);
                var fs = scene.Buildings.Select(b => b.GetFootprint()).ToList();
                int x0 = fs.Min(f => f.X0) - 4, z0 = fs.Min(f => f.Z0) - 4, x1 = fs.Max(f => f.X1) + 4, z1 = fs.Max(f => f.Z1) + 4;
                var origin = new Vector3((float)((x0 + x1) / 2 - _world.OriginX), TileBuilder.SurfaceHeight(gen, (x0 + x1) / 2, (z0 + z1) / 2), (float)((z0 + z1) / 2 - _world.OriginZ));
                var col = new CoplanarCollect(origin);
                col.AddGround(_world, x0, z0, x1, z1);
                foreach (var b in scene.Buildings)
                    if (view.NodeOf(b.Id) is { } node) col.Add(node, b.Def.Replace("building.", ""));
                foreach (var child in view.GetChildren())
                    if (child is MeshInstance3D { Visible: true } layer) col.Add(layer, "Ebene " + layer.Name); // path chunks
                tris += col.Tris.Count;
                var hits = CoplanarScan.Find(col.Tris, ZFightTolerance);
                // The ground cutting a level floor at an angle is a line that stays where it is.
                hits.RemoveAll(h => col.Parts[h.PartA] == "Boden" && h.Normal.Y < 0.99998f);
                // Two neighbours at different heights on a slope may meet in one plane by chance (a few cm² at their border).
                if (scene.Buildings.Count > 1 && scene.Name.EndsWith(" Hang"))
                    chance += hits.GroupBy(h => (h.PartA, h.PartB, h.ColourA, h.ColourB)).Where(g => g.Key.PartA != g.Key.PartB && g.Sum(h => h.Area) < 0.02f).ToList().Sum(g => hits.RemoveAll(g.Contains));
                total++;
                if (hits.Count == 0) continue;
                bad++;
                string id = scene.Buildings[0].Def;
                perDef[id] = perDef.GetValueOrDefault(id) + hits.Count;
                foreach (var line in col.Describe(hits, 6)) GD.Print($"[auto] zfight:   {scene.Name}: {line}");
            }
            GD.Print($"[auto] zfight: {total} scenes, {tris} triangles, {mines.Count} mines at walls, {chance} chance meetings of neighbours on the slope, {bad} scenes with fights [{string.Join(", ", perDef.Select(kv => $"{kv.Key} {kv.Value}"))}] ok={bad == 0 && mines.Count >= 2}");

            await ZFlicker(dir, view, store, ox, oz, slope, mines);
        }
        finally
        {
            store.ReplaceAll(Array.Empty<Building>());
            view.QueueFree();
            _world.Buildings.Visible = hid;
            rig.SetProcess(true);
            _world.TeleportPlayer(hx0, hz0);
            await Frames(3);
        }
    }

    /// <summary>Planes this close (m) count as fighting: the finest detail of the models stands out by more.</summary>
    const float ZFightTolerance = 0.004f;

    /// <summary>Every joint of a wall type, next to gates (straight and 45°), towers, stairs and over the ground at (bx, bz).</summary>
    static List<ZScene> ZWallScenes(string wall, int bx, int bz, string suffix)
    {
        string id = wall.Replace("building.", "");
        var list = new List<ZScene>();
        void Add(string name, params (int X, int Z)[] cells) => list.Add(new ZScene($"{id} {name}{suffix}", cells.Select(c => ZB(wall, bx + c.X, bz + c.Z)).ToList()));
        Add("gerade", (-2, 0), (-1, 0), (0, 0), (1, 0), (2, 0));
        Add("gerade NS", (0, -2), (0, -1), (0, 0), (0, 1), (0, 2));
        Add("Ecke", (-2, 0), (-1, 0), (0, 0), (0, 1), (0, 2));
        Add("T", (-2, 0), (-1, 0), (0, 0), (1, 0), (2, 0), (0, 1), (0, 2));
        Add("Kreuz", (-2, 0), (-1, 0), (0, 0), (1, 0), (2, 0), (0, 1), (0, 2), (0, -1), (0, -2));
        Add("schräg", (-3, -3), (-2, -2), (-1, -1), (0, 0), (1, 1), (2, 2));
        Add("schräg 2", (-3, 2), (-2, 2), (-1, 1), (0, 1), (1, 0), (2, 0), (3, -1));
        Add("doppelt", (-1, 0), (0, 0), (1, 0), (-1, 1), (0, 1), (1, 1));
        void With(string name, IEnumerable<(int X, int Z)> cells, params Building[] extra)
        {
            var all = cells.Select(c => ZB(wall, bx + c.X, bz + c.Z)).ToList();
            all.AddRange(extra);
            list.Add(new ZScene($"{id} {name}{suffix}", all));
        }
        foreach (string gate in new[] { DefenseRules.Gate, DefenseRules.StoneGate })
        {
            With($"mit {gate.Replace("building.", "")}", new[] { (-3, 0), (-2, 0), (2, 0), (3, 0) }, ZB(gate, bx - 1, bz));
            With($"mit {gate.Replace("building.", "")} 45 Grad", new[] { (-3, -3), (-2, -2), (2, 2), (3, 3) }, ZB(gate, bx - 1, bz - 1, 4));
            With($"mit {gate.Replace("building.", "")} 45 Grad andersherum", new[] { (3, -3), (2, -2), (-2, 2), (-3, 3) }, ZB(gate, bx - 1, bz - 1, 5));
        }
        foreach (string tower in new[] { DefenseRules.Watchtower, DefenseRules.StoneTower })
            With($"mit {tower.Replace("building.", "")}", new[] { (-2, 0), (-1, 0), (2, 0), (3, 0), (0, 2), (0, 3) }, ZB(tower, bx, bz));
        if (WayRules.IsWalkway(wall))
            foreach (string stairs in new[] { "building.stairs", WayRules.StoneStairs })
                With($"mit {stairs.Replace("building.", "")}", new[] { (-2, 0), (-1, 0), (0, 0), (1, 0), (2, 0) }, ZB(stairs, bx, bz + 1));
        With("mit Weg", new[] { (-2, 0), (-1, 0), (0, 0), (1, 0), (2, 0) }, ZB(WayRules.Path, bx - 1, bz + 1), ZB(WayRules.Path, bx, bz + 1), ZB(WayRules.Path, bx + 1, bz + 1), ZB(WayRules.Path, bx, bz - 1));
        return list;
    }

    /// <summary>
    /// Flicker in pictures: scenes filmed from several distances by a camera that moves by millimetres (a thousandth of a pixel
    /// or so). Edges hardly change; two surfaces in one plane swap their pixels. Counts strongly changed pixels in the picture's middle.
    /// </summary>
    async Task ZFlicker(string dir, BuildingView view, BuildingStore store, int ox, int oz, (int X, int Z) slope, List<WallSpot> mines)
    {
        var gen = _world.Generator;
        var rig = _world.Rig;
        var p = _world.Player;
        SetTourTime(13, WeatherKind.Clear);
        p.AimOverride = new Vector2(4, 4);
        bool hud = _hud.Visible;
        _hud.Visible = false;
        // 0.49: grass sways in the wind; only surfaces that fight each other are looked for here.
        _world.Meadow.SetProcess(false);
        _world.Meadow.Visible = false;
        var worst = new List<string>();
        int bad = 0, shots = 0;
        try
        {
            var sets = new List<(string Name, double X, double Z, float Yaw, List<Building> Buildings)>
            {
                ("mauer", ox + 0.5, oz + 0.5, 0.5f, ZWallScenes(DefenseRules.StoneWall, ox, oz, "").First(s => s.Name.Contains("Kreuz")).Buildings
                    .Concat(Enumerable.Range(3, 4).Select(i => ZB(DefenseRules.StoneWall, ox + i, oz))).Append(ZB(DefenseRules.StoneTower, ox - 4, oz)).Append(ZB(DefenseRules.StoneGate, ox - 1, oz + 3)).ToList()),
                ("haeuser", ox + 0.5, oz + 0.5, 0.5f, new List<Building> { ZB(VillageRules.TownCenter, ox - 8, oz - 3), ZB(VillageRules.Storehouse, ox, oz - 2), ZB(VillageRules.House, ox + 6, oz - 2), ZB("building.mill", ox - 2, oz + 4) }),
            };
            sets.Add(("hang", slope.X + 0.5, slope.Z + 0.5, 0.5f, new List<Building> { ZB(DefenseRules.StoneGate, slope.X - 1, slope.Z), ZB(DefenseRules.StoneWall, slope.X - 2, slope.Z), ZB(DefenseRules.StoneWall, slope.X + 2, slope.Z), ZB(VillageRules.House, slope.X - 2, slope.Z + 2) }));
            for (int i = 0; i < mines.Count && i < 2; i++)
            {
                var m = ZB(MineRules.Mine, mines[i].X, mines[i].Z, mines[i].Rotation, 1);
                m.Ore = mines[i].Kind;
                m.OreShare = 0.4f;
                var f = m.GetFootprint();
                sets.Add(($"mine{i + 1}", f.CenterX, f.CenterZ, MineYaw(m.Rotation) + 0.4f, new List<Building> { m }));
            }
            foreach (var (name, x, z, yaw, buildings) in sets)
            {
                store.ReplaceAll(Array.Empty<Building>());
                foreach (var b in buildings) store.Add(b);
                _world.TeleportPlayer(x, z);
                p.Visible = false;
                rig.SetProcess(true);
                rig.SnapToTarget();
                await Frames(3);
                await WaitUntil(() => view.AddsWaiting == 0 && _world.Terrain.IsSettled, 30);
                foreach (var (dist, pitch) in new[] { (12f, 40f), (60f, 45f), (130f, 45f), (250f, 45f) })
                {
                    rig.SetProcess(true);
                    rig.RotateTo(yaw);
                    rig.ZoomTo(dist, pitch);
                    rig.SnapToTarget();
                    await Frames(4);
                    await WaitUntil(() => _world.Terrain.IsSettled, 20);
                    rig.SetProcess(false);
                    GetTree().Paused = true; // nothing moves but the camera
                    var cam = rig.Camera;
                    var at = cam.Position;
                    cam.Fov = Mathf.Clamp(50f * 18f / dist, 5f, 50f); // far away through a telephoto lens: the same depth values, more pixels
                    await Frames(2);
                    var a = GetViewport().GetTexture().GetImage();
                    a.SavePng(System.IO.Path.Combine(dir, $"zfight_{name}_{dist:0}m_a.png"));
                    int most = 0;
                    for (int k = 1; k <= 4; k++)
                    {
                        // Towards the target by fractions of a millimetre per metre: the picture stays put, the depths round differently.
                        cam.Position = at + (at - new Vector3((float)(x - _world.OriginX), at.Y, (float)(z - _world.OriginZ))).Normalized() * (dist * 0.00007f * k) + Vector3.Up * (dist * 0.00005f * k);
                        await Frames(2);
                        var b = GetViewport().GetTexture().GetImage();
                        most = Math.Max(most, ZChanged(a, b));
                        if (k == 4) b.SavePng(System.IO.Path.Combine(dir, $"zfight_{name}_{dist:0}m_b.png"));
                    }
                    cam.Position = at;
                    cam.Fov = 50f;
                    GetTree().Paused = false;
                    shots++;
                    bool ok = most <= 100; // the moving edge of a sun shadow gives up to ~60
                    if (!ok) bad++;
                    worst.Add(Inv($"{name} {dist:0} m: {most}"));
                }
            }
        }
        finally
        {
            GetTree().Paused = false;
            rig.Camera.Fov = 50f;
            rig.SetProcess(true);
            p.Visible = true;
            p.AimOverride = null;
            _hud.Visible = hud;
            _world.Meadow.SetProcess(true);
        }
        GD.Print($"[auto] zfight: flicker, strongly changed pixels at a hair's move: {string.Join(", ", worst)} (near plane {rig.Camera.Near:0.00} m) ok={bad == 0 && shots >= 8}");
    }

    /// <summary>
    /// Pixels of the middle of the picture that changed strongly together with all eight around them: the one pixel wide
    /// lines along edges, which any movement changes, do not count, patches of two surfaces in one plane do.
    /// </summary>
    static int ZChanged(Image a, Image b)
    {
        int n = 0, w = a.GetWidth(), h = a.GetHeight();
        a.Convert(Image.Format.Rgb8);
        b.Convert(Image.Format.Rgb8);
        byte[] da = a.GetData(), db = b.GetData();
        var changed = new bool[w * h];
        for (int i = 0; i < changed.Length; i++)
            changed[i] = Math.Abs(da[i * 3] - db[i * 3]) + Math.Abs(da[i * 3 + 1] - db[i * 3 + 1]) + Math.Abs(da[i * 3 + 2] - db[i * 3 + 2]) > 40;
        for (int y = h / 5; y < h * 4 / 5; y++)
        for (int x = w / 5; x < w * 4 / 5; x++)
        {
            bool all = true;
            for (int dy = -1; dy <= 1 && all; dy++)
                for (int dx = -1; dx <= 1 && all; dx++) all = changed[(y + dy) * w + x + dx];
            if (all) n++;
        }
        return n;
    }
}
