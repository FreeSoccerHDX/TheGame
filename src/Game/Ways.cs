using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

// 0.37 "Wege und Ebenen" (build menu tab, category key "Wege"). Godot-free rules shared by the authority, the build
// preview, the views and the core tests:
// - Paths ("Kiesweg", way kind "path"): a drawn line of 1×1 segments (like a wall line, but walked over); units and the
//   hero on a path cell walk faster (WayDef.Speed).
// - The stone wall ("Steinmauer", way kind "walkway"; 0.37-0.39 a second type "Steinmauer mit Wehrgang", 0.40 the only one,
//   StoneWalls40.cs; it runs on over stone gates and through stone towers, kind "passage"): a wall segment (defence kind "wall")
//   whose top is a walkway on level +1 at WalkwayRules.Top. It blocks walkers on the ground like any wall; stairs (any
//   connector) whose front edge touches it lead up. Soldiers, archers and the hero stand on it; an archer or hero on it
//   shoots over walls (GameAuthority.Projectiles.cs). Only finished segments carry walkers.
// - Stone stairs ("Steintreppe", way kind "stairs"): a connector whose landing beyond its front edge may also be a wall
//   walk or simply higher ground (a cliff edge, up to StairsRules.MaxRise over its length): short and steep, unlike a ramp.
// - Stone ramp (way kind "ramp", style "stone"): a narrower, steeper ramp (RampRules.MaxGradeOf).
// - Levelling ("Planieren", way kind "level"): a rectangle flattened, raised or lowered by a construction site (a pad
//   TerrainEdit, LevelToolRules).
// WayIndex answers "where am I standing" quickly for units (their height on walls and stairs, path speed) from a
// BuildingStore; it rebuilds itself when the store changes.

/// <summary>0.37: the "way" part of a building type (data/buildings.json "way").</summary>
public sealed class WayDef
{
    /// <summary>"path", "walkway", "passage" (0.40: stone gate and tower, walls' walkways run on across them), "stairs", "ramp" or "level".</summary>
    public string Kind { get; set; }
    /// <summary>Path: speed factor of walkers on it (default 1.25).</summary>
    public float Speed { get; set; }
    /// <summary>Ramp: "stone" (steeper, narrower, a stone surface) or null (earth).</summary>
    public string Style { get; set; }
    /// <summary>Walkway: height of the deck above the segment's floor (default LevelRules.Height, so wooden stairs fit).</summary>
    public float Deck { get; set; }
    /// <summary>Short German help text shown under the cards while the tool is chosen.</summary>
    public string Help { get; set; }
}

/// <summary>0.37: kinds and numbers of the "Wege und Ebenen" tab.</summary>
public static class WayRules
{
    /// <summary>Category key of the tab (data) and its label.</summary>
    public const string Category = "Wege", TabLabel = "Wege und Ebenen";
    public const string KindPath = "path", KindWalkway = "walkway", KindPassage = "passage", KindStairs = "stairs", KindRamp = "ramp", KindLevel = "level";
    public const string Path = "building.path", WallWalk = "building.wall_walk", StoneStairs = "building.stone_stairs",
        StoneRamp = "building.stone_ramp", LevelSite = "building.level_site";
    public const string StyleStone = "stone";
    public const float DefaultPathSpeed = 1.25f;
    /// <summary>Fastest path factor allowed in the data (the server's movement check allows this much more).</summary>
    public const float MaxPathSpeed = 1.5f;

