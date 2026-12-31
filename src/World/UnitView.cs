using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

/// <summary>
/// Shows the worker units of the session (0.11; level of detail 0.12): every unit of the
/// <see cref="UnitStore"/> is drawn where the authority says (on a client between two position
/// updates: extrapolated along the reported velocity and smoothed), standing on the terrain.
/// The <see cref="MaxFullModels"/> units nearest to the camera within <see cref="FullRadius"/>
/// (and every selected one) get a full <see cref="WorkerModel"/> (pooled) with tool, load,
/// animation, selection ring and "Zz" for idle ones; the others within
/// <see cref="UnitLod.DrawRadius"/> are drawn as instances of a baked low-poly gnome
/// (two MultiMeshes: body and team-coloured cap, one draw call each) with a simple waddle and
/// work bob; farther ones are not drawn. Selection and orders live in UnitControl.cs (same class).
/// Child of the <see cref="WorldView"/>.
/// </summary>
public partial class UnitView : Node3D
{
    /// <summary>Snap instead of sliding when the shown position is farther off than this (m).</summary>
    const double SnapDistance = 8.0;
    /// <summary>
    /// 0.37: a correction larger than this (m; a far unit coming near is put on a free spot, a late report) is not slid in
    /// quickly but blended away: the figure keeps the offset and loses it at BlendRate (1/s), at most BlendSpeed m/s.
    /// </summary>
    const double BlendDistance = 0.75, BlendRate = 2.5, BlendSpeed = 5.0;
    /// <summary>A slow frame blends at most this many seconds' worth: no visible jump when the picture stutters.</summary>
    const double BlendMaxFrame = 1.0 / 20;
    /// <summary>Longest extrapolation along the reported velocity (s).</summary>
    const double MaxExtrapolation = 0.3;
    /// <summary>0.36: longest report interval the extrapolation follows (s; far workers are reported once a second).</summary>
    const double MaxReportInterval = 1.2;
    /// <summary>0.44: game seconds per real second of the local simulation (game speed; 0 = paused). Set by Main each frame.</summary>
    public static double SimRate { get; set; } = 1;
    /// <summary>Full models only within this distance of the camera's ground point (m).</summary>
    public const float FullRadius = 45f;
    /// <summary>Most full models at a time.</summary>
    public const int MaxFullModels = 64;

    sealed class Shown
    {
        public Unit Unit;
        public Full Full;
        public double X, Z;
        /// <summary>0.40: up on a deck (kept over and under a stone gate, WayIndex.StaysUp).</summary>
        public bool Up;
        /// <summary>0.37: tracked position (X, Z without the blend offset) and the offset still to blend away.</summary>
        public double BX = double.NaN, BZ, OffX, OffZ;
        /// <summary>0.49: shift of the picture that keeps fighters out of each other (UnitViewApart49.cs).</summary>
        public double ApartX, ApartZ;
        public float Facing;
        public double LastX = double.NaN, LastZ = double.NaN;
        public double Age;
        /// <summary>0.36: seconds between two position reports of this unit (smoothed; 1 s for far workers on a client).</summary>
        public double Interval = 0.2;
        public float Speed;
        public float Phase, Move, Work;
        /// <summary>Time since the limbs of the full model were last moved (it skips frames outside the picture).</summary>
        public float PoseTime;
        public bool Visible, Fresh = true;
        /// <summary>Render position of the feet (valid while <see cref="Visible"/>).</summary>
        public Vector3 Pos;
        public float Dist2;
        /// <summary>Terrain corner heights of the 1 m cell the unit stands in (the generator is expensive).</summary>
        public double CellX = double.NaN, CellZ = double.NaN;
        public float Ha, Hb, Hc, Hd;
        /// <summary>0.45: direction of his handcart (UnitViewCarts45.cs); Flat: not on the ground of his cell (deck, stairs).</summary>
        public float CartYaw = float.NaN;
        public bool Flat;
    }

    /// <summary>A pooled full model: root, gnome, selection ring, idle marker.</summary>
    sealed class Full
    {
        public Node3D Root;
        public WorkerModel Model;
        public MeshInstance3D Ring;
        public Label3D Idle;
        public int Team = -1;
    }

