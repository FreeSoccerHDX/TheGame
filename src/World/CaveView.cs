using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

/// <summary>
/// 0.16 caves in the 3D world: the mouths of the entrances (rock arch, dark hole, two torches, name label with
/// "geräumt"), and for the cave the camera is in: torches with light, the exit (a shaft of daylight), the chest in
/// the boss room, a dark rock frame hiding the sea around the instance, and the boss's warning circles
/// (BossSlamEvent). The cave floor is terrain (WorldGenerator.Height); 0.38: the uneven rock walls, the ceiling and the
/// decoration are the shell of CaveViewShell.cs (CaveShape, CaveMesher, CaveDecor).
/// A right click on a mouth walks the hero there and in; inside, "select" on the exit or the chest sends the <see cref="CaveCommand"/>.
/// </summary>
public partial class CaveView : Node3D
{
    WorldView _view;
    WorldSession _session;
    CaveWorld _caves;
    readonly Dictionary<int, (Node3D Node, Label3D Label)> _mouths = new();
    Node3D _inside;
    int _insideSite = -1;
    Node3D _chest;
    Node3D _chestLid;
    readonly List<BossTelegraph> _slams = new(); // 0.40
    (int Cave, CaveAction Action, double X, double Z)? _pending;
    double _pendingTime;

    /// <summary>Sets the darkness of the sky light (DayNightCycle.CaveDim) while the hero is in a cave.</summary>
    public Action<float> Dim { get; set; }
    /// <summary>Cave the local hero is in (-1 = outside).</summary>
    public int HeroCave { get; private set; } = -1;
    /// <summary>
    /// 0.31: a dark rock ceiling over the cave the hero is in (first person; the strategy camera looks in from above).
    /// 0.38: the ceiling parts of the uneven rock shell (CaveViewShell.cs).
    /// </summary>
    public bool Ceiling
    {
        get => _ceilingOn;
        set
        {
            _ceilingOn = value;
            ApplyCeiling();
        }
    }
    bool _ceilingOn;

    /// <summary>0.34: the explored cells of the caves this player has been in (CaveMapEvent from the authority; cave minimap).</summary>
    readonly Dictionary<int, byte[]> _explored = new();
    /// <summary>0.34: CaveMapEvents received (tests).</summary>
    public int MapEvents { get; private set; }

    /// <summary>0.34: the explored cells of a cave as this player knows them (null = nothing yet).</summary>
    public byte[] ExploredOf(int cave) => _explored.TryGetValue(cave, out var b) ? b : null;

    /// <summary>Commands sent by walking up to something (tests).</summary>
    public int CommandsSent { get; private set; }

    static StandardMaterial3D _rock, _hole, _wood, _frame, _shaft, _chestWood, _chestIron, _gold;

    public static CaveView For(WorldView view, WorldSession session)
    {
        var v = new CaveView { Name = "Caves" };
        v._view = view;
        v._session = session;
        v._caves = view.Generator?.Caves;
        return v;
    }

    public override void _Ready()
    {
        if (_caves == null) return;
        double hx = _view.Player?.WorldX ?? _view.FocusWorldX, hz = _view.Player?.WorldZ ?? _view.FocusWorldZ;
        foreach (var s in _caves.Open.OrderBy(s => (s.EntranceX - hx) * (s.EntranceX - hx) + (s.EntranceZ - hz) * (s.EntranceZ - hz))) _toBuild.Enqueue(s);
        if (_session?.Caves != null) _session.Caves.Changed += OnState;
        if (_session != null) _session.CavesKnown.Changed += OnKnown;
        if (_session?.Actions != null) _session.Actions.EventReceived += OnEvent;
        if (_view.Player != null) (_view.Player.WorldInteract, _view.Player.WorldCommand) = (Interact, ClickMouth);
        if (_view.Player != null) _view.Player.WorldHover = HoverMouth; // 0.40 (CaveMouthClicks.cs)
    }