    public static string KindOf(BuildingDef def) => def?.Way?.Kind ?? (def?.Id == RampRules.SiteDef ? KindRamp : null);
    public static bool IsPath(BuildingDef def) => def?.Way?.Kind == KindPath;
    public static bool IsPath(string defId) => IsPath(BuildingDatabase.Get(defId));
    public static bool IsWalkway(BuildingDef def) => def?.Way?.Kind == KindWalkway;
    public static bool IsWalkway(string defId) => IsWalkway(BuildingDatabase.Get(defId));
    /// <summary>0.40: a stone gate or tower: the walkway of the walls beside it runs on over or through it at the same deck height.</summary>
    public static bool IsPassage(BuildingDef def) => def?.Way?.Kind == KindPassage;
    /// <summary>Stairs that may also land on a wall walk or higher ground (stone stairs).</summary>
    public static bool IsFreeStairs(BuildingDef def) => def?.Way?.Kind == KindStairs && LevelRules.IsConnector(def);
    public static bool IsLevelSite(BuildingDef def) => def?.Way?.Kind == KindLevel;
    public static bool IsLevelSite(string defId) => IsLevelSite(BuildingDatabase.Get(defId));
    /// <summary>Line tools (drawn like a wall): walls and paths.</summary>
    public static bool IsLine(BuildingDef def) => DefenseRules.IsWall(def) || IsPath(def) || PierRules.IsPier(def); // 0.40: piers
    /// <summary>0.40: line tools with a width (PathLines.Cells): paths and piers.</summary>
    public static bool IsStrip(BuildingDef def) => IsPath(def) || PierRules.IsPier(def);

    /// <summary>Speed factor of a path type (1 for other buildings).</summary>
    public static float PathSpeed(BuildingDef def) =>
        !IsPath(def) ? 1f : def.Way.Speed > 0f ? Math.Clamp(def.Way.Speed, 1f, MaxPathSpeed) : DefaultPathSpeed;

    /// <summary>Deck height of a walkway type above its floor.</summary>
    public static float Deck(BuildingDef def) => def?.Way?.Deck > 0f ? Math.Clamp(def.Way.Deck, 1f, 6f) : LevelRules.Height;

    /// <summary>Help text of a tool (the data's "help", else a built-in line; null for other buildings).</summary>
    public static string HelpOf(BuildingDef def)
    {
        if (!string.IsNullOrWhiteSpace(def?.Way?.Help)) return def.Way.Help;
        switch (def?.Way?.Kind)
        {
            case KindPath: return TextHelpPath;
            case PierRules.Kind: return PierRules.TextHelp; // 0.40
            case KindLevel: return TextHelpLevel;
            case KindWalkway: return TextHelpWalkway;
            case KindStairs: return TextHelpStoneStairs;
            case KindRamp: return def.Way.Style == StyleStone ? TextHelpStoneRamp : TextHelpRamp;
        }
        if (def?.Id == RampRules.SiteDef) return TextHelpRamp;
        if (LevelRules.IsPlatform(def)) return TextHelpPlatform;
        if (LevelRules.IsConnector(def)) return TextHelpWoodStairs;
        return null;
    }

    public const string TextHelpRamp = "Erdrampe: zwei Klicks – unten den Fuß, oben das Ende. Höchstens 50 % Steigung, bis 60 m lang, 4 m breit.\nGrün = möglich, Gelb = steil, Rot = geht nicht. Ausgegrabenes Gestein kommt als Stein ins Lager.";
    public const string TextHelpPlatform = "Holzplattform: ein Boden eine Ebene (2,6 m) über dem Grund. Darauf kannst du bauen, darunter bleibt Platz.\nHinauf kommst du mit einer Holztreppe, deren oberes Ende an die Plattform stößt.";
    public const string TextHelpWoodStairs = "Holztreppe: 2,6 m hinauf auf eine Plattform oder eine Steinmauer.\nDas obere Ende (vorne) muss an die Plattform oder die Mauer stoßen. R dreht.";
    public const string TextHelpPath = "Weg: Linksklick halten und eine Linie ziehen. Wer auf dem Weg geht, ist schneller (+25 %).\nAuch über Hänge, die man begehen kann. 1 Stein pro Meter.";
    public const string TextHelpStoneRamp = "Steinrampe: zwei Klicks – unten den Fuß, oben das Ende. Steiler als die Erdrampe: höchstens 70 % Steigung, 3 m breit.\nKostet Stein und Holz; Grün = möglich, Gelb = steil, Rot = geht nicht.";
    public const string TextHelpStoneStairs = "Steintreppe: kurz und steil (bis 125 %), 2 × 6 m. Das obere Ende (vorne, R dreht) muss an eine Geländekante,\neine Steinmauer oder eine Plattform stoßen. Die Vorschau zeigt Höhe unten, oben und den Anstieg.";
    public const string TextHelpWalkway = "Steinmauer: Linksklick halten und eine Linie ziehen. Oben (2,6 m) gehen und stehen Held, Soldaten und Bogenschützen, auch über\nSteintore und durch Steintürme. Hinauf über eine Holz- oder Steintreppe an der Mauer. Ersetzt Palisaden.";
    public const string TextHelpLevel = "Planieren: zwei Klicks für zwei Ecken (2–32 m). R wechselt: Einebnen / Anheben +1 m / Absenken −1 m.\nHöchstens 2,5 m Unterschied, keine Gebäude, Bäume oder Felsen in der Fläche. Arbeiter erledigen die Erdarbeit.";
}