    /// <summary>0.37: jumps blended away so far (tour check).</summary>
    public int Blends { get; private set; }
    /// <summary>
    /// 0.37 tour check: the largest step (m) a drawn figure made in one frame beyond its own walking (reported speed × frame
    /// time), and on which unit; reset with <see cref="ResetShownSteps"/>. A teleport-like jump shows up here.
    /// </summary>
    public double MaxShownExcess { get; private set; }
    public long MaxShownExcessUnit { get; private set; }
    public System.Collections.Generic.HashSet<long> WatchSteps;

    public void ResetShownSteps()
    {
        MaxShownExcess = 0;
        MaxShownExcessUnit = 0;
    }

    void TrackShownStep(Shown s, double ox, double oz, double delta)
    {
        if (WatchSteps == null || !WatchSteps.Contains(s.Unit.Id)) return;
        double step = Math.Sqrt((s.X - ox) * (s.X - ox) + (s.Z - oz) * (s.Z - oz));
        double own = Math.Sqrt(s.Unit.VX * s.Unit.VX + s.Unit.VZ * s.Unit.VZ) * delta;
        double excess = step - own;
        if (excess <= MaxShownExcess) return;
        MaxShownExcess = excess;
        MaxShownExcessUnit = s.Unit.Id;
    }

    WorldView _view;
    UnitStore _store;
    readonly Dictionary<long, Shown> _shown = new();
    readonly List<Shown> _order = new();
    readonly Stack<Full> _pool = new();
    static StandardMaterial3D _ringMat;
    double _time, _simTime;
    /// <summary>0.33: one crowd (body + team-coloured parts, one draw call each) per look: workers and each soldier style.</summary>
    sealed class Crowd
    {
        public MultiMeshInstance3D Body, Cap;
        /// <summary>0.47: shadow-only copies with the simplified mesh (null for the far figures, which cast none).</summary>
        public MultiMeshInstance3D ShadowBody, ShadowCap;
        /// <summary>The first ones are in the picture, the rest only throws a shadow into it.</summary>
        public int InPicture;
        public float[] BodyBuf = Array.Empty<float>(), CapBuf = Array.Empty<float>();
        public int Capacity, Count;
        /// <summary>0.47: instances handed to the renderer last time (an empty crowd is uploaded once).</summary>
        public int Shown;
    }

    readonly Dictionary<SoldierLook.Style, Crowd> _crowds = new();
    /// <summary>0.47: the far figures per look (simplified mesh, no shadows).</summary>
    readonly Dictionary<SoldierLook.Style, Crowd> _farCrowds = new();
    readonly List<Shown> _rest = new();
    // 0.49: the simplified meshes are kept for all worlds (SoldierLook.Simple).
    int _full, _instanced, _far;

    /// <summary>Team of the local player (co-op: everybody is team 1).</summary>
    public int LocalTeam { get => VillageRules.LocalTeam; set => VillageRules.LocalTeam = value; } // 0.19: the local player faction
    /// <summary>Units known to the view (tests).</summary>
    public int Count => _shown.Count;
    /// <summary>Units drawn with a full model in the last frame.</summary>
    public int FullModels => _full;
    /// <summary>Units drawn as instances in the last frame.</summary>
    public int Instanced => _instanced;
    /// <summary>0.47: units drawn as far figures in the last frame.</summary>
    public int FarDrawn => _far;
    /// <summary>0.13: counters "3 Arbeiter drinnen" and sounds of the mines.</summary>
    public MineView Mines { get; private set; }
    /// <summary>Milliseconds of the last _Process (benchmark).</summary>
    public double LastProcessMs { get; private set; }

    public static UnitView For(WorldView view, UnitStore store) => new() { Name = "Units", _view = view, _store = store };

    public override void _Ready()
    {
        if (_store == null) return;
        _store.Added += OnAdded;
        _store.Removed += OnRemoved;
        TreeExiting += () =>
        {
            _store.Added -= OnAdded;
            _store.Removed -= OnRemoved;
        };
        BuildCrowd();
        AddChild(Mines = MineView.For(_view, _store)); // 0.13: counters and sounds of mines (MineView.cs)
        foreach (var u in _store.All) OnAdded(u);
        ReadyControl();
    }

    void OnAdded(Unit u)
    {
        if (u == null || _shown.ContainsKey(u.Id)) return;
        _shown[u.Id] = new Shown { Unit = u, X = u.X, Z = u.Z, Facing = u.Facing, Phase = (u.Id * 0.618f) % 1f * Mathf.Tau };
    }