    public override void _ExitTree()
    {
        if (_session?.Caves != null) _session.Caves.Changed -= OnState;
        if (_session != null) _session.CavesKnown.Changed -= OnKnown;
        if (_session?.Actions != null) _session.Actions.EventReceived -= OnEvent;
        if (_view?.Player != null && _view.Player.WorldInteract == Interact) (_view.Player.WorldInteract, _view.Player.WorldCommand) = (null, null);
        if (_view?.Player != null && _view.Player.WorldHover == HoverMouth) _view.Player.WorldHover = null; // 0.40
        Dim?.Invoke(0f);
    }

    Vector3 Local(double x, double z, float y) => new((float)(x - _view.OriginX), y, (float)(z - _view.OriginZ));

    float Ground(double x, double z) => TileBuilder.SurfaceHeight(_view.Generator, x, z);

    // ---------------------------------------------------------------- mouths

    /// <summary>0.39: the mouths still to build, nearest to the hero first; a few per frame instead of half a second at once.</summary>
    readonly Queue<CaveSite> _toBuild = new();

    void BuildMouth(CaveSite s)
    {
        var root = new Node3D { Name = $"Mouth{s.Id}" };
        AddChild(root);
        var arch = new Node3D { Rotation = new Vector3(0f, s.EntranceFacing, 0f) };
        root.AddChild(arch);
        // 0.31: the mouth is set into the rock face the terrain forms behind it (CaveWorld.ShapeHeight): a dark hole
        // reaching back into the cliff, framed by big boulders in the terrain's rock colour that sink into the ground
        // and the face; a lintel of flat stones over the opening (no free-standing box), scree at the foot.
        // 0.38: the hole is arched (a rounded top instead of a box edge) and sinks a little into the ground, so it reads as
        // the dark way into the rock rather than a black slab.
        arch.AddChild(Mesh(new BoxMesh { Size = new Vector3(2.3f, 1.75f, 3.4f) }, Hole(), new Vector3(0f, 0.62f, 1.55f)));
        arch.AddChild(Mesh(new CylinderMesh { TopRadius = 1.15f, BottomRadius = 1.15f, Height = 3.4f, RadialSegments = 16, Rings = 1 }, Hole(),
            new Vector3(0f, 1.5f, 1.55f), new Vector3(Mathf.Pi * 0.5f, 0f, 0f)));
        var rnd = new Random(s.Id * 31 + 7);
        for (int i = 0; i < 9; i++)
        {
            float a = Mathf.Pi * i / 8f;
            float r = 0.6f + (float)rnd.NextDouble() * 0.35f;
            var pos = new Vector3(Mathf.Cos(a) * 1.75f, Mathf.Sin(a) * 2.25f + 0.1f, 0.25f + (float)rnd.NextDouble() * 0.3f);
            arch.AddChild(Mesh(new SphereMesh { Radius = r, Height = r * 1.5f, RadialSegments = 7, Rings = 4 }, Rock(), pos,
                new Vector3((float)rnd.NextDouble(), (float)rnd.NextDouble() * 3f, 0f)));
        }
        // Lintel: flat stones over the top, reaching back into the face.
        for (int i = 0; i < 3; i++)
        {
            float x = (i - 1) * 1.25f;
            float r = 1.0f + (float)rnd.NextDouble() * 0.3f;
            arch.AddChild(Mesh(new SphereMesh { Radius = r, Height = r * 0.9f, RadialSegments = 7, Rings = 4 }, Rock(),
                new Vector3(x, 2.75f + (float)rnd.NextDouble() * 0.2f, 0.9f), new Vector3(0.05f, (float)rnd.NextDouble() * 3f, 0.08f)));
        }
        // Buttresses on both sides, half sunk into the ground, and scree at the foot.
        for (int side = -1; side <= 1; side += 2)
        {
            float r = 1.35f + (float)rnd.NextDouble() * 0.3f;
            arch.AddChild(Mesh(new SphereMesh { Radius = r, Height = r * 1.7f, RadialSegments = 8, Rings = 5 }, Rock(),
                new Vector3(side * 2.55f, 0.55f, 0.9f), new Vector3(0.1f, (float)rnd.NextDouble() * 3f, 0.05f * side)));
            for (int k = 0; k < 2; k++)
            {
                float rs = 0.22f + (float)rnd.NextDouble() * 0.18f;
                arch.AddChild(Mesh(new SphereMesh { Radius = rs, Height = rs * 1.3f, RadialSegments = 6, Rings = 3 }, Rock(),
                    new Vector3(side * (2.2f + k * 0.7f), 0.05f, -0.9f - k * 0.6f - (float)rnd.NextDouble() * 0.4f)));
            }
        }
        for (int i = 0; i < 2; i++)
        {
            var torch = TorchFire.Create(new Vector3(i == 0 ? -1.75f : 1.75f, 0f, -0.75f), 6f);
            arch.AddChild(torch);
            _torches.Add((s.Id, torch));
        }
        StaticBatch.Bake(arch); // 0.31: boulders and torch sticks as one mesh per look (StaticBatch.cs)
        var label = new Label3D
        {
            Text = CaveFindRules.Label(s, _session?.Caves?.Get(s.Id), _session?.CavesKnown),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            FontSize = 48, PixelSize = 0.01f, OutlineSize = 10, Position = new Vector3(0f, 5.2f, 0f),
            Modulate = new Color(1f, 0.92f, 0.75f),
        };
        root.AddChild(WorldLabel.Limit(label));
        _mouths[s.Id] = (root, label);
    }

