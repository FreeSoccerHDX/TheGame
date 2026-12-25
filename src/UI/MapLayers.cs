using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// What a map layer needs to draw itself (0.13): the canvas to draw on, the world and session of the game,
/// and the view (centre and metres per pixel; north = −Z is up). Coordinates are world metres.
/// </summary>
public sealed class MapDrawContext
{
    public Control Canvas;
    public WorldView World;
    public WorldSession Session;
    public MapTerrain Terrain;
    /// <summary>Team of the local player (own workers and buildings).</summary>
    public int LocalTeam = VillageRules.LocalTeam;
    public double CenterX, CenterZ;
    public float MetresPerPixel = 4f;
    public Vector2 Size;
    /// <summary>True for the small corner map (fewer labels).</summary>
    public bool Compact;

    /// <summary>0.49: the names of this picture (null: a map without names).</summary>
    public MapLabels Labels;

    /// <summary>
    /// 0.49: a name beside a marker with <paramref name="radius"/> pixels. The map draws all of them last, without overlaps:
    /// the higher <paramref name="priority"/> stays, the others show when the mouse is on their marker. None on the corner map.
    /// </summary>
    public void Label(string text, Vector2 at, float radius, Color color, int priority = 1)
    {
        if (!Compact) Labels?.Add(Canvas.GetThemeDefaultFont(), text, at, radius, color, priority);
    }

    public float PixelsPerMetre => 1f / MetresPerPixel;

    public Vector2 ToScreen(double x, double z) =>
        new((float)((x - CenterX) / MetresPerPixel) + Size.X * 0.5f, (float)((z - CenterZ) / MetresPerPixel) + Size.Y * 0.5f);

    public (double X, double Z) ToWorld(Vector2 p) =>
        (CenterX + (p.X - Size.X * 0.5f) * MetresPerPixel, CenterZ + (p.Y - Size.Y * 0.5f) * MetresPerPixel);

    /// <summary>True if a point is on the canvas (with a margin in pixels).</summary>
    public bool OnCanvas(Vector2 p, float margin = 8f) => p.X >= -margin && p.Y >= -margin && p.X <= Size.X + margin && p.Y <= Size.Y + margin;

    /// <summary>0.49: buildings, units and ships show how their clan stands to the player, not its chosen colour: red is an enemy.</summary>
    public Color SideColor(int team) => MapPaint.Fill(MapPaint.SideOf(Session?.Teams, team, LocalTeam));

    /// <summary>Colour of a team (PlayerPalette, team 1 = first colour).</summary>
    public static Color TeamColor(int team)
    {
        var (r, g, b) = TeamLook.Rgb(team); // 0.42: the clan's chosen colour
        return new Color(r, g, b);
    }
}

/// <summary>One toggleable layer of the map: id, German button label, shown by default, draw order and painter.</summary>
public sealed record MapLayer(string Id, string Label, bool DefaultOn, int Order, Action<MapDrawContext> Draw, string Tooltip = "");

/// <summary>
/// Data-driven list of map layers (0.13). The window shows one toggle button per layer in <see cref="Order"/>.
/// Later features add their own layer with <see cref="Register"/> (e.g. "Feinde" for enemy units), using only
/// what the local game knows (on a client: the units in its interest range).
/// </summary>
public static class MapLayers
{
    public const string Biome = "biome", Resources = "resources", Buildings = "buildings", Workers = "workers", Players = "players";
    /// <summary>0.34: ore deposits for mines (VeinRules: iron and coal, MapTerrain.Kind.Ore).</summary>
    public const string Ore = "ore";

    static readonly List<MapLayer> _layers = new();

    /// <summary>0.49: the groups of the layer buttons, in the order of the window.</summary>
    public static readonly string[] Groups = { "Gelände", "Orte", "Einheiten", "Markierungen" };

    /// <summary>0.49: the group of a layer (a layer nobody sorted in counts as a place).</summary>
    public static string GroupOf(string id) => id switch
    {
        Biome or Resources or Ore => Groups[0],
        Workers or Players or Enemies or "ships" => Groups[2],
        "events" or "waypoints" or "pings" => Groups[3],
        _ => Groups[1],
    };

    /// <summary>All layers in draw order (lowest first).</summary>
    public static IReadOnlyList<MapLayer> All
    {
        get
        {
            if (_layers.Count == 0) RegisterDefaults();
            return _layers;
        }
    }

