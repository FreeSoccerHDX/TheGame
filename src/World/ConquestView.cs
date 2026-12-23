using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

/// <summary>
/// 0.34 bandit camps in the world (GameAuthority.Conquest.cs): every camp within <see cref="ShowRange"/> of the hero is
/// built from primitives - a ring of sharpened palisade stakes with a gap as the entrance, two or three tents, a
/// campfire, crates and a dark banner. Damage shows in steps (ConquestRules.CampStage): stakes break away, a tent
/// falls, the fire shrinks; a destroyed camp is a burnt ruin (collapsed charred tents, stumps, scorched ground). While
/// a camp is damaged a health bar ("Banditenlager 540 / 900") floats above it. Blows (SiegeHitEvent) raise dust and the
/// thud of the wall blows. Also the right-click pick of camps and settlement buildings for troop orders
/// (<see cref="PickTarget"/>) and the shared siege health bar (<see cref="SiegeBar"/>).
/// </summary>
public partial class ConquestView : Node3D
{
    public const double ShowRange = 300, HideRange = 360;

    WorldView _view;
    WorldSession _session;
    IGameActions _actions;

    sealed class Shown
    {
        public Node3D Root;
        public int Stage = -1, Level;
        public SiegeBar Bar;
    }

    readonly Dictionary<int, Shown> _shown = new();

    /// <summary>Camps built right now, their look stage, the text of their bar (tests).</summary>
    public int ShownCount => _shown.Count;
    public int StageOf(int camp) => _shown.TryGetValue(camp, out var s) ? s.Stage : -1;
    public string BarText(int camp) => _shown.TryGetValue(camp, out var s) && s.Bar.Root.Visible ? s.Bar.Label.Text : null;
    /// <summary>Siege blows seen (tests).</summary>
    public int HitsSeen { get; private set; }

    public static ConquestView For(WorldView view, WorldSession session) => new() { Name = "Conquest", _view = view, _session = session };

    public override void _Ready()
    {
        if (_session?.Factions != null) _session.Factions.CampChanged += OnCamp;
        _actions = _session?.Actions;
        if (_actions != null) _actions.EventReceived += OnEvent;
    }

    public override void _ExitTree()
    {
        if (_session?.Factions != null) _session.Factions.CampChanged -= OnCamp;
        if (_actions != null) _actions.EventReceived -= OnEvent;
    }

    void OnCamp(BanditCamp c)
    {
        if (c == null)
        {
            foreach (int id in _shown.Keys.ToList()) Remove(id); // rebuilt next frame
            return;
        }
        if (_shown.TryGetValue(c.Id, out var s) && (s.Stage != ConquestRules.CampStage(c) || s.Level != c.Level)) Remove(c.Id);
    }

    void OnEvent(GameEvent e)
    {
        if (e is not SiegeHitEvent h || _view == null) return;
        HitsSeen++;
        var at = new Vector3((float)(h.X - _view.OriginX), Ground(h.X, h.Z) + 1.0f, (float)(h.Z - _view.OriginZ));
        SiteDust.Puff(_view, at);
        AudioManager.PlayAt(h.Broken ? Sfx.WallBreak : Sfx.WallHit, at, h.Broken ? 0f : -3f);
        if (h.Broken)
        {
            SiteDust.Puff(_view, at + new Vector3(0.6f, -0.3f, 0.3f));
            SiteDust.Puff(_view, at + new Vector3(-0.6f, -0.5f, -0.3f));
        }
    }

