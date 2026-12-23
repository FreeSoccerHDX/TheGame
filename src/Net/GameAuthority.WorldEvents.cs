using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.17 event system and event chains (roadmap stage 43, concept 12.3; data and rules in src/Game/WorldEvents.cs).
// (GameAuthority.Events.cs is the older domain-event bus of stage 5; this partial holds the world events.)
//
// The event system keeps its own clock (WorldEventsData.Clock: seconds the authority ticked, saved; a paused
// single-player game does not run it). Once a second: buffs and the event weather run out, open questions past their
// deadline take the default answer, due follow-ups fire when their conditions hold (or are dropped when they
// expire), and every CheckSeconds a random event may be rolled (RandomEvents; off in the scripted runs).
// Firing an event applies its effects through the existing systems, writes a log entry and broadcasts it
// (WorldEventEvent). A question is answered with EventChoiceCommand: the first answer counts, later ones get
// "Darüber wurde bereits entschieden". Everything is saved (entities/worldevents.json) and the log and buffs go
// out with the snapshot.
// 0.33: events per team (clan). Every entry, follow-up, cooldown and random roll belongs to a team (EventEntry.Team,
// EventPending.Team, cooldown key "id@team", WorldEventsData.TeamRolls; 0 / the plain keys = team 1, so saves before
// 0.33 and single player run exactly as before). Effects (enemies, stock, workers, buffs, the cave on the map) act on
// that team's village; only its members may answer (TeamRules.CanControl: a free answer is "Benutzen", one with a
// cost takes from the stockpile and needs "Verwalten"); random events are rolled for each team that has a player
// online, one open question per team. Everybody gets every entry (WorldEventEvent; the UI shows the own team's only),
// so a player who changes the clan sees the new clan's events at once. The event weather stays world-wide.
public sealed partial class GameAuthority
{
    /// <summary>The world's event state (the session's store; saved).</summary>
    public WorldEventStore WorldEvents { get; set; } = new();
    /// <summary>Random events are rolled (off in the scripted runs; DebugEventCommand fires them there).</summary>
    public bool RandomEvents { get; set; } = true;
    /// <summary>Scales the chance of random events (world/server setting; 1 = data/events.json).</summary>
    public double EventIntensity { get; set; } = 1.0;
    /// <summary>An event fired (logs, tests).</summary>
    public event Action<EventEntry> WorldEventFired;
    /// <summary>A question was answered (entry, net id; 0 = default after the deadline) or an answer refused (entry, -net id) (logs, tests).</summary>
    public event Action<EventEntry, int> WorldEventDecided;
    /// <summary>0.33: an answer was refused because the player may not answer for that team (entry, net id, reason) (logs, tests).</summary>
    public event Action<EventEntry, int, string> WorldEventRefused;

    double _eventTimer;
    bool _eventWeatherRestored;
    Random _eventRng;

    Random EventRng => _eventRng ??= new Random(unchecked(Changes.Seed * 131 + 17));

    WorldEventsData EventState => WorldEvents.Data;

    /// <summary>Seconds on the event clock (times of entries, follow-ups, buffs and cooldowns).</summary>
    double EventNow => WorldEvents?.Data.Clock ?? 0;

    // ---------------------------------------------------------------- commands

