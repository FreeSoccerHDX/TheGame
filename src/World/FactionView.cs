using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.17 NPC settlements in the world (roadmap stage 42): every settlement within <see cref="ShowRange"/> of the hero is
/// built from the village models and ring pieces (TownModels): what FactionState.Built says stands, the next building
/// as a scaffold that rises; a banner in the faction's colour and a name sign with level and relation; NPC villagers
/// (gnomes in the faction's colour) walk between the houses and guards stand about. All of it is local decoration from the deterministic layout and the
/// mirrored faction state (FactionStore); nothing of it is simulated by the authority (concept 12.2: units only near
/// players, values in the distance).
/// </summary>
public partial class FactionView : Node3D
{
    /// <summary>Settlements closer than this to the hero are shown; farther than <see cref="HideRange"/> removed.</summary>
    public const double ShowRange = 320, HideRange = 380;

    WorldView _view;
    WorldSession _session;
    FactionWorld _sites;

    sealed class Figure
    {
        public WorkerModel Model;
        public double X, Z, GoalX, GoalZ;
        public float Facing, Wait;
        public bool Guard;
        public Random Rng;
        public List<Footprint> Blocks; // 0.18: the settlement's standing buildings
    }

    sealed class Shown
    {
        public Node3D Root;
        public Label3D Label;
        public int Built = -1, Level = -1, GuardsOut;
        public Node3D Site, SiteModel;
        public int SiteIndex = -1;
        public int Villagers, Guards;
        public readonly List<Figure> Figures = new();
        /// <summary>0.18: footprints of the standing buildings (figures keep off them).</summary>
        public readonly List<Footprint> Blocks = new();
        /// <summary>0.34: building holders by layout index, their look stage and health bars (sieges).</summary>
        public readonly Dictionary<int, (Node3D Holder, Node3D Model, Vector3 Base)> Parts = new();
        public readonly Dictionary<int, int> Stages = new();
        public readonly Dictionary<int, SiegeBar> Bars = new();
    }

    /// <summary>Figures stay within this of the hall (inside the town's ring); guards stand on the lane at GuardRing.</summary>
    const double WalkRing = 23, GuardRing = 10.4;

    /// <summary>Clearance of the NPC figures from the house walls (m).</summary>
    const double FigureClear = 0.7;

    /// <summary>Tests: NPC figures standing inside a building of their settlement right now (should be 0).</summary>
    public int FiguresInBuildings => _shown.Values.Sum(s => s.Figures.Count(f => Blocked(s.Blocks, f.X, f.Z, 0.25)));

    static bool Blocked(List<Footprint> blocks, double x, double z, double clear)
    {
        foreach (var b in blocks)
            if (b.DistanceTo(x, z) < clear) return true;
        return false;
    }

    /// <summary>True if the straight walk from (ax, az) to (bx, bz) keeps clear of every building.</summary>
    static bool ClearLine(List<Footprint> blocks, double ax, double az, double bx, double bz)
    {
        double len = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
        int n = Math.Max(1, (int)Math.Ceiling(len / 0.4));
        for (int i = 1; i <= n; i++)
        {
            double t = (double)i / n;
            if (Blocked(blocks, ax + (bx - ax) * t, az + (bz - az) * t, FigureClear)) return false;
        }
        return true;
    }

    readonly Dictionary<int, Shown> _shown = new();

    /// <summary>Settlements built right now (tests).</summary>
    public int ShownCount => _shown.Count;
    /// <summary>NPC figures walking or standing right now (tests).</summary>
    public int FiguresShown => _shown.Values.Sum(s => s.Figures.Count);
    /// <summary>Building models of a shown settlement (tests; -1 = not shown).</summary>
    public int BuildingsShown(int id) => _shown.TryGetValue(id, out var s) ? s.Root.GetChildren().Count(c => c.Name.ToString().StartsWith("B_")) : -1;
    /// <summary>Name sign text of a shown settlement (tests).</summary>
    public string LabelOf(int id) => _shown.TryGetValue(id, out var s) ? s.Label.Text : "";

