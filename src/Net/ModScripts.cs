using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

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
// 0.50: a class of its own; what the scripts need from the rest of the game comes through IScriptHost (GameAuthority.ScriptHost50.cs).
public sealed partial class ModScripts
{
    readonly IScriptHost _host;

    internal ModScripts(IScriptHost host) => _host = host;

    /// <summary>Queued hooks beyond this many per tick are dropped (logged once).</summary>
    public const int QueueLimit = 256;
    /// <summary>Most entries game.buildings() returns.</summary>
    public const int BuildingListLimit = 500;
    /// <summary>Longest text of game.notify.</summary>
    public const int NoticeLength = 200;

    /// <summary>The scripts of this world (null until the first script is loaded).</summary>
    public ScriptRuntime Runtime { get; private set; }
    /// <summary>Tests (DebugScriptCommand "load"): scripts of a mod by id, also of switched-off mods. Null = none.</summary>
    public Func<string, IReadOnlyList<ScriptSource>> Catalogue { get; set; }
    /// <summary>A script action was taken: (script, action, detail) (logs, tests).</summary>
    public event Action<ScriptUnit, string, string> ActionTaken;
    /// <summary>A German message about scripts for the players and the log (script switched off).</summary>
    public event Action<string> Message;
    /// <summary>Log line of the script system (without "[scripts] ").</summary>
    public event Action<string> Log;

    readonly List<(string Hook, Func<ScriptVm, object[]> Args)> _queue = new();
    IDisposable _listening;
    double _timer;
    double _dawnIndex = double.NaN;
    bool _queueFull;

    // ---------------------------------------------------------------- loading

    ScriptRuntime Ensure()
    {
        if (Runtime != null) return Runtime;
        Runtime = new ScriptRuntime { Seed = _host.Seed, InstallApi = InstallApi, Log = t => Log?.Invoke(t) };
        Runtime.Disabled += (u, text) =>
        {
            _host.Broadcast(new NoticeEvent(text, true));
            Message?.Invoke(text);
        };
        _listening = _host.Listen(this); // the sources of the hooks; the bus may be the game-wide one: Stop ends it
        return Runtime;
    }

    /// <summary>Loads scripts (the active mods' at the start, or tests); returns the loaded units (broken ones switched off).</summary>
    public List<ScriptUnit> Load(IEnumerable<ScriptSource> sources)
    {
        var list = new List<ScriptUnit>();
        foreach (var src in sources ?? Enumerable.Empty<ScriptSource>()) list.Add(Ensure().Load(src));
        return list;
    }

    /// <summary>Removes the scripts of a mod; returns how many.</summary>
    public int Unload(string modId)
    {
        _host.RemoveCommands(modId); // 0.31: the mod's chat commands go with its scripts
        return Runtime?.Unload(modId) ?? 0;
    }

    /// <summary>Ends the script system of this authority (unsubscribes from the game-wide bus).</summary>
    public void Stop()
    {
        _listening?.Dispose();
        _listening = null;
        if (Runtime == null) return;
        Runtime = null;
        _queue.Clear();
    }

    /// <summary>German status lines of all scripts (debug window, mod manager).</summary>
    public IEnumerable<string> Status() => Runtime?.Units.Select(u => u.Status) ?? Enumerable.Empty<string>();

    /// <summary>Test commands (DebugScriptCommand); false = another command.</summary>
    public bool Handle(GameCommand command)
    {
        if (command is not DebugScriptCommand d) return false;
        if (!_host.DebugAllowed) return true;
        switch (d.Op)
        {
            case "load":
                var sources = Catalogue?.Invoke(d.Mod) ?? Array.Empty<ScriptSource>();
                if (sources.Count == 0) Log?.Invoke($"debug load {d.Mod}: no scripts known");
                Unload(d.Mod);
                Load(sources);
                break;
            case "unload":
                Log?.Invoke($"debug unload {d.Mod}: {Unload(d.Mod)} scripts");
                break;
            case "hook" when ScriptHooks.All.Contains(d.Hook):
                Queue(d.Hook, d.Hook == ScriptHooks.DayStart ? vm => new object[] { (double)(_host.Clock?.Day ?? 1) }
                    : d.Hook == ScriptHooks.Tick ? vm => new object[] { 1.0 } : null);
                break;
        }
        return true;
    }

