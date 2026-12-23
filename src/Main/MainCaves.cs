using System;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.16 caves in the game flow (roadmap stages 40–41): the authority side gets the world's caves (from the
// generator) and the saved cave states; every game shows the mouths, the inside of the cave the hero is in, the
// boss bar and the prompt (CaveView, CaveHud), the entrances on the map (layer "Höhlen"), and follows the
// authority's CaveTravelEvent (the hero is moved into or out of a cave).
public partial class Main
{
    CaveView _caveView;
    IGameActions _caveActions;
    CaveFirstPerson _caveFirstPerson;

    /// <summary>0.31: the hero (or the camera) is in a cave: no map, no waypoint target (0.34: the compass stays; the cave minimap replaces the minimap).</summary>
    bool HeroUnderground => _caveView != null && IsInstanceValid(_caveView) && _caveView.HeroCave >= 0;

    /// <summary>0.31: a window, menu or the chat needs the mouse (first person frees it).</summary>
    bool CaveUiBlocking() => CaveUiBlocker() != null;

    /// <summary>0.44: what holds the mouse in first person (null = nothing; the tour names it when the capture is missing).</summary>
    string CaveUiBlocker()
    {
        if (_state != State.Playing) return "state " + _state;
        if (_world?.InputEnabled != true) return "world input off";
        if (_overlay.IsOpen) return "overlay";
        if (_chat?.IsOpen == true) return "chat";
        foreach (var n in _hud.GetChildren())
            if (n is Control { Visible: true } and (InventoryWindow or StorageWindow or CraftingWindow or BuildMenu or CharacterWindow or DiplomacyWindow
                or ResearchWindow or StationWindow or MachineWindow or TroopWindow or VillageWindow or WorkerRulesPopup or DebugPanel or MapWindow
                or PortalWindow or RuinWindow or WaypointWindow or WaypointListWindow or UpgradeWindow or WonderWindow)) // 0.42: these need the mouse too
                return n.Name;
        return PopupNeedsMouse() ? "popup" : null;
    }

    /// <summary>
    /// 0.42 (playtest: "after an event in first person the mouse is gone until E"): a box that waits for a click frees the
    /// mouse while it is shown – the event card with an open question, the clan prompt, the backups window – and first
    /// person takes it again once it is answered or closed.
    /// </summary>
    bool PopupNeedsMouse() =>
        EventPanel.Find(_hud)?.NeedsMouse == true
        || _hud.GetNodeOrNull<ClanPrompt>("ClanPrompt")?.NeedsMouse == true
        || _backupsWindow is { Visible: true };

    /// <summary>Authority side (single player, host, dedicated server; from InitVillage).</summary>
    void InitCaves(GameAuthority authority, WorldSession session, WorldGenerator gen)
    {
        session.Caves ??= new CaveStore();
        authority.Caves = gen.Caves;
        authority.CaveStates = session.Caves;
        authority.CaveTravelled -= OnCaveTravelled;
        authority.CaveTravelled += OnCaveTravelled;
        authority.CaveWoke -= OnCaveWoke;
        authority.CaveWoke += OnCaveWoke;
        authority.CaveCleared -= OnCaveCleared;
        authority.CaveCleared += OnCaveCleared;
        var open = gen.Caves?.Open.ToList() ?? new();
        int cleared = session.Caves.All.Count(c => c.Cleared);
        var (spx, spz) = gen.FindSpawn();
        double nearest = open.Count > 0 ? open.Min(s => Math.Sqrt((s.EntranceX - spx) * (s.EntranceX - spx) + (s.EntranceZ - spz) * (s.EntranceZ - spz))) : -1;
        GD.Print(FormattableString.Invariant($"[cave] {open.Count} caves ({cleared} cleared), states {(session.Caves.FromFile ? "from save" : "new")}, nearest entrance {nearest:0} m from the spawn"));
        foreach (var s in open)
            GD.Print(FormattableString.Invariant(
                $"[cave] #{s.Id} '{s.Name}' level {s.Level} entrance ({s.EntranceX:0}, {s.EntranceZ:0}) instance ({s.OriginX:0}, {s.OriginZ:0}) rooms {s.Layout.Rooms.Count} monsters {s.Monsters.Count()}"));
    }

    static void OnCaveTravelled(int netId, int cave, bool inside) =>
        GD.Print($"[cave] player #{netId} {(inside ? "entered" : "left")} cave #{cave}");

    static void OnCaveWoke(int cave, bool awake, int monsters) =>
        GD.Print($"[cave] cave #{cave} {(awake ? "woke" : "sleeps")}: {monsters} monsters");

    static void OnCaveCleared(int cave, System.Collections.Generic.List<ItemStack> chest) =>
        GD.Print($"[cave] cave #{cave} cleared, chest: {string.Join(", ", chest.Select(s => $"{s.Item}×{s.Count}"))}");