    public static FactionView For(WorldView view, WorldSession session) =>
        new() { Name = "Factions", _view = view, _session = session, _sites = view.Generator?.Factions };

    public override void _Ready()
    {
        if (_session?.Factions != null) _session.Factions.Changed += OnState;
        if (_session?.Factions != null) _session.Factions.DamageChanged += OnDamage; // 0.34 sieges
    }

    public override void _ExitTree()
    {
        foreach (var p in _prototypes.Values) p.Free();
        _prototypes.Clear();
        if (_session?.Factions != null) _session.Factions.Changed -= OnState;
        if (_session?.Factions != null) _session.Factions.DamageChanged -= OnDamage;
    }

    /// <summary>0.34: look stage of a shown settlement building (0 whole … 3 broken; -1 = not shown) and its bar text (tests).</summary>
    public int BuildingStage(int site, int index) => _shown.TryGetValue(site, out var s) && s.Stages.TryGetValue(index, out int st) ? st : -1;
    public string BuildingBar(int site, int index) => _shown.TryGetValue(site, out var s) && s.Bars.TryGetValue(index, out var b) && b.Root.Visible ? b.Label.Text : null;

    void OnDamage(int id)
    {
        if (!_shown.TryGetValue(id, out var shown) || _sites?.Get(id) is not { } site || _session?.Factions?.Get(id) is not { } s) return;
        ApplyDamage(shown, site, s);
        UpdateLabel(shown, site, s);
    }

    /// <summary>
    /// 0.34: damage looks of the settlement's buildings (ConquestRules.BuildingStage): damaged ones lean and get rubble at
    /// their walls, a broken one has collapsed into a heap; a health bar floats above every damaged, unbroken building.
    /// </summary>
    void ApplyDamage(Shown shown, SettlementSite site, FactionState s)
    {
        foreach (var (i, part) in shown.Parts)
        {
            int stage = ConquestRules.BuildingStage(s, site, i);
            if (!shown.Stages.TryGetValue(i, out int was) || was != stage)
            {
                shown.Stages[i] = stage;
                var b = site.Buildings[i];
                float tilt = stage switch { 1 => 0.04f, 2 => 0.09f, 3 => 0.16f, _ => 0f };
                bool ring = TownModels.Own(b.Kind);
                part.Holder.Rotation = new Vector3(0f, Turn(b), ring ? 0f : tilt);
                part.Holder.Position = part.Base + new Vector3(0f, stage >= 2 ? -0.25f * (stage - 1) : 0f, 0f);
                if (part.Model != null) part.Model.Scale = new Vector3(1f, stage >= 3 ? 0.32f : 1f, 1f);
                part.Holder.GetNodeOrNull("Rubble")?.Free();
                if (stage > 0) part.Holder.AddChild(Rubble(b.Footprint, stage, site.Id * 31 + i));
            }
            float left = ConquestRules.Left(s, site, i), max = ConquestRules.BuildingHealth(site.Buildings[i].Kind);
            bool show = stage < 3 && left < max - 0.5f;
            if (stage == 0 && !show && !shown.Bars.ContainsKey(i)) continue;
            if (!shown.Bars.TryGetValue(i, out var bar))
            {
                if (!show) continue;
                shown.Bars[i] = bar = SiegeBar.Create();
                float h = BuildingDatabase.Get(site.Buildings[i].Def)?.Height ?? 3f;
                bar.Root.Position = part.Base + new Vector3(0f, h + 1.2f, 0f);
                shown.Root.AddChild(bar.Root);
            }
            bar.Root.Visible = show;
            if (show) bar.Set(ConquestRules.BuildingName(site.Buildings[i].Kind), left, max);
        }
    }

    static float Turn(SettlementBuilding b) => TownModels.Own(b.Kind) ? 0f : -b.Rotation * Mathf.Pi * 0.5f;