/// <summary>0.37: the top of a walkable wall (way kind "walkway").</summary>
public static class WalkwayRules
{
    /// <summary>The deck reaches this far (m) beyond a segment's footprint, so diagonal joints (touching corners) can be walked.</summary>
    public const double Margin = 0.2;

    /// <summary>Deck height of a walkway segment: its floor (highest ground point, as the view places walls) plus the deck height.</summary>
    public static float Top(Building b, BuildingDef def, Func<double, double, float> groundAt) =>
        Foundations.Floor(b.GetFootprint(def), groundAt) + WayRules.Deck(def);

    /// <summary>True if the building carries walkers on its deck (finished; level 0): a wall, 0.40 also a stone tower or a stone gate (not turned by 45°).</summary>
    public static bool Carries(Building b, BuildingDef def) =>
        b != null && b.Construction == null && b.Level == 0 && (WayRules.IsWalkway(def) || WayRules.IsPassage(def) && !BuildAngle.Diagonal(b.Rotation));

    /// <summary>0.40: people walk below the deck too (a gate): the position alone does not tell the height there.</summary>
    public static bool OpenBelow(BuildingDef def) => WayRules.IsPassage(def) && DefenseRules.IsGate(def);
}

/// <summary>0.37: where stairs end at the top.</summary>
public static class StairsRules
{
    /// <summary>Free stairs: the ground beyond the front must lie at least this much above the bottom.</summary>
    public const float MinRise = 0.8f;
    /// <summary>Free stairs: steepest rise per metre of the flight (LevelRules.MaxStep per half-metre lattice step leaves room).</summary>
    public const float MaxGrade = 1.25f;

    public const string TextNoTop = "Oben ist kein höherer Boden, keine Plattform und keine Steinmauer";
    public const string TextTooHigh = "Zu hoch für die Treppe (höchstens {0:0.0} m)";

    /// <summary>Kind of landing: a platform, a wall walk, higher ground, or none.</summary>
    public enum LandingKind { None, Platform, Walkway, Ground }

    /// <summary>The landing of stairs: its height, level and kind.</summary>
    public readonly record struct Landing(float Top, int Level, LandingKind Kind);

    /// <summary>
    /// The landing beyond the stairs' front edge: a platform on its ConnectsTo level, else (0.37) a wall walk (finished
    /// only when <paramref name="finishedOnly"/>), else for free stairs the higher ground there. Kind None: no landing.
    /// </summary>
    public static Landing LandingOf(BuildingStore store, Building stairs, BuildingDef def, Func<double, double, float> groundAt, float bottom, bool finishedOnly = true)
    {
        var f = stairs.GetFootprint(def);
        int to = def?.ConnectsTo ?? stairs.Level + 1;
        foreach (var (cx, cz) in LevelRules.CellsBeyondFront(f, stairs.Rotation))
        {
            var pf = LevelRules.PlatformAt(store, to, cx, cz);
            if (pf != null) return new Landing(LevelRules.FloorOf(pf, BuildingDatabase.Get(pf.Def), groundAt), to, LandingKind.Platform);
        }
        if (store != null && stairs.Level == 0)
        {
            foreach (var (cx, cz) in LevelRules.CellsBeyondFront(f, stairs.Rotation))
            {
                var w = WalkwayCell(store, cx, cz, finishedOnly);
                if (w != null) return new Landing(WalkwayRules.Top(w, BuildingDatabase.Get(w.Def), groundAt), 1, LandingKind.Walkway);
            }
        }
        if (WayRules.IsFreeStairs(def) && stairs.Level == 0)
        {
            var (fx, fz) = LevelRules.Front(stairs.Rotation);
            double tx = f.CenterX + fx * (f.W * 0.5 + 0.5), tz = f.CenterZ + fz * (f.D * 0.5 + 0.5);
            float top = Math.Max(groundAt(tx, tz), 0f);
            if (top - bottom >= MinRise) return new Landing(top, 0, LandingKind.Ground);
        }
        return new Landing(bottom + LevelRules.Height, to, LandingKind.None);
    }

