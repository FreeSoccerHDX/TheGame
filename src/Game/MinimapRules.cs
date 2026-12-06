using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Game;

// 0.33 corner minimap ("Minikarte") and the waypoint list ("Wegpunkte"): the Godot-free rules (CoreTests).
// The minimap (src/UI/Minimap.cs) sits in the right HUD column below the compass. It shows the terrain of the big map,
// the own hero in the middle, other players, the own buildings, enemies nearby and the waypoints, ONLY from what this
// game already knows (on a client: the interest areas the server sends; waypoints: the player's own view store, which
// the server fills by the sharing rule). North up, or turned with the camera (option). No minimap underground.

/// <summary>Zoom steps, the turn and the screen transform of the minimap.</summary>
public static class MinimapRules
{
    /// <summary>Zoom steps in metres per pixel (index 0 = closest).</summary>
    public static readonly IReadOnlyList<float> ZoomSteps = new[] { 0.75f, 1f, 1.5f, 2f, 3f, 4f, 6f };
    public const float DefaultMetresPerPixel = 2f;
    /// <summary>Redraws per second (the hero arrow moves smoothly enough, the cost stays tiny).</summary>
    public const double RedrawHz = 8;
    /// <summary>Side length in HUD pixels: about a fifth of the HUD height, 120..210 (0.33 N2: 120 instead of 140, so the
    /// right HUD column still has room for the event card on very small HUDs, e.g. 1280×720 with the UI at 125 %).</summary>
    public const float MinSize = 120f, MaxSize = 210f;

    public static float Size(float hudHeight) => float.IsFinite(hudHeight) ? Math.Clamp(MathF.Round(hudHeight * 0.21f), MinSize, MaxSize) : MinSize;

    /// <summary>The nearest zoom step to a saved value (unknown/broken values = the default).</summary>
    public static int StepOf(float metresPerPixel)
    {
        if (!float.IsFinite(metresPerPixel) || metresPerPixel <= 0) metresPerPixel = DefaultMetresPerPixel;
        int best = 0;
        for (int i = 1; i < ZoomSteps.Count; i++)
            if (Math.Abs(ZoomSteps[i] - metresPerPixel) < Math.Abs(ZoomSteps[best] - metresPerPixel)) best = i;
        return best;
    }

    /// <summary>Snaps a saved zoom to a step.</summary>
    public static float Clean(float metresPerPixel) => ZoomSteps[StepOf(metresPerPixel)];

    /// <summary>One step closer (<paramref name="closer"/>) or farther, clamped to the steps.</summary>
    public static float Zoom(float metresPerPixel, bool closer) =>
        ZoomSteps[Math.Clamp(StepOf(metresPerPixel) + (closer ? -1 : 1), 0, ZoomSteps.Count - 1)];

    /// <summary>The turn of the map: 0 = north up, else the camera yaw (what the camera looks at is up).</summary>
    public static float Turn(bool northUp, float cameraYaw) => northUp || !float.IsFinite(cameraYaw) ? 0f : cameraYaw;

    /// <summary>
    /// World offset (dx, dz from the centre, metres; north = −Z) → pixel offset from the map centre, turned by
    /// <paramref name="turn"/> (same sense as the compass: north points to (sin turn, −cos turn)).
    /// </summary>
    public static (float X, float Y) ToMap(double dx, double dz, float metresPerPixel, float turn)
    {
        float x = (float)(dx / metresPerPixel), y = (float)(dz / metresPerPixel);
        float c = MathF.Cos(turn), s = MathF.Sin(turn);
        return (x * c - y * s, x * s + y * c);
    }

    /// <summary>Inverse of <see cref="ToMap"/>: pixel offset from the centre → world offset.</summary>
    public static (double Dx, double Dz) ToWorld(float px, float py, float metresPerPixel, float turn)
    {
        float c = MathF.Cos(turn), s = MathF.Sin(turn);
        float x = px * c + py * s, y = -px * s + py * c;
        return (x * metresPerPixel, y * metresPerPixel);
    }

    /// <summary>Facing of an arrow on the turned map (facing 0 = north).</summary>
    public static float ArrowFacing(float facing, float turn) => facing - turn;

    /// <summary>Is the minimap shown? Off by option, in the menu, underground (like the big map) and while the big map is open.</summary>
    public static bool Shown(bool option, bool playing, bool underground, bool bigMapOpen) => option && playing && !underground && !bigMapOpen;

    /// <summary>Within the square map of side <paramref name="size"/> (pixel offset from the centre, with a margin)?</summary>
    public static bool Inside(float px, float py, float size, float margin = 0f) =>
        Math.Abs(px) <= size * 0.5f + margin && Math.Abs(py) <= size * 0.5f + margin;

