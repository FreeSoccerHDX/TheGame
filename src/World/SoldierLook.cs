using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

/// <summary>
/// 0.33 (playtest: "soldiers look like workers apart from the weapon"): the soldier look of the gnome model. Every troop
/// kind gets its own helmet, armour and tunic in the team colour, the Krieger a round shield on the left arm, the
/// Bogenschütze a hood and a quiver, the Speerträger a pointed helmet and a leather jerkin; the cap is hidden.
/// Rank marks: Soldat 1, Veteran 2, Elite 3 golden chevrons on the chest (and the back), from Veteran a golden helmet
/// rim (archers: hood band), Elite a golden plume (archers: a golden feather).
/// <para>
/// Cheap to draw: the gear of a look is baked once per (look, rank, team colour) into one vertex-coloured mesh per
/// limb - head, torso (with the quiver), left arm (shield), right arm - so a soldier draws 4 gear meshes instead of
/// its cap (and WorkerModel merges the gnome's own parts per limb since 0.33). Far soldiers use crowd instances of
/// their look (<see cref="Crowd"/>: body + team mesh, two draw calls per look for all of them).
/// </para>
/// Helper for other troop kinds (0.33 agent M: Reiter, Rammbock): <see cref="Register"/> a kind's style, or call
/// <see cref="Apply(WorkerModel, string, int, int)"/> on a gnome, or take <see cref="Meshes"/> for an own model.
/// Unknown troop kinds get a style from their weapon (TroopDef.Tool: sword → Krieger, spear → Speerträger,
/// bow → Bogenschütze, else a plain helmet and tunic).
/// </summary>
public static class SoldierLook
{
    public enum Style { Worker, Warrior, Spearman, Archer, Generic, Crossbow, Knight }

    /// <summary>Gear meshes of a look (null = nothing on that limb).</summary>
    public sealed record Gear(ArrayMesh Head, ArrayMesh Torso, ArrayMesh LeftArm, ArrayMesh RightArm);

    enum Slot { Head, Torso, LeftArm, RightArm }

    readonly record struct Piece(Slot Slot, PrimitiveMesh Mesh, Color Color, bool Team, Vector3 Pos, Vector3 Rot, Vector3 Scale);

    static readonly Color Metal = new(0.62f, 0.64f, 0.68f), Iron = new(0.36f, 0.38f, 0.42f), Leather = new(0.47f, 0.31f, 0.17f),
        LeatherDark = new(0.29f, 0.19f, 0.11f), Gold = new(0.96f, 0.78f, 0.22f), Feather = new(0.95f, 0.95f, 0.92f), Wood = new(0.62f, 0.45f, 0.27f);

    static readonly Dictionary<string, Style> Styles = new();
    static readonly Dictionary<string, Gear> GearCache = new();
    static readonly Dictionary<Style, (ArrayMesh Body, ArrayMesh Team)> CrowdCache = new();

    /// <summary>Gives a troop kind (also a new one) a style.</summary>
    public static void Register(string kind, Style style)
    {
        if (!string.IsNullOrEmpty(kind)) Styles[kind] = style;
    }

    /// <summary>The style of a unit kind (workers and unknown kinds: <see cref="Style.Worker"/>).</summary>
    public static Style StyleOf(string kind)
    {
        if (kind == null) return Style.Worker;
        if (Styles.TryGetValue(kind, out var s)) return s;
        switch (kind)
        {
            case MilitaryRules.Warrior: return Style.Warrior;
            case MilitaryRules.Spearman: return Style.Spearman;
            case MilitaryRules.Archer: return Style.Archer;
            case MilitaryRules.Crossbow: return Style.Crossbow; // 0.45
            case MilitaryRules.Knight: return Style.Knight;
        }
        var def = MilitaryRules.Get(kind);
        if (def == null) return Style.Worker;
        return def.Tool switch { "sword" => Style.Warrior, "spear" => Style.Spearman, "bow" => Style.Archer, "crossbow" => Style.Crossbow, _ => Style.Generic };
    }

    /// <summary>The soldier look of a unit on a gnome (workers: the worker look again). Cheap to call every frame.</summary>
    public static void Apply(WorkerModel model, Unit u) =>
        Apply(model, u != null && MilitaryRules.IsSoldier(u) ? u.Kind : null, u?.Team ?? 1, MilitaryRules.RankOf(u?.Xp ?? 0));