    /// <summary>Length of the flight (m along its rise).</summary>
    public static double Run(Footprint f, int rotation) => (((rotation % 4) + 4) % 4) % 2 == 0 ? f.D : f.W;

    /// <summary>Highest rise free stairs of this footprint may climb.</summary>
    public static float MaxRise(Footprint f, int rotation) => (float)(Run(f, rotation) * MaxGrade);

    [ThreadStatic] static List<Building> _cellNear;

    /// <summary>The walkway segment (any or only finished) covering cell (x, z), or null.</summary>
    public static Building WalkwayCell(BuildingStore store, int x, int z, bool finishedOnly)
    {
        if (store == null) return null;
        var near = _cellNear ??= new List<Building>();
        store.Near(x + 0.5, z + 0.5, 0.5, near); // own list: callers may be iterating LevelRules.NearList
        foreach (var b in near)
        {
            var def = BuildingDatabase.Get(b.Def);
            if (!WayRules.IsWalkway(def) || b.Level != 0 || (finishedOnly && b.Construction != null)) continue;
            var f = b.GetFootprint(def);
            if (x >= f.X0 && x < f.X1 && z >= f.Z0 && z < f.Z1) return b;
        }
        return null;
    }

    /// <summary>
    /// Placement problem of the landing of stairs (null = fine): Holztreppe need a platform or a wall walk (planned
    /// ones count), stone stairs also higher ground of at least MinRise and at most MaxRise.
    /// </summary>
    public static string LandingProblem(BuildingDef def, Footprint f, int rotation, int level, BuildingStore buildings, Func<double, double, float> groundAt)
    {
        var probe = new Building { Def = def.Id, X = f.X0, Z = f.Z0, Rotation = rotation, Level = level };
        float bottom = groundAt == null ? 0f : BottomOf(probe, def, groundAt);
        var landing = LandingOf(buildings, probe, def, groundAt ?? ((_, _) => 0f), bottom, finishedOnly: false);
        if (landing.Kind == LandingKind.None) return WayRules.IsFreeStairs(def) ? TextNoTop : LevelRules.TextNoLanding;
        if (WayRules.IsFreeStairs(def) && landing.Top - bottom > MaxRise(f, rotation) + 1e-3f)
            return string.Format(System.Globalization.CultureInfo.GetCultureInfo("de-DE"), TextTooHigh, MaxRise(f, rotation));
        return null;
    }

    /// <summary>Bottom of stairs: the ground at the middle of the back edge (plus its level).</summary>
    public static float BottomOf(Building stairs, BuildingDef def, Func<double, double, float> groundAt)
    {
        var f = stairs.GetFootprint(def);
        var (fx, fz) = LevelRules.Front(stairs.Rotation);
        double bx = f.CenterX - fx * f.W * 0.5, bz = f.CenterZ - fz * f.D * 0.5;
        return Math.Max(groundAt(bx, bz), 0f) + stairs.Level * LevelRules.Height;
    }
}

/// <summary>
/// 0.37: the levelling tool ("Planieren"): a rectangle of cells becomes one height (pad edit, PadRules) after its
/// construction site is worked off: the average ground (Einebnen), one metre above it (Anheben) or below (Absenken).
/// </summary>
public static class LevelToolRules
{
    /// <summary>0.42: up to 32 m a side (was 12: "far too small"); a longer drag stops at MaxSide from the first corner.</summary>
    public const int MinSide = 2, MaxSide = 32;
    /// <summary>Largest change of the ground anywhere in the rectangle (m).</summary>
    public const float MaxChange = 2.5f;
    /// <summary>Soft edge (m) around the rectangle.</summary>
    public const float Blend = 3f;
    /// <summary>Raise / lower step (m).</summary>
    public const float Step = 1f;