    /// <summary>A point outside the map moved onto its rim (inset <paramref name="inset"/> px), keeping the direction.</summary>
    public static (float X, float Y) OnRim(float px, float py, float size, float inset)
    {
        float half = size * 0.5f - inset;
        float m = Math.Max(Math.Abs(px), Math.Abs(py));
        if (m <= half || m < 1e-4f) return (px, py);
        return (px * half / m, py * half / m);
    }

    /// <summary>German tooltip of the minimap.</summary>
    public static string Tooltip(string toggleKey, string mapKey) =>
        $"Minikarte\nKlick: große Karte ({mapKey}) an dieser Stelle öffnen\nMausrad oder + / −: zoomen\nN-Knopf: nach Norden ausrichten oder mit der Kamera drehen\n{toggleKey}: Minikarte ein- und ausblenden\n"
        + "Dunkelgrüne Punkte: Bäume · graue Punkte: Felsen\nGebäude in Teamfarbe: eigene weiß umrandet, Verbündete grün, Feinde rot\nNPC-Siedlungen in der Farbe ihres Volkes"; // 0.33 (N2): legend
}

/// <summary>How a building is shown on the minimap (fill = team colour; the outline tells whose it is).</summary>
public enum MinimapBuildingKind
{
    /// <summary>The local player's team: white outline.</summary>
    Own,
    /// <summary>A clan in alliance with the local team: green outline.</summary>
    Ally,
    /// <summary>Another team (the default for other clans): dark outline.</summary>
    Foreign,
    /// <summary>A clan at war with the local team: red outline.</summary>
    Enemy,
}

/// <summary>
/// 0.33 (N2): what the minimap shows besides the terrain – forest and rocks (baked per map chunk, src/UI/MinimapNodes.cs),
/// the buildings of all teams and the NPC settlements (like the big map), and the room of the right HUD column.
/// </summary>
public static class MinimapContentRules
{
    /// <summary>Finest to coarsest map level with forest and rock dots (2^lod metres per pixel: 1, 2, 4 m = every zoom step).</summary>
    public const int NodeMaxLod = 2;
    /// <summary>Felled, regrown or mined nodes are baked again at most this often (seconds; dirty chunks wait for the next turn).</summary>
    public const double RefreshSeconds = 2.0;
    /// <summary>Nodes this far (metres) outside a chunk still reach into it with their dot.</summary>
    public const double NodeMargin = 4.0;

    /// <summary>The generator's tree of a cell is shown: never felled and no planted tree in the cell.</summary>
    public static bool NaturalTreeShown(ResourceState s) => !ForestryRules.HidesNatural(s);

    /// <summary>A planted (or wild regrown) tree in the cell: 0 = none (or felled), 1 = sapling, 2 = grown tree.</summary>
    public static int PlantedTree(ResourceState s) => s?.Plant == null || s.Status == NodeStatus.Depleted ? 0 : s.Plant.Grown ? 2 : 1;

    /// <summary>A rock is shown until it is used up (partly mined rocks stay).</summary>
    public static bool RockShown(ResourceState s) => s == null || s.Status != NodeStatus.Depleted;

    /// <summary>Size of a map chunk of <paramref name="chunkPx"/> pixels at level <paramref name="lod"/> in metres.</summary>
    public static double ChunkMetres(int chunkPx, int lod) => chunkPx * (double)(1 << lod);

    /// <summary>The chunks (level 0..<see cref="NodeMaxLod"/>) that overlap a world rectangle (a changed node with its margin).</summary>
    public static List<(int Lod, int X, int Z)> ChunksTouching(double x0, double z0, double x1, double z1, int chunkPx)
    {
        var list = new List<(int, int, int)>();
        if (!double.IsFinite(x0) || !double.IsFinite(z0) || !double.IsFinite(x1) || !double.IsFinite(z1) || chunkPx <= 0) return list;
        for (int lod = 0; lod <= NodeMaxLod; lod++)
        {
            double size = ChunkMetres(chunkPx, lod);
            int cx0 = (int)Math.Floor(x0 / size), cx1 = (int)Math.Floor(x1 / size);
            int cz0 = (int)Math.Floor(z0 / size), cz1 = (int)Math.Floor(z1 / size);
            for (int cz = cz0; cz <= cz1; cz++)
                for (int cx = cx0; cx <= cx1; cx++)
                    list.Add((lod, cx, cz));
        }
        return list;
    }