    // ---------------------------------------------------------------- hook sources

    void Queue(string hook, Func<ScriptVm, object[]> args)
    {
        if (Runtime == null || !Runtime.Wants(hook)) return;
        if (_queue.Count >= QueueLimit)
        {
            if (!_queueFull) Log?.Invoke($"queue full ({QueueLimit}): {hook} and later hooks of this tick dropped");
            _queueFull = true;
            return;
        }
        _queue.Add((hook, args));
    }

    internal void Crafted(ItemsCrafted e) =>
        Queue(ScriptHooks.ItemCrafted, vm => new object[] { Object(vm, ("recipe", e.RecipeId), ("item", e.MainOutput), ("count", e.OutputCount), ("player", e.NetId)) });

    /// <summary>A building is finished (site done or placed without a site).</summary>
    internal void BuildingFinished(Building b)
    {
        if (Runtime == null || b == null) return;
        long id = b.Id;
        string def = b.Def;
        int x = b.X, z = b.Z, team = VillageRules.TeamOf(b);
        Queue(ScriptHooks.BuildingFinished, vm => new object[] { Object(vm, ("id", id), ("def", def), ("x", x), ("z", z), ("team", team)) });
    }

    /// <summary>A unit appeared (worker trained or spawned, enemy spawned).</summary>
    internal void UnitSpawned(Unit u)
    {
        if (Runtime == null || u == null) return;
        long id = u.Id;
        string kind = u.Kind;
        int team = u.Team;
        bool enemy = CombatRules.IsHostile(u);
        double x = u.X, z = u.Z;
        Queue(ScriptHooks.UnitSpawned, vm => new object[] { Object(vm, ("id", id), ("kind", kind), ("team", team), ("enemy", enemy), ("x", x), ("z", z)) });
    }

    internal void UnitKilled(Unit u, long byUnit, int byNet)
    {
        if (!CombatRules.IsHostile(u)) return;
        long id = u.Id;
        string kind = u.Kind;
        Queue(ScriptHooks.EnemyKilled, vm => new object[] { Object(vm, ("id", id), ("kind", kind), ("by_unit", byUnit), ("by_player", byNet)) });
    }

    internal void EventFired(EventEntry e)
    {
        long id = e.Id;
        string ev = e.Event, title = e.Title;
        Queue(ScriptHooks.EventFired, vm => new object[] { Object(vm, ("id", id), ("event", ev), ("title", title)) });
    }

    static ScriptTable Object(ScriptVm vm, params (string Key, object Value)[] fields)
    {
        var t = vm.NewTable();
        foreach (var (k, v) in fields) vm.Put(t, k, v);
        return t;
    }

    // ---------------------------------------------------------------- tick

    internal void Tick(double dt)
    {
        if (Runtime == null) return;
        if (_queue.Count > 0)
        {
            var batch = _queue.ToList(); // hooks caused by these calls wait for the next tick
            _queue.Clear();
            _queueFull = false;
            foreach (var (hook, args) in batch) Runtime.Dispatch(hook, args);
        }
        _timer += dt;
        if (_timer < 1.0) return;
        double seconds = Math.Min(_timer, 60);
        _timer = 0;
        if (_host.Clock != null)
        {
            double dawn = Math.Floor((_host.Clock.TotalHours - ScriptHooks.DawnHour) / 24.0);
            if (!double.IsNaN(_dawnIndex) && dawn > _dawnIndex)
            {
                int day = _host.Clock.Day;
                if (Runtime.Wants(ScriptHooks.DayStart))
                {
                    Log?.Invoke($"dawn of day {day}: on_day_start");
                    Runtime.Dispatch(ScriptHooks.DayStart, vm => new object[] { (double)day });
                }
            }
            _dawnIndex = dawn;
        }
        if (Runtime.Wants(ScriptHooks.Tick)) Runtime.Dispatch(ScriptHooks.Tick, vm => new object[] { seconds });
    }