    float Ground(double x, double z) => Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, x, z), 0f);

    public override void _Process(double delta)
    {
        if (_view == null || _session?.Factions == null) return;
        var p = _view.Player;
        double fx = p?.WorldX ?? _view.FocusWorldX, fz = p?.WorldZ ?? _view.FocusWorldZ;
        foreach (var c in _session.Factions.Camps)
        {
            double d = Math.Sqrt((c.X - fx) * (c.X - fx) + (c.Z - fz) * (c.Z - fz));
            bool want = d < (_shown.ContainsKey(c.Id) ? HideRange : ShowRange);
            if (want && !_shown.ContainsKey(c.Id)) Build(c);
            else if (!want && _shown.ContainsKey(c.Id)) Remove(c.Id);
        }
        foreach (int id in _shown.Keys.ToList())
            if (_session.Factions.Camp(id) == null) Remove(id);
        foreach (var (id, s) in _shown)
        {
            var c = _session.Factions.Camp(id);
            s.Root.Position = new Vector3((float)(c.X - _view.OriginX), 0f, (float)(c.Z - _view.OriginZ));
            bool bar = !c.Destroyed && c.Damage > 0.5f;
            s.Bar.Root.Visible = bar;
            if (bar) s.Bar.Set(ConquestRules.CampName(c), ConquestRules.CampLeft(c), ConquestRules.CampMax(c));
        }
    }

    void Remove(int id)
    {
        if (!_shown.Remove(id, out var s)) return;
        s.Root.QueueFree();
    }

    // ---------------------------------------------------------------- the camp model

    static readonly Color Wood = new(0.42f, 0.29f, 0.17f), WoodDark = new(0.27f, 0.18f, 0.11f), Charred = new(0.2f, 0.15f, 0.11f);
    static readonly Color Canvas = new(0.55f, 0.47f, 0.36f), CanvasDark = new(0.36f, 0.3f, 0.24f), Banner = new(0.45f, 0.08f, 0.07f);

    void Build(BanditCamp c)
    {
        int stage = ConquestRules.CampStage(c);
        var root = new Node3D { Name = $"Camp{c.Id}" };
        AddChild(root);
        var shown = new Shown { Root = root, Stage = stage, Level = c.Level, Bar = SiegeBar.Create() };
        _shown[c.Id] = shown;
        var rng = new Random(c.Id * 7919 + 13);
        bool ruin = stage >= 3;
        float H(double dx, double dz) => Ground(c.X + dx, c.Z + dz);
        float y0 = H(0, 0);
        // Scorched ground of a ruin.
        if (ruin) // patches of burnt ground, each on the ground below it
            for (int i = 0; i < 9; i++)
            {
                double a = i * Math.Tau / 8 + rng.NextDouble() * 0.5, rr = i == 0 ? 0 : 1.6 + rng.NextDouble() * 2.6;
                double px = Math.Cos(a) * rr, pz = Math.Sin(a) * rr;
                float rad = 1.1f + (float)rng.NextDouble() * 0.9f;
                root.AddChild(Mesh(new CylinderMesh { TopRadius = rad, BottomRadius = rad, Height = 0.04f, RadialSegments = 10, Rings = 1 },
                    Mat(i % 2 == 0 ? new Color(0.24f, 0.2f, 0.15f) : new Color(0.3f, 0.26f, 0.19f)), new Vector3((float)px, H(px, pz) + 0.02f + i * 0.002f, (float)pz), i == 0 ? "Scorch" : null));
            }
        // Palisade: sharpened stakes on a ring with a gap (the entrance) towards +Z.
        const int stakes = 30;
        double r = ConquestRules.CampRadius;
        float brokenShare = stage switch { 0 => 0f, 1 => 0.3f, 2 => 0.6f, _ => 0.85f };
        for (int i = 0; i < stakes; i++)
        {
            double a = i * Math.Tau / stakes;
            if (Math.Abs(a - Math.PI / 2) < 0.2) continue; // the entrance
            double x = Math.Cos(a) * r, z = Math.Sin(a) * r;
            bool broken = rng.NextDouble() < brokenShare;
            float h = broken ? 0.35f + (float)rng.NextDouble() * 0.35f : 1.7f + (float)rng.NextDouble() * 0.4f;
            var col = ruin ? Charred : broken ? WoodDark : Wood;
            var stake = new Node3D { Position = new Vector3((float)x, H(x, z), (float)z), Rotation = new Vector3(broken ? (float)(rng.NextDouble() - 0.5) * 0.6f : 0f, (float)a, broken ? (float)(rng.NextDouble() - 0.5) * 0.5f : 0f) };
            stake.AddChild(Mesh(new CylinderMesh { TopRadius = 0.11f, BottomRadius = 0.13f, Height = h, RadialSegments = 6, Rings = 1 }, Mat(col), new Vector3(0f, h * 0.5f, 0f)));
            if (!broken) stake.AddChild(Mesh(new CylinderMesh { TopRadius = 0.0f, BottomRadius = 0.11f, Height = 0.3f, RadialSegments = 6, Rings = 1 }, Mat(col), new Vector3(0f, h + 0.15f, 0f)));
            root.AddChild(stake);
            if (broken && !ruin && rng.NextDouble() < 0.5) // the broken-off top lies beside it
                root.AddChild(Mesh(new CylinderMesh { TopRadius = 0.1f, BottomRadius = 0.12f, Height = 1.2f, RadialSegments = 6, Rings = 1 }, Mat(WoodDark),
                    new Vector3((float)(x * 0.9), H(x * 0.9, z * 0.9) + 0.1f, (float)(z * 0.9)), rot: new Vector3(Mathf.Pi * 0.5f, (float)a + 0.7f, 0f)));
        }
        // Tents: canvas prisms on poles; one falls at stage 2, all lie charred in the ruin.
        int tents = ConquestRules.Tents(c);
        for (int i = 0; i < tents; i++)
        {
            double a = Math.PI * 0.75 + i * Math.Tau / tents + rng.NextDouble() * 0.3;
            double tx = Math.Cos(a) * 3.4, tz = Math.Sin(a) * 3.4;
            bool fallen = ruin || (stage >= 2 && i == 0);
            var tent = new Node3D { Name = $"Tent{i}", Position = new Vector3((float)tx, H(tx, tz), (float)tz), Rotation = new Vector3(0f, (float)(-a + Math.PI * 0.5), 0f) };
            var col = ruin ? Charred : fallen ? CanvasDark : stage >= 1 && i == 1 ? CanvasDark : Canvas;
            if (fallen)
            {
                tent.AddChild(Mesh(new PrismMesh { Size = new Vector3(2.6f, 0.45f, 2.8f) }, Mat(col), new Vector3(0f, 0.22f, 0f), rot: new Vector3(0f, 0f, 0.15f)));
                tent.AddChild(Mesh(new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.05f, Height = 2.0f, RadialSegments = 5, Rings = 1 }, Mat(ruin ? Charred : WoodDark), new Vector3(0.6f, 0.1f, 0.4f), rot: new Vector3(Mathf.Pi * 0.5f, 0.4f, 0f)));
            }
            else
            {
                tent.AddChild(Mesh(new PrismMesh { Size = new Vector3(2.4f, 1.8f, 2.8f) }, Mat(col), new Vector3(0f, 0.9f, 0f)));
                tent.AddChild(Mesh(new BoxMesh { Size = new Vector3(0.7f, 1.1f, 0.04f) }, Mat(new Color(0.12f, 0.09f, 0.07f)), new Vector3(0f, 0.55f, 1.41f))); // the opening
                if (stage >= 1 && i == 1) tent.AddChild(Mesh(new BoxMesh { Size = new Vector3(0.6f, 0.4f, 0.05f) }, Mat(Charred), new Vector3(0.5f, 1.0f, 1.0f), rot: new Vector3(0.5f, 0f, 0.4f))); // a torn patch
            }
            root.AddChild(tent);
        }
        // Campfire: stones, logs and a flame (embers at stage 2, cold ash in the ruin).
        for (int i = 0; i < 7; i++)
        {
            double a = i * Math.Tau / 7;
            root.AddChild(Mesh(new SphereMesh { Radius = 0.16f, Height = 0.22f, RadialSegments = 6, Rings = 3 }, Mat(new Color(0.42f, 0.41f, 0.4f)),
                new Vector3((float)Math.Cos(a) * 0.6f, y0 + 0.08f, (float)Math.Sin(a) * 0.6f)));
        }
        root.AddChild(Mesh(new CylinderMesh { TopRadius = 0.07f, BottomRadius = 0.07f, Height = 0.9f, RadialSegments = 5, Rings = 1 }, Mat(ruin ? Charred : WoodDark), new Vector3(0f, y0 + 0.12f, 0f), rot: new Vector3(Mathf.Pi * 0.5f, 0.5f, 0f)));
        root.AddChild(Mesh(new CylinderMesh { TopRadius = 0.07f, BottomRadius = 0.07f, Height = 0.9f, RadialSegments = 5, Rings = 1 }, Mat(ruin ? Charred : WoodDark), new Vector3(0f, y0 + 0.16f, 0f), rot: new Vector3(Mathf.Pi * 0.5f, -0.7f, 0f)));
        if (!ruin)
        {
            float flame = stage >= 2 ? 0.35f : 0.75f;
            root.AddChild(Mesh(new CylinderMesh { TopRadius = 0f, BottomRadius = 0.28f, Height = flame, RadialSegments = 7, Rings = 1 },
                Glow(new Color(1f, 0.55f, 0.15f)), new Vector3(0f, y0 + 0.2f + flame * 0.5f, 0f), "Flame"));
            root.AddChild(new OmniLight3D { Name = "FireLight", LightColor = new Color(1f, 0.6f, 0.3f), LightEnergy = stage >= 2 ? 0.6f : 1.2f, OmniRange = 6f, Position = new Vector3(0f, y0 + 1f, 0f) });
        }
        else root.AddChild(Mesh(new CylinderMesh { TopRadius = 0.45f, BottomRadius = 0.5f, Height = 0.06f, RadialSegments = 10, Rings = 1 }, Mat(new Color(0.35f, 0.34f, 0.33f)), new Vector3(0f, y0 + 0.03f, 0f), "Ash"));
        // Crates (broken open in the ruin) and the banner.
        for (int i = 0; i < 2; i++)
        {
            double cx = -1.6 + i * 0.9, cz = -2.2;
            var crate = Mesh(new BoxMesh { Size = ruin ? new Vector3(0.7f, 0.25f, 0.7f) : new Vector3(0.7f, 0.6f, 0.7f) }, Mat(ruin ? Charred : Wood),
                new Vector3((float)cx, H(cx, cz) + (ruin ? 0.12f : 0.3f), (float)cz), rot: new Vector3(0f, (float)rng.NextDouble(), 0f));
            root.AddChild(crate);
        }
        if (!ruin)
        {
            double bx = -1.2, bz = 2.0;
            float by = H(bx, bz);
            root.AddChild(Mesh(new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.07f, Height = 3.4f, RadialSegments = 6, Rings = 1 }, Mat(WoodDark), new Vector3((float)bx, by + 1.7f, (float)bz)));
            root.AddChild(Mesh(new BoxMesh { Size = new Vector3(0.9f, 0.6f, 0.04f) }, Mat(stage >= 1 ? Banner.Darkened(0.4f) : Banner), new Vector3((float)bx + 0.48f, by + 3.0f, (float)bz), rot: new Vector3(0f, 0f, stage >= 2 ? -0.5f : 0f)));
        }
        var label = new Label3D
        {
            Name = "Sign", Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FontSize = 44, PixelSize = 0.011f, OutlineSize = 10,
            Position = new Vector3(0f, y0 + 4.6f, 0f), HorizontalAlignment = HorizontalAlignment.Center,
            Text = ruin ? "Zerstörtes Banditenlager" : ConquestRules.CampName(c), Modulate = ruin ? new Color(0.75f, 0.72f, 0.68f) : new Color(1f, 0.5f, 0.42f),
        };
        root.AddChild(WorldLabel.Limit(label));
        shown.Bar.Root.Position = new Vector3(0f, y0 + 3.7f, 0f);
        root.AddChild(shown.Bar.Root);
    }

    static readonly Dictionary<Color, StandardMaterial3D> Mats = new();

    static StandardMaterial3D Mat(Color c)
    {
        if (!Mats.TryGetValue(c, out var m)) Mats[c] = m = new StandardMaterial3D { AlbedoColor = c, Roughness = 0.92f };
        return m;
    }

    static StandardMaterial3D _glow;

    static StandardMaterial3D Glow(Color c) => _glow ??= new StandardMaterial3D
    {
        AlbedoColor = c, EmissionEnabled = true, Emission = c, EmissionEnergyMultiplier = 2.2f, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
    };

    static MeshInstance3D Mesh(Mesh mesh, Material mat, Vector3 pos, string name = null, Vector3? rot = null)
    {
        var m = new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = pos, Rotation = rot ?? Vector3.Zero };
        if (name != null) m.Name = name;
        return m;
    }

    // ---------------------------------------------------------------- right-click pick and order targets

    /// <summary>
    /// The camp or settlement building under the mouse (ray against their boxes) as a siege target id
    /// (ConquestRules.CampTarget / HouseTarget) and its centre; null = none. Destroyed camps and abandoned settlements
    /// are not picked.
    /// </summary>
    public static long? PickTarget(WorldView view, WorldSession session, Vector2 screen, out double x, out double z)
    {
        x = z = 0;
        var cam = view?.Rig?.Camera;
        var store = session?.Factions;
        if (cam == null || store == null) return null;
        Vector3 o = cam.ProjectRayOrigin(screen), d = cam.ProjectRayNormal(screen);
        long? best = null;
        float bestT = float.MaxValue;
        double fx = view.FocusWorldX, fz = view.FocusWorldZ;
        foreach (var c in store.Camps)
        {
            if (c.Destroyed || Math.Abs(c.X - fx) > 600 || Math.Abs(c.Z - fz) > 600) continue;
            var f = ConquestRules.CampFootprint(c);
            float g = Mathf.Max(TileBuilder.SurfaceHeight(view.Generator, c.X, c.Z), 0f);
            if (Hit(view, o, d, f, g, 2.6f, out float t) && t < bestT)
            {
                (bestT, best, x, z) = (t, ConquestRules.CampTarget(c.Id), f.CenterX, f.CenterZ);
            }
        }
        var sites = view.Generator?.Factions;
        if (sites != null)
            foreach (var site in sites.Sites)
            {
                if (Math.Abs(site.X - fx) > 600 || Math.Abs(site.Z - fz) > 600 || store.Get(site.Id) is not { Abandoned: false } s) continue;
                foreach (int i in ConquestRules.StandingIndexes(site, s))
                {
                    var b = site.Buildings[i];
                    var f = b.Footprint;
                    float g = Mathf.Max(TileBuilder.SurfaceHeight(view.Generator, f.CenterX, f.CenterZ), 0f);
                    float height = BuildingDatabase.Get(b.Def)?.Height ?? 3f;
                    if (Hit(view, o, d, f, g, Math.Max(2f, height), out float t) && t < bestT)
                        (bestT, best, x, z) = (t, ConquestRules.HouseTarget(site.Id, i), f.CenterX, f.CenterZ);
                }
            }
        return best;
    }

    internal static bool Hit(WorldView view, Vector3 o, Vector3 d, Footprint f, float ground, float height, out float t)
    {
        var min = new Vector3((float)(f.X0 - view.OriginX), ground - 0.2f, (float)(f.Z0 - view.OriginZ));
        var max = new Vector3((float)(f.X1 - view.OriginX), ground + height, (float)(f.Z1 - view.OriginZ));
        float t0 = 0f, t1 = float.MaxValue;
        t = 0f;
        for (int i = 0; i < 3; i++)
        {
            float oi = o[i], di = d[i];
            if (Mathf.Abs(di) < 1e-8f)
            {
                if (oi < min[i] || oi > max[i]) return false;
                continue;
            }
            float a = (min[i] - oi) / di, b = (max[i] - oi) / di;
            if (a > b) (a, b) = (b, a);
            t0 = Mathf.Max(t0, a);
            t1 = Mathf.Min(t1, b);
            if (t0 > t1) return false;
        }
        t = t0;
        return true;
    }

    /// <summary>Where a siege target lies and the soldier's activity text ("Greift das Banditenlager an"); false = gone.</summary>
    public static bool TargetInfo(WorldView view, WorldSession session, long target, out double x, out double z, out float ring, out string text)
    {
        x = z = 0;
        ring = 1f;
        text = null;
        var store = session?.Factions;
        if (store == null) return false;
        if (ConquestRules.IsCampTarget(target, out int campId) && store.Camp(campId) is { } c)
        {
            (x, z, ring, text) = (c.X, c.Z, (float)ConquestRules.CampRadius, "Greift das Banditenlager an");
            return true;
        }
        if (ConquestRules.IsHouseTarget(target, out int siteId, out int index) && view?.Generator?.Factions?.Get(siteId) is { } site
            && index >= 0 && index < site.Buildings.Count)
        {
            var f = site.Buildings[index].Footprint;
            (x, z, ring, text) = (f.CenterX, f.CenterZ, (float)Math.Max(f.W, f.D) * 0.5f + 0.4f, $"Belagert {site.Name}");
            return true;
        }
        return false;
    }
}