    /// <summary>The look of troop kind <paramref name="kind"/> of <paramref name="team"/> at <paramref name="rank"/> (0-3) on a gnome; null kind = worker look.</summary>
    public static void Apply(WorkerModel model, string kind, int team, int rank)
    {
        if (model == null) return;
        var style = StyleOf(kind);
        string key = style == Style.Worker ? null : $"{(int)style}|{Math.Clamp(rank, 0, 3)}|{team}";
        if (key == model.LookKey) return;
        model.LookKey = key;
        if (key == null)
        {
            model.SetGear(null, null, null, null);
            return;
        }
        var g = Meshes(style, rank, TeamColor(team));
        model.SetGear(g.Head, g.Torso, g.LeftArm, g.RightArm);
    }

    public static Color TeamColor(int team)
    {
        var (r, g, b) = TeamLook.Rgb(team); // 0.42: the clan's chosen colour
        return new Color(r, g, b);
    }

    /// <summary>The gear meshes of a look in a team colour (cached; vertex colours, own material).</summary>
    public static Gear Meshes(Style style, int rank, Color team)
    {
        rank = Math.Clamp(rank, 0, 3);
        string key = $"{(int)style}|{rank}|{team.ToHtml(false)}";
        if (GearCache.TryGetValue(key, out var g)) return g;
        var pieces = Pieces(style, rank);
        g = new Gear(Bake(pieces, Slot.Head, team, false, false), Bake(pieces, Slot.Torso, team, false, false),
            Bake(pieces, Slot.LeftArm, team, false, false), Bake(pieces, Slot.RightArm, team, false, false));
        GearCache[key] = g;
        return g;
    }

    static readonly Dictionary<Style, (ArrayMesh Body, ArrayMesh Team)> SimpleCache = new();

    /// <summary>0.49: the simplified crowd meshes of a look (far figures, shadows; FarMeshes47.cs), kept for all worlds.</summary>
    public static (ArrayMesh Body, ArrayMesh Team) Simple(Style style, string tool)
    {
        if (SimpleCache.TryGetValue(style, out var c)) return c;
        var (body, team) = Crowd(style, tool);
        return SimpleCache[style] = (FarMeshes.Simplified(body), FarMeshes.Simplified(team));
    }

    /// <summary>Crowd meshes of a look (rest pose, low poly, Rekrut): body with vertex colours and the team parts in white.</summary>
    public static (ArrayMesh Body, ArrayMesh Team) Crowd(Style style, string tool)
    {
        if (CrowdCache.TryGetValue(style, out var c)) return c;
        if (style == Style.Worker) return CrowdCache[style] = WorkerModel.BakeCrowd();
        var pieces = Pieces(style, 0);
        c = WorkerModel.BakeCrowd(tool, model =>
        {
            var team = new List<MeshInstance3D>();
            var pivots = new Dictionary<Slot, Node3D> { [Slot.Head] = model.HeadPivot, [Slot.Torso] = model.TorsoPivot, [Slot.LeftArm] = model.LeftArmPivot, [Slot.RightArm] = model.RightArmPivot };
            foreach (var (slot, pivot) in pivots)
            {
                var plain = Bake(pieces, slot, Colors.White, true, false);
                if (plain != null) pivot.AddChild(new MeshInstance3D { Mesh = plain });
                var tm = Bake(pieces, slot, Colors.White, true, true);
                if (tm == null) continue;
                var mi = new MeshInstance3D { Mesh = tm };
                pivot.AddChild(mi);
                team.Add(mi);
            }
            model.SetGear(null, null, null, null, hideCap: true);
            return team;
        });
        CrowdCache[style] = c;
        return c;
    }