    public static MapLayer Get(string id) => All.FirstOrDefault(l => l.Id == id);

    /// <summary>Adds or replaces a layer (same id), keeping the list sorted by order.</summary>
    public static void Register(MapLayer layer)
    {
        if (layer == null) return;
        if (_layers.Count == 0) RegisterDefaults();
        _layers.RemoveAll(l => l.Id == layer.Id);
        _layers.Add(layer);
        _layers.Sort((a, b) => a.Order.CompareTo(b.Order));
    }

    static void RegisterDefaults()
    {
        _layers.Add(new MapLayer(Biome, "Biome", true, 0, c => c.Terrain?.Draw(c, MapTerrain.Kind.Biome), "Gelände, Biome, Wasser und Höhen"));
        _layers.Add(new MapLayer(Resources, "Ressourcen", false, 10, c => c.Terrain?.Draw(c, MapTerrain.Kind.Resources), "Wälder (grün) und Felsen (grau)"));
        _layers.Add(new MapLayer(Ore, OreMapRules.LayerLabel, false, 12, c =>
            {
                c.Terrain?.Draw(c, MapTerrain.Kind.Ore);
                OreMapWatch45.Draw(c); // 0.45: explored rare deposits (gold) from the server
            },
            "Erze im Boden: rostrot = Eisenerz, fast schwarz = Kohle (von Anfang an sichtbar).\nGefärbt ist, wo sich eine Mine lohnt: mindestens 20 % der Ladungen sind Erz, höchstens 35 %.\nDen genauen Wert zeigt die Zeile unter der Karte, wenn du mit der Maus darauf zeigst.\nGoldene Rauten = Goldvorkommen; sie erscheinen erst, wenn dein Held oder deine Arbeiter die Gegend erkundet haben.\nBeim Platzieren einer Mine steht der Wert am Mauszeiger (z. B. „Eisen: 18 %“, „Kohle: 24 %“).")); // 0.34, 0.45 "Erze"
        _layers.Add(new MapLayer(Buildings, "Gebäude", true, 20, DrawBuildings, "Gebäude und Baustellen: eigene blau, verbündete, neutrale und feindliche in eigenen Farben"));
        _layers.Add(new MapLayer(Workers, "Arbeiter", true, 30, DrawWorkers, "Arbeiter: eigene blau und hell umrandet"));
        _layers.Add(new MapLayer("ships", "Schiffe", true, 32, DrawShips, "Schiffe: eigene blau und mit ihrem Ziel, Handelsrouten gelb")); // 0.40
        _layers.Add(new MapLayer(Players, "Mitspieler", true, 40, DrawPlayers, "Held und Mitspieler"));
        _layers.Add(new MapLayer(Enemies, "Gegner", true, 35, DrawEnemies, "Wölfe und Banditen in der Nähe")); // 0.14
    }

    // ---------------------------------------------------------------- default painters

    static void DrawBuildings(MapDrawContext c)
    {
        var store = c.Session?.Buildings;
        if (store == null) return;
        foreach (var b in store.All)
        {
            if (WaypointRules.IsMarker(b.Def)) continue; // 0.32: posts show as waypoints (layer "Wegpunkte"), private ones not at all
            var def = BuildingDatabase.Get(b.Def);
            var fp = b.GetFootprint(def);
            var a = c.ToScreen(fp.X0, fp.Z0);
            var e = c.ToScreen(fp.X1, fp.Z1);
            var rect = new Rect2(a, e - a);
            float minSize = c.Compact ? 4f : 6f; // small buildings stay visible when zoomed out
            if (rect.Size.X < minSize || rect.Size.Y < minSize) rect = rect.Grow(Math.Max(0f, (minSize - Math.Min(rect.Size.X, rect.Size.Y)) * 0.5f));
            if (!c.OnCanvas(rect.GetCenter(), 20f)) continue;
            var color = c.SideColor(VillageRules.TeamOf(b));
            if (b.Construction != null)
            {
                c.Canvas.DrawRect(rect, color with { A = 0.35f });
                c.Canvas.DrawRect(rect, color.Lightened(0.3f), false, 1.5f);
            }
            else
            {
                c.Canvas.DrawRect(rect, color.Darkened(0.1f));
                c.Canvas.DrawRect(rect, new Color(0f, 0f, 0f, 0.7f), false, 1f);
            }
        }
    }