    bool HandleWorldEvents(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case EventChoiceCommand c:
                DecideEvent(netId, c.Entry, c.Option);
                return true;
            case DebugEventCommand d:
                if (AllowDebugCommands) DebugEvent(d, TeamOf(netId)); // 0.33: fires for the sender's team
                return true;
            default:
                return false;
        }
    }

    void DebugEvent(DebugEventCommand d, int team)
    {
        switch (d.Op)
        {
            case "reset":
                ClearEventEffects();
                WorldEvents.ReplaceAll(new WorldEventsData { Clock = EventNow, NextRoll = EventNow + EventDatabase.Data.FirstRollSeconds });
                Sink?.Broadcast(new WorldEventEvent(null, new List<EventBuff>(), EventNow));
                break;
            case "random-on":
                RandomEvents = true;
                EventState.NextRoll = EventNow;
                break;
            case "random-off":
                RandomEvents = false;
                break;
            case "due": // the scheduled follow-ups are due now (they still wait for their conditions)
                foreach (var pe in EventState.Pending) // every team's
                {
                    pe.Expires = Math.Max(pe.Expires, EventNow + (pe.Expires - pe.Due));
                    pe.Due = Math.Min(pe.Due, EventNow);
                }
                _eventTimer = 1.0;
                break;
            default:
                FireEvent(d.Id, 0, team);
                break;
        }
    }

    /// <summary>Ends the event weather and every buff (debug reset).</summary>
    void ClearEventEffects()
    {
        if (EventState.Weather is { } w && Clock.WeatherOverride == w)
        {
            Clock.WeatherOverride = null;
            BroadcastClock();
        }
    }

    /// <summary>
    /// Answers an open question: checks that it is still open (the first answer counts), the answer index and the
    /// cost, pays it from the stockpile, applies the answer's effects and schedules its follow-ups. True if taken.
    /// </summary>
    public bool DecideEvent(int netId, long entryId, int option)
    {
        var e = WorldEvents.Get(entryId);
        if (e == null || !e.Open)
        {
            Sink?.Send(netId, new NoticeEvent(EventRules.TextDecided, true));
            if (e != null) WorldEventDecided?.Invoke(e, -netId);
            return false;
        }
        var def = EventDatabase.Get(e.Event);
        if (def == null || option < 0 || option >= def.Choices.Count) return false;
        var choice = def.Choices[option];
        int team = EventRules.TeamOf(e.Team);
        // 0.33: only the team's members answer; an answer that costs stock takes from the stockpile ("Verwalten").
        if (netId != 0 && _players.ContainsKey(netId) && !CanControl(netId, team, choice.Cost.Count > 0 ? ClanRight.Manage : ClanRight.Use))
        {
            string why = TeamOf(netId) != team ? EventRules.TextOtherClan : TeamRules.TextLeaderOnly;
            Sink?.Send(netId, new NoticeEvent(why, true));
            WorldEventRefused?.Invoke(e, netId, why);
            return false;
        }
        if (PayRules.Missing(EventRules.Price(choice), PayFrom(team, PlayerOf(netId))) is { } missing) // 0.39: stockpile, then backpack
        {
            Sink?.Send(netId, new NoticeEvent($"{EventRules.TextTooPoor}. {missing}", true));
            return false;
        }
        Resolve(e, def, option, netId);
        return true;
    }

    void Resolve(EventEntry e, EventDef def, int option, int netId)
    {
        var choice = def.Choices[option];
        int team = EventRules.TeamOf(e.Team);
        if (choice.Cost.Count > 0 && Village != null)
        {
            if (!TryPay(netId, PlayerOf(netId), team, EventRules.Price(choice), out _, out _)) // 0.39
            {
                foreach (var c in choice.Cost) Village.Take(team, c.Item, c.Amount); // time is up: what is there
                SyncVillage(team, choice.Cost.Select(c => c.Item).ToArray());
            }
            e.Effects.Add($"Bezahlt: {EventRules.CostText(choice)}");
        }
        e.Chosen = option;
        e.ChosenBy = netId;
        var vars = new Dictionary<string, string>();
        bool buffs = ApplyEffects(e, choice.Effects, vars);
        e.Result = EventRules.Fill(choice.Result ?? choice.Text, vars);
        Schedule(choice.Next, e.Chain, team);
        PublishEntry(e, buffs);
        WorldEventDecided?.Invoke(e, netId);
    }

    // ---------------------------------------------------------------- firing

    /// <summary>Fires an event now for a team (debug, follow-ups, random rolls); returns its log entry or null (unknown id).</summary>
    public EventEntry FireEvent(string id, long chain = 0, int team = VillageRules.DefaultTeam)
    {
        team = EventRules.TeamOf(team);
        var def = EventDatabase.Get(id);
        if (def == null) return null;
        var s = EventState;
        double now = EventNow;
        var e = new EventEntry
        {
            Id = s.NextId++, Event = def.Id, Team = team, Time = now, Day = Clock?.Day ?? 1, Title = def.Title,
        };
        e.Chain = chain != 0 ? chain : e.Id;
        s.Cooldowns[EventRules.CooldownKey(def.Id, team)] = now + def.CooldownSeconds;
        var vars = new Dictionary<string, string>();
        bool buffs = ApplyEffects(e, def.Effects, vars);
        e.Text = EventRules.Fill(def.Text, vars);
        if (def.Choices.Count > 0)
        {
            EventPackVars49(def, team, vars); // 0.49: the answers say how many wolves to expect
            e.Choices = def.Choices.Select(c => EventRules.Fill(c.Text, vars)).ToList();
            e.Costs = def.Choices.Select(EventRules.CostText).ToList();
            e.Deadline = now + EventDatabase.Data.ChoiceSeconds;
        }
        else Schedule(def.Next, e.Chain, team);
        s.Log.Add(e);
        int size = EventDatabase.Data.LogSize; // 0.33: per team (a busy clan does not push out the others' chronicle)
        while (s.Log.Count(x => EventRules.Of(x, team)) > size && s.Log.FindIndex(x => !x.Open && EventRules.Of(x, team)) is >= 0 and var drop) s.Log.RemoveAt(drop);
        PublishEntry(e, buffs);
        WorldEventFired?.Invoke(e);
        return e;
    }

    void Schedule(List<EventFollowUp> next, long chain, int team)
    {
        if (next == null) return;
        double now = EventNow;
        foreach (var f in next)
        {
            if (EventDatabase.Get(f.Event) == null) continue;
            if (f.Chance < 1 && EventRng.NextDouble() >= f.Chance) continue;
            double due = now + Math.Max(0, f.DelaySeconds);
            EventState.Pending.Add(new EventPending
            {
                Event = f.Event, Chain = chain, Due = due, Team = EventRules.TeamOf(team),
                Expires = due + (f.ExpireSeconds > 0 ? f.ExpireSeconds : EventDatabase.Data.FollowUpExpireSeconds),
            });
        }
    }

    void PublishEntry(EventEntry e, bool buffs)
    {
        Sink?.Broadcast(new WorldEventEvent(e.Clone(), buffs ? EventState.Buffs.Select(b => b.Clone()).ToList() : null, EventNow));
        WorldEvents.Raise(e);
    }

    // ---------------------------------------------------------------- effects

    /// <summary>Applies effects for the entry (texts into e.Effects, placeholders into vars); true when the buffs changed.</summary>
    bool ApplyEffects(EventEntry e, List<EventEffectDef> effects, Dictionary<string, string> vars)
    {
        bool buffs = false;
        int team = EventRules.TeamOf(e.Team); // 0.33: the event's team (its village)
        var tc = TeamCentre(team);
        double cx = 0, cz = 0;
        if (tc != null)
        {
            var f = tc.GetFootprint();
            (cx, cz) = (f.CenterX, f.CenterZ);
        }
        double now = EventNow;
        foreach (var x in effects ?? new List<EventEffectDef>())
        {
            switch (x.Type)
            {
                case "spawn":
                    SpawnForEvent(e, x, tc != null, cx, cz, vars);
                    break;
                case "weather" when WeatherSchedule.Parse(x.Weather) is { } w:
                    EventState.Weather = w;
                    EventState.WeatherUntil = now + Math.Max(1, x.Seconds);
                    Clock.ChangeWeather(w); // 0.31: the event weather comes gradually (clouds, rain, then the storm)
                    BroadcastClock();
                    e.Effects.Add($"Wetter: {WeatherSchedule.Name(w)} für {EventRules.Duration(x.Seconds)}");
                    break;
                case "stock" when Village != null && !string.IsNullOrEmpty(x.Item):
                {
                    int have = Village.Count(team, x.Item);
                    int amount = x.Amount != 0 ? x.Amount : (int)Math.Round(have * x.Percent);
                    int done = amount > 0 ? StockAdd(team, x.Item, amount) : amount < 0 ? -Village.Take(team, x.Item, -amount) : 0;
                    if (done != 0) SyncVillage(team, x.Item);
                    vars["amount"] = Math.Abs(done).ToString(CultureInfo.InvariantCulture);
                    e.Effects.Add(done >= 0 ? $"+{done} {EventRules.ItemName(x.Item)}" : $"−{-done} {EventRules.ItemName(x.Item)}");
                    break;
                }
                case "harvest" when Village != null: // 0.36: a food the workers produce, as whole items ("+8 Brot")
                {
                    string item = EventRules.HarvestItem(x.Items, it => Village.Count(team, it), EventRng.NextDouble());
                    if (item == null) break;
                    int done = StockAdd(team, item, EventRules.HarvestCount(item, x.Amount));
                    if (done != 0) SyncVillage(team, item);
                    vars["amount"] = done.ToString(CultureInfo.InvariantCulture);
                    vars["item"] = EventRules.ItemName(item);
                    e.Effects.Add($"+{done} {EventRules.ItemName(item)}");
                    break;
                }
                case "buff" when x.Keys is { Count: > 0 } && x.Seconds > 0:
                    EventState.Buffs.RemoveAll(b => b.Label == x.Label && b.Team == team);
                    EventState.Buffs.Add(new EventBuff { Keys = new List<string>(x.Keys), Percent = x.Percent, Until = now + x.Seconds, Label = x.Label ?? e.Title, Event = e.Event, Team = team });
                    buffs = true;
                    e.Effects.Add($"{x.Label ?? e.Title}: Arbeiter {(x.Percent >= 0 ? "+" : "−")}{Math.Abs(x.Percent):0} % für {EventRules.Duration(x.Seconds)}");
                    break;
                case "workers" when tc != null && x.Count > 0:
                {
                    int n = 0;
                    for (int i = 0, most = Math.Min(Math.Min(x.Count, 20), ArrivalRoom45(team)); i < most; i++) // 0.45: age cap, world option
                    {
                        var (ex, ez) = DoorExit(tc, i); // 0.39: in front of the entrance
                        if (SpawnWorker(team, ex, ez) != 0) n++;
                    }
                    SyncPopulation(team, force: true);
                    vars["count"] = n.ToString(CultureInfo.InvariantCulture);
                    e.Effects.Add(n == 1 ? "1 neuer Arbeiter" : $"{n} neue Arbeiter");
                    break;
                }
                case "revealCave":
                {
                    var site = Caves?.Open.OrderBy(s => (CaveStates?.Get(s.Id)?.Visited == true ? 1e9 : 0) + Dist(s.EntranceX, s.EntranceZ, cx, cz)).FirstOrDefault();
                    if (site == null)
                    {
                        vars["cave"] = "Höhle in den Bergen";
                        vars["where"] = "weit weg";
                        break;
                    }
                    e.HasPos = true;
                    (e.X, e.Z) = (site.EntranceX, site.EntranceZ);
                    double d = Dist(site.EntranceX, site.EntranceZ, cx, cz);
                    vars["cave"] = site.Name;
                    vars["where"] = $"{Math.Round(d / 10) * 10:0} m {EventRules.Direction(site.EntranceX - cx, site.EntranceZ - cz)}";
                    e.Effects.Add($"Karte: {site.Name} ({vars["where"]})");
                    break;
                }
            }
        }
        return buffs;
    }

    void SpawnForEvent(EventEntry e, EventEffectDef x, bool village, double cx, double cz, Dictionary<string, string> vars)
    {
        var kind = EnemyDatabase.Get(x.Enemy);
        int count = x.Count;
        bool raid = kind != null && CombatRules.IsBanditKind(kind.Id);
        if (kind?.Id == CombatRules.Wolf && village && EnemySpawning) count = EventPack49(e.Team, x.Count / EventPackFull); // 0.49: what the colony can take
        if (raid && village) count = EventRaiders(e.Team, kind.Id, count); // the colony's threat budget (GameAuthority.Raids.cs)
        if (kind == null || !village || EnemyMode == EnemyMode.Off || count <= 0)
        {
            vars["count"] = "0";
            vars["enemies"] = "niemand";
            e.Effects.Add("Niemand taucht auf");
            return;
        }
        double d = Math.Clamp(x.Distance, 15, 200);
        double a0 = EventRng.NextDouble() * Math.Tau;
        double sx = cx + d, sz = cz;
        bool found = false; // 0.40: a place from which they can walk to the village (GameAuthority.LandReach.cs)
        for (int i = 0; i < 12; i++)
        {
            double a = a0 + i * Math.Tau / 12;
            double px = cx + Math.Cos(a) * d, pz = cz + Math.Sin(a) * d;
            if ((GroundAt?.Invoke(px, pz) ?? 1f) <= WaterLevel + 0.3f || InCaveSpace(px, pz) || !OnFoot(px, pz, cx, cz)) continue;
            (sx, sz) = (px, pz);
            found = true;
            break;
        }
        if (!found && Reach is { } reach)
        {
            if (reach.Spot(cx, cz, a0, d, DryGround) is not { } near) // a tiny island: nobody gets there
            {
                vars["count"] = "0";
                e.Effects.Add("Niemand taucht auf");
                return;
            }
            (sx, sz) = near;
        }
        (sx, sz) = ClearSpawn(sx, sz, cx, cz); // 0.42: out of sight of the colony (GameAuthority.SpawnSafety.cs)
        // Home halfway to the town centre: the pack roams into the village and notices the workers.
        double hx = cx + (sx - cx) * 0.5, hz = cz + (sz - cz) * 0.5;
        var chain = EventState.Chains.Find(c => c.Chain == e.Chain);
        if (chain == null) EventState.Chains.Add(chain = new EventChainUnits { Chain = e.Chain });
        int n = 0;
        var came = new List<long>();
        count = Math.Min(count, 12);
        if (raid) (hx, hz) = (sx, sz); // raiders go back to where they came from
        for (int i = 0; i < count; i++)
        {
            var (ox, oz) = UnitRules.FormationOffset(i, count);
            long id = SpawnEnemy(kind.Id, sx + ox * 1.6, sz + oz * 1.6, hx, hz);
            if (id == 0) continue;
            n++;
            chain.Units.Add(id);
            came.Add(id);
        }
        if (raid) EventRaidCame(e.Team, kind.Id, came, sx, sz);
        e.HasPos = true;
        (e.X, e.Z) = (sx, sz);
        vars["count"] = n.ToString(CultureInfo.InvariantCulture);
        vars["where"] = EventRules.Direction(sx - cx, sz - cz);
        vars["enemies"] = ThreatRules.CountText(kind.Id, n); // 0.49
        e.Effects.Add($"{n} {(n == 1 || string.IsNullOrEmpty(kind.Plural) ? kind.Name : kind.Plural)} {EventRules.Direction(sx - cx, sz - cz)}");
    }

    /// <summary>
    /// 0.42: a random event whose enemies cannot come (no town centre, enemies off, the colony may not be raided now)
    /// is not rolled – its text would announce a scout that never shows up.
    /// </summary>
    internal bool EventCanHappen(EventDef d, int team)
    {
        foreach (var x in d?.Effects ?? new List<EventEffectDef>())
        {
            if (x.Type != "spawn") continue;
            var kind = EnemyDatabase.Get(x.Enemy);
            if (kind == null || TeamCentre(team) == null || EnemyMode == EnemyMode.Off) return false;
            if (CombatRules.IsBanditKind(kind.Id) && EnemySpawning && !MayRaid(team)) return false;
        }
        return true;
    }

    /// <summary>0.49: {pack0}, {pack1}, …: "etwa 3 Wölfe", what the follow-up of each answer brings now.</summary>
    void EventPackVars49(EventDef def, int team, Dictionary<string, string> vars)
    {
        for (int i = 0; i < def.Choices.Count; i++)
        {
            var spawn = (def.Choices[i].Next ?? new List<EventFollowUp>()).Select(f => EventDatabase.Get(f.Event)).Where(d => d != null)
                .SelectMany(d => d.Effects ?? new List<EventEffectDef>()).FirstOrDefault(x => x.Type == "spawn" && x.Enemy == CombatRules.Wolf);
            if (spawn == null) continue;
            int n = EnemyMode == EnemyMode.Off || TeamCentre(team) == null ? 0 : EnemySpawning ? EventPack49(team, spawn.Count / EventPackFull) : spawn.Count;
            vars["pack" + i] = n == 0 ? "niemand" : n == 1 ? ThreatRules.CountText(spawn.Enemy, 1) : "etwa " + ThreatRules.CountText(spawn.Enemy, n);
        }
    }

    Building TeamCentre(int team) =>
        Buildings?.All.Where(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team).OrderBy(b => b.Id).FirstOrDefault();

    /// <summary>Percent of the active event buffs for a modifier key (added to the research modifiers; cheap when none).</summary>
    double EventModifier(int team, string key)
    {
        var buffs = WorldEvents?.Data.Buffs;
        return buffs == null || buffs.Count == 0 ? 0 : EventRules.BuffPercent(buffs, team, key, EventNow);
    }

    // ---------------------------------------------------------------- tick

    /// <summary>The conditions' view of the world for the team (and a chain's enemies).</summary>
    public EventContext EventContextFor(int team, long chain = 0)
    {
        var clock = Clock ?? new WorldClock();
        var units = chain == 0 ? null : EventState.Chains.Find(c => c.Chain == chain);
        return new EventContext
        {
            Day = clock.Day,
            Age = TechRules.AgeIndex(Tech?.Of(team)),
            Season = clock.Season, // 0.19: the world's real season (GameAuthority.Seasons.cs)
            Weather = clock.Weather.Current,
            Night = clock.Night > 0.5,
            Population = WorkerCount(team),
            Stock = k => VillageCount(team, k),
            ChainCleared = units == null || units.Units.All(id => Units.Get(id) == null),
        };
    }

    void TickWorldEvents(double dt)
    {
        EventState.Clock += dt;
        _eventTimer += dt;
        if (_eventTimer < 1.0) return;
        _eventTimer = 0;
        var s = EventState;
        double now = EventNow;

        // Weather of an event: restored after loading, released when it ran out.
        if (s.Weather is { } w)
        {
            if (now >= s.WeatherUntil)
            {
                if (Clock.WeatherOverride == w)
                {
                    Clock.ChangeWeather(null); // 0.31: and goes gradually
                    BroadcastClock();
                }
                s.Weather = null;
            }
            else if (!_eventWeatherRestored && Clock.WeatherOverride == null)
            {
                Clock.WeatherOverride = w;
                BroadcastClock();
            }
        }
        _eventWeatherRestored = true;

        if (s.Buffs.RemoveAll(b => b.Until <= now) > 0)
        {
            Sink?.Broadcast(new WorldEventEvent(null, s.Buffs.Select(b => b.Clone()).ToList(), EventNow));
            WorldEvents.Raise(null);
        }

        foreach (var e in s.Log.Where(e => e.Open && now >= e.Deadline).ToList())
        {
            var def = EventDatabase.Get(e.Event);
            if (def == null || def.Choices.Count == 0)
            {
                e.Chosen = 0;
                PublishEntry(e, false);
                continue;
            }
            int pick = EventRules.DefaultChoice(def);
            int team = EventRules.TeamOf(e.Team);
            if (!EventRules.Affordable(def.Choices[pick], k => VillageCount(team, k)))
                pick = Enumerable.Range(0, def.Choices.Count).LastOrDefault(i => def.Choices[i].Cost.Count == 0, pick);
            Resolve(e, def, pick, 0);
        }

        foreach (var p in s.Pending.Where(p => now >= p.Due).OrderBy(p => p.Due).ToList())
        {
            var def = EventDatabase.Get(p.Event);
            if (def == null || now > p.Expires)
            {
                s.Pending.Remove(p);
                continue;
            }
            int team = EventRules.TeamOf(p.Team);
            if (!EventRules.Holds(def.Conditions, EventContextFor(team, p.Chain))) continue;
            s.Pending.Remove(p);
            FireEvent(def.Id, p.Chain, team);
        }
        s.Chains.RemoveAll(c => !s.Pending.Any(p => p.Chain == c.Chain) && c.Units.All(id => Units.Get(id) == null));

        if (s.NextRoll <= 0) s.NextRoll = now + EventDatabase.Data.FirstRollSeconds;
        if (!RandomEvents || _players.Count == 0) return;
        foreach (int team in EventTeams())
        {
            if (team == VillageRules.DefaultTeam)
            {
                if (now < s.NextRoll) continue;
                s.NextRoll = now + EventDatabase.Data.CheckSeconds;
            }
            else
            {
                // 0.33: a clan's own roll clock; a new clan gets its first event no sooner than a new world.
                s.TeamRolls ??= new Dictionary<int, double>();
                if (!s.TeamRolls.TryGetValue(team, out double next) || next <= 0)
                {
                    s.TeamRolls[team] = now + EventDatabase.Data.FirstRollSeconds;
                    continue;
                }
                if (now < next) continue;
                s.TeamRolls[team] = now + EventDatabase.Data.CheckSeconds;
            }
            RollRandomEvent(team);
        }
    }

    /// <summary>
    /// 0.33: teams that get random events: without clans team 1 (as before); with clans every team with a player online
    /// (team 1 first, then the clans by id).
    /// </summary>
    List<int> EventTeams()
    {
        if (Teams == null || Teams.Teams.Count == 0) return new List<int> { VillageRules.DefaultTeam };
        return _players.Keys.Select(id => TeamOf(id)).Distinct().OrderBy(t => t).ToList();
    }

    /// <summary>One roll: with the base chance a weighted pick among the ready random events whose conditions hold.</summary>
    EventDef RollRandomEvent(int team)
    {
        var s = EventState;
        if (s.Log.Any(e => e.Open && EventRules.Of(e, team))) return null; // one question at a time (0.33: per team)
        if (EventRng.NextDouble() >= EventDatabase.Data.BaseChance * Math.Max(0, EventIntensity)) return null;
        double now = EventNow;
        var ctx = EventContextFor(team);
        var candidates = EventDatabase.All.Where(d => d.Random && EventRules.Ready(EventRules.CooldownKey(d.Id, team), now, s.Cooldowns) && EventRules.Holds(d.Conditions, ctx) && EventCanHappen(d, team)).ToList();
        var pick = EventRules.Pick(candidates, EventRng.NextDouble());
        if (pick == null || EventRng.NextDouble() >= pick.Chance) return null;
        FireEvent(pick.Id, 0, team);
        return pick;
    }

    /// <summary>Snapshot part: the log and the buffs.</summary>
    void AddWorldEvents(WorldSnapshot snapshot) => snapshot.WorldEvents = WorldEvents?.Data.View();
}
