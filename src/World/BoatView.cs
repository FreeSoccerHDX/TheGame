using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// 0.40 the boats of the world (agent W): one node per boat of the session's <see cref="BoatStore"/>, floating at the water
/// level, rocking on the waves, with a wake, sails that fill with the speed (or oars that pull) and the people aboard. The
/// positions come in steps (host: 30 a second, clients: about 7) and are smoothed with the boat's speed. Child "Boats" of
/// the <see cref="WorldView"/>; works for every kind, also boats of workplaces (Boat.Rowers draws people without units).
/// </summary>
public partial class BoatView : Node3D
{
    /// <summary>Boats farther from the camera focus than this are not drawn.</summary>
    public const float DrawDistance = 1100f;
    const float WakeDistance = 320f;
    const int WakePoints = 26;
    const float WakeStep = 0.16f;

    /// <summary>One drawn boat.</summary>
    public sealed class Shown
    {
        public Boat Boat;
        public Node3D Node;
        public BoatModels.Parts Parts;
        public int Team;
        public string People = "";
        public Node3D Crew;
        /// <summary>Drawn place (world metres) and heading.</summary>
        public double X, Z;
        public float Heading;
        /// <summary>Turning speed shown (radians per second), for the list in bends.</summary>
        public float Turning;
        internal double LastX, LastZ, Age;
        internal float LastH, Sail = 0.14f, Oar, Phase;
        internal MeshInstance3D Wake;
        internal readonly List<(double X, double Z, float Heading, float Speed, float Age)> Trail = new();
        internal float TrailTime;
        internal readonly ImmediateMesh WakeMesh = new();
    }

    WorldView _view;
    BoatStore _store;
    readonly Dictionary<long, Shown> _shown = new();
    float _time;
    static StandardMaterial3D _wakeMat;

    public IReadOnlyDictionary<long, Shown> Boats => _shown;
    public Shown Get(long id) => _shown.TryGetValue(id, out var s) ? s : null;

    public static BoatView For(WorldView view, BoatStore store) => new() { Name = "Boats", _view = view, _store = store };

    public override void _Process(double delta)
    {
        if (_view == null || _store == null) return;
        if (_store.Count == 0 && _shown.Count == 0) return;
        using var prof = Profiler.Scope("boats");
        float dt = (float)Math.Min(delta, 0.1);
        _time += dt;
        foreach (var b in _store.All)
        {
            if (!_shown.TryGetValue(b.Id, out var s) || s.Parts == null || s.Boat.Kind != b.Kind) s = Create(b);
            s.Boat = b;
            Follow(s, dt);
            var local = new Vector3((float)(s.X - _view.OriginX), GameLevel, (float)(s.Z - _view.OriginZ));
            float far = new Vector2(local.X - _view.Rig.Focus.X, local.Z - _view.Rig.Focus.Z).Length();
            bool draw = far < DrawDistance;
            s.Node.Visible = draw;
            if (!draw)
            {
                s.Trail.Clear();
                continue;
            }
            Place(s, local, dt);
            UpdateTeam(s);
            UpdatePeople(s);
            UpdateFishing(s, dt); // rod, float and catch of the fisher (BoatViewFishing.cs)
            UpdateWake(s, dt, far < WakeDistance);
        }
        if (_shown.Count > _store.Count)
            foreach (long id in _shown.Keys.Where(id => _store.Get(id) == null).ToList()) Drop(id);
    }

    const float GameLevel = Net.GameAuthority.WaterLevel;

