using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.Tour;

/// <summary>
/// Developer tool: draws the build menu icon of every building from its 3D model (0.48; before that every icon was drawn by a script).
/// Run tools/build_icons.ps1, or: Godot --path . res://src/Tour/IconSheet.tscn -- --icons-out=DIR [--icons-only=id,id]
/// Writes DIR/&lt;def.Icon&gt; (128×128, transparent, dark outline, soft shadow) for all buildings of data/buildings.json.
/// 0.52: also the weapons of the hero that have a model of their own (bow, crossbow, arrows).
/// The picture comes from BuildingModels.Create; only what one model alone does not show is arranged here: runs of wall and
/// pier, animals, a ripe field, lit fires, the look of a level (<see cref="Views"/>) and samples of the terrain works.
/// </summary>
public partial class IconSheet : Node
{
    /// <summary>Render, compose and output size (px); outline and margin are in compose pixels.</summary>
    const int Render = 1536, Work = 512, Out = 128, Outline = 11, Margin = 7;

    /// <summary>How one building is shown: level of the look, turn of the model and height of the camera (degrees); the part of a long pole that is left out (shares of the height).</summary>
    readonly record struct View(int Tier, float Yaw = 0f, float Pitch = 27f, float CutFrom = 0f, float CutTo = 0f);

    static readonly Dictionary<string, View> Views = new()
    {
        ["tenement"] = new(2), ["apartment_block"] = new(2), ["drill"] = new(1), ["wonder"] = new(4),
        ["stairs"] = new(0, 150, 30), ["stone_stairs"] = new(0, 150, 30), ["platform"] = new(0, 0, 32), ["pier"] = new(0, 0, 32),
        ["field"] = new(0, 0, 36), ["pasture"] = new(0, 0, 36), ["coop"] = new(0, 0, 32), ["drone_port"] = new(0, 0, 36),
        ["path"] = new(0, 0, 40), ["deco_flowerbed"] = new(0, 0, 36), ["deco_fountain"] = new(0, 0, 34), ["campfire"] = new(0, 0, 32),
        ["palisade"] = new(0, 6, 22), ["wattle_fence"] = new(0, 8, 20), ["stone_wall"] = new(0, 4, 28),
        ["deco_flagpole"] = new(0, 24, 14, 0.15f, 0.64f), ["waypoint"] = new(0, 24, 14, 0.15f, 0.44f), ["deco_signpost"] = new(0, 24, 16, 0.1f, 0.5f), ["deco_scarecrow"] = new(0, 16, 14, 0.03f, 0.36f),
        ["deco_lantern"] = new(0, 60, 14, 0.14f, 0.62f), ["lamp"] = new(0, 0, 20, 0.2f, 0.62f), ["power_pole"] = new(0, 16, 16, 0.12f, 0.66f), ["portal"] = new(0, 8, 20), ["mill"] = new(0, 14, 18), ["power_pylon"] = new(0, 14, 18, 0.2f, 0.45f), ["archery_range"] = new(0, 0, 32),
    };

    SubViewport _view;
    Camera3D _cam;