    /// <summary>The world rectangle a changed node touches (its grid cell plus <see cref="NodeMargin"/>).</summary>
    public static (double X0, double Z0, double X1, double Z1) NodeRect(ResourceId id) =>
        (id.CellX - NodeMargin, id.CellZ - NodeMargin, id.CellX + id.Grid + NodeMargin, id.CellZ + id.Grid + NodeMargin);

    /// <summary>Time for the next bake of the dirty chunks?</summary>
    public static bool RefreshDue(double now, double last, int dirty) => dirty > 0 && now - last >= RefreshSeconds;

    /// <summary>Crown radius of a tree on the minimap (metres; scale 0.7..1.3).</summary>
    public static float TreeRadius(float scale) => 1.4f * Math.Clamp(float.IsFinite(scale) ? scale : 1f, 0.3f, 2f);

    /// <summary>Radius of a rock on the minimap (metres; scale 0.35..2.6).</summary>
    public static float RockRadius(float scale) => Math.Max(0.8f, 0.9f * Math.Clamp(float.IsFinite(scale) ? scale : 1f, 0.2f, 3f));

    /// <summary>
    /// Paints a round dot into an RGBA8 square of <paramref name="side"/> pixels (pixel centres at i + 0.5), soft at the
    /// rim, alpha-blended over what is there. A dot smaller than a pixel still colours its pixel (with its alpha scaled by
    /// its area, at least a third). Returns false when the dot lies wholly outside.
    /// </summary>
    public static bool Stamp(byte[] rgba, int side, float px, float py, float radius, float r, float g, float b, float a)
    {
        if (rgba == null || side <= 0 || rgba.Length < side * side * 4 || !float.IsFinite(px) || !float.IsFinite(py) || a <= 0f) return false;
        radius = Math.Max(0f, radius);
        int i0 = (int)Math.Floor(px - radius - 0.5f), i1 = (int)Math.Floor(px + radius + 0.5f);
        int j0 = (int)Math.Floor(py - radius - 0.5f), j1 = (int)Math.Floor(py + radius + 0.5f);
        if (i1 < 0 || j1 < 0 || i0 >= side || j0 >= side) return false;
        bool any = false;
        if (radius < 0.7f)
        {
            int i = (int)Math.Floor(px), j = (int)Math.Floor(py);
            if (i < 0 || j < 0 || i >= side || j >= side) return false;
            float cover = Math.Clamp(radius * radius * MathF.PI, 0.34f, 1f);
            Blend(rgba, (j * side + i) * 4, r, g, b, a * cover);
            return true;
        }
        for (int j = Math.Max(0, j0); j <= Math.Min(side - 1, j1); j++)
            for (int i = Math.Max(0, i0); i <= Math.Min(side - 1, i1); i++)
            {
                float dx = i + 0.5f - px, dy = j + 0.5f - py;
                float d = MathF.Sqrt(dx * dx + dy * dy);
                float cover = Math.Clamp(radius + 0.5f - d, 0f, 1f);
                if (cover <= 0f) continue;
                Blend(rgba, (j * side + i) * 4, r, g, b, a * cover);
                any = true;
            }
        return any;
    }

    static void Blend(byte[] p, int at, float r, float g, float b, float a)
    {
        float ea = p[at + 3] / 255f;
        float oa = a + ea * (1f - a);
        if (oa <= 0f) return;
        p[at] = ToByte((r * a + p[at] / 255f * ea * (1f - a)) / oa);
        p[at + 1] = ToByte((g * a + p[at + 1] / 255f * ea * (1f - a)) / oa);
        p[at + 2] = ToByte((b * a + p[at + 2] / 255f * ea * (1f - a)) / oa);
        p[at + 3] = ToByte(oa);
    }

    static byte ToByte(float v) => (byte)Math.Clamp((int)(v * 255f + 0.5f), 0, 255);

    /// <summary>Whose building it is for the outline: own team, allied clan, clan at war, any other team.</summary>
    public static MinimapBuildingKind BuildingKind(int buildingTeam, int localTeam, DiplomacyStance stance)
    {
        int team = buildingTeam > 0 ? buildingTeam : VillageRules.DefaultTeam;
        int local = localTeam > 0 ? localTeam : VillageRules.DefaultTeam;
        if (team == local) return MinimapBuildingKind.Own;
        return stance switch
        {
            DiplomacyStance.Alliance => MinimapBuildingKind.Ally,
            DiplomacyStance.War => MinimapBuildingKind.Enemy,
            _ => MinimapBuildingKind.Foreign,
        };
    }

    // ---------------------------------------------------------------- the right HUD column (src/UI/HudColumn.cs)