    Shown Create(Boat b)
    {
        Drop(b.Id);
        var s = new Shown
        {
            Boat = b, Node = new Node3D { Name = $"Boat{b.Id}" }, Parts = BoatModels.Build(b.Kind, b.Team), Team = b.Team,
            X = b.X, Z = b.Z, Heading = b.Heading, LastX = b.X, LastZ = b.Z, LastH = b.Heading, Phase = b.Id * 1.7f,
        };
        s.Node.AddChild(s.Parts.Root);
        s.Crew = new Node3D { Name = "People" };
        s.Parts.Root.AddChild(s.Crew);
        AddChild(s.Node);
        s.Wake = new MeshInstance3D { Name = $"Wake{b.Id}", Mesh = s.WakeMesh, MaterialOverride = WakeMaterial(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(s.Wake);
        _shown[b.Id] = s;
        return s;
    }

    void Drop(long id)
    {
        if (!_shown.Remove(id, out var s)) return;
        _gear.Remove(id);
        s.Node.QueueFree();
        s.Wake.QueueFree();
    }

    /// <summary>Goes on with the boat's speed since the last known position and closes the rest smoothly.</summary>
    static void Follow(Shown s, float dt)
    {
        var b = s.Boat;
        if (b.X != s.LastX || b.Z != s.LastZ || b.Heading != s.LastH) (s.LastX, s.LastZ, s.LastH, s.Age) = (b.X, b.Z, b.Heading, 0);
        else s.Age += dt;
        double ahead = b.Speed * Math.Min(s.Age, 1.1);
        var (fx, fz) = b.Forward;
        double tx = b.X + fx * ahead, tz = b.Z + fz * ahead, dx = tx - s.X, dz = tz - s.Z;
        if (dx * dx + dz * dz > 60 * 60) // a jump (loaded, came into view)
        {
            (s.X, s.Z, s.Heading) = (tx, tz, b.Heading);
            s.Trail.Clear();
            return;
        }
        double k = 1 - Math.Exp(-9 * dt);
        // With the speed itself first, so a steady voyage has no lag; the rest is eased away.
        s.X += fx * b.Speed * dt;
        s.Z += fz * b.Speed * dt;
        s.X += (tx - s.X) * k;
        s.Z += (tz - s.Z) * k;
        float turn = BoatMotion.Angle(b.Heading - s.Heading) * (1 - Mathf.Exp(-7 * dt));
        s.Heading = BoatMotion.Angle(s.Heading + turn);
        s.Turning = Mathf.Lerp(s.Turning, turn / Math.Max(dt, 1e-4f), 1 - Mathf.Exp(-3 * dt));
    }

    void Place(Shown s, Vector3 local, float dt)
    {
        var spec = s.Boat.Spec;
        float full = Mathf.Clamp(s.Boat.Speed / spec.Speed, 0f, 1f), size = 5f / spec.Length;
        // Waves: slow swell from the position (neighbours differ) and time; small boats rock more.
        float w = _time + s.Phase;
        float heave = (Mathf.Sin(w * 1.1f) * 0.045f + Mathf.Sin(w * 0.63f + 1.3f) * 0.035f) * (0.7f + 0.3f * size);
        float pitch = Mathf.Sin(w * 0.9f + 0.4f) * 0.022f * size + full * 0.02f;
        float roll = Mathf.Sin(w * 0.75f + 2.1f) * 0.032f * size + Mathf.Clamp(s.Turning * 0.16f * full, -0.11f, 0.11f);
        s.Node.Position = local;
        s.Node.Rotation = new Vector3(0, s.Heading, 0);
        s.Parts.Root.Position = new Vector3(0, heave, 0);
        s.Parts.Root.Rotation = new Vector3(pitch, 0, roll);
        s.Sail = Mathf.MoveToward(s.Sail, s.Boat.Moving ? 1f : 0.14f, dt * 0.9f);
        foreach (var sail in s.Parts.Sails) sail.Scale = new Vector3(1, s.Sail, 0.35f + 0.65f * s.Sail * (0.55f + 0.45f * full) + Mathf.Sin(w * 2.3f) * 0.03f);
        if (s.Parts.Oars.Count == 0) return;
        s.Oar += dt * (s.Boat.Speed > 0.1f ? 2.6f : 0f);
        for (int i = 0; i < s.Parts.Oars.Count; i++)
        {
            float side = i == 0 ? -1 : 1;
            bool pull = s.Boat.Speed > 0.1f;
            float lift = pull ? 0.28f + 0.16f * Mathf.Sin(s.Oar) : 0.12f;
            s.Parts.Oars[i].Rotation = new Vector3(0, pull ? side * Mathf.Cos(s.Oar) * 0.5f : side * 1.1f, -side * lift);
        }
    }

    void UpdateTeam(Shown s)
    {
        if (s.Team == s.Boat.Team) return;
        s.Team = s.Boat.Team;
        var fresh = BoatModels.Build(s.Boat.Kind, s.Team);
        for (int i = 0; i < s.Parts.Team.Count && i < fresh.Team.Count; i++) s.Parts.Team[i].MaterialOverride = fresh.Team[i].MaterialOverride;
        fresh.Root.Free();
    }

    /// <summary>People aboard as standing figures on their places (rebuilt only when somebody comes or goes).</summary>
    void UpdatePeople(Shown s)
    {
        var b = s.Boat;
        string key = $"{b.Rowers}|{(b.Heroes == null ? "" : string.Join(',', b.Heroes.Select(h => h.Player)))}|{(b.Crew == null ? "" : string.Join(',', b.Crew.Select(u => u.Id)))}";
        if (key == s.People) return;
        s.People = key;
        foreach (var c in s.Crew.GetChildren()) c.QueueFree();
        int seat = 0;
        void Person(string kind, Color color, float scale)
        {
            if (seat >= s.Parts.Seats.Length) return;
            var at = s.Parts.Seats[seat++];
            var def = kind == null ? null : MilitaryRules.Get(kind);
            var (body, cap) = SoldierLook.Crowd(SoldierLook.StyleOf(kind), def?.Tool);
            bool small = b.Kind != BoatRules.Large;
            var basis = new Basis(Vector3.Up, seat % 3 * 0.25f - 0.2f).Scaled(Vector3.One * scale);
            var pos = at + new Vector3(0, small ? -0.2f : 0f, 0); // in small boats they sit
            s.Crew.AddChild(new MeshInstance3D { Mesh = body, MaterialOverride = WorkerModel.VertexColorMaterial(), Transform = new Transform3D(basis, pos) });
            s.Crew.AddChild(new MeshInstance3D { Mesh = cap, MaterialOverride = CapMaterial(color), Transform = new Transform3D(basis, pos) });
        }
        foreach (var h in b.Heroes ?? new List<BoatHero>()) Person(null, SoldierLook.TeamColor(b.Team).Lightened(0.25f), 1.22f);
        foreach (var u in b.Crew ?? new List<Unit>()) Person(MilitaryRules.IsSoldier(u) ? u.Kind : null, SoldierLook.TeamColor(u.Team), 1f);
        for (int i = 0; i < b.Rowers; i++) Person(null, SoldierLook.TeamColor(b.Team), 1f);
    }

    static readonly Dictionary<Color, StandardMaterial3D> Caps = new();
    static StandardMaterial3D CapMaterial(Color c)
    {
        if (!Caps.TryGetValue(c, out var m)) Caps[c] = m = new StandardMaterial3D { AlbedoColor = c, Roughness = 0.85f };
        return m;
    }

    // ---------------------------------------------------------------- wake

    static StandardMaterial3D WakeMaterial() => _wakeMat ??= new StandardMaterial3D
    {
        VertexColorUseAsAlbedo = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.PerVertex,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled, RenderPriority = 1, Roughness = 1f, DisableReceiveShadows = true,
    };

    /// <summary>Two foam lines that spread behind the stern and fade, along the way the boat really took.</summary>
    void UpdateWake(Shown s, float dt, bool near)
    {
        var mesh = s.WakeMesh;
        for (int i = 0; i < s.Trail.Count; i++) s.Trail[i] = s.Trail[i] with { Age = s.Trail[i].Age + dt };
        s.TrailTime += dt;
        float life = WakePoints * WakeStep;
        while (s.Trail.Count > 0 && s.Trail[0].Age > life) s.Trail.RemoveAt(0);
        if (near && s.TrailTime >= WakeStep)
        {
            s.TrailTime = 0;
            s.Trail.Add((s.X, s.Z, s.Heading, s.Boat.Speed, 0));
        }
        mesh.ClearSurfaces();
        if (!near || s.Trail.Count < 2 || s.Trail.All(p => p.Speed < 0.4f)) return;
        var spec = s.Boat.Spec;
        float half = spec.Width * 0.42f, stern = spec.Length * 0.3f;
        mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        foreach (int side in new[] { -1, 1 })
        {
            for (int i = 0; i + 1 < s.Trail.Count + 1; i++)
            {
                var a = s.Trail[i];
                var b = i + 1 < s.Trail.Count ? s.Trail[i + 1] : (s.X, s.Z, s.Heading, s.Boat.Speed, 0f);
                var (ai, ao, ac) = Edge(a, side, half, stern, spec.Speed, life);
                var (bi, bo, bc) = Edge(b, side, half, stern, spec.Speed, life);
                foreach (var (v, c) in new[] { (ai, ac), (ao, ac with { A = 0 }), (bo, bc with { A = 0 }), (ai, ac), (bo, bc with { A = 0 }), (bi, bc) })
                {
                    mesh.SurfaceSetNormal(Vector3.Up);
                    mesh.SurfaceSetColor(c);
                    mesh.SurfaceAddVertex(v);
                }
            }
        }
        mesh.SurfaceEnd();
    }

    (Vector3 Inner, Vector3 Outer, Color Color) Edge((double X, double Z, float Heading, float Speed, float Age) p, int side, float half, float stern, float top, float life)
    {
        float fx = -Mathf.Sin(p.Heading), fz = -Mathf.Cos(p.Heading), rx = -fz, rz = fx;
        float strength = Mathf.Clamp(p.Speed / top, 0f, 1f), old = p.Age / life;
        float at = half + p.Age * (0.5f + 0.55f * strength), wide = 0.35f + p.Age * 0.55f;
        double x = p.X - fx * stern * Math.Min(1, p.Age * 3 + 0.2), z = p.Z - fz * stern * Math.Min(1, p.Age * 3 + 0.2);
        Vector3 V(float off) => new((float)(x + rx * side * off - _view.OriginX), GameLevel + 0.05f, (float)(z + rz * side * off - _view.OriginZ));
        return (V(at), V(at + wide), new Color(0.95f, 0.98f, 1f, 0.55f * strength * (1 - old) * (1 - old)));
    }
}