    public enum Mode { Flatten = 0, Raise = 1, Lower = 2 }

    public static readonly string[] ModeNames = { "Einebnen", "Anheben +1 m", "Absenken −1 m" };

    public const string TextTooSmall = "Zu klein (mindestens 2 × 2 m)";
    public const string TextTooBig = "Zu groß (höchstens 32 × 32 m)";
    public const string TextTooMuch = "Zu großer Höhenunterschied (höchstens 2,5 m pro Stelle)";
    public const string TextBuildings = "Gebäude in der Fläche oder am Rand";
    public const string TextNature = "Bäume oder Felsen in der Fläche";
    public const string TextWater = "Nicht im oder unter Wasser";
    public const string TextPlanned = "Hier wird schon gegraben oder planiert";
    public const string TextUseTool = "Planieren geht mit zwei Klicks für die Ecken";

    public static Mode Next(Mode m) => (Mode)(((int)m + 1) % 3);

    /// <summary>Cell rectangle spanned by two clicked points (both cells included); 0.42: at most MaxSide from the first one.</summary>
    public static (int X0, int Z0, int X1, int Z1) Cells(double ax, double az, double bx, double bz)
    {
        bx = Math.Clamp(bx, ax - (MaxSide - 1), ax + (MaxSide - 1));
        bz = Math.Clamp(bz, az - (MaxSide - 1), az + (MaxSide - 1));
        int x0 = (int)Math.Floor(Math.Min(ax, bx)), z0 = (int)Math.Floor(Math.Min(az, bz));
        int x1 = (int)Math.Floor(Math.Max(ax, bx)) + 1, z1 = (int)Math.Floor(Math.Max(az, bz)) + 1;
        return (x0, z0, x1, z1);
    }

    /// <summary>Average ground height over the rectangle (every half metre).</summary>
    public static float Average(int x0, int z0, int x1, int z1, Func<double, double, float> ground)
    {
        double sum = 0;
        int n = 0;
        for (double z = z0 + 0.25; z < z1; z += 0.5)
        for (double x = x0 + 0.25; x < x1; x += 0.5)
        {
            sum += ground(x, z);
            n++;
        }
        return n == 0 ? 0f : (float)(sum / n);
    }

    /// <summary>The planned pad for a rectangle between two points in a mode (not stored; Id/Site/Team set by the authority).</summary>
    public static TerrainEdit Make(double ax, double az, double bx, double bz, Mode mode, Func<double, double, float> ground)
    {
        var (x0, z0, x1, z1) = Cells(ax, az, bx, bz);
        float avg = Average(x0, z0, x1, z1, ground);
        float h = mode == Mode.Raise ? avg + Step : mode == Mode.Lower ? avg - Step : avg;
        h = (float)Math.Round(h * 10) / 10f;
        return new TerrainEdit { Kind = PadRules.Kind, X0 = x0, Z0 = z0, X1 = x1, Z1 = z1, H0 = h, H1 = h, Width = Blend };
    }