    /// <summary>Room kept free under the right HUD column (HUD pixels): the key help line, the pickup feed's anchor and
    /// one row of it, so a tall event card never covers the newest pickup or notice.</summary>
    public const float ColumnBottomReserve = 120f;
    /// <summary>The pickup feed (bottom right) is anchored this far above the bottom edge (Hud.FeedBottom).</summary>
    public const float FeedBottom = 64f;

    /// <summary>
    /// Highest the event card may be: from its top down to the reserve at the bottom, at least <paramref name="minHeight"/>.
    /// </summary>
    public static float EventsMaxHeight(float screenHeight, float eventsTop, float minHeight) =>
        Math.Max(minHeight, screenHeight - eventsTop - ColumnBottomReserve);

    /// <summary>Height the pickup feed may use above its anchor without reaching into the column (+ 10 px gap); ∞ = no limit.</summary>
    public static float FeedRoom(float screenHeight, float columnBottom) =>
        columnBottom > 0 ? Math.Max(0f, screenHeight - FeedBottom - columnBottom - 10f) : float.PositiveInfinity;
}

/// <summary>One row of the waypoint list: the waypoint, its distance and direction from the hero, and what the player may do.</summary>
public sealed record WaypointListEntry(Waypoint Waypoint, double Distance, string Direction, bool Own, bool CanEdit, bool CanDelete);

/// <summary>0.33: the list of visible waypoints, the compass target ("Ziel") and the colour of a post's pennant.</summary>
public static class WaypointListRules
{
    /// <summary>The target counts as reached within this distance (metres): it is cleared with a message.</summary>
    public const double ArrivedWithin = 6;
    /// <summary>Colour index of a neutral pennant (a post whose waypoint the viewer may not see: private or not shared).</summary>
    public const int NeutralFlag = -1;

    public const string TextEmpty = "Du kennst noch keine Wegpunkte.\nBaue einen „Wegpunkt“ (Baumenü „Wege“) oder setze einen mit Umschalt + Klick auf der Karte (M).";
    public const string TextPrivatePost = "Ein Wegpunkt-Pfosten. Sein Wegpunkt ist nicht mit dir geteilt.";

    /// <summary>
    /// The rows of the list: every waypoint of the player's view (= what the server shares with it), nearest first,
    /// then by name. Delete only for an editable waypoint set on the map (built ones go with their post).
    /// </summary>
    public static List<WaypointListEntry> Entries(IEnumerable<Waypoint> view, double heroX, double heroZ, string me, Func<Waypoint, bool> canEdit)
    {
        var list = new List<WaypointListEntry>();
        foreach (var w in view ?? Enumerable.Empty<Waypoint>())
        {
            if (w == null) continue;
            double dx = w.X - heroX, dz = w.Z - heroZ;
            bool edit = canEdit?.Invoke(w) ?? (!string.IsNullOrEmpty(me) && w.Owner == me);
            list.Add(new WaypointListEntry(w, Math.Sqrt(dx * dx + dz * dz), WaypointRules.Direction(dx, dz), !string.IsNullOrEmpty(me) && w.Owner == me, edit, edit && w.Building == 0));
        }
        list.Sort((a, b) =>
        {
            int c = a.Distance.CompareTo(b.Distance);
            if (c != 0) return c;
            c = string.Compare(a.Waypoint.Name, b.Waypoint.Name, StringComparison.CurrentCultureIgnoreCase);
            return c != 0 ? c : a.Waypoint.Id.CompareTo(b.Waypoint.Id);
        });
        return list;
    }

    /// <summary>
    /// The pennant of a marker post: the colour of its waypoint when the viewer's view has it, else neutral – so a
    /// private post never shows its colour (nor its name) to others.
    /// </summary>
    public static int FlagColor(Waypoint visible) => visible == null ? NeutralFlag : WaypointRules.CleanColor(visible.Color);

    /// <summary>The target is still valid: it is in the view (removed or no longer shared = cleared).</summary>
    public static bool TargetValid(long target, Func<long, Waypoint> view) => target > 0 && view?.Invoke(target) != null;

    /// <summary>"Ziel: Lager Nord · 120 m NO" for the line below the minimap.</summary>
    public static string TargetText(Waypoint w, double distance, string direction) =>
        w == null ? "" : $"Ziel: {w.Name} · {Math.Round(distance):0} m {direction}";

    /// <summary>One line of the list for tests and the log: "Lager Nord (Lager, Alle) · 12 m NO".</summary>
    public static string Line(WaypointListEntry e) => e == null ? "" : $"{WaypointRules.Describe(e.Waypoint, e.Distance)} {e.Direction}";
}
