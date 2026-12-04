using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace ModularSandbox.Game;

// Levels −1 / 0 / +1 (roadmap stage 11, concept 3.3). Godot-free: shared by the authority's
// placement check, the client's build preview, the player's walking and the view.
//
// Height rule: the floor of a platform on level L lies L × LevelRules.Height metres above the
// highest ground point at the corners of its footprint. Buildings on level L ≥ 1 stand on the
// platforms of that level (every footprint cell must be covered by one). A connector (stairs)
// stands on its own level and rises along its front direction (rotation 0: towards −Z) to the
// floor of the platform right beyond its front edge on level ConnectsTo.
//
// Level −1: buildings there need a cellar room (building.cellar, see Cellars.cs); elsewhere placing
// on −1 is refused (TextNoCellar).

/// <summary>Level range and height (data: buildings.json, root object "levels").</summary>
public static class LevelRules
{
    public const string RolePlatform = "platform";
    public const string RoleConnector = "connector";

    /// <summary>Lowest and highest level a building may use (default −1..+1; special areas may widen it later).</summary>
    public static int Min { get; set; } = -1;
    public static int Max { get; set; } = 1;
    /// <summary>Height of one level step in metres.</summary>
    public static float Height { get; set; } = 2.6f;
    /// <summary>Largest height change (m) the figure takes in one step between surfaces (ground, stairs, platforms).</summary>
    public const float MaxStep = 0.7f;

    public const string TextNoLevel = "Diese Ebene gibt es hier nicht";
    public const string TextWrongLevel = "Nicht auf dieser Ebene";
    public const string TextNoSupport = "Braucht eine Plattform darunter";
    public const string TextNoLanding = "Treppe braucht oben eine Plattform";
    public const string TextNoCellar = "Hier gibt es keinen Keller";

    public static void Reset()
    {
        Min = -1;
        Max = 1;
        Height = 2.6f;
    }