    /// <summary>0.49: the clan found caves: the mouths show their names.</summary>
    void OnKnown()
    {
        foreach (var (id, m) in _mouths) m.Label.Text = CaveFindRules.Label(_caves?.Get(id), _session?.Caves?.Get(id), _session?.CavesKnown);
    }

    void OnState(CaveState state)
    {
        if (state == null) return;
        if (_mouths.TryGetValue(state.Id, out var m)) m.Label.Text = CaveFindRules.Label(_caves?.Get(state.Id), state, _session?.CavesKnown);
        if (state.Id == _insideSite) UpdateChest();
    }

    // ---------------------------------------------------------------- inside

    void BuildInside(CaveSite s)
    {
        _inside?.QueueFree();
        _insideSite = s.Id;
        _inside = new Node3D { Name = $"Inside{s.Id}" };
        AddChild(_inside);
        float top = s.WallTop + 0.03f;
        // Dark rock around the instance (hides the sea).
        const float far = 1500f;
        double w = s.SizeX, d = s.SizeZ;
        void Frame(double x0, double z0, double x1, double z1)
        {
            var m = Mesh(new PlaneMesh { Size = new Vector2((float)(x1 - x0), (float)(z1 - z0)) }, FrameMat(), new Vector3(0f, top, 0f));
            m.SetMeta("wx", (x0 + x1) * 0.5);
            m.SetMeta("wz", (z0 + z1) * 0.5);
            _inside.AddChild(m);
        }
        Frame(s.OriginX - far, s.OriginZ - far, s.MaxX + far, s.OriginZ);
        Frame(s.OriginX - far, s.MaxZ, s.MaxX + far, s.MaxZ + far);
        Frame(s.OriginX - far, s.OriginZ, s.OriginX, s.MaxZ);
        Frame(s.MaxX, s.OriginZ, s.MaxX + far, s.MaxZ);
        // 0.38: the ceiling is part of the rock shell (CaveViewShell.cs, built on a worker thread; UpdateShell adds it).
        ClearShell();
        TorchesShown = s.Layout.Torches.Count;
        foreach (var (tx, tz) in s.Layout.Torches)
        {
            var (x, z) = s.World(tx, tz);
            var t = TorchFire.Create(Vector3.Zero, 11f, s.Theme?.TorchRgb);
            _torches.Add((-1, t));
            t.SetMeta("wx", x);
            t.SetMeta("wz", z);
            t.SetMeta("wy", s.FloorHeight(x, z)); // 0.38: gentle floor bumps
            _inside.AddChild(t);
        }
        // The exit: a shaft of daylight and a rope ladder.
        var (ex, ez) = s.ExitPos;
        var exit = new Node3D();
        exit.SetMeta("wx", ex);
        exit.SetMeta("wz", ez);
        exit.SetMeta("wy", s.FloorHeight(ex, ez));
        exit.AddChild(Mesh(new CylinderMesh { TopRadius = 1.6f, BottomRadius = 1.1f, Height = 9f, RadialSegments = 16, Rings = 1 }, ShaftMat(), new Vector3(0f, 4.5f, 0f)));
        exit.AddChild(new OmniLight3D { LightColor = new Color(0.85f, 0.92f, 1f), LightEnergy = 1.6f, OmniRange = 8f, Position = new Vector3(0f, 3f, 0f) });
        for (int i = 0; i < 2; i++)
            exit.AddChild(Mesh(new CylinderMesh { TopRadius = 0.04f, BottomRadius = 0.04f, Height = 7f, RadialSegments = 6, Rings = 1 }, Wood(), new Vector3(i == 0 ? -0.3f : 0.3f, 3.5f, 0.6f)));
        for (int i = 0; i < 10; i++)
            exit.AddChild(Mesh(new BoxMesh { Size = new Vector3(0.66f, 0.05f, 0.08f) }, Wood(), new Vector3(0f, 0.4f + i * 0.6f, 0.6f)));
        exit.AddChild(WorldLabel.Limit(new Label3D
        {
            Text = "Ausgang", Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FontSize = 40, PixelSize = 0.01f, OutlineSize = 8,
            Position = new Vector3(0f, 3.2f, 0f), Modulate = new Color(0.9f, 0.95f, 1f),
        }, 0));
        _inside.AddChild(exit);
        // The chest at the back wall of the boss room.
        var (cx, cz) = s.ChestPos;
        _chest = new Node3D();
        _chest.SetMeta("wx", cx);
        _chest.SetMeta("wz", cz);
        _chest.SetMeta("wy", s.FloorHeight(cx, cz));
        _chest.AddChild(Mesh(new BoxMesh { Size = new Vector3(1.3f, 0.7f, 0.8f) }, ChestWood(), new Vector3(0f, 0.35f, 0f)));
        _chest.AddChild(Mesh(new BoxMesh { Size = new Vector3(1.34f, 0.08f, 0.84f) }, ChestIron(), new Vector3(0f, 0.5f, 0f)));
        _chestLid = new Node3D { Position = new Vector3(0f, 0.7f, -0.4f) };
        _chestLid.AddChild(Mesh(new BoxMesh { Size = new Vector3(1.3f, 0.25f, 0.8f) }, ChestWood(), new Vector3(0f, 0.12f, 0.4f)));
        _chestLid.AddChild(Mesh(new BoxMesh { Size = new Vector3(0.2f, 0.2f, 0.06f) }, ChestIron(), new Vector3(0f, 0.05f, 0.82f)));
        _chest.AddChild(_chestLid);
        var gold = Mesh(new SphereMesh { Radius = 0.45f, Height = 0.3f, RadialSegments = 10, Rings = 3 }, GoldMat(), new Vector3(0f, 0.68f, 0f));
        gold.Name = "Gold";
        _chest.AddChild(gold);
        _inside.AddChild(_chest);
        UpdateChest();
        PlaceInside();
    }