    public override async void _Ready()
    {
        try
        {
            string dir = null;
            string[] only = null;
            foreach (string a in OS.GetCmdlineUserArgs())
            {
                if (a.StartsWith("--icons-out=")) dir = a["--icons-out=".Length..];
                if (a.StartsWith("--icons-only=")) only = a["--icons-only=".Length..].Split(',');
            }
            if (dir == null) throw new ArgumentException("--icons-out=DIR is missing");
            Directory.CreateDirectory(dir);
            GameData.LoadAll();
            BuildStage();
            int count = 0;
            foreach (var def in BuildingDatabase.All)
            {
                string id = def.Id.Replace("building.", "");
                if (only != null && !only.Contains(id)) continue;
                var view = Views.TryGetValue(id, out var v) ? v : new View(0);
                var holder = new Node3D { RotationDegrees = new Vector3(0, 180 + view.Yaw, 0) }; // the front (−Z) towards the camera
                _view.AddChild(holder);
                Arrange(holder, def, id, view.Tier);
                if (view.CutTo > 0f) Shorten(holder, view.CutFrom, view.CutTo);
                Frame(holder, view.Pitch);
                for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                Finish(_view.GetTexture().GetImage()).SavePng(Path.Combine(dir, def.Icon));
                holder.Free();
                count++;
            }
            foreach (string id in new[] { "bow", "crossbow", "arrows" })
            {
                if (only != null && !only.Contains(id)) continue;
                var holder = new Node3D();
                _view.AddChild(holder);
                Weapon(holder, id);
                Frame(holder, 0f, 0f);
                for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                Finish(_view.GetTexture().GetImage()).SavePng(Path.Combine(dir, id + ".png"));
                holder.Free();
                count++;
            }
            GD.Print($"icons: {count} written to {dir}");
            GetTree().Quit();
        }
        catch (Exception e)
        {
            GD.PrintErr("IconSheet: " + e);
            GetTree().Quit(1);
        }
    }