    static Node3D Rubble(Footprint f, int stage, int seed)
    {
        var root = new Node3D { Name = "Rubble" };
        var rng = new Random(seed);
        int n = stage * 4;
        for (int k = 0; k < n; k++)
        {
            float x = (float)((rng.NextDouble() - 0.5) * (f.W + 0.6)), z = (float)((rng.NextDouble() - 0.5) * (f.D + 0.6));
            float size = 0.25f + (float)rng.NextDouble() * (stage >= 3 ? 0.7f : 0.35f);
            var col = rng.NextDouble() < 0.5 ? new Color(0.36f, 0.27f, 0.18f) : new Color(0.5f, 0.48f, 0.45f);
            root.AddChild(Mesh(new BoxMesh { Size = new Vector3(size * 1.4f, size * 0.5f, size) }, Mat(col), new Vector3(x, size * 0.2f, z)));
        }
        if (stage >= 3)
            root.AddChild(Mesh(new BoxMesh { Size = new Vector3(f.W * 0.8f, 0.6f, f.D * 0.8f) }, Mat(new Color(0.3f, 0.24f, 0.18f)), new Vector3(0f, 0.3f, 0f)));
        return root;
    }

    Vector3 Local(double x, double z, float y) => new((float)(x - _view.OriginX), y, (float)(z - _view.OriginZ));