    void UpdateChest()
    {
        if (_chest == null || _insideSite < 0) return;
        var st = _session?.Caves?.Get(_insideSite);
        bool open = st?.Cleared == true;
        _chestLid.Rotation = new Vector3(open ? -1.9f : 0f, 0f, 0f);
        if (_chest.GetNodeOrNull<Node3D>("Gold") is { } g) g.Visible = open && st.Chest.Count > 0;
    }

    void PlaceInside()
    {
        if (_inside == null) return;
        foreach (var c in _inside.GetChildren())
        {
            if (c is not Node3D n || !n.HasMeta("wx")) continue;
            double x = n.GetMeta("wx").AsDouble(), z = n.GetMeta("wz").AsDouble();
            float y = n.HasMeta("wy") ? (float)n.GetMeta("wy").AsDouble() : n.Position.Y;
            n.Position = Local(x, z, y);
        }
    }

    // ---------------------------------------------------------------- frame

    public override void _Process(double delta)
    {
        if (_caves == null || _view == null) return;
        for (int i = 0; i < 2 && _toBuild.TryDequeue(out var next); i++) BuildMouth(next); // 0.39
        var p = _view.Player;
        double fx = p?.WorldX ?? _view.FocusWorldX, fz = p?.WorldZ ?? _view.FocusWorldZ;
        var site = _caves.SiteAt(fx, fz);
        int now = site?.Id ?? -1;
        if (now != HeroCave)
        {
            HeroCave = now;
            Dim?.Invoke(site != null ? 1f : 0f);
        }
        if (site != null && site.Id != _insideSite) BuildInside(site);
        else if (site == null && _inside != null && _insideSite >= 0)
        {
            _inside.QueueFree();
            _inside = null;
            _chest = null;
            _insideSite = -1;
            TorchesShown = 0;
            ClearShell();
        }
        foreach (var (id, m) in _mouths)
        {
            var s = _caves.Get(id);
            m.Node.Position = Local(s.EntranceX, s.EntranceZ, Ground(s.EntranceX, s.EntranceZ));
        }
        UpdateShell(delta); // 0.38: rock shell, decoration, lantern (CaveViewShell.cs)
        PlaceInside();
        UpdateHauls(); // 0.53 (CaveChests53.cs)
        UpdateSlams((float)(delta * UnitView.SimRate)); // 0.49: game time, like the blow itself
        UpdatePending(delta);
        UpdateMouthGlow(); // 0.40 (CaveMouthClicks.cs)
        FlickerTorches(delta);
    }

