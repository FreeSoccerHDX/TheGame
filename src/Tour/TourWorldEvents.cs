using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.17 events and chains (roadmap stage 43): the single-player tour step "events" and the multiplayer step "events".
public partial class Main
{
    /// <summary>
    /// Tour step "events": the wolf chain end to end. "Wolfsspuren" (debug fire) opens the event card with two answers
    /// (the first costs wood); the hero answers with the card's button; the follow-up is made due (debug) and the pack
    /// attacks near the village (map layer); the wolves are removed (debug) and the reward fills the stockpile. Then the
    /// festival question gives the "Festlaune" buff (modifier pipeline), the Chronik lists the chain and the buff, and the
    /// profiler has a lap with a German label. Random events are off in scripted runs. Prints "[auto] events: … ok=…".
    /// </summary>
    async Task TourWorldEvents(string dir)
    {
        var panel = _hud != null ? EventPanel.Find(_hud) : null;
        var store = _session?.WorldEvents;
        if (_authority == null || panel == null || store == null || _world?.Player == null)
        {
            GD.Print("[auto] events: setup ok=False (no authority, event card or event store)");
            return;
        }
        var actions = _session.Actions;
        var mode0 = _authority.EnemyMode;
        _authority.EnemyMode = EnemyMode.Normal;
        var rig = _world.Rig;
        try
        {
            // 0.18: the world option "Ereignisse" reached the authority (the tour world: Normal); scripted runs roll none.
            GD.Print(Inv($"[auto] events: world option Ereignisse '{EventIntensities.Label(_save?.Config?.Events)}' x{_authority.EventIntensity:0.0}, random events {_authority.RandomEvents} ok={Math.Abs(_authority.EventIntensity - EventIntensities.Value(_save?.Config?.Events)) < 1e-9 && !_authority.RandomEvents}"));
            actions.Send(new DebugEventCommand(null, "reset"));
            bool randomOff = !_authority.RandomEvents;
            actions.Send(new DebugGrantCommand("item.wood", 40));
            actions.Send(new DebugGrantCommand(VillageRules.Food, 120));
            await Wait(0.3);
            int wood0 = _session.Village.Count(VillageRules.DefaultTeam, "item.wood");

            // 1) The question: card with two answers, the first costs 20 wood.
            actions.Send(new DebugEventCommand("event.wolf_tracks"));
            bool card = await WaitFor(() => panel.ShownTitle == "Wolfsspuren", 5);
            // 0.49: a new event is one line; the player's click opens the card.
            await Frames(3);
            bool line = panel.LineShown && panel.LineText.Contains("Wolfsspuren") && panel.CardRect.Size.X <= 0;
            await Shot(dir, "events_line");
            Click(panel.BadgeRect.GetCenter());
            await Frames(3);
            card &= line && panel.ShownTitle == "Wolfsspuren" && panel.CardRect.Size.X > 0;
            var q = store.OpenQuestion;
            var choices = panel.ShownChoices;
            rig.ZoomTo(30f, 50f);
            await Wait(0.8);
            await Shot(dir, "events_question");
            GD.Print($"[auto] events: question '{panel.ShownTitle}' answers [{string.Join(" | ", choices.Select(c => $"{c.Text}{(c.Enabled ? "" : " (gesperrt)")}"))}] random events off {randomOff} ok={card && q != null && choices.Count == 2 && choices[0].Enabled && choices[0].Text.Contains("20 Holz") && randomOff}");
            if (q == null) return;

            // 2) The hero answers with the button; the decision shows on the card.
            bool pressed = panel.PressChoice(0);
            bool decided = await WaitFor(() => store.Get(q.Id)?.Chosen == 0 && panel.ShownDecision.Length > 0, 5);
            int wood1 = _session.Village.Count(VillageRules.DefaultTeam, "item.wood");
            await Shot(dir, "events_decided");
            GD.Print($"[auto] events: answered '{q.Choices[0]}' pressed={pressed} decision '{panel.ShownDecision.Replace('\n', ' ')}' wood {wood0}->{wood1} ok={pressed && decided && wood1 == wood0 - 20 && panel.ShownDecision.Contains("von dir")}");

            // 3) The chain goes on: the attack (made due by debug) brings wolves to the village.
            int roomH = _authority.StorageFree(VillageRules.DefaultTeam, "item.hide"); // the reward needs room in the store
            if (roomH < 12) _session.Village.Take(VillageRules.DefaultTeam, "item.hide", 12 - roomH);
            int hides0 = _session.Village.Count(VillageRules.DefaultTeam, "item.hide"); // before the attack: defenders may end the pack (and bring the reward) early
            actions.Send(new DebugEventCommand(null, "due"));
            bool attack = await WaitFor(() => store.Log.Any(e => e.Chain == q.Chain && e.Event == "event.wolf_attack_small"), 5);
            var at = store.Log.LastOrDefault(e => e.Event == "event.wolf_attack_small");
            int wolves = at == null ? 0 : _session.Units.All.Count(u => CombatRules.IsHostile(u) && u.Kind == CombatRules.Wolf && Dist(u.X, u.Z, at.X, at.Z) < 20);
            bool shown = await WaitFor(() => panel.ShownTitle == "Wolfsangriff!", 5);
            rig.ZoomTo(95f, 60f);
            await Wait(1.5);
            await Shot(dir, "events_attack");
            rig.ZoomTo(30f, 50f);
            GD.Print(Inv($"[auto] events: attack '{at?.Text}' wolves={wolves} at ({at?.X ?? 0:0}, {at?.Z ?? 0:0}) card={shown} map layer {MapLayers.Get("events")?.Label ?? "-"} ok={attack && wolves == 2 && shown && at?.HasPos == true && MapLayers.Get("events") != null}"));

            // 4) The reward waits until the pack is gone. 0.33: in the full tour the towers and soldiers of earlier steps
            // may kill the pack within these 1.5 s; then the reward is due and right. Early = a reward while wolves live.
            var pack = at == null ? new List<long>() : _session.Units.All.Where(u => CombatRules.IsHostile(u) && u.Kind == CombatRules.Wolf && Dist(u.X, u.Z, at.X, at.Z) < 20).Select(u => u.Id).ToList();
            bool early = false;
            for (int i = 0; i < 6; i++)
            {
                await Wait(0.25);
                bool alive = pack.Any(id => _session.Units.Get(id) != null);
                early |= alive && store.Log.Any(e => e.Chain == q.Chain && e.Event == "event.wolf_reward");
            }
            bool killedByDefenders = !pack.Any(id => _session.Units.Get(id) != null);
            if (killedByDefenders) GD.Print("[auto] events: the pack fell to the village's defenders before the debug kill (full tour)");
            if (at != null) actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, at.X, at.Z, 0));
            bool reward = await WaitFor(() => store.Log.Any(e => e.Chain == q.Chain && e.Event == "event.wolf_reward"), 6);
            await WaitFor(() => panel.ShownTitle == "Das Rudel ist vertrieben", 3);
            int hides1 = _session.Village.Count(VillageRules.DefaultTeam, "item.hide");
            await Shot(dir, "events_reward");
            GD.Print($"[auto] events: reward early={early} card '{panel.ShownTitle}' hides {hides0}->{hides1} chain steps {store.Log.Count(e => e.Chain == q.Chain)} ok={!early && reward && hides1 >= hides0 + 6 && store.Log.Count(e => e.Chain == q.Chain) == 3}");