    /// <summary>Lowest and highest ground in the rectangle (every half metre).</summary>
    public static (float Lo, float Hi) Span(TerrainEdit e, Func<double, double, float> ground)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        for (double z = e.Z0; z <= e.Z1 + 1e-6; z += 0.5)
        for (double x = e.X0; x <= e.X1 + 1e-6; x += 0.5)
        {
            float h = ground(x, z);
            lo = Math.Min(lo, h);
            hi = Math.Max(hi, h);
        }
        return lo > hi ? (0f, 0f) : (lo, hi);
    }

    /// <summary>Shape problems (size, height change, water, planned edits) or null; buildings and nature: the caller.</summary>
    public static string ShapeProblem(TerrainEdit e, Func<double, double, float> ground, TerrainEditStore edits, float waterLevel = 0f)
    {
        double w = e.X1 - e.X0, d = e.Z1 - e.Z0;
        if (w < MinSide || d < MinSide) return TextTooSmall;
        if (w > MaxSide || d > MaxSide) return TextTooBig;
        if (!(e.H0 > waterLevel + BuildRules.LandMargin)) return TextWater;
        var (lo, hi) = Span(e, ground);
        if (e.H0 - lo > MaxChange + 1e-3f || hi - e.H0 > MaxChange + 1e-3f) return TextTooMuch;
        if (lo <= waterLevel + BuildRules.LandMargin) return TextWater;
        if (edits != null)
            foreach (var o in edits.All)
                if (!o.Done && Touches(o, e)) return TextPlanned;
        return null;
    }

    /// <summary>True if two edits' changed areas overlap.</summary>
    public static bool Touches(TerrainEdit a, TerrainEdit b)
    {
        var (ax0, az0, ax1, az1) = RampRules.Bounds(a);
        var (bx0, bz0, bx1, bz1) = RampRules.Bounds(b);
        return ax0 < bx1 && bx0 < ax1 && az0 < bz1 && bz0 < az1;
    }

    /// <summary>Origin cell of the 2×2 construction site: the rectangle's centre.</summary>
    public static (int X, int Z) SiteOrigin(TerrainEdit e, BuildingDef def)
    {
        double cx = (e.X0 + e.X1) * 0.5, cz = (e.Z0 + e.Z1) * 0.5;
        return ((int)Math.Floor(cx - (def?.SizeX ?? 2) * 0.5 + 0.5), (int)Math.Floor(cz - (def?.SizeZ ?? 2) * 0.5 + 0.5));
    }
}

/// <summary>
/// 0.37: quick answers about walkways, stairs and paths of a building store (units: height on walls and stairs, path
/// speed; shots from wall walks). Rebuilt when the store changes (Version: adds, upserts, finished sites, removals) or
/// the terrain does (the caller's terrain revision: decks and stair ends follow the ground). 0.38: no wall clock (was
/// "at least every second" by TickCount64); game logic depends on the simulation's own state only. Main thread only.
/// </summary>
public sealed class WayIndex
{
    readonly Dictionary<(int, int), float> _deck = new();
    /// <summary>0.40: decks of stone gates (people walk below them too).</summary>
    readonly Dictionary<(int, int), float> _over = new();
    /// <summary>0.40: deck heights by building (a wall line of hundreds is not measured again for every building placed).</summary>
    readonly Dictionary<long, (int X, int Z, string Def, float Top)> _tops = new();
    readonly Dictionary<(int, int), float> _path = new();
    readonly List<(Footprint F, int Rotation, float Bottom, float Top)> _stairs = new();
    BuildingStore _store;
    long _version = -1;
    long _terrain = long.MinValue;

    /// <summary>Walkway decks, stairs or paths exist (quick exit for callers).</summary>
    public bool Any => _deck.Count > 0 || _path.Count > 0 || _stairs.Count > 0;
    public bool AnyDeck => _deck.Count > 0;
    public int DeckCells => _deck.Count;
    /// <summary>0.40: gates with a deck exist.</summary>
    public bool AnyGate => _over.Count > 0;
    public int PathCells => _path.Count;
    /// <summary>Rebuilds so far (tests).</summary>
    public int Rebuilds { get; private set; }

    /// <summary>Rebuilds if the store changed (<paramref name="force"/>: now).</summary>
    public void Refresh(BuildingStore store, Func<double, double, float> ground, bool force = false) => Refresh(store, ground, 0, force);