    /// <summary>0.49: burning torches: of a mouth (its id) or inside (-1).</summary>
    readonly List<(int Mouth, Node3D Torch)> _torches = new();
    double _fireTime;
    const float FlickerRange = 90f;

    /// <summary>0.49: the fires in reach of the eye flicker.</summary>
    void FlickerTorches(double delta)
    {
        _fireTime += delta;
        var eye = _view.Rig?.Camera?.GlobalPosition ?? Vector3.Zero;
        for (int i = _torches.Count - 1; i >= 0; i--)
        {
            var t = _torches[i].Torch;
            if (!IsInstanceValid(t) || t.IsQueuedForDeletion()) _torches.RemoveAt(i);
            else if (t.IsInsideTree() && t.GlobalPosition.DistanceSquaredTo(eye) < FlickerRange * FlickerRange) TorchFire.Flicker(t, _fireTime);
        }
    }

    // ---------------------------------------------------------------- boss slams

    void OnEvent(GameEvent e)
    {
        if (e is CaveMapEvent m && _caves?.Get(m.Cave) is { } ms) // 0.34 cave minimap
        {
            _explored[m.Cave] = CaveMapRules.Decode(m.Cells, ms.Layout);
            MapEvents++;
            return;
        }
        if (e is BossSlamEvent b)
        {
            // 0.40: the exact hit area of this attack, filling up until the impact (BossTelegraph.cs).
            var site = _caves?.SiteAt(b.X, b.Z);
            var t = BossTelegraph.For(b, (x, z) => site != null ? site.FloorHeight(x, z) : Ground(x, z));
            AddChild(t);
            t.Position = Local(b.X, b.Z, 0f);
            _slams.Add(t);
            SlamsSeen++;
            if (t.Kind == BossAttack.Sweep) SweepsSeen++;
            t.Begin();
        }
    }

