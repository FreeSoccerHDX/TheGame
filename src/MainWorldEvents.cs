using System;
using System.Linq;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.17 events in the game flow (roadmap stage 43): the authority side gets the saved event state and whether random
// events are rolled (off in the scripted runs --shots/--mp-test/--village-sites-only and with --no-events; --random-events
// forces them on); every game shows the event card (EventPanel, right below the clock) and the places of events on the
// map (layer "Ereignisse"); a new event also goes to the message feed.
public partial class Main
{
    IGameActions _eventActions;

    /// <summary>Authority side (single player, host, dedicated server; from InitVillage).</summary>
    void InitWorldEvents(GameAuthority authority, WorldSession session, bool testSites, string intensity = null)
    {
        session.WorldEvents ??= new WorldEventStore();
        authority.WorldEvents = session.WorldEvents;
        authority.RandomEvents = _args.Has("random-events") || (!testSites && !_args.Has("no-events"));
        authority.EventIntensity = EventIntensities.Value(intensity); // 0.18 world option "Ereignisse" (old worlds: Normal)
        GD.Print(FormattableString.Invariant($"[events] world option Ereignisse: {EventIntensities.Key(intensity)}{(intensity == null ? " (old world: normal)" : "")} x{authority.EventIntensity:0.0}"));
        authority.WorldEventFired -= OnWorldEventFired;
        authority.WorldEventFired += OnWorldEventFired;
        authority.WorldEventDecided -= OnWorldEventDecided;
        authority.WorldEventDecided += OnWorldEventDecided;
        authority.WorldEventRefused -= OnWorldEventRefused;
        authority.WorldEventRefused += OnWorldEventRefused;
        var s = session.WorldEvents.Data;
        GD.Print($"[events] {EventDatabase.All.Count} events ({EventDatabase.All.Count(e => e.Random)} random), state {(session.WorldEvents.FromFile ? "from save" : "new")}: "
            + $"log {s.Log.Count}, pending {s.Pending.Count}, cooldowns {s.Cooldowns.Count}, buffs {s.Buffs.Count}; random events {(authority.RandomEvents ? "on" : "off (test)")}");
    }

    static void OnWorldEventFired(EventEntry e) =>
        GD.Print(FormattableString.Invariant($"[events] fired #{e.Id} {e.Event} chain #{e.Chain} '{e.Title}' choices={e.Choices?.Count ?? 0} team={EventRules.TeamOf(e.Team)} effects: {string.Join(" | ", e.Effects)}"));

    static void OnWorldEventDecided(EventEntry e, int netId) =>
        GD.Print(netId < 0
            ? $"[events] answer of #{-netId} to #{e.Id} {e.Event} ignored (already decided by #{e.ChosenBy})"
            : $"[events] decided #{e.Id} {e.Event} option {e.Chosen} by #{netId} team={EventRules.TeamOf(e.Team)}: {e.Result}");

    static void OnWorldEventRefused(EventEntry e, int netId, string why) => // 0.33
        GD.Print($"[events] answer of #{netId} to #{e.Id} {e.Event} of team {EventRules.TeamOf(e.Team)} refused: {why}");

    /// <summary>A game started (BindVillage): event card, map layer, feed messages.</summary>
    void BindWorldEvents()
    {
        if (_eventActions != null) _eventActions.EventReceived -= OnWorldEventMessage;
        _eventActions = null;
        _eventSounded.Clear(); // 0.36: entry ids start again in another world
        if (_session == null) return;
        EventPanel.Ensure(_hud, _session);
        _eventActions = _session.Actions;
        if (_eventActions != null) _eventActions.EventReceived += OnWorldEventMessage;
        MapLayers.Register(new MapLayer("events", "Ereignisse", true, 26, DrawWorldEvents, "Orte der letzten Ereignisse"));
    }

    void OnWorldEventMessage(GameEvent e)
    {
        if (e is not WorldEventEvent { Entry: { } entry } || _hud == null || !EventRules.Of(entry, VillageRules.LocalTeam)) return; // 0.33: own team's
        if (entry.Chosen < 0) _hud.Feed.Message($"Ereignis: {entry.Title}", entry.Open);
        // 0.36: a short signal for each new event, louder for important ones (bus "UI", volume slider "Oberfläche").
        if (entry.Chosen < 0 && _eventSounded.Add((entry.Id, entry.Time))) // id + time: a reset log reuses ids
        {
            bool important = EventRules.Important(entry);
            AudioManager.Play(important ? Sfx.EventAlert : Sfx.EventNotice);
            EventSounds.Add((entry.Id, important));
        }
    }

    readonly System.Collections.Generic.HashSet<(long, double)> _eventSounded = new();
    /// <summary>0.36 tests: the event signals played (entry id, important).</summary>
    internal readonly System.Collections.Generic.List<(long Id, bool Important)> EventSounds = new();

    static void DrawWorldEvents(MapDrawContext c)
    {
        var store = c.Session?.WorldEvents;
        if (store == null) return;
        var font = ThemeDB.FallbackFont;
        double now = store.Data.Clock;
        foreach (var e in store.LogOf(VillageRules.LocalTeam).Where(e => e.HasPos).Reverse().Take(6)) // 0.33: own team's
        {
            var p = c.ToScreen(e.X, e.Z);
            if (!c.OnCanvas(p, 30f)) continue;
            bool fresh = now - e.Time < 900;
            var col = fresh ? UiTheme.Warning : new Color(0.75f, 0.7f, 0.6f);
            float r = c.Compact ? 5f : 8f;
            c.Canvas.DrawCircle(p, r + 2f, new Color(0f, 0f, 0f, 0.85f));
            c.Canvas.DrawCircle(p, r, col);
            if (font != null) c.Canvas.DrawString(font, p + new Vector2(-3f, 5f), "!", HorizontalAlignment.Left, -1, c.Compact ? 11 : 14, new Color(0.1f, 0.06f, 0.02f));
            if (!c.Compact && font != null)
                c.Canvas.DrawString(font, p + new Vector2(r + 4f, 5f), e.Title ?? "", HorizontalAlignment.Left, -1, 13, col.Lightened(0.3f));
        }
    }
}