    float Ground(double x, double z) => Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, x, z), 0f);

    /// <summary>German sign text: "Grünau – Bauernbund · Weiler\nneutral (12)".</summary>
    public static string SignText(SettlementSite site, FactionState s, int team)
    {
        var a = FactionDatabase.Archetype(site.Archetype);
        double rel = FactionRules.Relation(s, team);
        string text = $"{site.Name} – {a?.Name} · {FactionRules.LevelName(s?.Level ?? 0)}\n{FactionRules.StanceText(FactionRules.Stance(s, team))} ({rel:0})"; // 0.34: "unterworfen"
        var (left, max) = ConquestRules.SettlementHealth(site, s); // 0.34: while besieged
        if (s != null && max > 0 && left < max - 0.5f && FactionRules.Stance(s, team) == FactionStance.Hostile) text += $" · Widerstand {left / max * 100f:0} %";
        return text;
    }

    public static Color StanceColor(FactionStance st) => st switch
    {
        FactionStance.Hostile => MapColors.ColorHelp ? new Color(1f, 0.62f, 0.15f) : new Color(1f, 0.45f, 0.38f), // 0.49 colour help
        FactionStance.Friendly => MapColors.ColorHelp ? new Color(0.62f, 0.9f, 1f) : new Color(0.6f, 0.95f, 0.55f),
        FactionStance.Subjugated => new Color(0.95f, 0.8f, 0.4f), // 0.34
        _ => new Color(1f, 0.93f, 0.75f),
    };

    public static Color ColorOf(string archetype)
    {
        string hex = FactionDatabase.Archetype(archetype)?.Color;
        return !string.IsNullOrEmpty(hex) && Color.HtmlIsValid(hex) ? Color.FromHtml(hex) : new Color(0.75f, 0.6f, 0.35f);
    }

    void OnState(FactionState s)
    {
        if (s == null || !_shown.TryGetValue(s.Id, out var shown)) return;
        var site = _sites?.Get(s.Id);
        if (site == null) return;
        if (s.Abandoned || s.Built < shown.Built)
        {
            Remove(s.Id);
            return;
        }
        Sync(shown, site, s);
        UpdateLabel(shown, site, s);
    }

    void UpdateLabel(Shown shown, SettlementSite site, FactionState s)
    {
        int team = VillageRules.LocalTeam; // 0.19: relation of the local player faction
        shown.Label.Text = SignText(site, s, team);
        shown.Label.Modulate = StanceColor(FactionRules.Stance(s, team));
    }

    public override void _Process(double delta)
    {
        if (_sites == null || _view == null) return;
        var p = _view.Player;
        double fx = p?.WorldX ?? _view.FocusWorldX, fz = p?.WorldZ ?? _view.FocusWorldZ;
        foreach (var site in _sites.Sites)
        {
            double d = Math.Sqrt((site.X - fx) * (site.X - fx) + (site.Z - fz) * (site.Z - fz));
            var state = _session?.Factions?.Get(site.Id);
            bool want = state != null && !state.Abandoned && d < (_shown.ContainsKey(site.Id) ? HideRange : ShowRange);
            if (want && !_shown.ContainsKey(site.Id)) Build(site, state);
            else if (!want && _shown.ContainsKey(site.Id)) Remove(site.Id);
        }
        float dt = (float)delta;
        foreach (var (id, shown) in _shown)
        {
            var site = _sites.Get(id);
            shown.Root.Position = Local(site.X, site.Z, 0f);
            foreach (var f in shown.Figures) StepFigure(site, f, dt);
        }
    }

    void Remove(int id)
    {
        if (!_shown.Remove(id, out var s)) return;
        s.Root.QueueFree();
    }

    void Build(SettlementSite site, FactionState state)
    {
        var root = new Node3D { Name = $"Settlement{site.Id}" };
        AddChild(root);
        var shown = new Shown { Root = root };
        _shown[site.Id] = shown;
        var hall = site.Hall;
        float hy = hall != null ? Ground(hall.X, hall.Z) : Ground(site.X, site.Z);
        var col = ColorOf(site.Archetype);
        // Banner pole in the faction's colour next to the hall.
        var bx = (float)((hall?.Footprint.X1 ?? site.X) - site.X + 1.2);
        var bz = (float)((hall?.Footprint.Z1 ?? site.Z) - site.Z + 1.2);
        float by = Ground(site.X + bx, site.Z + bz);
        root.AddChild(Mesh(new CylinderMesh { TopRadius = 0.06f, BottomRadius = 0.08f, Height = 5f, RadialSegments = 6, Rings = 1 }, Mat(new Color(0.35f, 0.24f, 0.14f)), new Vector3(bx, by + 2.5f, bz)));
        root.AddChild(Mesh(new BoxMesh { Size = new Vector3(1.4f, 0.9f, 0.04f) }, Mat(col), new Vector3(bx + 0.75f, by + 4.4f, bz)));
        var label = new Label3D
        {
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FontSize = 52, PixelSize = 0.012f, OutlineSize = 12,
            Position = new Vector3(0f, hy + 8.5f, 0f), HorizontalAlignment = HorizontalAlignment.Center,
        };
        root.AddChild(WorldLabel.Limit(label));
        shown.Label = label;
        UpdateLabel(shown, site, state);
        Sync(shown, site, state);
    }

    /// <summary>Most figures walking about (more houses do not mean more models to animate).</summary>
    const int MaxVillagers = 14, MaxGuards = 8;

    /// <summary>Brings a shown settlement to its state: new buildings, the one under way, damage, figures.</summary>
    void Sync(Shown shown, SettlementSite site, FactionState s)
    {
        if (shown.Built != s.Built)
        {
            foreach (int i in shown.Parts.Keys.Where(i => !site.Stands(i, s.Built)).ToList())
            {
                shown.Parts[i].Holder.QueueFree();
                shown.Parts.Remove(i);
                shown.Stages.Remove(i);
                if (shown.Bars.Remove(i, out var bar)) bar.Root.QueueFree();
            }
            foreach (int i in ConquestRules.StandingIndexes(site, s))
            {
                if (shown.Parts.ContainsKey(i)) continue;
                var holder = Place(site, i, out var model);
                if (holder == null) continue;
                holder.Name = $"B_{site.Buildings[i].Kind}{i}";
                shown.Root.AddChild(holder);
                shown.Parts[i] = (holder, model, holder.Position);
            }
            shown.Blocks.Clear(); // the figures keep off the buildings
            shown.Blocks.AddRange(ConquestRules.StandingIndexes(site, s).Where(i => site.Buildings[i].Kind is not ("gate" or "stonegate")).Select(i => site.Buildings[i].Footprint));
            shown.Built = s.Built;
        }
        ApplyDamage(shown, site, s);
        ShowSite(shown, site, s);
        int villagers = Math.Min(MaxVillagers, TownRules.Villagers(site, s)), guards = Math.Min(MaxGuards, TownRules.Guards(site, s));
        if (villagers != shown.Villagers || guards != shown.Guards || shown.Level != s.Level) Populate(shown, site, s, villagers, guards);
        shown.Level = s.Level;
        shown.GuardsOut = s.GuardsOut;
        foreach (var f in shown.Figures) f.Model.Visible = !f.Guard || s.GuardsOut == 0;
    }

    readonly Dictionary<(string Kind, string Def, int W, int D), Node3D> _prototypes = new();

    /// <summary>The model of a plot: a copy of one baked model per type and size (baking reads every part back from the graphics card).</summary>
    Node3D Copy(SettlementBuilding b)
    {
        var f = b.Footprint;
        var key = (b.Kind, b.Def, f.W, f.D);
        if (!_prototypes.TryGetValue(key, out var proto))
        {
            proto = TownModels.Own(b.Kind) ? TownModels.Ring(b.Kind, f) : BuildingModels.Create(BuildingDatabase.Get(b.Def), b.Def == VillageRules.House ? 1 : b.Def == VillageRules.TownCenter ? 2 : 0); // 0.45: other villages live in level 2 houses
            if (proto == null) return null;
            StaticBatch.Bake(proto);
            _prototypes[key] = proto;
        }
        return (Node3D)proto.Duplicate();
    }

    Node3D Place(SettlementSite site, int index, out Node3D model)
    {
        var b = site.Buildings[index];
        var f = b.Footprint;
        model = Copy(b);
        if (model == null) return null;
        float y = new[] { Ground(f.CenterX, f.CenterZ), Ground(f.X0, f.Z0), Ground(f.X1, f.Z0), Ground(f.X0, f.Z1), Ground(f.X1, f.Z1) }.Min();
        var holder = new Node3D { Position = new Vector3((float)(b.X - site.X), y, (float)(b.Z - site.Z)), Rotation = new Vector3(0f, Turn(b), 0f) };
        var rise = new Node3D(); // its scale is the height shown; the model keeps the scale that fits its footprint
        rise.AddChild(model);
        model = rise;
        holder.AddChild(rise);
        return holder;
    }

    /// <summary>The building under way: a scaffold in which the model rises with the progress (a repair: only the scaffold).</summary>
    void ShowSite(Shown shown, SettlementSite site, FactionState s)
    {
        int next = TownRules.Next(site, s);
        if (next != shown.SiteIndex)
        {
            shown.Site?.QueueFree();
            (shown.Site, shown.SiteModel, shown.SiteIndex) = (null, null, next);
            if (next < 0) return;
            var f = site.Buildings[next].Footprint;
            Node3D model = null;
            shown.Site = next >= s.Built ? Place(site, next, out model) : null;
            shown.SiteModel = model;
            shown.Site ??= new Node3D { Position = new Vector3((float)(f.CenterX - site.X), Ground(f.CenterX, f.CenterZ), (float)(f.CenterZ - site.Z)) };
            shown.Site.Name = "Site";
            var scaffold = TownModels.Scaffold(f);
            scaffold.Rotation = new Vector3(0f, -shown.Site.Rotation.Y, 0f);
            shown.Site.AddChild(scaffold);
            shown.Root.AddChild(shown.Site);
        }
        if (shown.SiteModel == null) return;
        float done = (float)TownRules.Progress(site, s);
        shown.SiteModel.Visible = done > 0.1f;
        shown.SiteModel.Scale = new Vector3(1f, Math.Clamp(done, 0.1f, 0.95f), 1f);
    }

    /// <summary>The figures: villagers between the houses, guards in a circle around the hall looking outwards.</summary>
    void Populate(Shown shown, SettlementSite site, FactionState s, int villagers, int guards)
    {
        foreach (var f in shown.Figures) f.Model.QueueFree();
        shown.Figures.Clear();
        (shown.Villagers, shown.Guards) = (villagers, guards);
        var col = ColorOf(site.Archetype);
        var rng = new Random(site.Id * 977 + s.Level * 31 + 5);
        for (int i = 0; i < villagers + guards; i++)
        {
            bool guard = i >= villagers;
            var model = new WorkerModel { Name = guard ? $"Guard{i}" : $"Villager{i}" };
            shown.Root.AddChild(model);
            model.SetTeamColor(col);
            if (guard)
            {
                model.SetTool("axe");
                model.Scale = Vector3.One * 1.12f;
            }
            else if (i % 3 == 1) model.SetLoad("item.wheat");
            double x, z;
            float facing;
            if (guard)
            {
                double a = (i - villagers) * Math.Tau / Math.Max(1, guards) + site.Id;
                for (int k = 0; k < 40 && Blocked(shown.Blocks, site.X + Math.Cos(a) * GuardRing, site.Z + Math.Sin(a) * GuardRing, FigureClear); k++)
                    a += 0.15; // never inside a house
                x = site.X + Math.Cos(a) * GuardRing;
                z = site.Z + Math.Sin(a) * GuardRing;
                facing = (float)Math.Atan2(-Math.Cos(a), -Math.Sin(a));
            }
            else
            {
                (x, z) = Wander(site, rng, shown.Blocks, null);
                facing = (float)(rng.NextDouble() * Math.Tau);
            }
            var fig = new Figure { Model = model, X = x, Z = z, GoalX = x, GoalZ = z, Facing = facing, Guard = guard, Rng = rng, Wait = (float)rng.NextDouble() * 3f, Blocks = shown.Blocks };
            shown.Figures.Add(fig);
            PlaceFigure(site, fig);
        }
    }

    /// <summary>
    /// A new spot for a villager: free of the buildings and (from <paramref name="from"/>) reachable in a straight line
    /// that keeps clear of them (0.18: no walking through houses). Stays put when no such spot is found.
    /// </summary>
    static (double X, double Z) Wander(SettlementSite site, Random rng, List<Footprint> blocks, (double X, double Z)? from)
    {
        for (int tries = 0; tries < 16; tries++)
        {
            double a = rng.NextDouble() * Math.Tau, r = 5 + rng.NextDouble() * (WalkRing - 5);
            double x = site.X + Math.Cos(a) * r, z = site.Z + Math.Sin(a) * r;
            if (Blocked(blocks, x, z, FigureClear)) continue;
            if (from is { } f && !ClearLine(blocks, f.X, f.Z, x, z)) continue;
            return (x, z);
        }
        if (from is { } stay) return stay;
        double b = rng.NextDouble() * Math.Tau; // the lane between two rows of houses
        return (site.X + Math.Cos(b) * GuardRing, site.Z + Math.Sin(b) * GuardRing);
    }

    void StepFigure(SettlementSite site, Figure f, float dt)
    {
        float speed = 0f;
        if (!f.Guard)
        {
            if (f.Wait > 0) f.Wait -= dt;
            else
            {
                double dx = f.GoalX - f.X, dz = f.GoalZ - f.Z, d = Math.Sqrt(dx * dx + dz * dz);
                if (d < 0.3)
                {
                    (f.GoalX, f.GoalZ) = Wander(site, f.Rng, f.Blocks, (f.X, f.Z));
                    f.Wait = 1.5f + (float)f.Rng.NextDouble() * 4f;
                }
                else
                {
                    speed = 1.1f;
                    double step = Math.Min(d, speed * dt);
                    f.X += dx / d * step;
                    f.Z += dz / d * step;
                    f.Facing = Mathf.LerpAngle(f.Facing, (float)Math.Atan2(-dx, -dz), 1f - Mathf.Exp(-dt * 8f));
                }
            }
        }
        f.Model.Animate(dt, speed, false);
        PlaceFigure(site, f);
    }

    void PlaceFigure(SettlementSite site, Figure f)
    {
        f.Model.Position = new Vector3((float)(f.X - site.X), Ground(f.X, f.Z), (float)(f.Z - site.Z));
        f.Model.Rotation = new Vector3(0f, f.Facing, 0f);
    }

    static readonly Dictionary<Color, StandardMaterial3D> Mats = new();

    static StandardMaterial3D Mat(Color c)
    {
        if (!Mats.TryGetValue(c, out var m)) Mats[c] = m = new StandardMaterial3D { AlbedoColor = c, Roughness = 0.9f };
        return m;
    }

    static MeshInstance3D Mesh(Mesh mesh, Material mat, Vector3 pos) => new() { Mesh = mesh, MaterialOverride = mat, Position = pos };
}