    // ---------------------------------------------------------------- API ("game" table)

    void InstallApi(ScriptUnit unit)
    {
        var vm = unit.Vm;
        var g = new ScriptTable();
        vm.Globals.Set("game", g);
        int team = VillageRules.DefaultTeam;
        string who = unit.Label;

        void Def(string name, Func<ScriptVm, object[], object[]> body) => g.Set(name, ScriptVm.Fn("game." + name, body));
        InstallChatApi(unit, g); // 0.31 game.register_command, game.chat (ModScripts.Chat.cs)

        // read
        Def("stock", (v, a) => ScriptVm.One((double)_host.StockCount(team, ScriptKey(ScriptVm.StrArg(a, 0, "game.stock")))));
        Def("population", (v, a) => ScriptVm.One((double)_host.Population(team)));
        Def("day", (v, a) => ScriptVm.One((double)(_host.Clock?.Day ?? 1)));
        Def("time", (v, a) =>
        {
            var c = _host.Clock ?? new WorldClock();
            double h = c.HourOfDay;
            return ScriptVm.One(Object(v, ("day", c.Day), ("hour", Math.Floor(h)), ("minute", Math.Floor((h - Math.Floor(h)) * 60)),
                ("hours", Math.Round(h, 3)), ("night", c.Night > 0.5)));
        });
        Def("weather", (v, a) => ScriptVm.One((_host.Clock ?? new WorldClock()).Weather.Current.ToString().ToLowerInvariant()));
        Def("season", (v, a) => ScriptVm.One(SeasonRules.Key(_host.Clock?.Season ?? 0))); // 0.19: "spring" .. "winter"
        Def("enemies_on", (v, a) => ScriptVm.One(_host.EnemiesOn));
        Def("item_name", (v, a) => ScriptVm.One(EventRules.ItemName(ScriptKey(ScriptVm.StrArg(a, 0, "game.item_name")))));
        Def("buildings", (v, a) =>
        {
            string filter = ScriptVm.Arg(a, 0) == null ? null : ScriptVm.StrArg(a, 0, "game.buildings");
            if (filter != null) filter = (BuildingDatabase.Resolve(filter) ?? BuildingDatabase.Resolve("building." + filter))?.Id ?? filter; // 0.40: a retired type counts its replacement
            var list = v.NewTable();
            int n = 0;
            foreach (var b in _host.Buildings.OrderBy(b => b.Id))
            {
                if (filter != null && b.Def != filter && b.Def != "building." + filter) continue;
                if (n >= BuildingListLimit) break;
                v.Charge(2);
                v.Put(list, ++n, Object(v, ("id", b.Id), ("def", b.Def), ("x", b.X), ("z", b.Z), ("team", VillageRules.TeamOf(b)),
                    ("finished", b.Construction == null), ("level", b.Level)));
            }
            return ScriptVm.One(list);
        });
        Def("log", (v, a) =>
        {
            Log?.Invoke($"{who}: {string.Join(" ", a.Select(ScriptVm.ToText))}");
            return null;
        });

        // actions
        Def("give", (v, a) =>
        {
            Runtime.CountAction("give");
            string key = ScriptKey(ScriptVm.StrArg(a, 0, "game.give"));
            int n = ScriptAmount(a, 1, "game.give");
            if (!VillageRules.CanDeposit(key)) throw new ScriptError($"game.give: „{key}“ kann nicht ins Dorflager");
            int added = _host.AddToStock(team, key, n);
            Acted(unit, "give", $"{key} +{added} (wanted {n})");
            return ScriptVm.One((double)added);
        });
        Def("take", (v, a) =>
        {
            Runtime.CountAction("take");
            string key = ScriptKey(ScriptVm.StrArg(a, 0, "game.take"));
            int n = ScriptAmount(a, 1, "game.take");
            if (key is not (VillageRules.Food or VillageRules.Water) && ItemDatabase.Get(key) == null) throw new ScriptError($"game.take: unbekannter Gegenstand „{key}“");
            int taken = _host.TakeFromStock(team, key, n);
            Acted(unit, "take", $"{key} -{taken} (wanted {n})");
            return ScriptVm.One((double)taken);
        });
        Def("notify", (v, a) =>
        {
            Runtime.CountAction("notify");
            string text = CleanNotice(ScriptVm.StrArg(a, 0, "game.notify"));
            if (text.Length == 0) throw new ScriptError("game.notify: leerer Text");
            bool warn = ScriptVm.Truthy(ScriptVm.Arg(a, 1));
            _host.Broadcast(new NoticeEvent(text, warn));
            Acted(unit, "notify", $"'{text}'");
            return ScriptVm.One(true);
        });
        Def("spawn_enemy", (v, a) =>
        {
            Runtime.CountAction("spawn_enemy");
            string kind = ScriptVm.StrArg(a, 0, "game.spawn_enemy");
            int count = (int)Math.Floor(ScriptVm.NumArg(a, 1, "game.spawn_enemy", 1));
            if (EnemyDatabase.Get(kind) == null) throw new ScriptError($"game.spawn_enemy: unbekannte Gegnerart „{kind}“");
            if (count < 1 || count > 5) throw new ScriptError("game.spawn_enemy: Anzahl muss 1 bis 5 sein");
            int n = _host.EnemiesOn ? _host.SpawnEnemies(kind, count, ScriptVm.NumArg(a, 2, "game.spawn_enemy", 45)) : 0;
            Acted(unit, "spawn_enemy", $"{kind} x{n} (wanted {count}, enemies {(_host.EnemiesOn ? "on" : "off")})");
            return ScriptVm.One((double)n);
        });
        Def("set_job_priority", (v, a) =>
        {
            Runtime.CountAction("set_job_priority");
            string cat = ScriptVm.StrArg(a, 0, "game.set_job_priority");
            double p = ScriptVm.NumArg(a, 1, "game.set_job_priority");
            if (JobRules.Parse(cat) == null) throw new ScriptError($"game.set_job_priority: unbekannte Arbeit „{cat}“ ({string.Join(", ", JobRules.Keys)})");
            if (p < 0 || p > JobRules.MaxPriority || p != Math.Floor(p)) throw new ScriptError($"game.set_job_priority: Stufe muss 0 bis {JobRules.MaxPriority} sein");
            _host.SetJobPriority(cat, (int)p);
            Acted(unit, "set_job_priority", $"{cat}={p}");
            return ScriptVm.One(true);
        });
        Def("fire_event", (v, a) =>
        {
            Runtime.CountAction("fire_event");
            string id = ScriptVm.StrArg(a, 0, "game.fire_event");
            var def = EventDatabase.Get(id) ?? EventDatabase.Get("event." + id);
            if (def == null) throw new ScriptError($"game.fire_event: unbekanntes Ereignis „{id}“ (data/events.json)");
            var e = _host.FireEvent(def);
            Acted(unit, "fire_event", $"{def.Id} {(e != null ? $"fired #{e.Id}" : "refused (cooldown or open question)")}");
            return ScriptVm.One(e != null);
        });
    }

    void Acted(ScriptUnit unit, string action, string detail)
    {
        Log?.Invoke($"{unit.Label} {action}: {detail}");
        ActionTaken?.Invoke(unit, action, detail);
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
        return s.Length <= NoticeLength ? s : s[..NoticeLength];
    }
}