    static void DrawWorkers(MapDrawContext c)
    {
        var units = c.Session?.Units;
        if (units == null) return;
        var selected = c.World?.Units?.Selected;
        float r = Mathf.Clamp(1.2f * c.PixelsPerMetre, 3f, 5f);
        foreach (var u in units.All)
        {
            if (CombatRules.IsHostile(u)) continue; // 0.14: own layer (DrawEnemies)
            var p = c.ToScreen(u.X, u.Z);
            if (!c.OnCanvas(p)) continue;
            var color = c.SideColor(u.Team);
            bool own = u.Team == c.LocalTeam;
            c.Canvas.DrawCircle(p, r + 1f, own ? new Color(1f, 1f, 1f, 0.9f) : new Color(0f, 0f, 0f, 0.8f));
            c.Canvas.DrawCircle(p, r, color);
            if (selected != null && selected.Contains(u.Id)) c.Canvas.DrawArc(p, r + 3f, 0f, Mathf.Tau, 16, UiTheme.Warning, 1.5f);
        }
    }

    /// <summary>0.40: ships as small hulls in their heading; a line to the goal of own ones under way.</summary>
    static void DrawShips(MapDrawContext c)
    {
        var boats = c.Session?.Boats;
        if (boats == null) return;
        foreach (var b in boats.All)
        {
            var p = c.ToScreen(b.X, b.Z);
            if (b.Team == c.LocalTeam && b.Trip is { Faction: >= 0, Length: > 0 } t) // 0.52: the whole trade route
            {
                Vector2 home = c.ToScreen(t.HomeX, t.HomeZ), dock = c.ToScreen(t.DockX, t.DockZ);
                c.Canvas.DrawDashedLine(home, dock, new Color(1f, 0.82f, 0.4f, 0.75f), 2f, 9f);
                c.Canvas.DrawCircle(home, 3.5f, new Color(1f, 0.82f, 0.4f));
                c.Canvas.DrawCircle(dock, 3.5f, new Color(1f, 0.82f, 0.4f));
            }
            if (b.Team == c.LocalTeam && b.Order == BoatOrder.Sail && b.Spec.Orderable)
                c.Canvas.DrawDashedLine(p, c.ToScreen(b.GoalX, b.GoalZ), new Color(0.75f, 0.9f, 1f, 0.6f), 1.5f, 6f);
            if (!c.OnCanvas(p, 20f)) continue;
            DrawShip(c.Canvas, p, b.Heading, Mathf.Max(b.Spec.Orderable ? b.Spec.Capacity > 4 ? 10f : 8f : 5f, (float)b.Spec.Length * 0.5f * c.PixelsPerMetre), c.SideColor(b.Team), b.Team == c.LocalTeam);
        }
    }

    /// <summary>A hull seen from above with a sail; <paramref name="r"/> = half its length in pixels, heading 0 = up.</summary>
    public static void DrawShip(CanvasItem canvas, Vector2 at, float heading, float r, Color color, bool own)
    {
        var f = new Vector2(-Mathf.Sin(heading), -Mathf.Cos(heading));
        var s = new Vector2(-f.Y, f.X);
        Vector2[] Hull(float k) => new[] { at + f * r * k, at + f * r * 0.25f * k + s * r * 0.42f * k, at - f * r * 0.85f * k + s * r * 0.32f * k, at - f * r * 0.85f * k - s * r * 0.32f * k, at + f * r * 0.25f * k - s * r * 0.42f * k };
        canvas.DrawColoredPolygon(Hull(1.28f), own ? new Color(1f, 1f, 1f, 0.95f) : new Color(0f, 0f, 0f, 0.85f));
        canvas.DrawColoredPolygon(Hull(1f), color);
        canvas.DrawLine(at - s * r * 0.5f, at + s * r * 0.5f, new Color(0.96f, 0.93f, 0.82f), Mathf.Max(2f, r * 0.22f));
    }

    /// <summary>Id of the 0.14 enemy layer.</summary>
    public const string Enemies = "enemies";