    void UpdateSlams(float dt)
    {
        for (int i = _slams.Count - 1; i >= 0; i--)
        {
            var t = _slams[i];
            t.Position = Local(t.Event.X, t.Event.Z, 0f);
            t.Advance(dt, _view.Rig);
            if (!t.Done && (t.Landed || _session?.Units?.Get(t.Unit) != null)) continue; // a boss that fell hits nobody any more
            t.QueueFree();
            _slams.RemoveAt(i);
        }
    }

    /// <summary>0.40: the special attack being wound up right now, or null (HUD, tests).</summary>
    public BossTelegraph Warning => _slams.FindLast(t => !t.Landed);
    /// <summary>0.40: club sweeps telegraphed so far (tests).</summary>
    public int SweepsSeen { get; private set; }
    /// <summary>Warning circles shown right now (tests).</summary>
    public int SlamCount => _slams.Count;
    /// <summary>Boss slams telegraphed so far (tests).</summary>
    public int SlamsSeen { get; private set; }
    /// <summary>Torches of the cave the hero is in (tests).</summary>
    public int TorchesShown { get; private set; }

    // ---------------------------------------------------------------- interaction

    /// <summary>The thing of a cave the hero can use near (x, z) within <paramref name="reach"/>: an entrance outside, the exit or chest inside.</summary>
    public (int Cave, CaveAction Action, double X, double Z)? UsableNear(double x, double z, double reach)
    {
        if (_caves == null) return null;
        var site = _caves.SiteAt(x, z);
        if (site != null)
        {
            var (ex, ez) = site.ExitPos;
            if (Dist(x, z, ex, ez) <= reach) return (site.Id, CaveAction.Leave, ex, ez);
            var (cx, cz) = site.ChestPos;
            if (Dist(x, z, cx, cz) <= reach) return (site.Id, CaveAction.OpenChest, cx, cz);
            return null;
        }
        if (HaulNear(x, z, reach) is { } haul) return (haul.Id, CaveAction.OpenHaul, haul.X, haul.Z); // 0.53
        foreach (var s in _caves.Open)
            if (Dist(x, z, s.EntranceX, s.EntranceZ) <= reach) return (s.Id, CaveAction.Enter, s.EntranceX, s.EntranceZ);
        return null;
    }

    /// <summary>Sends the command for a cave thing at once (the prompt button).</summary>
    public void Use(int cave, CaveAction action)
    {
        if (action == CaveAction.Enter && !CaveRaidRules.HeroEnters) // 0.53
        {
            RaidRequested?.Invoke(cave, null);
            _pending = null;
            return;
        }
        _session?.Actions?.Send(action == CaveAction.OpenHaul ? new CaveRaidCommand("open", Chest: cave) : new CaveCommand(cave, action));
        CommandsSent++;
        _pending = null;
    }

    bool Interact(Vector2 screen)
    {
        var cam = _view.Rig?.Camera;
        var p = _view.Player;
        if (cam == null || p == null || _caves == null) return false;
        var targets = new List<(int, CaveAction, double, double, float)>();
        var site = _caves.SiteAt(p.WorldX, p.WorldZ);
        if (site == null) return false;
        if (_view.Units?.PickBody(screen) is { } foe && CombatRules.IsHostile(foe)) return false; // 0.40: the enemy in front is meant, not the chest behind him
        var (ex, ez) = site.ExitPos;
        targets.Add((site.Id, CaveAction.Leave, ex, ez, 2f));
        var (cx, cz) = site.ChestPos;
        targets.Add((site.Id, CaveAction.OpenChest, cx, cz, 0.5f));
        foreach (var (id, action, x, z, h) in targets)
        {
            var world = Local(x, z, Ground(x, z) + h);
            if (cam.IsPositionBehind(world)) continue;
            if (cam.UnprojectPosition(world).DistanceTo(screen) > 70f) continue;
            // 0.39: inside a cave the hero walks with the keys only: the chest and the exit are used within reach,
            // farther away (and in sight) there is a hint. An enemy under the cursor is attacked instead.
            double d = Dist(p.WorldX, p.WorldZ, x, z);
            if (d <= CaveDatabase.Data.UseReach)
            {
                Use(id, action);
                return true;
            }
            if (d > HintRange || !InSight(p.WorldX, p.WorldZ, x, z) || _view.Units?.PickUnit(screen) != null || p.PickPile(screen) != null) continue;
            p.CaveTooFar();
            return true;
        }
        return false;
    }

