using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.18 script mods (roadmap stage 46, concept 13.2/13.3/13.4): the authority runs the scripts of the active mods in
// sandboxes (src/Game/ScriptVm.cs, runtime in src/Game/ScriptMods.cs). Only the authority (single player, host,
// dedicated server) has scripts; clients see their effects through the normal events (VillageEvent, NoticeEvent,
// UnitUpsertEvent, WorldEventEvent, …).
//
// Hooks: domain events are queued as they happen (building finished, unit spawned, item crafted, enemy killed, world
// event fired) and handed to the scripts at the next authority tick, never in the middle of another rule (a script
// action cannot change a list some rule is walking). Events caused by a script wait for the following tick. Once per
// second of game time the scripts get on_tick and, when the clock passed dawn (ScriptHooks.DawnHour), on_day_start.
// API: the global table "game" (read: stock, population, time, weather, buildings; actions: give, take, notify,
// spawn_enemy, set_job_priority, fire_event). Every action is checked like a player command (known ids, amounts,
// capacity, enemies on, cooldowns) and counted (ScriptRuntime.MaxActionsPerCall). Everything works on the team
// VillageRules.DefaultTeam (co-op).
public sealed partial class GameAuthority
{
    /// <summary>Queued hooks beyond this many per tick are dropped (logged once).</summary>
    public const int ScriptQueueLimit = 256;
    /// <summary>Most entries game.buildings() returns.</summary>
    public const int ScriptBuildingListLimit = 500;
    /// <summary>Longest text of game.notify.</summary>
    public const int ScriptNoticeLength = 200;

    /// <summary>The scripts of this world (null until the first script is loaded).</summary>
    public ScriptRuntime Scripts { get; private set; }
    /// <summary>Tests (DebugScriptCommand "load"): scripts of a mod by id, also of switched-off mods. Null = none.</summary>
    public Func<string, IReadOnlyList<ScriptSource>> ScriptCatalogue { get; set; }
    /// <summary>A script action was taken: (script, action, detail) (logs, tests).</summary>
    public event Action<ScriptUnit, string, string> ScriptActed;
    /// <summary>A German message about scripts for the players and the log (script switched off).</summary>
    public event Action<string> ScriptMessage;
    /// <summary>Log line of the script system (without "[scripts] ").</summary>
    public event Action<string> ScriptLog;

    readonly List<(string Hook, Func<ScriptVm, object[]> Args)> _scriptQueue = new();
    readonly List<IDisposable> _scriptSubs = new();
    double _scriptTimer;
    double _scriptDawnIndex = double.NaN;
    bool _scriptQueueFull;
    Random _scriptRng;

    // ---------------------------------------------------------------- loading

    ScriptRuntime EnsureScripts()
    {
        if (Scripts != null) return Scripts;
        Scripts = new ScriptRuntime { Seed = Changes.Seed, InstallApi = InstallScriptApi, Log = t => ScriptLog?.Invoke(t) };
        Scripts.Disabled += (u, text) =>
        {
            Sink?.Broadcast(new NoticeEvent(text, true));
            ScriptMessage?.Invoke(text);
        };
        // Sources of the hooks (the bus may be the game-wide one: DisposeScripts unsubscribes).
        if (Events != null)
        {
            _scriptSubs.Add(Events.Subscribe<ItemsCrafted>(OnScriptCrafted));
            _scriptSubs.Add(Events.Subscribe<BuildingPlaced>(OnScriptPlaced));
        }
        UnitKilled += OnScriptUnitKilled;
        EnemySpawned += ScriptUnitSpawned;
        WorldEventFired += OnScriptEventFired;
        return Scripts;
    }

    /// <summary>Loads scripts (the active mods' at the start, or tests); returns the loaded units (broken ones switched off).</summary>
    public List<ScriptUnit> LoadScripts(IEnumerable<ScriptSource> sources)
    {
        var list = new List<ScriptUnit>();
        foreach (var src in sources ?? Enumerable.Empty<ScriptSource>()) list.Add(EnsureScripts().Load(src));
        return list;
    }