    void OnRemoved(Unit u)
    {
        if (u == null || !_shown.Remove(u.Id, out var s)) return;
        WorkerRemoved(u, s); // 0.14: a killed worker falls (UnitViewDeaths.cs)
        Release(s);
        _selected.Remove(u.Id);
        EnemyRemoved(u); // 0.14 (UnitViewCombat.cs)
    }

    static StandardMaterial3D RingMaterial() => _ringMat ??= new StandardMaterial3D
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        AlbedoColor = new Color(0.45f, 1f, 0.5f, 0.9f),
        NoDepthTest = true,
    };

    // ---------------------------------------------------------------- full models (pooled)

    Full Acquire()
    {
        if (_pool.Count > 0)
        {
            var f = _pool.Pop();
            f.Root.Visible = true;
            return f;
        }
        var root = new Node3D { Name = "Unit" };
        var model = new WorkerModel { Name = "Model" };
        root.AddChild(model);
        var ring = new MeshInstance3D
        {
            Name = "Ring",
            Mesh = new TorusMesh { InnerRadius = 0.36f, OuterRadius = 0.46f, Rings = 24, RingSegments = 4, Material = RingMaterial() },
            Scale = new Vector3(1f, 0.25f, 1f),
            Position = new Vector3(0f, 0.06f, 0f),
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        root.AddChild(ring);
        var idle = new Label3D
        {
            Name = "Idle",
            Text = "Zz",
            FontSize = 48,
            PixelSize = 0.0042f,
            OutlineSize = 12,
            Modulate = new Color(1f, 0.88f, 0.4f),
            OutlineModulate = new Color(0.1f, 0.08f, 0.05f),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = true,
            Position = new Vector3(0.18f, WorkerModel.Height + 0.25f, 0f),
            Visible = false,
        };
        root.AddChild(idle);
        AddChild(root);
        return new Full { Root = root, Model = model, Ring = ring, Idle = idle };
    }

    void Release(Shown s)
    {
        if (s.Full == null) return;
        s.Full.Root.Visible = false;
        s.Full.Ring.Visible = false;
        s.Full.Idle.Visible = false;
        _pool.Push(s.Full);
        s.Full = null;
    }

    // ---------------------------------------------------------------- crowd (instances)

    void BuildCrowd() => CrowdFor(SoldierLook.Style.Worker, null);

    /// <summary>The crowd of a look (built on first use: 0.33 soldiers look like soldiers far away too).</summary>
    Crowd CrowdFor(SoldierLook.Style style, string tool, bool farFigures = false)
    {
        var crowds = farFigures ? _farCrowds : _crowds;
        if (crowds.TryGetValue(style, out var c)) return c;
        var (body, cap) = SoldierLook.Crowd(style, tool);
        // 0.47 (FarMeshes47.cs): the far figures use a simplified mesh; the animated crowd casts its shadow with it too.
        var simple = SoldierLook.Simple(style, tool);
        if (farFigures) (body, cap) = simple;
        var mat = WorkerModel.VertexColorMaterial();
        string name = (style == SoldierLook.Style.Worker ? "Crowd" : "Crowd" + style) + (farFigures ? "Far" : "");
        c = new Crowd
        {
            Body = new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = body },
                MaterialOverride = mat,
            },
            Cap = new MultiMeshInstance3D
            {
                Name = style == SoldierLook.Style.Worker ? "CrowdCaps" : name + "Team",
                Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = cap },
                MaterialOverride = mat,
            },
        };
        if (GraphicsQuality.Legacy && !farFigures) { } // --bench-legacy: the crowd casts its own shadow as in 0.46
        else
        {
            c.Body.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            c.Cap.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }
        if (!farFigures && !GraphicsQuality.Legacy)
        {
            // 0.47: the shadow of the crowd from the simplified mesh (an eighth of the triangles in every shadow pass).
            c.ShadowBody = new MultiMeshInstance3D
            {
                Name = name + "Shadow",
                Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = simple.Item1 },
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.ShadowsOnly,
            };
            c.ShadowCap = new MultiMeshInstance3D
            {
                Name = name + "ShadowTeam",
                Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = simple.Item2 },
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.ShadowsOnly,
            };
            AddChild(c.ShadowBody);
            AddChild(c.ShadowCap);
        }
        AddChild(c.Body);
        AddChild(c.Cap);
        crowds[style] = c;
        return c;
    }

    Crowd CrowdOf(Unit u, bool farFigures = false) => MilitaryRules.IsSoldier(u) ? CrowdFor(SoldierLook.StyleOf(u.Kind), MilitaryRules.Get(u.Kind)?.Tool, farFigures) : CrowdFor(SoldierLook.Style.Worker, null, farFigures);

    static void EnsureCapacity(Crowd c, int n)
    {
        if (n <= c.Capacity) return;
        int cap = Math.Max(c.Body.Name == "Crowd" || c.Body.Name == "CrowdFar" ? 256 : 32, c.Capacity);
        while (cap < n) cap *= 2;
        c.Capacity = cap;
        Array.Resize(ref c.BodyBuf, cap * 12);
        Array.Resize(ref c.CapBuf, cap * 16);
        c.Body.Multimesh.InstanceCount = cap;
        c.Cap.Multimesh.InstanceCount = cap;
        if (c.ShadowBody == null) return;
        c.ShadowBody.Multimesh.InstanceCount = cap;
        c.ShadowCap.Multimesh.InstanceCount = cap;
    }

    static void PutTransform(float[] buf, int at, in Transform3D t)
    {
        var b = t.Basis;
        buf[at] = b.X.X; buf[at + 1] = b.Y.X; buf[at + 2] = b.Z.X; buf[at + 3] = t.Origin.X;
        buf[at + 4] = b.X.Y; buf[at + 5] = b.Y.Y; buf[at + 6] = b.Z.Y; buf[at + 7] = t.Origin.Y;
        buf[at + 8] = b.X.Z; buf[at + 9] = b.Y.Z; buf[at + 10] = b.Z.Z; buf[at + 11] = t.Origin.Z;
    }

    // ---------------------------------------------------------------- frame

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("unitview"); // 0.15 profiler
        if (_view == null || _store == null) return;
        ulong t0 = Time.GetTicksUsec();
        float dt = (float)(delta * SimRate); // 0.49: walks, swings and deaths run with the world: faster at 2×/3×, still in a pause
        _time += delta;
        _simTime += dt;
        var cam = _view.Rig?.Camera;
        // Distances from the camera's ground point (world coordinates).
        double cx = 0, cz = 0;
        if (cam != null)
        {
            var cp = cam.GlobalPosition;
            cx = cp.X + _view.OriginX;
            cz = cp.Z + _view.OriginZ;
        }
        // 0.47: detail levels of the graphics preset (GraphicsQuality47.cs): full models, the animated crowd (with shadows)
        // and simple far figures up to 400 m. Enemies and units with their own model are drawn within UnitLod.DrawRadius as before.
        var lod = GraphicsQuality.Current;
        float draw2 = Mathf.Max(lod.FarRadius, UnitLod.DrawRadius) * Mathf.Max(lod.FarRadius, UnitLod.DrawRadius);
        float enemy2 = UnitLod.DrawRadius * UnitLod.DrawRadius;
        float full2 = lod.FullRadius * lod.FullRadius, crowd2 = lod.CrowdRadius * lod.CrowdRadius, far2 = lod.FarRadius * lod.FarRadius;
        _order.Clear();
        _rest.Clear();
        var collect = Profiler.Scope("unitview.collect");
        var ways = _view.Ways; // 0.37
        KeepApart(delta); // 0.49 (UnitViewApart49.cs)
        foreach (var s in _shown.Values)
        {
            var u = s.Unit;
            double ddx = u.X - cx, ddz = u.Z - cz;
            float d2 = (float)(ddx * ddx + ddz * ddz);
            bool own = CombatRules.IsHostile(u) || TroopModels.OwnModel(u.Kind); // 0.33: also the Reiter and the Rammbock (TroopModels.cs)
            if ((cam != null && d2 > (own ? enemy2 : draw2) && !_selected.Contains(u.Id)) || u.Activity == UnitActivity.Inside) // 0.13: inside a mine
            {
                // Not drawn: follow the reports directly (snaps in when it comes into view).
                s.Visible = false;
                s.Fresh = true;
                if (s.Full != null) Release(s);
                HideEnemy(u.Id); // 0.14
                continue;
            }
            Smooth(s, delta, dt);
            s.Up = ways.AnyGate && ways.StaysUp(s.X, s.Z, s.Up);
            float? way = ways.Any ? ways.Elevated(s.X, s.Z, s.Up) : null;
            s.Flat = way != null;
            float ground = way ?? Surface(s); // 0.37: on a wall walk or stairs (WayIndex)
            if (ground < 1.2f && _view.Fishers?.DeckAt(s.X, s.Z) is { } deck && deck > ground) ground = deck; // 0.40: on a fisher's jetty
            s.Pos = new Vector3((float)(s.X - _view.OriginX), Mathf.Max(ground, -0.5f), (float)(s.Z - _view.OriginZ));
            s.Visible = true;
            if (own)
            {
                DrawEnemy(s, dt); // 0.14: wolves and bandits have their own models (UnitViewCombat.cs)
                continue;
            }
            // Units that already have a model keep it a little longer (no flicker at the border).
            s.Dist2 = _selected.Contains(u.Id) ? -1f : s.Full != null ? d2 * 0.8f : d2;
            // 0.47: only the candidates for a full model are sorted; the others go to the crowd or the far figures.
            if (s.Dist2 <= full2) _order.Add(s);
            else _rest.Add(s);
        }
        collect.Dispose();
        var draw = Profiler.Scope("unitview.draw");
        _order.Sort(ByDistance);
        int full = 0, inst = 0, far = 0;
        foreach (var c in _crowds.Values) c.Count = 0;
        foreach (var c in _farCrowds.Values) c.Count = 0;
        BeginCarts(); // 0.45 (UnitViewCarts45.cs)
        BeginSight(cam); // 0.49 (UnitViewSight49.cs)
        foreach (var s in _rest)
        {
            if (s.Full != null) Release(s);
            if (s.Dist2 <= crowd2 || cam == null) // within the crowd radius: animated, with shadows
            {
                inst++;
                if (InSight(s.Pos, SightMargin))
                {
                    if (Sees(s.Pos, SightMarginFar)) AddToCrowd(s, dt);
                    else _shadowOnly.Add(s);
                }
            }
            else if (s.Dist2 <= far2)
            {
                far++;
                s.CartYaw = float.NaN;
                if (!InSight(s.Pos, SightMarginFar)) continue;
                var crowd = CrowdOf(s.Unit, true);
                EnsureCapacity(crowd, crowd.Count + 1);
                DrawFar(s, crowd, crowd.Count++);
            }
            else s.Visible = false; // beyond the preset's far radius (the draw radius above covers enemies)
            if (s.Unit.Cart && s.Dist2 <= crowd2) DrawCart(s, dt);
            else s.CartYaw = float.NaN;
        }
        var fullScope = Profiler.Scope("unitview.full");
        foreach (var s in _order)
        {
            bool wantFull = full < lod.MaxFull && s.Dist2 <= full2;
            if (wantFull)
            {
                full++;
                if (s.Full == null)
                {
                    s.Full = Acquire();
                    ResumeStrike(s); // 0.37: a blow that started before the figure had its full model (UnitViewCombat.cs)
                }
                DrawFull(s, dt);
            }
            else
            {
                if (s.Full != null) Release(s);
                AddToCrowd(s, dt);
                inst++;
            }
            if (s.Unit.Cart) DrawCart(s, dt);
            else s.CartYaw = float.NaN;
        }
        fullScope.Dispose();
        // Figures just outside the picture come last in each crowd: only their shadow is drawn.
        foreach (var c in _crowds.Values) c.InPicture = c.Count;
        foreach (var s in _shadowOnly) AddToCrowd(s, dt);
        _shadowOnly.Clear();
        foreach (var c in _farCrowds.Values) c.InPicture = c.Count;
        _full = full;
        _instanced = inst;
        _far = far;
        foreach (var c in _crowds.Values) Upload(c);
        foreach (var c in _farCrowds.Values) Upload(c);
        EndCarts();
        draw.Dispose();
        using (Profiler.Scope("unitview.control")) ProcessControl(delta);
        using (Profiler.Scope("unitview.combat")) ProcessCombat(delta); // 0.14: dying enemies, hover ring, health bars, hit feedback (UnitViewCombat.cs)
        LastProcessMs = (Time.GetTicksUsec() - t0) / 1000.0;
    }

    static readonly Comparison<Shown> ByDistance = (a, b) => a.Dist2.CompareTo(b.Dist2);

    /// <summary>Hands the instances of a crowd to the renderer (only the used part of the buffer; 0.47).</summary>
    static void Upload(Crowd c)
    {
        if (c.Count == 0 && c.Shown == 0) return;
        int shown = c.ShadowBody != null ? Math.Min(c.InPicture, c.Count) : c.Count;
        c.Body.Multimesh.VisibleInstanceCount = shown;
        c.Cap.Multimesh.VisibleInstanceCount = shown;
        if (c.ShadowBody != null)
        {
            c.ShadowBody.Multimesh.VisibleInstanceCount = c.Count;
            c.ShadowCap.Multimesh.VisibleInstanceCount = c.Count;
        }
        c.Shown = c.Count;
        if (c.Count == 0) return;
        RenderingServer.MultimeshSetBuffer(c.Body.Multimesh.GetRid(), c.BodyBuf);
        RenderingServer.MultimeshSetBuffer(c.Cap.Multimesh.GetRid(), c.CapBuf);
        if (c.ShadowBody == null) return;
        RenderingServer.MultimeshSetBuffer(c.ShadowBody.Multimesh.GetRid(), c.BodyBuf);
        RenderingServer.MultimeshSetBuffer(c.ShadowCap.Multimesh.GetRid(), c.CapBuf);
    }

    readonly List<Shown> _shadowOnly = new();
    SurfaceMemo _ground;
    WorldGenerator _groundOf;

    void AddToCrowd(Shown s, float dt)
    {
        var crowd = CrowdOf(s.Unit);
        EnsureCapacity(crowd, crowd.Count + 1);
        DrawInstance(s, crowd, crowd.Count++, dt);
    }

    /// <summary>Same as TileBuilder.SurfaceHeight, with the corner heights kept per unit while it stays in its cell.</summary>
    float Surface(Shown s)
    {
        double x0 = Math.Floor(s.X), z0 = Math.Floor(s.Z);
        if (x0 != s.CellX || z0 != s.CellZ)
        {
            // 1 500 walking gnomes enter some 80 new cells a frame, mostly the ones others have just left: the corners are remembered.
            if (_ground == null || !ReferenceEquals(_groundOf, _view.Generator)) _ground = new SurfaceMemo(_groundOf = _view.Generator);
            var gen = _ground;
            s.CellX = x0;
            s.CellZ = z0;
            s.Ha = gen.Corner(x0, z0);
            s.Hb = gen.Corner(x0 + 1, z0);
            s.Hc = gen.Corner(x0, z0 + 1);
            s.Hd = gen.Corner(x0 + 1, z0 + 1);
        }
        float fx = (float)(s.X - x0), fz = (float)(s.Z - z0);
        float h = fx + fz <= 1f ? s.Ha + (s.Hb - s.Ha) * fx + (s.Hc - s.Ha) * fz : s.Hd + (s.Hc - s.Hd) * (1f - fx) + (s.Hb - s.Hd) * (1f - fz);
        return PierDecks.Shown?.Raise(s.X, s.Z, h) ?? h; // 0.40: on a pier
    }

    void Smooth(Shown s, double delta, float dt)
    {
        var u = s.Unit;
        // A new report (position changed): extrapolation starts again from there.
        if (u.X != s.LastX || u.Z != s.LastZ)
        {
            // 0.36: learn how often this unit is reported (5 a second near, once a second farther away on a client),
            // so the figure walks on until the next report instead of stopping after 0.3 s and jumping (playtest).
            if (!s.Fresh && !double.IsNaN(s.LastX) && s.Age > 0)
                s.Interval = Math.Clamp(s.Interval + (s.Age + delta * SimRate - s.Interval) * 0.35, 0.05, MaxReportInterval);
            s.LastX = u.X;
            s.LastZ = u.Z;
            s.Age = 0;
        }
        else s.Age += delta * SimRate; // 0.44: in game time (2× runs the reports twice as fast; paused: they stand)
        double ahead = Math.Min(s.Age, Math.Max(MaxExtrapolation, s.Interval * 1.1));
        double tx = u.X + u.VX * ahead, tz = u.Z + u.VZ * ahead;
        double ox = s.X, oz = s.Z;
        bool wasFresh = s.Fresh;
        if (double.IsNaN(s.BX)) (s.BX, s.BZ) = (s.X, s.Z);
        double dx = tx - s.BX, dz = tz - s.BZ, d2 = dx * dx + dz * dz;
        if (s.Fresh || d2 > SnapDistance * SnapDistance)
        {
            s.BX = tx;
            s.BZ = tz;
            s.OffX = s.OffZ = 0;
            s.Facing = u.Facing;
            s.Fresh = false;
        }
        else if (d2 > BlendDistance * BlendDistance)
        {
            // 0.37: a jump of the reported position (far → near switch, late report): the figure stays where it is and
            // blends over to the new place instead of sliding there within a few frames.
            s.OffX += s.BX - tx;
            s.OffZ += s.BZ - tz;
            s.BX = tx;
            s.BZ = tz;
            Blends++;
        }
        else
        {
            double k = 1.0 - Math.Exp(-delta * 12.0);
            s.BX += dx * k;
            s.BZ += dz * k;
        }
        double off = Math.Sqrt(s.OffX * s.OffX + s.OffZ * s.OffZ);
        if (off > 1e-4)
        {
            double bd = Math.Min(delta, BlendMaxFrame);
            double keep = Math.Max(off * Math.Exp(-bd * BlendRate), off - BlendSpeed * bd);
            keep = keep < 0.01 ? 0 : keep;
            s.OffX *= keep / off;
            s.OffZ *= keep / off;
        }
        else s.OffX = s.OffZ = 0;
        s.X = s.BX + s.OffX + s.ApartX;
        s.Z = s.BZ + s.OffZ + s.ApartZ;
        if (!wasFresh && delta > 0) TrackShownStep(s, ox, oz, delta); // 0.37 tour check
        float moved = delta > 0 ? (float)(Math.Sqrt((s.X - ox) * (s.X - ox) + (s.Z - oz) * (s.Z - oz)) / delta) : 0f;
        s.Speed = Mathf.Lerp(s.Speed, moved, 1f - Mathf.Exp(-dt * 10f));
        s.Facing = Mathf.LerpAngle(s.Facing, u.Facing, 1f - Mathf.Exp(-dt * 12f));
    }

    void DrawFull(Shown s, float dt)
    {
        var u = s.Unit;
        var f = s.Full;
        if (f.Team != TeamLook.PaletteIndex(u.Team)) // 0.42: Team = the palette index shown (a clan may change its colour)
        {
            f.Team = TeamLook.PaletteIndex(u.Team);
            var (r, g, b) = TeamLook.Rgb(u.Team); // 0.42: the clan's chosen colour
            f.Model.SetTeamColor(new Color(r, g, b));
        }
        f.Root.Position = s.Pos;
        f.Model.Rotation = new Vector3(0f, s.Facing, 0f);
        // Behind the camera nobody sees the limbs move: every fourth frame is enough there, with the time that has passed.
        s.PoseTime += dt;
        if (!Sees(s.Pos, SightMargin) && ((ulong)u.Id + Engine.GetProcessFrames()) % 4 != 0) return;
        dt = s.PoseTime;
        s.PoseTime = 0f;
        f.Model.SetTool(u.Cart ? null : u.Tool);
        f.Model.SetLoad(u.CarryCount > 0 && !u.Cart ? u.Carry : null); // 0.45: on the handcart
        f.Model.Pulls = u.Cart;
        SoldierLook.Apply(f.Model, u); // 0.33: helmet, armour, shield, rank marks (cached; workers: cap again)
        bool working = u.Activity == UnitActivity.Work;
        bool fighter = MilitaryRules.IsSoldier(u) || u.Order == UnitOrder.Attack; // 0.33: swings once per UnitStrikeEvent
        bool handles = u.Activity == UnitActivity.Handle; // 0.48: at the store
        f.Model.Animate(dt, working || handles ? 0f : s.Speed, working, u.Order == UnitOrder.Work ? FieldCareRules.WorkCycle(u.Want) : 1f, strikeDriven: fighter); // 0.13 field care
        f.Model.ApplyHandling(dt, handles, handIn: u.CarryCount > 0, u.CarryCount > 0 ? u.Carry : u.Want);
        f.Model.ApplyRest(dt, SitsDown(u, s.Speed)); // 0.12: the store is full
        WorkSound(s.Pos, u, f.Model, working); // 0.13: hammer / chop / mine sounds (UnitViewSounds.cs)

        bool selected = _selected.Contains(u.Id);
        f.Ring.Visible = selected;
        if (selected) f.Ring.Rotation = new Vector3(0f, (float)_time * 0.8f, 0f);
        f.Idle.Visible = UnitRules.CountsAsIdle(u) && u.Home == 0 && u.Team == LocalTeam && !selected; // 0.33: selected ones have their activity label instead; "Zz": idle or resting (0.12); 0.30: not soldiers on guard; 0.42: none on the way home
        if (f.Idle.Visible) f.Idle.Position = new Vector3(0.18f, WorkerModel.Height + 0.25f + 0.05f * Mathf.Sin((float)_time * 2.5f + u.Id), 0f);
    }

    /// <summary>
    /// 0.42 (playtest: "the gnome fell asleep and sits while he walks home"): the sitting pose only where he waits – not on
    /// the way home to sleep (Unit.Home set, not inside yet) and never while he moves.
    /// </summary>
    public static bool SitsDown(Unit u, float shownSpeed) =>
        (u.Resting || u.Activity == UnitActivity.Rest) && u.Home == 0 && shownSpeed < 0.3f;

    /// <summary>One crowd instance: waddle while walking, a bob and lean while working.</summary>
    void DrawInstance(Shown s, Crowd c, int i, float dt)
    {
        var u = s.Unit;
        bool handles = u.Activity == UnitActivity.Handle, working = u.Activity == UnitActivity.Work || handles; // 0.48: bends at the store
        float k = 1f - Mathf.Exp(-dt * 8f);
        s.Move = Mathf.Lerp(s.Move, working ? 0f : Mathf.Clamp(s.Speed / 1.2f, 0f, 1f), k);
        s.Work = Mathf.Lerp(s.Work, working ? 1f : 0f, k);
        s.Phase = Mathf.PosMod(s.Phase + (s.Speed / 0.9f * Mathf.Tau + (handles ? Mathf.Tau / WorkerModel.HandleCycle : working ? Mathf.Tau : 0f)) * dt, Mathf.Tau);
        float sin = Mathf.Sin(s.Phase), cos = Mathf.Cos(s.Phase);
        float bob = Mathf.Abs(cos) * 0.045f * s.Move;
        float roll = sin * 0.1f * s.Move;
        float pitch = -0.08f * s.Move - s.Work * (0.12f + 0.12f * sin);
        var basis = new Basis(Vector3.Up, s.Facing) * new Basis(Vector3.Back, roll) * new Basis(Vector3.Right, pitch);
        var t = new Transform3D(basis, s.Pos + new Vector3(0f, bob, 0f));
        PutTransform(c.BodyBuf, i * 12, t);
        PutTransform(c.CapBuf, i * 16, t);
        var (r, g, b) = TeamLook.Rgb(u.Team); // 0.42: the clan's chosen colour
        c.CapBuf[i * 16 + 12] = r;
        c.CapBuf[i * 16 + 13] = g;
        c.CapBuf[i * 16 + 14] = b;
        c.CapBuf[i * 16 + 15] = 1f;
    }

    /// <summary>0.47: a far figure: standing upright, turned to its facing (no waddle; a few pixels tall at that distance).</summary>
    static void DrawFar(Shown s, Crowd c, int i)
    {
        var t = new Transform3D(new Basis(Vector3.Up, s.Facing), s.Pos);
        PutTransform(c.BodyBuf, i * 12, t);
        PutTransform(c.CapBuf, i * 16, t);
        var (r, g, b) = TeamLook.Rgb(s.Unit.Team);
        c.CapBuf[i * 16 + 12] = r;
        c.CapBuf[i * 16 + 13] = g;
        c.CapBuf[i * 16 + 14] = b;
        c.CapBuf[i * 16 + 15] = 1f;
    }

    /// <summary>Where unit <paramref name="id"/> is drawn (world coordinates), or null.</summary>
    public (double X, double Z)? ShownPosition(long id) => _shown.TryGetValue(id, out var s) ? (s.X, s.Z) : null;
    /// <summary>The direction a unit's figure looks in now (like Unit.Facing; tests).</summary>
    public float ShownFacing(long id) => _shown.TryGetValue(id, out var s) ? s.Facing : float.NaN;

    /// <summary>0.40: height (scene y) a unit is drawn at, or NaN (tests: on the walls, over and under a gate).</summary>
    public float ShownHeight(long id) => _shown.TryGetValue(id, out var s) && s.Visible ? s.Pos.Y : float.NaN;

    /// <summary>The drawn full model of a unit (tests), or null (drawn as an instance or not at all).</summary>
    public WorkerModel ModelOf(long id) => _shown.TryGetValue(id, out var s) ? s.Full?.Model : null;

    /// <summary>Render position of a unit's body centre (for picking and the camera in tests).</summary>
    public Vector3? RenderCenter(long id) =>
        _shown.TryGetValue(id, out var s) && s.Visible ? s.Pos + new Vector3(0f, 0.6f, 0f) : null;
}