    /// <summary>A game started (BindVillage): mouths, inside, HUD, map layer, travel events.</summary>
    void BindCaves()
    {
        if (_caveView != null && IsInstanceValid(_caveView)) _caveView.QueueFree();
        _caveView = null;
        if (_caveActions != null) _caveActions.EventReceived -= OnCaveEvent;
        _caveActions = null;
        if (_caveFirstPerson != null && IsInstanceValid(_caveFirstPerson)) _caveFirstPerson.QueueFree();
        _caveFirstPerson = null;
        if (_world == null || _session == null) return;
        _caveView = CaveView.For(_world, _session);
        _caveView.Dim = v => { if (_dayNight != null) _dayNight.CaveDim = v; };
        _world.AddChild(_caveView);
        _caveFirstPerson = CaveFirstPerson.For(_world, _caveView); // 0.31: caves in first person
        _caveFirstPerson.UiBlocking = CaveUiBlocking;
        _caveFirstPerson.Scripted = _args.Has("shots") || _args.Has("mp-test"); // 0.34: scripts aim themselves, no mouse capture
        _world.AddChild(_caveFirstPerson);
        var caveMap = CaveMinimap.Ensure(_hud, _world, _caveView); // 0.34: the cave minimap (explored cells, exit)
        caveMap.Playing = () => _state == State.Playing && _session != null && !_overlay.IsOpen;
        if (_hud.CompassView != null && caveMap.GetIndex() > _hud.CompassView.GetIndex() + 2)
            _hud.MoveChild(caveMap, _hud.CompassView.GetIndex() + 1); // below every window in the draw order (like the minimap)
        CaveHud.Ensure(_hud).Bind(_world, _session, _caveView);
        _caveActions = _session.Actions;
        if (_caveActions != null) _caveActions.EventReceived += OnCaveEvent;
        MapLayers.Register(new MapLayer("caves", "Höhlen", true, 25, DrawCaves, "Höhlen, die dein Clan entdeckt hat, mit Stufe: gelb leicht, rot schwer, grau geräumt.\nHeld, Arbeiter und Soldaten entdecken eine Höhle, wenn sie in ihre Nähe kommen.\nEin „?“ zeigt, wo die nächste Höhle sein soll."));
    }

    void OnCaveEvent(GameEvent e)
    {
        if (e is CaveFindsEvent f && _session != null) // 0.49
        {
            foreach (int id in _session.CavesKnown.Take(f.Reset, f.Found, f.Hint))
                if (_world?.Generator?.Caves?.Get(id) is { } site) _hud.Feed.Message(CaveFindRules.FoundText(site));
            return;
        }
        if (e is not CaveTravelEvent t || _world?.Player == null) return;
        _world.Player.StopAttack();
        _world.TeleportPlayer(t.X, t.Z);
        AudioManager.Play(Sfx.MineDoor);
        _hud.Feed.Message(t.Inside ? CaveRules.EnterText(_world.Generator?.Caves?.Get(t.Cave)) : "Zurück an der Oberfläche");
    }

    static void DrawCaves(MapDrawContext c)
    {
        var caves = c.World?.Generator?.Caves;
        if (caves == null) return;
        var known = c.Session?.CavesKnown;
        foreach (var s in caves.Open)
        {
            bool hint = known?.Hint == s.Id;
            if (known?.Has(s.Id) != true && !hint) continue; // 0.49: only what the clan has found
            var p = c.ToScreen(s.EntranceX, s.EntranceZ);
            if (!c.OnCanvas(p, 30f)) continue;
            if (hint)
            {
                DrawCaveHint(c, p);
                continue;
            }
            bool cleared = c.Session?.Caves?.Get(s.Id)?.Cleared == true;
            // 0.45: yellow (level 1) to red (the hardest).
            float hard = Math.Clamp((s.Level - 1) / (float)Math.Max(1, CaveDatabase.Data.Levels.Count - 1), 0f, 1f);
            var col = cleared ? new Color(0.6f, 0.6f, 0.6f) : new Color(0.95f, 0.72f, 0.2f).Lerp(new Color(0.95f, 0.15f, 0.12f), hard);
            float r = c.Compact ? 5f : 7f;
            c.Canvas.DrawCircle(p, r + 2f, new Color(0f, 0f, 0f, 0.85f));
            c.Canvas.DrawCircle(p, r, col);
            c.Canvas.DrawCircle(p + new Vector2(0f, r * 0.25f), r * 0.5f, new Color(0.05f, 0.04f, 0.04f));
            c.Label(CaveRules.Label(s, c.Session?.Caves?.Get(s.Id)), p, r + 2f, col.Lightened(0.3f), cleared ? 0 : 2);
        }
    }

    /// <summary>0.49: the "?" where the next cave is said to be.</summary>
    static void DrawCaveHint(MapDrawContext c, Vector2 p)
    {
        float r = c.Compact ? 7f : 10f;
        var col = new Color(0.98f, 0.86f, 0.5f);
        c.Canvas.DrawCircle(p, r + 2f, new Color(0f, 0f, 0f, 0.8f));
        c.Canvas.DrawArc(p, r, 0f, Mathf.Tau, 24, col, 1.5f, true);
        var font = c.Canvas.GetThemeDefaultFont();
        int size = c.Compact ? 13 : 18;
        var w = font.GetStringSize("?", HorizontalAlignment.Left, -1, size);
        c.Canvas.DrawString(font, p + new Vector2(-w.X * 0.5f, (font.GetAscent(size) - font.GetDescent(size)) * 0.5f), "?", HorizontalAlignment.Left, -1, size, col);
        c.Label(CaveFindRules.TextHint, p, r + 2f, col, 1);
    }
}
