using System;
using System.IO;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.Tour;

/// <summary>
/// Developer tool: photographs every building model in the same daylight, for before/after comparisons.
/// Run: Godot --path . res://src/Tour/ModelSheet.tscn -- --sheet-out=DIR [--sheet-only=id,id]
/// --sheet-handle: a gnome handing in and taking out at a store, eight pictures each.
/// --sheet-settle=FILE: writes the shifts of the Look48 models (src/World/Look48Settle.cs) that end such flicker.
/// --sheet-upgraded: with the additions of level 3.
/// --sheet-scan: no pictures, lists faces that would flicker (parts by size @ centre, like the tour steps zfight and rainview).
/// --sheet-trees: the near tree meshes instead (tree_&lt;kind&gt;.png); --sheet-far: buildings as beyond PartRange (without the fine detail).
/// --sheet-logic: no pictures, lists parts that hang in the air or stand out of the footprint; --sheet-map: heights over the footprint.
/// Writes DIR/&lt;id&gt;.png (id without "building.") and, for buildings with further looks, DIR/&lt;id&gt;_t1.png …
/// </summary>
public partial class ModelSheet : Node
{
    public override async void _Ready()
    {
        try
        {
            string dir = null;
            string[] only = null;
            bool trees = false, far = false, scan = false, upgraded = false, logic = false, map = false;
            string settle = null;
            foreach (string a in OS.GetCmdlineUserArgs())
            {
                if (a.StartsWith("--sheet-out=")) dir = a["--sheet-out=".Length..];
                trees |= a == "--sheet-trees";
                if (a.StartsWith("--sheet-settle=")) settle = a["--sheet-settle=".Length..];
                scan |= a == "--sheet-scan";
                upgraded |= a == "--sheet-upgraded";
                logic |= a == "--sheet-logic"; // 0.52.1: ModelLogic52.cs
                map |= a == "--sheet-map";
                far |= a == "--sheet-far";
                if (a.StartsWith("--sheet-only=")) only = a["--sheet-only=".Length..].Split(',');
            }
            if (dir == null) throw new ArgumentException("--sheet-out=DIR is missing");
            Directory.CreateDirectory(dir);
            GameData.LoadAll();

            var view = new SubViewport { Size = new Vector2I(720, 540), OwnWorld3D = true, Msaa3D = Viewport.Msaa.Msaa4X, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
            AddChild(view);
            var horizon = new Color(0.68f, 0.78f, 0.86f);
            view.AddChild(new WorldEnvironment
            {
                Environment = new Godot.Environment
                {
                    BackgroundMode = Godot.Environment.BGMode.Sky,
                    Sky = new Sky { SkyMaterial = new ProceduralSkyMaterial { SkyTopColor = new Color(0.24f, 0.44f, 0.72f), SkyHorizonColor = horizon, GroundHorizonColor = horizon, GroundBottomColor = new Color(0.2f, 0.27f, 0.3f) } },
                    AmbientLightSource = Godot.Environment.AmbientSource.Sky,
                    ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
                    TonemapMode = Godot.Environment.ToneMapper.Filmic,
                },
            });
            view.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-52f, -38f, 0f), LightEnergy = 1.05f, LightColor = new Color(1f, 0.96f, 0.9f), ShadowEnabled = true, DirectionalShadowMaxDistance = 90f });
            view.AddChild(new MeshInstance3D
            {
                Mesh = new PlaneMesh { Size = new Vector2(400, 400) },
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.36f, 0.47f, 0.24f), Roughness = 1f },
            });
            var cam = new Camera3D { Fov = 30f, Current = true };
            view.AddChild(cam);

            async System.Threading.Tasks.Task Shoot(Node3D holder, string file, string info)
            {
                var (box, parts, tris) = Measure(holder);
                float reach = Mathf.Max(box.Size.Length() * 0.5f, 0.7f);
                var centre = box.GetCenter();
                cam.Position = centre + new Vector3(0.8f, 0.72f, 1.05f).Normalized() * (reach / Mathf.Sin(Mathf.DegToRad(15f)) * 0.98f);
                cam.LookAt(centre, Vector3.Up);
                for (int i = 0; i < 5; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                view.GetTexture().GetImage().SavePng(Path.Combine(dir, file + ".png"));
                GD.Print($"sheet {file} parts={parts} tris={tris} size={box.Size.X:0.0}x{box.Size.Y:0.0}x{box.Size.Z:0.0} {info}");
                holder.QueueFree();
            }
            if (settle != null) SettleAll(settle, only, view);
            else if (OS.GetCmdlineUserArgs().Contains("--sheet-handle"))
                foreach (bool handIn in new[] { true, false }) // a gnome at the store, eight pictures of one bend
                {
                    for (int i = 0; i < 8; i++)
                    {
                        var holder = new Node3D { RotationDegrees = new Vector3(0, 90, 0) };
                        var gnome = new WorkerModel();
                        holder.AddChild(gnome);
                        view.AddChild(holder);
                        gnome.SetTool("axe");
                        if (handIn) gnome.SetLoad("item.wood");
                        int steps = (int)((1f + i / 8f) * WorkerModel.HandleCycle * 60f);
                        for (int k = 0; k < steps; k++)
                        {
                            gnome.Animate(1f / 60f, 0f, false);
                            gnome.ApplyHandling(1f / 60f, true, handIn, "item.wood");
                        }
                        await Shoot(holder, $"{(handIn ? "in" : "out")}_{i}", $"piece={gnome.HoldsPiece}");
                    }
                }
            else if (trees)
                foreach (var kind in Enum.GetValues<TreeKind>())
                {
                    if ((int)kind == TileBuilder.RockKind || (int)kind == TileBuilder.StumpKind) continue;
                    var tree = new Node3D();
                    tree.AddChild(new MeshInstance3D { Mesh = Decorations.Get((int)kind) });
                    view.AddChild(tree);
                    await Shoot(tree, "tree_" + kind, "");
                }
            else foreach (var def in BuildingDatabase.All)
            {
                string id = def.Id.Replace("building.", "");
                if (only != null && !only.Contains(id)) continue;
                string last = null;
                for (int tier = 0; tier <= (StoreRules.IsTownCentre(def) ? TechDatabase.Ages.Count - 1 : 4); tier++)
                {
                    var model = BuildingModels.Create(def, tier);
                    if (model == null) { GD.Print($"sheet {id}: no model"); break; }
                    if (logic || map)
                    {
                        float scale = model.Scale.X;
                        if (map && tier == 0) GD.Print($"map {id} scale {scale:0.00}\n{ModelLogic.Roofs(model)}{ModelLogic.Map(model, def.SizeX / scale, def.SizeZ / scale, 99f)}low parts:\n{ModelLogic.Map(model, def.SizeX / scale, def.SizeZ / scale, 0.9f)}");
                        if (logic) foreach (string problem in ModelLogic.Problems(model, def.SizeX / scale, def.SizeZ / scale)) GD.Print($"logic {id} level {tier + 1}: {problem}");
                        model.Free();
                        continue;
                    }
                    if (scan) { Scan(def, id, tier, model, view); if (!StoreRules.IsTownCentre(def) && (tier > 1 || !UpgradeRules.CanUpgrade(def) && !LevelLooks.Has(def))) break; continue; }
                    var holder = new Node3D { RotationDegrees = new Vector3(0, 180, 0) }; // the front (−Z) towards the sun and the camera
                    holder.AddChild(model);
                    if (LevelRules.IsPlatform(def)) holder.Position = new Vector3(0, LevelRules.Height, 0); // its posts reach down
                    else if (PierRules.IsPier(def)) holder.Position = new Vector3(0, 0.9f, 0);
                    view.AddChild(holder);
                    var (box, parts, tris) = Measure(holder);
                    string sig = $"{parts}/{tris}/{box}";
                    if (sig == last) { holder.Free(); break; } // no further look
                    last = sig;
                    if (upgraded && UpgradeRules.CanUpgrade(def)) UpgradeDecor.Refresh(holder, new Building { Def = def.Id, Tier = 2 });
                    if (far && StaticBatch.Bake(model) > 0 && model.GetNodeOrNull<Node3D>(StaticBatch.DetailName) is { } fine) fine.Visible = false;
                    await Shoot(holder, tier == 0 ? id : $"{id}_t{tier}", $"foot={def.SizeX}x{def.SizeZ} h={def.Height}");
                }
            }
            GetTree().Quit();
        }
        catch (Exception e)
        {
            GD.PrintErr("ModelSheet: " + e);
            GetTree().Quit(1);
        }
    }

    static void SettleAll(string file, string[] only, Node view)
    {
        var tables = new System.Collections.Generic.SortedDictionary<int, string>();
        foreach (var def in BuildingDatabase.All)
        {
            string id = def.Id.Replace("building.", "");
            if (only != null && !only.Contains(id)) continue;
            for (int tier = 0; tier <= (StoreRules.IsTownCentre(def) ? TechDatabase.Ages.Count - 1 : 2); tier++) // a look per level, or per age
            {
                Look48.Trace = new();
                var model = BuildingModels.Create(def, tier);
                if (model == null) break;
                if (Look48.Trace.Count == 0 || tables.ContainsKey(Look48.Model)) { model.Free(); continue; }
                tables[Look48.Model] = SettleOne(def, id, model, Look48.Trace, view);
            }
        }
        Look48.Trace = null;
        string head = File.ReadAllText(file);
        string open = "Settle = new()";
        int body = head.IndexOf('{', head.IndexOf(open, StringComparison.Ordinal)) + 1;
        if (only != null) // 0.52.1: the other models keep their line
            foreach (System.Text.RegularExpressions.Match old in System.Text.RegularExpressions.Regex.Matches(head[body..], @"\[(\d+)\] = new short\[\] \{ ([^}]*) \}"))
                if (!tables.ContainsKey(int.Parse(old.Groups[1].Value))) tables[int.Parse(old.Groups[1].Value)] = old.Groups[2].Value;
        head = head[..body];
        File.WriteAllText(file, head + "\n" + string.Concat(tables.Where(t => t.Value != "").Select(t => $"        [{t.Key}] = new short[] {{ {t.Value} }},\n")) + "    };\n}\n");
    }

    /// <summary>Moves one part of every flickering pair along the face, again and again, until none is left.</summary>
    static string SettleOne(BuildingDef def, string id, Node3D model, System.Collections.Generic.List<MeshInstance3D> own, Node view)
    {
        const float step = 0.006f, most = 0.024f;
        var holder = new Node3D();
        holder.AddChild(model);
        if (Foundations.Has(def, 0)) holder.AddChild(BuildingView.CreateFoundation(def, 0.6f));
        view.AddChild(holder);
        if (UpgradeRules.CanUpgrade(def)) UpgradeDecor.Refresh(holder, new Building { Def = def.Id, Tier = 2 }); // corner stones and banner of a level
        var meshes = holder.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>().Where(m => m.Mesh != null && m.IsVisibleInTree()).ToList();
        var start = own.Select(m => m.Position).ToArray();
        var index = own.Select((m, i) => (m, i)).ToDictionary(p => p.m, p => p.i);
        var rng = new Random(48);
        var best = start.ToArray();
        int least = int.MaxValue, first = -1, round = 0;
        var left = new System.Collections.Generic.List<string>();
        for (; round < 120 && least > 0; round++)
        {
            var col = new CoplanarCollect(Vector3.Zero);
            var owner = new System.Collections.Generic.List<MeshInstance3D>();
            foreach (var m in meshes)
            {
                col.Add(m, "");
                while (owner.Count < col.Parts.Count) owner.Add(m);
            }
            // Both scans of the tour, once more with a margin, and the look from afar (without the fine detail).
            var far = col.Tris.Where(t => owner[t.Part].Mesh.ResourceName != StaticBatch.DetailMark).ToList();
            var hits = CoplanarScan.Find(col.Tris).Concat(CoplanarScan.Find(col.Tris, step * 0.85f, 0.0001f)).Concat(CoplanarScan.Find(far, step * 0.85f, 0.0001f))
                .Select(h => (A: owner[h.PartA], B: owner[h.PartB], Normal: new Vector3(h.Normal.X, h.Normal.Y, h.Normal.Z), h.Area))
                .Concat(ZFightScan.Find(holder, step * 0.7f).Select(h => (A: meshes[h.PartA], B: meshes[h.PartB], h.Normal, h.Area))).ToList();
            if (first < 0) first = hits.Count;
            if (hits.Count < least)
            {
                least = hits.Count;
                best = own.Select(m => m.Position).ToArray();
                string At(MeshInstance3D m) => $"{(index.TryGetValue(m, out int part) ? part : -1)} {m.Mesh.GetType().Name} {m.Mesh.GetAabb().Size:0.00} at {m.GlobalPosition:0.00}";
                left = hits.Take(12).Select(h => $"  left {At(h.A)} / {At(h.B)} n={h.Normal:0.0}").ToList();
            }
            var moved = new System.Collections.Generic.HashSet<MeshInstance3D>();
            foreach (var h in hits.OrderByDescending(h => h.Area))
            {
                MeshInstance3D a = h.A, b = h.B;
                if (moved.Contains(a) || moved.Contains(b)) continue;
                float Size(MeshInstance3D m) => m.Mesh.GetAabb().Volume;
                if (!index.ContainsKey(a) || index.ContainsKey(b) && (Size(b) < Size(a)) ^ (rng.NextDouble() < 0.2)) a = b;
                if (!index.TryGetValue(a, out int k)) continue;
                var n = h.Normal * step * (rng.NextDouble() < 0.7 ? 1f : -1f);
                var to = a.Position + ((Node3D)a.GetParent()).GlobalBasis.Inverse() * n;
                if ((to - start[k]).Length() > most) to = start[k];
                a.Position = to;
                moved.Add(a);
            }
        }
        var shifts = new System.Collections.Generic.List<string>();
        for (int k = 0; k < own.Count; k++)
        {
            var d = (best[k] - start[k]) * 1000f;
            int x = Mathf.RoundToInt(d.X), y = Mathf.RoundToInt(d.Y), z = Mathf.RoundToInt(d.Z);
            if (x != 0 || y != 0 || z != 0) shifts.Add($"{k}, {x}, {y}, {z}");
        }
        GD.Print($"settle {id}: {first} to {least} in {round} rounds, {shifts.Count} of {own.Count} parts");
        foreach (string line in left) GD.Print(line);
        holder.Free();
        return string.Join(", ", shifts);
    }

    static void Scan(BuildingDef def, string id, int tier, Node3D model, Node view)
    {
        var holder = new Node3D();
        holder.AddChild(model);
        if (Foundations.Has(def, 0)) holder.AddChild(BuildingView.CreateFoundation(def, 0.6f));
        view.AddChild(holder);
        if (UpgradeRules.CanUpgrade(def)) UpgradeDecor.Refresh(holder, new Building { Def = def.Id, Tier = tier }); // corner stones and banner of a level
        var col = new CoplanarCollect(Vector3.Zero);
        var fine = new System.Collections.Generic.HashSet<int>();
        foreach (var m in holder.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
        {
            if (m.Mesh == null || !m.IsVisibleInTree()) continue;
            if (m.Mesh.ResourceName == StaticBatch.DetailMark) fine.Add(col.Parts.Count);
            var size = m.Mesh.GetAabb().Size;
            var c = m.GlobalTransform * m.Mesh.GetAabb().GetCenter();
            col.Add(m, FormattableString.Invariant($"[{size.X:0.00} {size.Y:0.00} {size.Z:0.00} @ {c.X:0.00} {c.Y:0.00} {c.Z:0.00}]"));
        }
        var hits = CoplanarScan.Find(col.Tris);
        int near = hits.Count;
        hits.AddRange(CoplanarScan.Find(col.Tris.Where(t => !fine.Contains(t.Part)).ToList()));
        var axis = ZFightScan.Find(holder);
        GD.Print($"scan {id} t{tier}: {near} + {axis.Count}, far {hits.Count - near}");
        foreach (var line in col.Describe(hits, 14)) GD.Print("  " + line);
        foreach (var h in axis.Take(6)) GD.Print($"  axis {h.A} / {h.B} {h.Plane} {h.Area * 1e4:0} cm2");
        holder.Free();
    }

    static (Aabb Box, int Parts, int Tris) Measure(Node3D root)
    {
        Aabb? box = null;
        int parts = 0, tris = 0;
        foreach (var m in root.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
        {
            if (m.Mesh == null || !m.IsVisibleInTree()) continue;
            parts++;
            tris += m.Mesh.GetFaces().Length / 3;
            var b = m.GlobalTransform * m.GetAabb();
            box = box is { } o ? o.Merge(b) : b;
        }
        if (box is { } b0 && b0.Position.Y < 0f && b0.End.Y > 0.1f) box = new Aabb(new Vector3(b0.Position.X, 0, b0.Position.Z), new Vector3(b0.Size.X, b0.End.Y, b0.Size.Z)); // posts in the ground
        return (box ?? new Aabb(Vector3.Zero, Vector3.One), parts, tris);
    }
}
