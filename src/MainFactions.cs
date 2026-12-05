using System;
using System.Linq;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.17 NPC factions and settlements in the game flow (roadmap stage 42): the authority side gets the world's
// settlements (from the generator) and the saved faction states (a 0.16 save without entities/factions.json gets them
// generated); every game shows the settlements near the hero (FactionView), the visit prompt and the settlement window
// (FactionHud), the settlements on the map (layer "Siedlungen"), and follows the debug travel event of the tests.
// Raids by themselves only outside the scripted test runs (like enemy spawning).
public partial class Main
{
    FactionView _factionView;
    IGameActions _factionActions;

    /// <summary>Authority side (single player, host, dedicated server; from InitVillage).</summary>
    void InitFactions(GameAuthority authority, WorldSession session, WorldGenerator gen)
    {
        session.Factions ??= new FactionStore();
        ulong t0 = Time.GetTicksMsec();
        authority.Settlements = gen.Factions;
        authority.FactionStates = session.Factions;
        authority.FactionRaids = authority.EnemySpawning; // off in the scripted runs (--shots, --mp-test); DebugFactionCommand "raid" still works
        bool fromFile = session.Factions.FromFile;
        int made = authority.EnsureFactionStates();
        authority.FactionChanged -= OnFactionChanged;
        authority.FactionChanged += OnFactionChanged;
        var (spx, spz) = gen.FindSpawn();
        GD.Print(FormattableString.Invariant(
            $"[faction] {gen.Factions.Sites.Count} settlements ({made} new{(fromFile ? "" : ", no factions.json: generated")}), raids {(authority.FactionRaids ? "on" : "off (test)")}, search {Time.GetTicksMsec() - t0} ms"));
        foreach (var s in gen.Factions.Sites)
        {
            var st = session.Factions.Get(s.Id);
            GD.Print(FormattableString.Invariant(
                $"[faction] #{s.Id} '{s.Name}' {s.Archetype} at ({s.X:0}, {s.Z:0}) {Math.Sqrt((s.X - spx) * (s.X - spx) + (s.Z - spz) * (s.Z - spz)):0} m from the spawn level {st?.Level} relation {FactionRules.Relation(st, VillageRules.DefaultTeam):0}{(st?.Abandoned == true ? " abandoned" : "")}"));
        }
    }

    static void OnFactionChanged(int faction, string what, string detail)
    {
        if (what == "tick") return; // one line per minute would only fill the log
        GD.Print($"[faction] #{faction} {what}: {detail}");
    }

    /// <summary>A game started (BindVillage): settlements, prompt and window, map layer, travel events.</summary>
    void BindFactions()
    {
        if (_factionView != null && IsInstanceValid(_factionView)) _factionView.QueueFree();
        _factionView = null;
        if (_factionActions != null) _factionActions.EventReceived -= OnFactionEvent;
        _factionActions = null;
        if (_world == null || _session == null) return;
        _ = _world.Generator?.Factions?.Sites; // search the settlements now (clients: before the terrain threads ask)
        _factionView = FactionView.For(_world, _session);
        _world.AddChild(_factionView);
        FactionHud.Ensure(_hud).Bind(_world, _session);
        _factionActions = _session.Actions;
        if (_factionActions != null) _factionActions.EventReceived += OnFactionEvent;
        var sites = _world.Generator?.Factions;
        var store = _session.Factions;
        ObstacleField.ExtraBoxes = sites == null || store == null ? null : () => sites.Sites
            .Where(s => store.Get(s.Id) is { Abandoned: false })
            .SelectMany(s => s.Standing(FactionRules.LevelOf(store.Get(s.Id)).Houses).Select(b => b.Footprint)).ToList();
        if (store != null) store.Changed += _ => ObstacleField.ExtraVersion++; // a settlement grew: its new houses block the hero
        ObstacleField.ExtraVersion++;
        MapLayers.Register(new MapLayer("factions", "Siedlungen", true, 26, DrawFactions, "NPC-Siedlungen (Farbe der Fraktion, Ring: Beziehung)"));
    }

    void OnFactionEvent(GameEvent e)
    {
        if (e is not FactionTravelEvent t || _world?.Player == null) return;
        _world.Player.StopAttack();
        _world.TeleportPlayer(t.X, t.Z);
    }

    static void DrawFactions(MapDrawContext c)
    {
        var sites = c.World?.Generator?.Factions;
        if (sites == null) return;
        var font = ThemeDB.FallbackFont;
        foreach (var s in sites.Sites)
        {
            var st = c.Session?.Factions?.Get(s.Id);
            if (st == null || st.Abandoned) continue;
            var p = c.ToScreen(s.X, s.Z);
            if (!c.OnCanvas(p, 40f)) continue;
            var stance = FactionRules.Stance(st, c.LocalTeam);
            var col = FactionView.ColorOf(s.Archetype);
            var ring = FactionView.StanceColor(stance);
            float r = Mathf.Max(c.Compact ? 5f : 7f, (float)(s.Radius * c.PixelsPerMetre));
            c.Canvas.DrawCircle(p, r + 3f, new Color(0f, 0f, 0f, 0.8f));
            c.Canvas.DrawCircle(p, r + 1.5f, ring);
            c.Canvas.DrawCircle(p, r, col);
            // A little roof as the symbol of a settlement.
            float k = Mathf.Min(r, 9f) * 0.7f;
            c.Canvas.DrawColoredPolygon(new[] { p + new Vector2(-k, 0.2f * k), p + new Vector2(0, -k), p + new Vector2(k, 0.2f * k) }, new Color(0.15f, 0.1f, 0.06f));
            c.Canvas.DrawRect(new Rect2(p + new Vector2(-k * 0.6f, 0.2f * k), new Vector2(k * 1.2f, k * 0.7f)), new Color(0.95f, 0.9f, 0.8f));
            if (!c.Compact && font != null)
                c.Canvas.DrawString(font, p + new Vector2(r + 5f, 5f), $"{s.Name} ({FactionRules.StanceText(stance)})", HorizontalAlignment.Left, -1, 13, ring);
        }
    }
}