    /// <summary>0.14: hostile units (wolves, bandits) the local game knows as diamonds in the colour of enemies.</summary>
    static void DrawEnemies(MapDrawContext c)
    {
        var units = c.Session?.Units;
        if (units == null) return;
        float r = Mathf.Clamp(1.4f * c.PixelsPerMetre, 3f, 6f);
        var fill = MapPaint.Fill(MapSide.Enemy);
        foreach (var u in units.All)
        {
            if (!CombatRules.IsHostile(u)) continue;
            var p = c.ToScreen(u.X, u.Z);
            if (!c.OnCanvas(p)) continue;
            var pts = new[] { p + new Vector2(0f, -r - 1f), p + new Vector2(r + 1f, 0f), p + new Vector2(0f, r + 1f), p + new Vector2(-r - 1f, 0f) };
            c.Canvas.DrawColoredPolygon(pts, new Color(0f, 0f, 0f, 0.85f));
            var inner = new[] { p + new Vector2(0f, -r), p + new Vector2(r, 0f), p + new Vector2(0f, r), p + new Vector2(-r, 0f) };
            c.Canvas.DrawColoredPolygon(inner, u.Kind == CombatRules.Bandit ? fill.Darkened(0.25f) : fill);
        }
    }

    static void DrawPlayers(MapDrawContext c)
    {
        var remotes = c.World?.Remotes;
        if (remotes != null)
        {
            foreach (int id in remotes.NetIds)
            {
                var rp = remotes.Get(id);
                if (rp == null || !rp.HasState) continue;
                var color = CharacterModel.TunicColor(rp.Info?.ColorIndex ?? 0);
                var p = c.ToScreen(rp.WorldX, rp.WorldZ);
                if (!c.OnCanvas(p, 30f)) continue;
                DrawArrow(c.Canvas, p, rp.Facing, color, 7f);
                // 0.30 clans: "Name [Clan]" in the clan's colour.
                int team = rp.Info == null ? VillageRules.DefaultTeam : c.Session?.Teams?.TeamOfNet(rp.Info.NetId, rp.Info.PlayerId) ?? VillageRules.DefaultTeam;
                string label = (rp.Info?.Name ?? "") + (team != VillageRules.DefaultTeam ? $" [{c.Session.Teams.NameOf(team)}]" : "");
                var labelColor = team != VillageRules.DefaultTeam ? MapDrawContext.TeamColor(team).Lightened(0.45f) : color.Lightened(0.5f);
                c.Label(label, p, 7f, labelColor, 8);
            }
        }
        // 0.30 clans: the clan's name at each of its town centres.
        var teams = c.Session?.Teams;
        if (!c.Compact && teams != null && teams.Teams.Count > 0 && c.Session.Buildings != null)
            foreach (var b in c.Session.Buildings.All)
            {
                if (b.Def != VillageRules.TownCenter || VillageRules.TeamOf(b) == VillageRules.DefaultTeam || teams.Get(b.Team) == null) continue;
                var p = c.ToScreen(b.X, b.Z);
                if (!c.OnCanvas(p, 60f)) continue;
                c.Label(teams.NameOf(b.Team), p, 8f, MapDrawContext.TeamColor(b.Team).Lightened(0.45f), 7);
            }
        var hero = c.World?.Player;
        if (hero != null)
        {
            var p = c.ToScreen(hero.WorldX, hero.WorldZ);
            DrawArrow(c.Canvas, p, hero.Facing, CharacterModel.TunicColor(hero.ColorIndex).Lightened(0.2f), c.Compact ? 6f : 8f);
        }
    }

    /// <summary>A small arrow (pointing along the facing; facing 0 = north = −Z) with a white outline.</summary>
    public static void DrawArrow(Control canvas, Vector2 p, float facing, Color color, float size)
    {
        var fwd = new Vector2(-Mathf.Sin(facing), -Mathf.Cos(facing));
        var side = new Vector2(-fwd.Y, fwd.X);
        var pts = new[] { p + fwd * size, p - fwd * size * 0.6f + side * size * 0.7f, p - fwd * size * 0.25f, p - fwd * size * 0.6f - side * size * 0.7f };
        canvas.DrawColoredPolygon(pts, color);
        var outline = new[] { pts[0], pts[1], pts[2], pts[3], pts[0] };
        canvas.DrawPolyline(outline, Colors.White, 1.5f, true);
    }
}