    /// <summary>0.39: up to this distance a click on the chest or the exit of a cave answers with the hint "Geh näher heran".</summary>
    const double HintRange = 25;

    /// <summary>0.39: no cave wall on the straight line between two points.</summary>
    bool InSight(double x0, double z0, double x1, double z1)
    {
        int steps = (int)Math.Ceiling(Dist(x0, z0, x1, z1) / 0.5);
        for (int i = 1; i < steps - 1; i++)
        {
            double t = i / (double)steps;
            if (_caves.WallAt(x0 + (x1 - x0) * t, z0 + (z1 - z0) * t, 0.05)) return false;
        }
        return true;
    }

    void UpdatePending(double delta)
    {
        if (_pending is not { } pend || _view.Player is not { } p) return;
        _pendingTime += delta;
        if (Dist(p.WorldX, p.WorldZ, pend.X, pend.Z) <= CaveDatabase.Data.UseReach - 0.3)
        {
            p.ClearTarget();
            Use(pend.Cave, pend.Action);
            return;
        }
        if (!OtherOrder(p)) return; // 0.40: on the way
        _pending = null; // movement keys, another click, no way there
        EntersCancelled++;
    }

    static double Dist(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

    // ---------------------------------------------------------------- parts

    static MeshInstance3D Mesh(Mesh mesh, Material mat, Vector3 pos, Vector3? rot = null) => new()
    {
        Mesh = mesh, MaterialOverride = mat, Position = pos, Rotation = rot ?? Vector3.Zero,
    };

    static StandardMaterial3D Rock() => _rock ??= new StandardMaterial3D { AlbedoColor = new Color(0.4f, 0.4f, 0.42f), Roughness = 0.95f }; // 0.31: close to the terrain's rock
    static StandardMaterial3D Hole() => _hole ??= new StandardMaterial3D { AlbedoColor = new Color(0.02f, 0.02f, 0.025f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
    static StandardMaterial3D Wood() => _wood ??= new StandardMaterial3D { AlbedoColor = new Color(0.36f, 0.24f, 0.14f), Roughness = 0.9f };
    static StandardMaterial3D FrameMat() => _frame ??= new StandardMaterial3D { AlbedoColor = new Color(0.05f, 0.045f, 0.045f), Roughness = 1f };
    static StandardMaterial3D ShaftMat() => _shaft ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(0.9f, 0.95f, 1f, 0.16f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };
    static StandardMaterial3D ChestWood() => _chestWood ??= new StandardMaterial3D { AlbedoColor = new Color(0.45f, 0.28f, 0.14f), Roughness = 0.8f };
    static StandardMaterial3D ChestIron() => _chestIron ??= new StandardMaterial3D { AlbedoColor = new Color(0.3f, 0.3f, 0.32f), Metallic = 0.6f, Roughness = 0.5f };
    static StandardMaterial3D GoldMat() => _gold ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(1f, 0.8f, 0.25f), Metallic = 0.8f, Roughness = 0.3f, EmissionEnabled = true, Emission = new Color(0.5f, 0.35f, 0.05f),
    };
}