    void BuildStage()
    {
        _view = new SubViewport
        {
            Size = new Vector2I(Render, Render), OwnWorld3D = true, TransparentBg = true, Msaa3D = Viewport.Msaa.Msaa4X,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always, PositionalShadowAtlasSize = 0,
        };
        AddChild(_view);
        _view.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.ClearColor,
                AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.80f, 0.86f, 1f), AmbientLightEnergy = 0.5f,
                TonemapMode = Godot.Environment.ToneMapper.Filmic, TonemapExposure = 1f,
            },
        });
        // Key light from the upper left in front, a weak warm fill from the right.
        _view.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-48f, 8f, 0f), LightEnergy = 1.1f, LightColor = new Color(1f, 0.96f, 0.88f), ShadowEnabled = true, ShadowOpacity = 0.75f, DirectionalShadowMaxDistance = 90f });
        _view.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-20f, 80f, 0f), LightEnergy = 0.32f, LightColor = new Color(1f, 0.90f, 0.78f) });
        _cam = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Current = true, Near = 0.1f, Far = 80f };
        _view.AddChild(_cam);
    }

    // ---------------------------------------------------------------- what is shown

    static void Arrange(Node3D holder, BuildingDef def, string id, int tier)
    {
        if (DefenseModels.Joins(id))
        {
            // A run of three cells.
            Put(holder, DefenseModels.Joined(def.Id, WallJoin.E), -1, 0);
            Put(holder, DefenseModels.Joined(def.Id, WallJoin.E | WallJoin.W), 0, 0);
            Put(holder, DefenseModels.Joined(def.Id, WallJoin.W), 1, 0);
            Clip(holder, 0f);
            return;
        }
        if (id == "pier")
        {
            for (int x = -1; x <= 1; x++)
            for (int z = 0; z < 2; z++)
            {
                var cell = BuildingModels.Create(def);
                Put(holder, cell, x, z - 0.5f);
                if (cell.GetNodeOrNull<Node3D>(HarbourModels.PostsName) is { } posts) posts.Visible = x != 0;
            }
            Clip(holder, -0.75f);
            return;
        }
        var model = BuildingModels.Create(def, StoreRules.IsTownCentre(def) ? 2 : tier);
        if (model == null)
        {
            Terrain(holder, id);
            return;
        }
        holder.AddChild(model);
        if (id == "platform") Clip(holder, -1.1f);
        if (id == "field") FoodModels.Refresh(holder, new Building { Def = def.Id, Food = new FoodState { Stage = FoodRules.RipeStage } });
        if (model.GetNodeOrNull<HerdView>(HerdModels.ViewName) is { } herd) ShowHerd(herd, def);
        // Fires burn, but no smoke.
        if (IndustryModels46.Is(def.Id)) IndustryModels46.Animate(model, true, 0);
        else if (model.FindChild(SteamModels.FireName, true, false) != null) SmeltModels.Animate(model, true, 0);
        if (model.FindChild("Smoke", true, false) is Node3D smoke) smoke.Visible = false;
        foreach (var guard in model.FindChildren("Guard", "", true, false).OfType<Node3D>()) guard.Visible = false;
        model.ProcessMode = ProcessModeEnum.Disabled; // the same picture every time
    }

    /// <summary>0.52: a weapon of the hero, seen by a camera that looks straight along −Z; thicker than it is, so it reads at menu size.</summary>
    static void Weapon(Node3D holder, string id)
    {
        var materials = WeaponMeshes52.Materials();
        // Points up on the screen with its upper side towards the camera, then tilted a little and turned to the right.
        var upwards = Basis.FromEuler(new Vector3(Mathf.Pi / 2f, 0f, 0f));
        Basis Turn(float roll, float tilt = 0f, float yaw = 0f) =>
            new Basis(Vector3.Back, -Mathf.DegToRad(roll)) * new Basis(Vector3.Right, -Mathf.DegToRad(tilt)) * new Basis(Vector3.Up, Mathf.DegToRad(yaw));
        switch (id)
        {
            case "crossbow":
                var crossbow = CrossbowModel.Build(materials);
                holder.AddChild(crossbow);
                crossbow.Set(1f, true);
                crossbow.Basis = Turn(45f, 24f, 18f) * upwards * Basis.FromScale(new Vector3(1f, 1.25f, 1f));
                break;
            case "bow":
                var bow = BowModel.Build(materials);
                holder.AddChild(bow);
                bow.Set(0f, false);
                bow.Basis = Turn(40f) * new Basis(Vector3.Up, Mathf.DegToRad(-72f)) * Basis.FromScale(new Vector3(1.5f, 1f, 1.35f));
                break;
            default:
                for (int i = -1; i <= 1; i++)
                {
                    var arrow = WeaponMeshes52.ShapePart("Arrow", WeaponMeshes52.Arrow, materials);
                    holder.AddChild(arrow);
                    arrow.Transform = new Transform3D(Turn(45f + i * 17f) * upwards * new Basis(Vector3.Back, 0.5f) * Basis.FromScale(new Vector3(2.1f, 2.1f, 1f)), new Vector3(i * 0.05f, -i * 0.05f, i * 0.06f));
                }
                break;
        }
    }

    static void Put(Node3D holder, Node3D part, float x, float z)
    {
        part.Position = new Vector3(x, 0, z);
        holder.AddChild(part);
    }

    /// <summary>A few animals larger than life in the middle: at menu size real ones are dots.</summary>
    static void ShowHerd(HerdView herd, BuildingDef def)
    {
        herd.Show(new Building { Def = def.Id, Food = new FoodState { Herd = new HerdState { Count = 3, Grass = 1e6 } } });
        bool sheep = def.Id == HerdRules.Pasture;
        var spots = sheep ? new[] { (-1.6f, -0.6f, 60f), (1.4f, -1.4f, -40f), (0.9f, 1.7f, 100f) } : new[] { (-0.75f, -0.95f, 60f), (0.1f, -0.8f, -50f), (0.85f, -0.95f, 120f) };
        int k = 0;
        foreach (var animal in herd.GetChildren().OfType<Node3D>())
        {
            if (k >= spots.Length) break;
            var (x, z, yaw) = spots[k++];
            animal.Position = new Vector3(x, 0.09f, z);
            animal.RotationDegrees = new Vector3(0, yaw, 0);
            animal.Scale = Vector3.One * (sheep ? 2.4f : 1.7f);
        }
    }

    /// <summary>Pulls everything below <paramref name="low"/> up to that height (posts and masonry that go deep into the ground).</summary>
    static void Clip(Node3D holder, float low) => Reshape(holder, y => Mathf.Max(y, low));

    /// <summary>Takes a piece out of a pole, so the lamp or flag on top is large enough to be recognized.</summary>
    static void Shorten(Node3D holder, float from, float to)
    {
        float top = Meshes(holder).Max(m => (Relative(m, holder) * m.Mesh.GetAabb()).End.Y);
        float a = from * top, b = to * top;
        Reshape(holder, y => y <= a ? y : y >= b ? y - (b - a) : a);
    }

    /// <summary>Moves the corners of all meshes to other heights.</summary>
    static void Reshape(Node3D holder, Func<float, float> height)
    {
        foreach (var m in Meshes(holder).ToList())
        {
            var toModel = Relative(m, holder);
            var back = toModel.AffineInverse();
            var mesh = new ArrayMesh();
            for (int s = 0; s < m.Mesh.GetSurfaceCount(); s++)
            {
                var arrays = m.Mesh.SurfaceGetArrays(s);
                var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                for (int i = 0; i < verts.Length; i++)
                {
                    var p = toModel * verts[i];
                    verts[i] = back * new Vector3(p.X, height(p.Y), p.Z);
                }
                var changed = SurfaceArrays.From(arrays);
                changed[(int)Mesh.ArrayType.Vertex] = verts;
                mesh.AddTriangles(changed);
                mesh.SurfaceSetMaterial(s, m.Mesh.SurfaceGetMaterial(s));
            }
            m.Mesh = mesh;
        }
    }

    // ---------------------------------------------------------------- terrain works (no model of their own)

    static StandardMaterial3D Colour(float r, float g, float b) => new() { AlbedoColor = new Color(r, g, b), Roughness = 0.95f };

    static MeshInstance3D Block(Node3D parent, float x0, float x1, float y0, float y1, float z0, float z1, Material m)
    {
        var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(x1 - x0, y1 - y0, z1 - z0) }, MaterialOverride = m, Position = new Vector3(x0 + x1, y0 + y1, z0 + z1) / 2 };
        parent.AddChild(mi);
        return mi;
    }

    /// <summary>A wedge rising from the front (z0, height 0) to the back (z1, height h).</summary>
    static void Wedge(Node3D parent, float x0, float x1, float h, float z0, float z1, Material m) => parent.AddChild(new MeshInstance3D
    {
        Mesh = new PrismMesh { Size = new Vector3(z1 - z0, h, x1 - x0), LeftToRight = 0f }, MaterialOverride = m,
        Position = new Vector3((x0 + x1) / 2, h / 2, (z0 + z1) / 2), RotationDegrees = new Vector3(0, 90, 0),
    });

    static void Terrain(Node3D holder, string id)
    {
        StandardMaterial3D grass = Colour(0.36f, 0.60f, 0.24f), soil = Colour(0.50f, 0.35f, 0.21f), dark = Colour(0.36f, 0.25f, 0.15f), sand = Colour(0.80f, 0.66f, 0.44f),
            stone = Colour(0.70f, 0.68f, 0.63f), grey = Colour(0.52f, 0.51f, 0.48f), wood = Colour(0.62f, 0.43f, 0.25f), red = Colour(0.80f, 0.20f, 0.14f), steel = Colour(0.72f, 0.75f, 0.80f);
        var rng = new Random(48);
        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        switch (id)
        {
            case "path":
                Block(holder, -1.5f, 1.5f, -0.45f, -0.12f, -1.5f, 1.5f, soil);
                Block(holder, -1.5f, 1.5f, -0.12f, 0f, -1.5f, 1.5f, grass);
                for (int i = 0; i < 12; i++) // a bend of trodden earth with stones at its edges
                {
                    float z = -1.375f + i * 0.25f, x = Mathf.Sin((z + 0.2f) * 1.25f) * 0.5f;
                    Block(holder, x - 0.52f, x + 0.52f, 0f, 0.03f + i % 2 * 0.006f, z - 0.135f, z + 0.135f, sand);
                    foreach (float s in new[] { -1f, 1f })
                        if ((i + (s > 0 ? 1 : 0)) % 2 == 0) Block(holder, x + s * 0.6f - 0.1f, x + s * 0.6f + 0.1f, 0f, 0.12f, z - 0.1f, z + 0.1f, i % 3 == 0 ? stone : grey).RotationDegrees = new Vector3(0, 25 * i, 0);
                }
                break;
            case "ramp" or "stone_ramp":
                bool paved = id == "stone_ramp";
                Block(holder, -1.3f, 1.3f, 0f, 1.35f, 0.1f, 1.3f, paved ? grey : soil);
                Block(holder, -1.36f, 1.36f, 1.35f, 1.52f, 0.05f, 1.36f, grass);
                Wedge(holder, -0.85f, 0.85f, 1.44f, -1.75f, 0.12f, paved ? grey : dark);
                float len = new Vector2(1.87f, 1.44f).Length(), tilt = -Mathf.RadToDeg(Mathf.Atan2(1.44f, 1.87f));
                var top = new Node3D { Position = new Vector3(0, 0.72f, -0.815f), RotationDegrees = new Vector3(tilt, 0, 0) };
                holder.AddChild(top);
                if (paved)
                    for (int r = 0; r < 7; r++)
                    for (int k = 0; k < 3; k++)
                        Block(top, -0.84f + k * 0.56f + 0.02f, -0.28f + k * 0.56f - 0.02f, 0f, R(0.05f, 0.08f), -len / 2 + r * len / 7 + 0.02f, -len / 2 + (r + 1) * len / 7 - 0.02f, (r + k) % 3 == 0 ? grey : stone);
                else
                {
                    Block(top, -0.8f, 0.8f, 0f, 0.05f, -len / 2, len / 2, sand);
                    for (int r = 0; r < 5; r++) Block(top, -0.88f, 0.88f, 0f, 0.13f, -len / 2 + 0.12f + r * 0.5f, -len / 2 + 0.24f + r * 0.5f, wood); // logs across
                }
                break;
            default: // level_site: rough ground on the left, flat earth on the right, a spade and a measuring stake
                Block(holder, -1.5f, 1.5f, -0.5f, 0f, -1.1f, 1.1f, soil);
                Block(holder, -0.1f, 1.5f, 0f, 0.05f, -1.1f, 1.1f, sand);
                Block(holder, -1.5f, -0.1f, 0f, 0.5f, -1.1f, 1.1f, soil);
                Block(holder, -1.55f, -0.75f, 0.5f, 0.85f, -1.0f, 1.12f, soil);
                Block(holder, -1.58f, -0.72f, 0.85f, 1.0f, -1.05f, 1.15f, grass);
                Block(holder, -0.75f, -0.07f, 0.5f, 0.62f, -1.13f, 1.13f, grass);
                var spade = new Node3D { Position = new Vector3(0.35f, 0.12f, -0.55f), RotationDegrees = new Vector3(0, 10, -16) };
                holder.AddChild(spade);
                Block(spade, -0.2f, 0.2f, -0.12f, 0.42f, -0.03f, 0.03f, steel);
                Block(spade, -0.05f, 0.05f, 0.35f, 1.45f, -0.05f, 0.05f, wood);
                Block(spade, -0.2f, 0.2f, 1.42f, 1.54f, -0.06f, 0.06f, wood);
                for (int i = 0; i < 6; i++) Block(holder, 1.05f, 1.2f, 0.05f + i * 0.27f, 0.32f + i * 0.27f, 0.3f, 0.45f, i % 2 == 0 ? red : Colour(0.95f, 0.93f, 0.88f));
                break;
        }
    }

    // ---------------------------------------------------------------- framing

    static IEnumerable<MeshInstance3D> Meshes(Node root) =>
        root.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>().Where(m => m.Mesh != null && m.IsVisibleInTree());

    static Transform3D Relative(Node3D node, Node3D root)
    {
        var t = Transform3D.Identity;
        for (Node3D n = node; n != root; n = (Node3D)n.GetParent()) t = n.Transform * t;
        return t;
    }

    /// <summary>Looks at the model from the front right and above; its outline on the screen fills the picture up to the margin.</summary>
    void Frame(Node3D holder, float pitch, float yaw = 34f)
    {
        _cam.RotationDegrees = new Vector3(-pitch, yaw, 0);
        var toCam = _cam.Basis.Inverse();
        Vector3 low = Vector3.Inf, high = -Vector3.Inf;
        void Take(Vector3 world)
        {
            var p = toCam * world;
            low = low.Min(p);
            high = high.Max(p);
        }
        foreach (var m in Meshes(holder))
        {
            var t = m.GlobalTransform;
            foreach (var v in m.Mesh.GetFaces()) Take(t * v);
        }
        foreach (var m in holder.FindChildren("*", "MultiMeshInstance3D", true, false).OfType<MultiMeshInstance3D>().Where(m => m.IsVisibleInTree()))
        {
            var box = m.Multimesh.Mesh.GetAabb();
            for (int i = 0; i < m.Multimesh.InstanceCount; i++)
                for (int c = 0; c < 8; c++) Take(m.GlobalTransform * (m.Multimesh.GetInstanceTransform(i) * box.GetEndpoint(c)));
        }
        var size = high - low;
        float free = (Work - 2f * (Outline + Margin)) / Work;
        _cam.Size = Mathf.Max(size.X, size.Y) / free;
        var centre = (low + high) / 2;
        _cam.Position = _cam.Basis * new Vector3(centre.X, centre.Y, high.Z + 5f);
        _cam.Far = size.Z + 10f;
    }

    // ---------------------------------------------------------------- picture

    /// <summary>The rendered picture (premultiplied) with stronger colours, a dark outline and a soft shadow, scaled down to the icon size.</summary>
    static Image Finish(Image shot)
    {
        shot.Convert(Image.Format.Rgba8);
        var src = shot.GetData();
        const int step = Render / Work, n = Work;
        var rgb = new float[n * n * 3];
        var alpha = new float[n * n];
        for (int y = 0; y < Render; y++)
        for (int x = 0; x < Render; x++)
        {
            int s = (y * Render + x) * 4, d = y / step * n + x / step;
            const float w = 1f / (255f * step * step);
            for (int c = 0; c < 3; c++) rgb[d * 3 + c] += src[s + c] * w;
            alpha[d] += src[s + 3] * w;
        }
        // Colours: a little more contrast and saturation, darker tones lifted (the slots of the menu are dark).
        for (int i = 0; i < n * n; i++)
        {
            float a = alpha[i];
            if (a < 0.004f) continue;
            float r = rgb[i * 3] / a, g = rgb[i * 3 + 1] / a, b = rgb[i * 3 + 2] / a, grey = 0.30f * r + 0.59f * g + 0.11f * b;
            float light = Mathf.Pow(Mathf.Clamp(grey, 0f, 1f), 0.95f);
            light = Mathf.Lerp(light, light * light * (3f - 2f * light), 0.35f);
            light = 0.05f + 0.95f * light;
            float k = grey > 0.001f ? light / grey : 1f;
            float Tone(float v) => Mathf.Clamp((grey + (v - grey) * 1.22f) * k, 0f, 1f) * a;
            rgb[i * 3] = Tone(r);
            rgb[i * 3 + 1] = Tone(g);
            rgb[i * 3 + 2] = Tone(b);
        }
        var line = Grow(alpha, n, Outline);
        var shadow = Blur(Shift(line, n, 7), n, 7);
        var pic = new float[n * n * 4];
        for (int i = 0; i < n * n; i++)
        {
            float a = Mathf.Clamp(alpha[i], 0f, 1f), l = line[i] * (1f - a), s = shadow[i] * 0.5f * (1f - a - l);
            pic[i * 4] = rgb[i * 3] + l * 0.105f;
            pic[i * 4 + 1] = rgb[i * 3 + 1] + l * 0.075f;
            pic[i * 4 + 2] = rgb[i * 3 + 2] + l * 0.055f;
            pic[i * 4 + 3] = a + l + s;
        }
        // Down to 128 px, then sharper edges between the parts.
        const int q = Work / Out;
        var small = new float[Out * Out * 4];
        for (int i = 0; i < n * n; i++)
            for (int c = 0; c < 4; c++) small[(i / n / q * Out + i % n / q) * 4 + c] += pic[i * 4 + c] / (q * q);
        var data = new byte[Out * Out * 4];
        for (int y = 0; y < Out; y++)
        for (int x = 0; x < Out; x++)
        {
            int i = (y * Out + x) * 4;
            float a = small[i + 3];
            for (int c = 0; c < 3; c++)
            {
                float v = small[i + c], near = 0f;
                near += small[(Math.Max(y - 1, 0) * Out + x) * 4 + c] + small[(Math.Min(y + 1, Out - 1) * Out + x) * 4 + c];
                near += small[(y * Out + Math.Max(x - 1, 0)) * 4 + c] + small[(y * Out + Math.Min(x + 1, Out - 1)) * 4 + c];
                if (a > 0.95f) v += (v - near / 4f) * 0.45f;
                data[i + c] = (byte)Mathf.RoundToInt(255f * Mathf.Clamp(a > 0.004f ? v / a : 0f, 0f, 1f));
            }
            data[i + 3] = (byte)Mathf.RoundToInt(255f * Mathf.Clamp(a, 0f, 1f));
        }
        return Image.CreateFromData(Out, Out, false, Image.Format.Rgba8, data);
    }

    /// <summary>The mask widened by a disc of radius <paramref name="r"/>.</summary>
    static float[] Grow(float[] mask, int n, int r)
    {
        var res = new float[n * n];
        var reach = new int[2 * r + 1];
        for (int dy = -r; dy <= r; dy++) reach[dy + r] = (int)Mathf.Sqrt(r * r + r * 0.8f - dy * dy);
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float a = mask[y * n + x];
            if (a <= 0.02f) continue;
            // Inside a full area only its rim matters.
            if (a > 0.99f && x > 0 && y > 0 && x < n - 1 && y < n - 1 && mask[y * n + x - 1] > 0.99f && mask[y * n + x + 1] > 0.99f && mask[(y - 1) * n + x] > 0.99f && mask[(y + 1) * n + x] > 0.99f)
            {
                res[y * n + x] = 1f;
                continue;
            }
            for (int dy = -r; dy <= r; dy++)
            {
                int yy = y + dy;
                if (yy < 0 || yy >= n) continue;
                for (int xx = Math.Max(0, x - reach[dy + r]); xx <= Math.Min(n - 1, x + reach[dy + r]); xx++)
                    if (res[yy * n + xx] < a) res[yy * n + xx] = a;
            }
        }
        return res;
    }

    static float[] Shift(float[] mask, int n, int down)
    {
        var res = new float[n * n];
        Array.Copy(mask, 0, res, down * n, (n - down) * n);
        return res;
    }

    /// <summary>Two passes of a box blur along both axes.</summary>
    static float[] Blur(float[] mask, int n, int r)
    {
        for (int pass = 0; pass < 4; pass++)
        {
            var res = new float[n * n];
            int a = pass % 2 == 0 ? 1 : n, b = pass % 2 == 0 ? n : 1;
            for (int l = 0; l < n; l++)
            {
                float sum = 0f;
                for (int k = -r; k < n; k++)
                {
                    if (k + r < n) sum += mask[l * b + (k + r) * a];
                    if (k - r - 1 >= 0) sum -= mask[l * b + (k - r - 1) * a];
                    if (k >= 0) res[l * b + k * a] = sum / (2 * r + 1);
                }
            }
            mask = res;
        }
        return mask;
    }
}