    /// <summary>Reads {"levels": {"min", "max", "height"}} from the root object of buildings.json (other roots: defaults).</summary>
    public static void LoadFromJson(string json, List<string> warnings)
    {
        Reset();
        try
        {
            using var doc = JsonDocument.Parse(GameJson.StripBom(json), GameJson.Document);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (!string.Equals(p.Name, "levels", StringComparison.OrdinalIgnoreCase) || p.Value.ValueKind != JsonValueKind.Object) continue;
                foreach (var f in p.Value.EnumerateObject())
                {
                    if (f.Value.ValueKind != JsonValueKind.Number) continue;
                    switch (f.Name.ToLowerInvariant())
                    {
                        case "min": Min = Math.Clamp(f.Value.GetInt32(), -9, 0); break;
                        case "max": Max = Math.Clamp(f.Value.GetInt32(), 0, 9); break;
                        case "height":
                            float h = f.Value.GetSingle();
                            if (h >= 1.5f && h <= 10f) Height = h;
                            else warnings?.Add($"levels.height {h} out of 1.5..10, using {Height}");
                            break;
                    }
                }
            }
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException)
        {
            warnings?.Add($"levels: {e.Message}");
        }
    }

    public static bool IsPlatform(BuildingDef def) => def?.Role == RolePlatform;
    public static bool IsConnector(BuildingDef def) => def?.Role == RoleConnector;
    /// <summary>Platforms and stairs are walked on, not walked around.</summary>
    public static bool IsWalkable(BuildingDef def) => IsPlatform(def) || IsConnector(def);

    /// <summary>The level a new building of this type gets by default (preferred = the player's level).</summary>
    public static int DefaultLevel(BuildingDef def, int preferred)
    {
        var allowed = AllowedLevels(def);
        return allowed.Contains(preferred) ? preferred : allowed.Count > 0 ? allowed.OrderBy(l => Math.Abs(l - preferred)).First() : 0;
    }

    /// <summary>Levels a building type may be placed on within the range (def.Levels, or every level).</summary>
    public static List<int> AllowedLevels(BuildingDef def)
    {
        var list = new List<int>();
        for (int l = Min; l <= Max; l++)
            if (def?.Levels == null || def.Levels.Count == 0 || def.Levels.Contains(l)) list.Add(l);
        return list;
    }

    /// <summary>Levels a building occupies (overlap is checked per level): its own and, for stairs, the one it leads to.</summary>
    public static (int A, int B) Occupied(BuildingDef def, int level) =>
        IsConnector(def) && def.ConnectsTo is { } to ? (level, to) : (level, level);

    public static bool SharesLevel((int A, int B) a, (int A, int B) b) => a.A == b.A || a.A == b.B || a.B == b.A || a.B == b.B;

    /// <summary>
    /// True if two buildings at overlapping footprints conflict: they share a level, unless one is a
    /// platform and the other an ordinary building (it stands on the platform).
    /// </summary>
    public static bool Conflicts(BuildingDef a, int levelA, BuildingDef b, int levelB)
    {
        if (!SharesLevel(Occupied(a, levelA), Occupied(b, levelB))) return false;
        if (IsPlatform(a) != IsPlatform(b) && !IsConnector(a) && !IsConnector(b)) return false;
        return true;
    }

    /// <summary>Highest level a building shows content on (the view hides by this level).</summary>
    public static int TopLevel(Building b, BuildingDef def)
    {
        var (a, c) = Occupied(def, b.Level);
        return IsConnector(def) ? Math.Min(a, c) : Math.Max(a, c);
    }

    /// <summary>Front direction of a rotation (quarter turns clockwise from above, 0 = −Z).</summary>
    public static (int X, int Z) Front(int rotation) => (((rotation % 4) + 4) % 4) switch
    {
        0 => (0, -1),
        1 => (1, 0),
        2 => (0, 1),
        _ => (-1, 0),
    };

    /// <summary>The cells right beyond the front edge of a footprint.</summary>
    public static IEnumerable<(int X, int Z)> CellsBeyondFront(Footprint f, int rotation)
    {
        var (fx, fz) = Front(rotation);
        if (fz != 0)
        {
            int z = fz < 0 ? f.Z0 - 1 : f.Z1;
            for (int x = f.X0; x < f.X1; x++) yield return (x, z);
        }
        else
        {
            int x = fx < 0 ? f.X0 - 1 : f.X1;
            for (int z = f.Z0; z < f.Z1; z++) yield return (x, z);
        }
    }

    /// <summary>The platform on <paramref name="level"/> whose footprint covers cell (x, z), or null.</summary>
    public static Building PlatformAt(BuildingStore store, int level, int x, int z)
    {
        if (store == null) return null;
        foreach (var b in store.All)
        {
            if (b.Level != level) continue;
            var def = BuildingDatabase.Get(b.Def);
            if (!IsPlatform(def)) continue;
            var f = b.GetFootprint(def);
            if (x >= f.X0 && x < f.X1 && z >= f.Z0 && z < f.Z1) return b;
        }
        return null;
    }

    /// <summary>
    /// The level part of the placement rules (range, allowed levels, support by platforms, stairs
    /// landing); null = fine. Ground, overlap, nodes and players are checked by GameAuthority.PlacementProblem.
    /// </summary>
    public static string Problem(BuildingDef def, int x, int z, int rotation, int level, BuildingStore buildings)
    {
        if (level < Min || level > Max) return TextNoLevel;
        if (!AllowedLevels(def).Contains(level)) return TextWrongLevel;
        var f = Footprint.Of(def, x, z, rotation);
        if (IsPlatform(def))
        {
            // Platforms carry themselves on posts from the ground: only levels above 0 make sense.
            return level >= 1 ? null : TextWrongLevel;
        }
        if (level < 0 && !CellarRules.Covers(buildings, f)) return TextNoCellar;
        if (level >= 1)
        {
            foreach (var (cx, cz) in f.Cells())
                if (PlatformAt(buildings, level, cx, cz) == null) return TextNoSupport;
        }
        if (IsConnector(def) && def.ConnectsTo is { } to)
        {
            if (to < 0) return CellarRules.Problem(def, x, z, rotation, buildings); // cellar entrance (Cellars.cs)
            foreach (var (cx, cz) in CellsBeyondFront(f, rotation))
                if (PlatformAt(buildings, to, cx, cz) == null) return TextNoLanding;
        }
        return null;
    }

    /// <summary>True if a building on <paramref name="level"/> stands on platforms (no ground, node or player checks).</summary>
    public static bool Elevated(BuildingDef def, int level) => level != 0 && !IsPlatform(def);

    // ---------------------------------------------------------------- heights

    /// <summary>Floor height of a platform: highest corner ground of its footprint + level × Height.</summary>
    public static float FloorOf(Building platform, BuildingDef def, Func<double, double, float> groundAt)
    {
        var f = platform.GetFootprint(def);
        float hi = float.MinValue;
        foreach (var (gx, gz) in new[] { (f.X0, f.Z0), (f.X1, f.Z0), (f.X0, f.Z1), (f.X1, f.Z1) })
            hi = Math.Max(hi, Math.Max(groundAt(gx, gz), 0f));
        return hi + platform.Level * Height;
    }

    /// <summary>Height of the surface a building of level ≥ 1 stands on (highest platform floor under its centre cell), or null.</summary>
    public static float? SupportHeight(BuildingStore store, Building b, BuildingDef def, Func<double, double, float> groundAt)
    {
        var f = b.GetFootprint(def);
        float? best = null;
        foreach (var (cx, cz) in f.Cells())
        {
            var pf = PlatformAt(store, b.Level, cx, cz);
            if (pf == null) continue;
            float h = FloorOf(pf, BuildingDatabase.Get(pf.Def), groundAt);
            if (best == null || h > best) best = h;
        }
        return best;
    }

    /// <summary>Bottom and top height of stairs: the ground at the middle of the back edge, the floor of the landing platform (or bottom + Height).</summary>
    public static (float Bottom, float Top) StairEnds(BuildingStore store, Building stairs, BuildingDef def, Func<double, double, float> groundAt)
    {
        var f = stairs.GetFootprint(def);
        var (fx, fz) = Front(stairs.Rotation);
        double bx = f.CenterX - fx * f.W * 0.5, bz = f.CenterZ - fz * f.D * 0.5;
        float bottom = Math.Max(groundAt(bx, bz), 0f) + stairs.Level * Height;
        float top = bottom + (def?.ConnectsTo < stairs.Level ? -Height : Height); // cellar stairs go down
        int to = def?.ConnectsTo ?? stairs.Level + 1;
        foreach (var (cx, cz) in CellsBeyondFront(f, stairs.Rotation))
        {
            var pf = PlatformAt(store, to, cx, cz);
            if (pf != null)
            {
                top = FloorOf(pf, BuildingDatabase.Get(pf.Def), groundAt);
                break;
            }
        }
        return (bottom, top);
    }

    /// <summary>Progress 0 (back edge) .. 1 (front edge) of (x, z) along stairs.</summary>
    public static double StairProgress(Footprint f, int rotation, double x, double z) => Math.Clamp((((rotation % 4) + 4) % 4) switch
    {
        0 => (f.Z1 - z) / f.D,
        1 => (x - f.X0) / f.W,
        2 => (z - f.Z0) / f.D,
        _ => (f.X1 - x) / f.W,
    }, 0, 1);

    // ---------------------------------------------------------------- walking

    /// <summary>A surface the figure can stand on: level and height; OnStructure = platform or stairs (not the ground).</summary>
    public readonly record struct Surface(int Level, float Height, bool OnStructure);

    /// <summary>True if (x, z) lies on (or at the edge of) a platform or stairs (the level rules of walking apply there).</summary>
    public static bool InWalkable(BuildingStore store, double x, double z)
    {
        if (store == null) return false;
        foreach (var b in store.All)
        {
            var def = BuildingDatabase.Get(b.Def);
            if (IsWalkable(def) && b.GetFootprint(def).Contains(x, z)) return true;
        }
        return false;
    }

    /// <summary>
    /// The surface at (x, z) closest to <paramref name="height"/> within <see cref="MaxStep"/>: the
    /// ground (level 0; not inside stairs), a platform floor or the stairs' slope (the lower half of
    /// stairs counts as their own level, the upper half as the level they lead to). Null = no
    /// surface within a step (platform edge, side of high stairs): the figure must not go there.
    /// </summary>
    public static Surface? StepTo(BuildingStore store, Func<double, double, float> groundAt, float height, double x, double z)
    {
        var candidates = new List<Surface>();
        bool inStairs = false;
        if (store != null)
        {
            foreach (var b in store.All)
            {
                var def = BuildingDatabase.Get(b.Def);
                if (!IsWalkable(def)) continue;
                var f = b.GetFootprint(def);
                if (!f.Contains(x, z)) continue;
                if (IsPlatform(def)) candidates.Add(new Surface(b.Level, FloorOf(b, def, groundAt), true));
                else
                {
                    inStairs = true;
                    var (bottom, top) = StairEnds(store, b, def, groundAt);
                    double t = StairProgress(f, b.Rotation, x, z);
                    int level = t < 0.5 ? b.Level : def.ConnectsTo ?? b.Level + 1;
                    candidates.Add(new Surface(level, (float)(bottom + (top - bottom) * t), true));
                }
            }
        }
        CellarRules.AddFloors(store, groundAt, x, z, candidates);
        if (!inStairs) candidates.Add(new Surface(0, groundAt(x, z), false));
        Surface? best = null;
        float bestD = LevelRules.MaxStep;
        foreach (var c in candidates)
        {
            float d = Math.Abs(c.Height - height);
            // Ground wins ties (walking off the low end of stairs).
            if (d < bestD || (d <= bestD && best is { OnStructure: true } && !c.OnStructure))
            {
                bestD = d;
                best = c;
            }
        }
        return best;
    }
}