            // 5) Festival: the buff through the modifier pipeline; the Chronik lists the chain and the buff.
            actions.Send(new DebugEventCommand("event.festival"));
            bool fest = await WaitFor(() => panel.ShownTitle == "Erntefest", 5);
            panel.Expand();
            await Frames(2);
            fest &= panel.ShownChoices.Count == 2;
            panel.PressChoice(0);
            bool buff = await WaitFor(() => store.Buffs.Any(b => b.Label == "Festlaune"), 5);
            double move = _authority.Modifier(VillageRules.DefaultTeam, TechRules.KeyMove);
            panel.ToggleLog();
            await Wait(0.5);
            var log = panel.ShownLog;
            await Shot(dir, "events_log");
            GD.Print(Inv($"[auto] events: festival buff={buff} move +{move:0} % chronik [{string.Join(" | ", log)}] ok={fest && buff && Math.Abs(move - 20) < 0.01 && log.Any(l => l.StartsWith("Festlaune")) && log.Count(l => l.Contains("Wolf") || l.Contains("Rudel")) >= 3}"));
            panel.ToggleLog();

            // 6) Profiler: the event system has its own lap with a German label.
            bool prof0 = Profiler.Enabled;
            Profiler.SetEnabled(true);
            await Wait(1.0);
            bool lap = Profiler.Tick.Sections.Any(sec => sec.Name == "world_events");
            Profiler.SetEnabled(prof0);
            string label = ProfilerOverlay.LabelOf("world_events", tick: true);
            GD.Print($"[auto] events: profiler lap {lap} label '{label}' ok={lap && label == "Ereignisse"}");
        }
        finally
        {
            actions.Send(new DebugEventCommand(null, "reset"));
            actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, _world.Player.WorldX, _world.Player.WorldZ, 0));
            _authority.EnemyMode = mode0;
            rig.ZoomTo(14f, 40f);
            await Wait(0.3);
        }
    }

    /// <summary>
    /// Multiplayer step "events" (roles a and walk): the client fires "Wolfsspuren" (debug command through the server),
    /// sees the question, answers it, and sees the follow-up (made due by debug) with its wolves, then the reward once the
    /// wolves are removed. Observers (MpWatchWorldEvents) log every entry they get; the host answers late in scenario 2
    /// (MpEventsHost) and must be refused. Prints "[mp] events: …" lines.
    /// </summary>
    async Task MpWorldEvents()
    {
        var store = _session.WorldEvents;
        var a = _session.Actions;
        a.Send(new DebugGrantCommand("item.wood", 40));
        a.Send(new DebugEventCommand("event.wolf_tracks"));
        bool seen = await WaitFor(() => !InGame || store.OpenQuestion?.Event == "event.wolf_tracks", 8);
        if (!InGame) return;
        var q = store.OpenQuestion;
        bool card = await WaitFor(() => !InGame || EventPanel.Find(_hud)?.ShownTitle == "Wolfsspuren", 3);
        GD.Print($"[mp] events: question #{q?.Id ?? 0} chain #{q?.Chain ?? 0} '{q?.Title}' answers={q?.Choices?.Count ?? 0} card={card} ok={seen && q != null && q.Choices.Count == 2 && card}");
        if (q == null) return;
        await Wait(2.0); // the other player (host in scenario 2) sees the question too
        bool pressed = EventPanel.Find(_hud)?.PressChoice(0) == true;
        if (!pressed) a.Send(new EventChoiceCommand(q.Id, 0));
        bool decided = await WaitFor(() => !InGame || store.Get(q.Id)?.Chosen >= 0, 8);
        if (!InGame) return;
        var d = store.Get(q.Id);
        GD.Print($"[mp] events: answered #{q.Id} option {d?.Chosen} by #{d?.ChosenBy} self #{a.LocalNetId} pressed={pressed} ok={decided && d?.Chosen == 0 && d.ChosenBy == a.LocalNetId}");
        await Wait(2.5); // a late answer of the other player (host) is refused meanwhile
        a.Send(new DebugEventCommand(null, "due"));
        bool attack = await WaitFor(() => !InGame || store.Log.Any(e => e.Chain == q.Chain && e.Event == "event.wolf_attack_small"), 8);
        if (!InGame) return;
        var at = store.Log.LastOrDefault(e => e.Chain == q.Chain && e.Event == "event.wolf_attack_small");
        bool wolves = await WaitFor(() => !InGame || (at != null && _session.Units.All.Count(u => CombatRules.IsHostile(u) && u.Kind == CombatRules.Wolf && Dist(u.X, u.Z, at.X, at.Z) < 25) >= 2), 6);
        GD.Print($"[mp] events: follow-up #{at?.Id ?? 0} {at?.Event} chain #{q.Chain} wolves={wolves} ok={attack && wolves}");
        await Wait(1.0);
        if (at != null) a.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, at.X, at.Z, 0));
        bool reward = await WaitFor(() => !InGame || store.Log.Any(e => e.Chain == q.Chain && e.Event == "event.wolf_reward"), 8);
        if (!InGame) return;
        var r = store.Log.LastOrDefault(e => e.Chain == q.Chain && e.Event == "event.wolf_reward");
        GD.Print($"[mp] events: reward #{r?.Id ?? 0} chain #{q.Chain} steps={store.Log.Count(e => e.Chain == q.Chain)} ok={reward && store.Log.Count(e => e.Chain == q.Chain) == 3}");
        await Wait(1.0);
    }

    /// <summary>
    /// Host of scenario 2: waits for the guest's question, logs that it sees it, waits until the guest decided and then
    /// answers too (option 1): the authority must refuse the late answer and keep the guest's.
    /// </summary>
    async Task MpEventsHost(double timeout)
    {
        var store = _session.WorldEvents;
        ulong start = SimMsec();
        double Left() => timeout - (SimMsec() - start) / 1000.0;
        // r42a: the host's earlier step (MpRampHost, walking up the guest's ramp) may still run while the guest asks and
        // answers; then the question is already in the log, decided. Answering it late must be refused all the same.
        EventEntry Asked() => store.OpenQuestion is { Event: "event.wolf_tracks" } open ? open : store.Log.FirstOrDefault(e => e.Event == "event.wolf_tracks");
        bool seen = await WaitFor(() => !InGame || Asked() != null, Math.Max(1, Left()));
        if (!InGame || !seen) return;
        var q = Asked();
        bool card = await WaitFor(() => !InGame || EventPanel.Find(_hud)?.ShownTitle == q.Title, 2);
        GD.Print($"[mp] events-host: sees question #{q.Id} '{q.Title}' card={card}");
        bool decided = await WaitFor(() => !InGame || store.Get(q.Id)?.Chosen >= 0, Math.Max(1, Left()));
        if (!InGame || !decided) return;
        int by = store.Get(q.Id).ChosenBy;
        _session.Actions.Send(new EventChoiceCommand(q.Id, 1)); // too late: refused
        await Wait(0.5);
        var d = store.Get(q.Id);
        GD.Print($"[mp] events-host: late answer refused: option {d.Chosen} by #{d.ChosenBy} (guest #{by}) ok={d.Chosen == 0 && d.ChosenBy == by && by != _session.Actions.LocalNetId}");
    }

    /// <summary>Every multiplayer role: event entries with the snapshot ("[mp] event= …") and as they come ("[mp] event~ …").</summary>
    void MpWatchWorldEvents()
    {
        var store = _session?.WorldEvents;
        if (store == null) return;
        string Text(EventEntry e) => $"#{e.Id} {e.Event} chain #{e.Chain} open={e.Open} chosen={e.Chosen} by=#{e.ChosenBy}";
        foreach (var e in store.Log) GD.Print($"[mp] event= {Text(e)}");
        var last = new Dictionary<long, string>();
        store.Changed += e =>
        {
            if (e == null) return;
            string t = Text(e);
            if (last.TryGetValue(e.Id, out var old) && old == t) return;
            last[e.Id] = t;
            GD.Print($"[mp] event~ {t}");
        };
    }
}