    /// <summary>Removes the scripts of a mod; returns how many.</summary>
    public int UnloadScripts(string modId)
    {
        _commands?.UnregisterOwner(modId); // 0.31: the mod's chat commands go with its scripts
        return Scripts?.Unload(modId) ?? 0;
    }

    /// <summary>Ends the script system of this authority (unsubscribes from the game-wide bus).</summary>
    public void DisposeScripts()
    {
        foreach (var s in _scriptSubs) s.Dispose();
        _scriptSubs.Clear();
        if (Scripts == null) return;
        UnitKilled -= OnScriptUnitKilled;
        EnemySpawned -= ScriptUnitSpawned;
        WorldEventFired -= OnScriptEventFired;
        Scripts = null;
        _scriptQueue.Clear();
    }

    /// <summary>German status lines of all scripts (debug window, mod manager).</summary>
    public IEnumerable<string> ScriptStatus() => Scripts?.Units.Select(u => u.Status) ?? Enumerable.Empty<string>();

    bool HandleScripts(GameCommand command)
    {
        if (command is not DebugScriptCommand d) return false;
        if (!AllowDebugCommands) return true;
        switch (d.Op)
        {
            case "load":
                var sources = ScriptCatalogue?.Invoke(d.Mod) ?? Array.Empty<ScriptSource>();
                if (sources.Count == 0) ScriptLog?.Invoke($"debug load {d.Mod}: no scripts known");
                UnloadScripts(d.Mod);
                LoadScripts(sources);
                break;
            case "unload":
                ScriptLog?.Invoke($"debug unload {d.Mod}: {UnloadScripts(d.Mod)} scripts");
                break;
            case "hook" when ScriptHooks.All.Contains(d.Hook):
                QueueScriptHook(d.Hook, d.Hook == ScriptHooks.DayStart ? vm => new object[] { (double)(Clock?.Day ?? 1) }
                    : d.Hook == ScriptHooks.Tick ? vm => new object[] { 1.0 } : null);
                break;
        }
        return true;
    }

    // ---------------------------------------------------------------- hook sources

    void QueueScriptHook(string hook, Func<ScriptVm, object[]> args)
    {
        if (Scripts == null || !Scripts.Wants(hook)) return;
        if (_scriptQueue.Count >= ScriptQueueLimit)
        {
            if (!_scriptQueueFull) ScriptLog?.Invoke($"queue full ({ScriptQueueLimit}): {hook} and later hooks of this tick dropped");
            _scriptQueueFull = true;
            return;
        }
        _scriptQueue.Add((hook, args));
    }

    void OnScriptCrafted(ItemsCrafted e) =>
        QueueScriptHook(ScriptHooks.ItemCrafted, vm => new object[] { ScriptObject(vm, ("recipe", e.RecipeId), ("item", e.MainOutput), ("count", e.OutputCount), ("player", e.NetId)) });

    void OnScriptPlaced(BuildingPlaced e)
    {
        if (Buildings?.Get(e.BuildingId) is { Construction: null } b) ScriptBuildingFinished(b); // placed finished (no site)
    }

    /// <summary>A building is finished (site done or placed without a site).</summary>
    void ScriptBuildingFinished(Building b)
    {
        if (Scripts == null || b == null) return;
        long id = b.Id;
        string def = b.Def;
        int x = b.X, z = b.Z, team = VillageRules.TeamOf(b);
        QueueScriptHook(ScriptHooks.BuildingFinished, vm => new object[] { ScriptObject(vm, ("id", id), ("def", def), ("x", x), ("z", z), ("team", team)) });
    }

    /// <summary>A unit appeared (worker trained or spawned, enemy spawned).</summary>
    void ScriptUnitSpawned(Unit u)
    {
        if (Scripts == null || u == null) return;
        long id = u.Id;
        string kind = u.Kind;
        int team = u.Team;
        bool enemy = CombatRules.IsHostile(u);
        double x = u.X, z = u.Z;
        QueueScriptHook(ScriptHooks.UnitSpawned, vm => new object[] { ScriptObject(vm, ("id", id), ("kind", kind), ("team", team), ("enemy", enemy), ("x", x), ("z", z)) });
    }