    /// <summary>
    /// 0.38: rebuilds if the store's <see cref="BuildingStore.Version"/> or <paramref name="terrainRevision"/>
    /// (TerrainEditStore.Revision of the ground used) changed (<paramref name="force"/>: now).
    /// </summary>
    public void Refresh(BuildingStore store, Func<double, double, float> ground, long terrainRevision, bool force = false)
    {
        if (!force && ReferenceEquals(store, _store) && store != null && store.Version == _version && terrainRevision == _terrain) return;
        if (force || !ReferenceEquals(store, _store) || terrainRevision != _terrain || _tops.Count > 2 * (store?.All.Count ?? 0) + 64) _tops.Clear();
        _store = store;
        _version = store?.Version ?? -1;
        _terrain = terrainRevision;
        Rebuilds++;
        _deck.Clear();
        _over.Clear();
        _path.Clear();
        _stairs.Clear();
        if (store == null || ground == null) return;
        foreach (var b in store.All)
        {
            if (b.Construction != null) continue;
            var def = BuildingDatabase.Get(b.Def);
            if (def == null) continue;
            if (WalkwayRules.Carries(b, def))
            {
                if (!_tops.TryGetValue(b.Id, out var t) || t.X != b.X || t.Z != b.Z || t.Def != b.Def)
                    _tops[b.Id] = t = (b.X, b.Z, b.Def, WalkwayRules.Top(b, def, ground));
                var cells = WalkwayRules.OpenBelow(def) ? _over : _deck;
                foreach (var c in b.GetFootprint(def).Cells()) cells[c] = t.Top;
            }
            else if (WayRules.IsPath(def) && b.Level == 0)
            {
                float s = WayRules.PathSpeed(def);
                foreach (var c in b.GetFootprint(def).Cells()) _path[c] = s;
            }
            else if (LevelRules.IsConnector(def) && b.Level == 0)
            {
                var (bottom, top) = LevelRules.StairEnds(store, b, def, ground);
                _stairs.Add((b.GetFootprint(def), b.Rotation, bottom, top));
            }
        }
    }

    /// <summary>Deck height of a wall walk at (x, z) (within WalkwayRules.Margin of a finished segment), or null.</summary>
    public float? Deck(double x, double z)
    {
        if (_deck.Count == 0) return null;
        double m = WalkwayRules.Margin;
        int x0 = (int)Math.Floor(x - m), x1 = (int)Math.Floor(x + m), z0 = (int)Math.Floor(z - m), z1 = (int)Math.Floor(z + m);
        float? best = null;
        double bestD = double.MaxValue;
        for (int cz = z0; cz <= z1; cz++)
        for (int cx = x0; cx <= x1; cx++)
        {
            if (!_deck.TryGetValue((cx, cz), out float top)) continue;
            double dx = Math.Max(Math.Max(cx - x, 0), x - (cx + 1)), dz = Math.Max(Math.Max(cz - z, 0), z - (cz + 1));
            double d = Math.Sqrt(dx * dx + dz * dz);
            if (d > m || d > bestD + 1e-9 || (Math.Abs(d - bestD) < 1e-9 && best >= top)) continue;
            bestD = d;
            best = top;
        }
        return best;
    }

    /// <summary>0.40: deck of a stone gate over (x, z), or null.</summary>
    public float? OverGate(double x, double z) =>
        _over.Count > 0 && _over.TryGetValue(((int)Math.Floor(x), (int)Math.Floor(z)), out float top) ? top : null;

    /// <summary>True if (x, z) lies on a finished wall walk; 0.40: over a gate only for someone who is <paramref name="up"/>.</summary>
    public bool OnWalkway(double x, double z, bool up = false) => (up && OverGate(x, z) != null) || Deck(x, z) != null;

    /// <summary>
    /// 0.40: whether someone at (x, z) who was <paramref name="up"/> a moment ago still is: over or under a gate nothing
    /// changes (it is entered from the walls at deck height or from the ground), elsewhere the position tells.
    /// </summary>
    public bool StaysUp(double x, double z, bool up) => Any && (OverGate(x, z) != null ? up : Elevated(x, z) != null);

    /// <summary>
    /// Height of a unit standing at (x, z) on a structure: a wall walk's deck or the slope of stairs; null = on the ground.
    /// (Units cannot stand inside a wall's footprint on the ground, so the position alone tells; over a gate 0.40
    /// <paramref name="up"/> does, see <see cref="StaysUp"/>.)
    /// </summary>
    public float? Elevated(double x, double z, bool up = false)
    {
        if (OverGate(x, z) is { } over) return up ? over : null;
        if (Deck(x, z) is { } deck) return deck;
        foreach (var (f, rot, bottom, top) in _stairs)
            if (f.Contains(x, z)) return (float)(bottom + (top - bottom) * LevelRules.StairProgress(f, rot, x, z));
        return null;
    }

    /// <summary>Speed factor of a walker at (x, z): a path's factor, else 1.</summary>
    public float PathFactor(double x, double z) =>
        _path.Count > 0 && _path.TryGetValue(((int)Math.Floor(x), (int)Math.Floor(z)), out float s) ? s : 1f;
}