    /// <summary>
    /// One limb's pieces as a mesh. Full models: everything with the team colour filled in. Crowd (<paramref name="split"/>):
    /// <paramref name="teamOnly"/> false = the other pieces, true = the team pieces in white.
    /// </summary>
    static ArrayMesh Bake(List<Piece> pieces, Slot slot, Color team, bool split, bool teamOnly)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        int n = 0;
        foreach (var p in pieces)
        {
            if (p.Slot != slot || (split && p.Team != teamOnly)) continue;
            if (split) WorkerModel.Reduce(p.Mesh);
            var xf = new Transform3D(Basis.FromEuler(p.Rot) * Basis.FromScale(p.Scale), p.Pos);
            WorkerModel.Append(st, p.Mesh, xf, p.Team ? (split ? Colors.White : team) : p.Color);
            n++;
        }
        if (n == 0) return null;
        var mesh = st.Commit();
        if (!split) mesh.SurfaceSetMaterial(0, WorkerModel.VertexColorMaterial());
        return mesh;
    }

    // ---------------------------------------------------------------- the looks (gnome coordinates: front is -Z)

    static List<Piece> Pieces(Style style, int rank)
    {
        var l = new List<Piece>();
        void Add(Slot s, PrimitiveMesh m, Color c, float x, float y, float z, Vector3? rot = null, Vector3? scale = null, bool team = false) =>
            l.Add(new Piece(s, m, c, team, new Vector3(x, y, z), rot ?? Vector3.Zero, scale ?? Vector3.One));
        void Team(Slot s, PrimitiveMesh m, float x, float y, float z, Vector3? rot = null, Vector3? scale = null) => Add(s, m, Colors.White, x, y, z, rot, scale, team: true);
        static SphereMesh Sphere(float r, float h, int seg = 14, int rings = 7, bool half = false) => new() { Radius = r, Height = h, RadialSegments = seg, Rings = rings, IsHemisphere = half };
        static CylinderMesh Cyl(float top, float bottom, float h, int seg = 14) => new() { TopRadius = top, BottomRadius = bottom, Height = h, RadialSegments = seg, Rings = 1 };
        static BoxMesh Box(float x, float y, float z) => new() { Size = new Vector3(x, y, z) };
        static CapsuleMesh Capsule(float r, float h) => new() { Radius = r, Height = h, RadialSegments = 8, Rings = 2 };

        bool goldRim = rank >= 2, elite = rank >= 3;
        // Torso: tunic in the team colour over the coat, a skirt over the hem, belt and buckle.
        Team(Slot.Torso, Sphere(0.258f, 0.516f), 0f, 0.22f, 0f, scale: new Vector3(1f, 1.05f, 0.93f));
        Team(Slot.Torso, Cyl(0.245f, 0.275f, 0.12f), 0f, 0.04f, 0f, scale: new Vector3(1f, 1f, 0.93f));
        Add(Slot.Torso, Cyl(0.264f, 0.264f, 0.05f), LeatherDark, 0f, 0.17f, 0f, scale: new Vector3(1f, 1f, 0.95f));
        Add(Slot.Torso, Box(0.08f, 0.065f, 0.03f), Gold, 0f, 0.17f, -0.25f);
        float chestZ = -0.24f, backZ = 0.24f;
        bool back = true;
        Color sleeve = Colors.White;
        bool teamSleeve = true;
        switch (style)
        {
            case Style.Warrior:
                // Mail over the shoulders, iron pauldrons; round helmet with a nose guard and a crest in the team colour; round shield.
                Add(Slot.Torso, Sphere(0.272f, 0.25f, 14, 6, half: true), Metal, 0f, 0.25f, 0f, scale: new Vector3(1f, 0.92f, 0.95f));
                foreach (float sx in new[] { -1f, 1f }) Add(Slot.Torso, Sphere(0.09f, 0.14f, 10, 5), Iron, sx * 0.25f, 0.39f, 0f);
                chestZ = -0.262f;
                backZ = 0.262f;
                Add(Slot.Head, Sphere(0.176f, 0.2f, 14, 6, half: true), Metal, 0f, 0.168f, 0f);
                Add(Slot.Head, Cyl(0.186f, 0.186f, 0.035f), goldRim ? Gold : Iron, 0f, 0.178f, 0f);
                Add(Slot.Head, Box(0.03f, 0.11f, 0.024f), Iron, 0f, 0.145f, -0.178f);
                Team(Slot.Head, Box(0.045f, 0.07f, 0.27f), 0f, 0.385f, 0.01f);
                Team(Slot.LeftArm, Cyl(0.2f, 0.2f, 0.03f, 16), -0.085f, -0.15f, -0.02f, rot: new Vector3(0f, 0f, Mathf.Pi / 2f));
                Add(Slot.LeftArm, Cyl(0.216f, 0.216f, 0.022f, 16), Iron, -0.075f, -0.15f, -0.02f, rot: new Vector3(0f, 0f, Mathf.Pi / 2f));
                Add(Slot.LeftArm, Box(0.012f, 0.3f, 0.05f), Iron, -0.1f, -0.15f, -0.02f);
                Add(Slot.LeftArm, Sphere(0.05f, 0.07f, 10, 4), elite ? Gold : Metal, -0.105f, -0.15f, -0.02f);
                sleeve = Metal;
                teamSleeve = false;
                if (elite) Add(Slot.Head, Cyl(0f, 0.055f, 0.2f, 8), Gold, 0f, 0.48f, 0.04f, rot: new Vector3(-0.35f, 0f, 0f));
                break;
            case Style.Spearman:
                // Leather jerkin; pointed iron helmet with a team tassel; leather bracer.
                Add(Slot.Torso, Sphere(0.27f, 0.23f, 14, 6, half: true), Leather, 0f, 0.25f, 0f, scale: new Vector3(1f, 0.9f, 0.95f));
                Add(Slot.Torso, Box(0.05f, 0.42f, 0.02f), LeatherDark, 0f, 0.3f, -0.258f, rot: new Vector3(0f, 0f, 0.62f));
                chestZ = -0.262f;
                backZ = 0.258f;
                Add(Slot.Head, Cyl(0.025f, 0.18f, 0.22f), Metal, 0f, 0.285f, 0f);
                Add(Slot.Head, Cyl(0.188f, 0.188f, 0.035f), goldRim ? Gold : Iron, 0f, 0.178f, 0f);
                Team(Slot.Head, Sphere(0.04f, 0.08f, 8, 4), 0f, 0.405f, 0f);
                Add(Slot.LeftArm, Cyl(0.066f, 0.066f, 0.1f, 10), Leather, 0f, -0.18f, 0f);
                sleeve = Leather;
                teamSleeve = false;
                if (elite) Add(Slot.Head, Cyl(0f, 0.05f, 0.2f, 8), Gold, 0f, 0.5f, 0.03f, rot: new Vector3(-0.3f, 0f, 0f));
                break;
            case Style.Archer:
                // Hood in the team colour with a feather; strap and quiver on the back; bracer.
                Team(Slot.Head, Sphere(0.18f, 0.19f, 14, 6, half: true), 0f, 0.172f, 0f, scale: new Vector3(1f, 1f, 1.05f));
                Team(Slot.Head, Cyl(0f, 0.075f, 0.22f, 10), 0f, 0.25f, 0.17f, rot: new Vector3(1.05f, 0f, 0f));
                if (goldRim) Add(Slot.Head, Cyl(0.186f, 0.186f, 0.03f), Gold, 0f, 0.19f, 0f);
                Add(Slot.Head, Box(0.016f, 0.17f, 0.05f), elite ? Gold : Feather, 0.13f, 0.32f, 0.06f, rot: new Vector3(0f, 0f, -0.45f));
                Add(Slot.Torso, Box(0.05f, 0.5f, 0.02f), LeatherDark, 0f, 0.27f, -0.24f, rot: new Vector3(0f, 0f, 0.62f));
                Add(Slot.Torso, Cyl(0.062f, 0.055f, 0.38f, 10), Leather, 0.07f, 0.33f, 0.27f, rot: new Vector3(-0.28f, 0f, -0.35f));
                for (int i = 0; i < 4; i++)
                {
                    float ax = 0.13f + (i % 2) * 0.035f - 0.02f, az = 0.31f + (i / 2) * 0.03f;
                    Add(Slot.Torso, Cyl(0.007f, 0.007f, 0.16f, 4), Wood, ax, 0.56f, az, rot: new Vector3(-0.28f, 0f, -0.35f));
                    Add(Slot.Torso, Box(0.012f, 0.06f, 0.035f), Feather, ax + 0.025f, 0.63f, az + 0.02f, rot: new Vector3(-0.28f, 0f, -0.35f));
                }
                Add(Slot.LeftArm, Cyl(0.066f, 0.066f, 0.1f, 10), Leather, 0f, -0.18f, 0f);
                chestZ = -0.236f;
                back = false; // the quiver is there
                break;
            case Style.Crossbow: // 0.45
                // Quilted jack and a broad kettle hat with a team band; a bolt case at the belt.
                Add(Slot.Torso, Sphere(0.27f, 0.25f, 14, 6, half: true), Leather, 0f, 0.25f, 0f, scale: new Vector3(1f, 0.92f, 0.95f));
                foreach (float bx in new[] { -0.1f, 0f, 0.1f }) Add(Slot.Torso, Box(0.014f, 0.2f, 0.014f), LeatherDark, bx, 0.33f, -0.25f);
                chestZ = -0.262f;
                backZ = 0.262f;
                Add(Slot.Head, Sphere(0.17f, 0.19f, 14, 6, half: true), Metal, 0f, 0.19f, 0f);
                Add(Slot.Head, Cyl(0.18f, 0.27f, 0.05f, 16), goldRim ? Gold : Iron, 0f, 0.19f, 0f);
                Team(Slot.Head, Cyl(0.178f, 0.182f, 0.04f), 0f, 0.232f, 0f);
                Add(Slot.Torso, Box(0.1f, 0.2f, 0.07f), LeatherDark, 0.26f, 0.08f, 0.06f, rot: new Vector3(0.25f, 0f, 0f));
                for (int i = 0; i < 3; i++) Add(Slot.Torso, Cyl(0.008f, 0.008f, 0.1f, 4), Wood, 0.235f + i * 0.025f, 0.21f, 0.04f);
                Add(Slot.LeftArm, Cyl(0.068f, 0.068f, 0.1f, 10), Iron, 0f, -0.18f, 0f);
                sleeve = Leather;
                teamSleeve = false;
                if (elite) Add(Slot.Head, Sphere(0.035f, 0.07f, 8, 4), Gold, 0f, 0.39f, 0f);
                break;
            case Style.Knight: // 0.45
                // Plate from the neck to the hips, a closed helm with an eye slit and a plume, big pauldrons, a tall shield in the team colour.
                Add(Slot.Torso, Sphere(0.282f, 0.5f), Metal, 0f, 0.235f, 0f, scale: new Vector3(1f, 1f, 0.95f));
                Add(Slot.Torso, Cyl(0.262f, 0.3f, 0.1f), Iron, 0f, 0.05f, 0f, scale: new Vector3(1f, 1f, 0.95f));
                Team(Slot.Torso, Box(0.15f, 0.3f, 0.03f), 0f, 0.2f, -0.262f); // a strip of the surcoat
                foreach (float sx in new[] { -1f, 1f })
                {
                    Add(Slot.Torso, Sphere(0.118f, 0.17f, 12, 6), goldRim ? Gold : Iron, sx * 0.25f, 0.41f, 0f);
                    Add(Slot.Torso, Sphere(0.1f, 0.12f, 12, 6), Metal, sx * 0.26f, 0.44f, 0f);
                }
                chestZ = -0.285f;
                backZ = 0.272f;
                Add(Slot.Head, Cyl(0.178f, 0.186f, 0.3f), Metal, 0f, 0.12f, 0f);
                Add(Slot.Head, Sphere(0.178f, 0.15f, 14, 6, half: true), Metal, 0f, 0.265f, 0f);
                Add(Slot.Head, Cyl(0.192f, 0.192f, 0.03f), goldRim ? Gold : Iron, 0f, 0.27f, 0f);
                Add(Slot.Head, Box(0.23f, 0.026f, 0.03f), LeatherDark, 0f, 0.15f, -0.178f); // the eye slit
                Add(Slot.Head, Box(0.028f, 0.22f, 0.024f), goldRim ? Gold : Iron, 0f, 0.09f, -0.19f);
                Team(Slot.Head, Sphere(0.06f, 0.3f, 10, 6), 0f, 0.45f, 0.08f, rot: new Vector3(0.6f, 0f, 0f));
                if (elite) Add(Slot.Head, Sphere(0.04f, 0.08f, 8, 4), Gold, 0f, 0.35f, 0f);
                Team(Slot.LeftArm, Box(0.03f, 0.4f, 0.32f), -0.085f, -0.12f, -0.02f);
                Team(Slot.LeftArm, Cyl(0.16f, 0.01f, 0.18f, 4), -0.085f, -0.4f, -0.02f, scale: new Vector3(0.13f, 1f, 1.4f));
                Add(Slot.LeftArm, Box(0.036f, 0.42f, 0.04f), elite ? Gold : Metal, -0.09f, -0.13f, -0.02f);
                Add(Slot.LeftArm, Box(0.036f, 0.04f, 0.3f), elite ? Gold : Metal, -0.09f, -0.06f, -0.02f);
                sleeve = Metal;
                teamSleeve = false;
                break;
            default:
                Add(Slot.Head, Sphere(0.176f, 0.18f, 14, 6, half: true), Metal, 0f, 0.168f, 0f);
                Add(Slot.Head, Cyl(0.186f, 0.186f, 0.035f), goldRim ? Gold : Iron, 0f, 0.178f, 0f);
                chestZ = -0.236f;
                break;
        }
        // Sleeves over the upper arms (both arms).
        foreach (var s in new[] { Slot.LeftArm, Slot.RightArm })
        {
            if (teamSleeve) Team(s, Capsule(0.064f, 0.22f), 0f, -0.09f, 0f);
            else Add(s, Capsule(0.064f, 0.22f), sleeve, 0f, -0.09f, 0f);
        }
        // Rank: golden chevrons, Soldat 1, Veteran 2, Elite 3 (front, and on the back unless a quiver hides it).
        for (int i = 0; i < rank; i++)
        {
            float y = 0.35f - i * 0.045f;
            foreach (float z in back ? new[] { chestZ, backZ } : new[] { chestZ })
                foreach (float sx in new[] { -1f, 1f })
                    Add(Slot.Torso, Box(0.085f, 0.022f, 0.014f), Gold, sx * 0.03f, y, z, rot: new Vector3(0f, 0f, sx * 0.55f));
        }
        return l;
    }
}