/// <summary>0.34: a health bar above a besieged camp or settlement building (red to green, "Banditenlager 540 / 900").</summary>
public sealed class SiegeBar
{
    const int W = 120, H = 14;
    public Node3D Root;
    public Sprite3D Bar;
    public Label3D Label;
    Image _image;
    ImageTexture _texture;
    int _shown = -1;

    public static SiegeBar Create()
    {
        var bar = new SiegeBar { Root = new Node3D { Name = "SiegeBar", Visible = false } };
        bar._image = Image.CreateEmpty(W, H, false, Image.Format.Rgba8);
        bar._texture = ImageTexture.CreateFromImage(bar._image);
        bar.Bar = new Sprite3D
        {
            Name = "Bar", Texture = bar._texture, PixelSize = 0.02f, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true,
            Shaded = false, TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest, RenderPriority = 10,
        };
        bar.Root.AddChild(bar.Bar);
        bar.Label = new Label3D
        {
            Name = "Label", Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, Shaded = false, FontSize = 40, OutlineSize = 10,
            PixelSize = 0.008f, Modulate = new Color(1f, 0.95f, 0.88f), OutlineModulate = new Color(0.08f, 0.06f, 0.04f, 0.9f),
            Position = new Vector3(0f, 0.38f, 0f), RenderPriority = 11, OutlineRenderPriority = 10,
        };
        bar.Root.AddChild(bar.Label);
        return bar;
    }

    public void Set(string name, float left, float max)
    {
        float share = max <= 0 ? 0f : Math.Clamp(left / max, 0f, 1f);
        int key = (int)Math.Round(left) * 7 + name.Length;
        if (key == _shown) return;
        _shown = key;
        var frame = new Color(0.08f, 0.06f, 0.04f, 0.92f);
        var empty = new Color(0.22f, 0.19f, 0.15f, 0.85f);
        var fill = new Color(0.9f, 0.22f, 0.16f).Lerp(new Color(0.45f, 0.85f, 0.35f), share);
        var top = fill.Lightened(0.25f);
        int inner = W - 4, filled = (int)Math.Round(inner * share);
        _image.Fill(frame);
        for (int y = 2; y < H - 2; y++)
        for (int x = 2; x < W - 2; x++)
            _image.SetPixel(x, y, x - 2 < filled ? (y < 5 ? top : fill) : empty);
        _texture.Update(_image);
        Label.Text = $"{name} {Math.Ceiling(left):0} / {max:0}";
    }
}