    void OnScriptUnitKilled(Unit u, long byUnit, int byNet)
    {
        if (!CombatRules.IsHostile(u)) return;
        long id = u.Id;
        string kind = u.Kind;
        QueueScriptHook(ScriptHooks.EnemyKilled, vm => new object[] { ScriptObject(vm, ("id", id), ("kind", kind), ("by_unit", byUnit), ("by_player", byNet)) });
    }

    void OnScriptEventFired(EventEntry e)
    {
        long id = e.Id;
        string ev = e.Event, title = e.Title;
        QueueScriptHook(ScriptHooks.EventFired, vm => new object[] { ScriptObject(vm, ("id", id), ("event", ev), ("title", title)) });
    }

    static ScriptTable ScriptObject(ScriptVm vm, params (string Key, object Value)[] fields)
    {
        var t = vm.NewTable();
        foreach (var (k, v) in fields) vm.Put(t, k, v);
        return t;
    }

    // ---------------------------------------------------------------- tick

    void TickScripts(double dt)
    {
        if (Scripts == null) return;
        if (_scriptQueue.Count > 0)
        {
            var batch = _scriptQueue.ToList(); // hooks caused by these calls wait for the next tick
            _scriptQueue.Clear();
            _scriptQueueFull = false;
            foreach (var (hook, args) in batch) Scripts.Dispatch(hook, args);
        }
        _scriptTimer += dt;
        if (_scriptTimer < 1.0) return;
        double seconds = Math.Min(_scriptTimer, 60);
        _scriptTimer = 0;
        if (Clock != null)
        {
            double dawn = Math.Floor((Clock.TotalHours - ScriptHooks.DawnHour) / 24.0);
            if (!double.IsNaN(_scriptDawnIndex) && dawn > _scriptDawnIndex)
            {
                int day = Clock.Day;
                if (Scripts.Wants(ScriptHooks.DayStart))
                {
                    ScriptLog?.Invoke($"dawn of day {day}: on_day_start");
                    Scripts.Dispatch(ScriptHooks.DayStart, vm => new object[] { (double)day });
                }
            }
            _scriptDawnIndex = dawn;
        }
        if (Scripts.Wants(ScriptHooks.Tick)) Scripts.Dispatch(ScriptHooks.Tick, vm => new object[] { seconds });
    }

    // ---------------------------------------------------------------- API ("game" table)

    void InstallScriptApi(ScriptUnit unit)
    {
        var vm = unit.Vm;
        var g = new ScriptTable();
        vm.Globals.Set("game", g);
        int team = VillageRules.DefaultTeam;
        string who = unit.Label;

        void Def(string name, Func<ScriptVm, object[], object[]> body) => g.Set(name, ScriptVm.Fn("game." + name, body));
        InstallChatApi(unit, g); // 0.31 game.register_command, game.chat (GameAuthority.ScriptChat.cs)

        // read
        Def("stock", (v, a) => ScriptVm.One((double)VillageCount(team, ScriptKey(ScriptVm.StrArg(a, 0, "game.stock")))));
        Def("population", (v, a) => ScriptVm.One((double)WorkerCount(team)));
        Def("day", (v, a) => ScriptVm.One((double)(Clock?.Day ?? 1)));
        Def("time", (v, a) =>
        {
            var c = Clock ?? new WorldClock();
            double h = c.HourOfDay;
            return ScriptVm.One(ScriptObject(v, ("day", c.Day), ("hour", Math.Floor(h)), ("minute", Math.Floor((h - Math.Floor(h)) * 60)),
                ("hours", Math.Round(h, 3)), ("night", c.Night > 0.5)));
        });
        Def("weather", (v, a) => ScriptVm.One((Clock ?? new WorldClock()).Weather.Current.ToString().ToLowerInvariant()));
        Def("season", (v, a) => ScriptVm.One(SeasonRules.Key(Clock?.Season ?? 0))); // 0.19: "spring" .. "winter"
        Def("enemies_on", (v, a) => ScriptVm.One(EnemyMode != EnemyMode.Off));
        Def("item_name", (v, a) => ScriptVm.One(EventRules.ItemName(ScriptKey(ScriptVm.StrArg(a, 0, "game.item_name")))));
        Def("buildings", (v, a) =>
        {
            string filter = ScriptVm.Arg(a, 0) == null ? null : ScriptVm.StrArg(a, 0, "game.buildings");
            if (filter != null) filter = (BuildingDatabase.Resolve(filter) ?? BuildingDatabase.Resolve("building." + filter))?.Id ?? filter; // 0.40: a retired type counts its replacement
            var list = v.NewTable();
            int n = 0;
            foreach (var b in (Buildings?.All ?? Enumerable.Empty<Building>()).OrderBy(b => b.Id))
            {
                if (filter != null && b.Def != filter && b.Def != "building." + filter) continue;
                if (n >= ScriptBuildingListLimit) break;
                v.Charge(2);
                v.Put(list, ++n, ScriptObject(v, ("id", b.Id), ("def", b.Def), ("x", b.X), ("z", b.Z), ("team", VillageRules.TeamOf(b)),
                    ("finished", b.Construction == null), ("level", b.Level)));
            }
            return ScriptVm.One(list);
        });
        Def("log", (v, a) =>
        {
            ScriptLog?.Invoke($"{who}: {string.Join(" ", a.Select(ScriptVm.ToText))}");
            return null;
        });

        // actions
        Def("give", (v, a) =>
        {
            Scripts.CountAction("give");
            string key = ScriptKey(ScriptVm.StrArg(a, 0, "game.give"));
            int n = ScriptAmount(a, 1, "game.give");
            if (!VillageRules.CanDeposit(key)) throw new ScriptError($"game.give: „{key}“ kann nicht ins Dorflager");
            int added = StockAdd(team, key, n);
            if (added > 0) SyncVillage(team, key);
            Acted(unit, "give", $"{key} +{added} (wanted {n})");
            return ScriptVm.One((double)added);
        });
        Def("take", (v, a) =>
        {
            Scripts.CountAction("take");
            string key = ScriptKey(ScriptVm.StrArg(a, 0, "game.take"));
            int n = ScriptAmount(a, 1, "game.take");
            if (key != VillageRules.Food && ItemDatabase.Get(key) == null) throw new ScriptError($"game.take: unbekannter Gegenstand „{key}“");
            int taken = Village?.Take(team, key, n) ?? 0;
            if (taken > 0) SyncVillage(team, key);
            Acted(unit, "take", $"{key} -{taken} (wanted {n})");
            return ScriptVm.One((double)taken);
        });
        Def("notify", (v, a) =>
        {
            Scripts.CountAction("notify");
            string text = CleanNotice(ScriptVm.StrArg(a, 0, "game.notify"));
            if (text.Length == 0) throw new ScriptError("game.notify: leerer Text");
            bool warn = ScriptVm.Truthy(ScriptVm.Arg(a, 1));
            Sink?.Broadcast(new NoticeEvent(text, warn));
            Acted(unit, "notify", $"'{text}'");
            return ScriptVm.One(true);
        });
        Def("spawn_enemy", (v, a) =>
        {
            Scripts.CountAction("spawn_enemy");
            string kind = ScriptVm.StrArg(a, 0, "game.spawn_enemy");
            int count = (int)Math.Floor(ScriptVm.NumArg(a, 1, "game.spawn_enemy", 1));
            if (EnemyDatabase.Get(kind) == null) throw new ScriptError($"game.spawn_enemy: unbekannte Gegnerart „{kind}“");
            if (count < 1 || count > 5) throw new ScriptError("game.spawn_enemy: Anzahl muss 1 bis 5 sein");
            int n = EnemyMode == EnemyMode.Off ? 0 : ScriptSpawnEnemies(kind, count, ScriptVm.NumArg(a, 2, "game.spawn_enemy", 45));
            Acted(unit, "spawn_enemy", $"{kind} x{n} (wanted {count}, enemies {(EnemyMode == EnemyMode.Off ? "off" : "on")})");
            return ScriptVm.One((double)n);
        });
        Def("set_job_priority", (v, a) =>
        {
            Scripts.CountAction("set_job_priority");
            string cat = ScriptVm.StrArg(a, 0, "game.set_job_priority");
            double p = ScriptVm.NumArg(a, 1, "game.set_job_priority");
            if (JobRules.Parse(cat) == null) throw new ScriptError($"game.set_job_priority: unbekannte Arbeit „{cat}“ ({string.Join(", ", JobRules.Keys)})");
            if (p < 0 || p > JobRules.MaxPriority || p != Math.Floor(p)) throw new ScriptError($"game.set_job_priority: Stufe muss 0 bis {JobRules.MaxPriority} sein");
            SetJobPriority(NetConst.HostNetId, new JobPriorityCommand(cat, (int)p)); // the player command's own path
            Acted(unit, "set_job_priority", $"{cat}={p}");
            return ScriptVm.One(true);
        });
        Def("fire_event", (v, a) =>
        {
            Scripts.CountAction("fire_event");
            string id = ScriptVm.StrArg(a, 0, "game.fire_event");
            var def = EventDatabase.Get(id) ?? EventDatabase.Get("event." + id);
            if (def == null) throw new ScriptError($"game.fire_event: unbekanntes Ereignis „{id}“ (data/events.json)");
            bool ready = EventRules.Ready(def.Id, EventNow, EventState.Cooldowns) && !(def.Choices.Count > 0 && EventState.Log.Any(e => e.Open && EventRules.Of(e, team))); // 0.33: team 1's question
            var e = ready ? FireEvent(def.Id) : null;
            Acted(unit, "fire_event", $"{def.Id} {(e != null ? $"fired #{e.Id}" : "refused (cooldown or open question)")}");
            return ScriptVm.One(e != null);
        });
    }

    void Acted(ScriptUnit unit, string action, string detail)
    {
        ScriptLog?.Invoke($"{unit.Label} {action}: {detail}");
        ScriptActed?.Invoke(unit, action, detail);
    }

    /// <summary>"bread" → "item.bread", "food" → village food; full ids stay.</summary>
    static string ScriptKey(string name)
    {
        name = (name ?? "").Trim();
        if (name.Contains('.')) return name;
        return name switch
        {
            "food" => VillageRules.Food,
            "water" => VillageRules.Water,
            _ => "item." + name,
        };
    }

    static int ScriptAmount(object[] a, int i, string fn)
    {
        double n = ScriptVm.NumArg(a, i, fn);
        if (n < 1 || n > 1000 || n != Math.Floor(n)) throw new ScriptError($"{fn}: Menge muss eine ganze Zahl von 1 bis 1000 sein");
        return (int)n;
    }

    static string CleanNotice(string text)
    {
        var chars = (text ?? "").Where(c => !char.IsControl(c)).ToArray();
        string s = new string(chars).Trim();
        return s.Length <= ScriptNoticeLength ? s : s[..ScriptNoticeLength];
    }

    /// <summary>Enemies of a kind on land <paramref name="distance"/> m from the town centre (15..150), roaming towards it.</summary>
    int ScriptSpawnEnemies(string kind, int count, double distance)
    {
        var tc = TeamCentre(VillageRules.DefaultTeam);
        if (tc == null) return 0;
        var f = tc.GetFootprint();
        double cx = f.CenterX, cz = f.CenterZ, d = Math.Clamp(distance, 15, 150);
        _scriptRng ??= new Random(unchecked(Changes.Seed * 97 + 5));
        double a0 = _scriptRng.NextDouble() * Math.Tau;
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
            if (reach.Spot(cx, cz, a0, d, DryGround) is not { } near) return 0;
            (sx, sz) = near;
        }
        double hx = cx + (sx - cx) * 0.5, hz = cz + (sz - cz) * 0.5;
        int n = 0;
        for (int i = 0; i < count; i++)
        {
            var (ox, oz) = UnitRules.FormationOffset(i, count);
            if (SpawnEnemy(kind, sx + ox * 1.6, sz + oz * 1.6, hx, hz) != 0) n++;
        }
        return n;
    }
}
