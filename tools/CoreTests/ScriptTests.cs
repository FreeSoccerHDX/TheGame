using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.18 script mods (roadmap stage 46): the Lua-subset interpreter, its sandbox limits, the hooks from the
/// authority, the validated game API, scripts switched off after errors, the example mods and the manifest field.</summary>
public static class ScriptTests
{
    const int Seed = 777;
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("scripts: Lua subset (arithmetic, strings, tables, closures, multiple returns, loops, pcall, library)", Language);
        add("scripts: sandbox has no io/os/debug/load/require/metatables; syntax errors are German messages, not crashes", Sandbox);
        add("scripts: limits stop endless loops, deep recursion, memory growth and deep nesting; pcall cannot catch them", Limits);
        add("scripts: deterministic (same steps, same random numbers, pairs in insertion order)", Determinism);
        add("scripts: hooks from the authority (building, unit, crafted, enemy killed, event fired, on_tick, on_day_start at dawn)", Hooks);
        add("scripts: game API actions are validated like player commands; errors switch the script off with a German message", Actions);
        add("scripts51: game.take knows water by its short name", TakeWater);
        add("scripts: example mods: dawn script gives 5 apples when bread < 10; endless loop is stopped and switched off", ExampleMods);
        add("scripts: manifest field 'scripts', file order, scripts in the content hash, debug command only with debug commands", Manifest);
    }

    // ---------------------------------------------------------------- fixtures

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    sealed class NetSink : IEventSink
    {
        public readonly List<(int To, GameEvent E)> Sent = new();
        public void Send(int netId, GameEvent e) => Sent.Add((netId, e));
        public void Broadcast(GameEvent e) => Sent.Add((0, e));
        public IEnumerable<T> Of<T>() => Sent.Select(s => s.E).OfType<T>();
    }

    sealed class World
    {
        public GameAuthority A;
        public NetSink Sink;
        public Building Tc;
        public List<string> Log = new();
        public List<string> Messages = new();
    }

    static World Setup(double hour = 10)
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        EventDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "events.json")));
        var w = new World { Sink = new NetSink() };
        w.A = new GameAuthority(new WorldChanges(Seed) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = w.Sink, Events = new EventBus(), EnemySpawning = false, RandomEvents = false,
            Clock = new WorldClock(Seed, hour) { Frozen = false },
        };
        w.A.Village = new VillageStore();
        w.A.AddPlayer(Me, new Inventory(8), 0, 0);
        w.Tc = w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        w.A.SeedStartStock(Team);
        w.A.Scripts.Log += t => w.Log.Add(t);
        w.A.Scripts.Message += t => w.Messages.Add(t);
        return w;
    }

    static ScriptUnit Load(World w, string code, string file = "test.lua", string mod = "test") =>
        w.A.Scripts.Load(new[] { new ScriptSource { ModId = mod, ModName = "Test-Mod", File = file, Code = code } }).Single();

    static object Run(string code, string expr = "result")
    {
        var vm = new ScriptVm();
        vm.Load(code);
        return vm.Globals.Get(expr);
    }

    static string Text(string code) => ScriptVm.ToText(Run(code));

    // ---------------------------------------------------------------- language

    static void Language()
    {
        Assert.Equal("7", Text("result = 1 + 2 * 3"), "precedence");
        Assert.Equal("512", Text("result = 2 ^ 3 ^ 2"), "^ right associative");
        Assert.Equal("3", Text("result = 7 // 2"), "floor division");
        Assert.Equal("2", Text("result = -7 % 3"), "Lua modulo sign");
        Assert.Equal("0.5", Text("result = 1 / 2"), "float text");
        Assert.Equal("ab12", Text("result = 'a' .. \"b\" .. 1 .. 2"), "concat numbers");
        Assert.Equal("11", Text("result = '10' + 1"), "string coerced in arithmetic");
        Assert.Equal("true", Text("result = not nil and (1 < 2) and 'x' ~= 'y'"), "logic");
        Assert.Equal("b", Text("result = nil or false or 'b'"), "or returns value");
        Assert.Equal("3", Text("local t = {1, 2, 3}; result = #t"), "length");
        Assert.Equal("5", Text("result = #'hallo'"), "string length");
        Assert.Equal("55", Text("local function fib(n) if n < 2 then return n end return fib(n-1) + fib(n-2) end result = fib(10)"), "recursion");
        Assert.Equal("3", Text("local function counter() local c = 0 return function() c = c + 1 return c end end local f = counter() f() f() result = f()"), "closure upvalue");
        Assert.Equal("1-2", Text("local function two() return 1, 2 end local a, b = two() result = a .. '-' .. b"), "multiple returns");
        Assert.Equal("3", Text("local function two() return 1, 2 end local t = {two()} result = #t + 1"), "last call expands in constructor");
        Assert.Equal("1", Text("local function two() return 1, 2 end local t = {(two())} result = #t"), "parentheses truncate");
        Assert.Equal("15", Text("result = 0 for i = 1, 5 do result = result + i end"), "numeric for");
        Assert.Equal("10", Text("result = 0 for i = 10, 1, -3 do result = result + 1 end result = result + 6"), "for with negative step");
        Assert.Equal("6", Text("result = 0 local t = {1, 2, 3} for i, v in ipairs(t) do result = result + v end"), "ipairs");
        Assert.Equal("a1b2", Text("result = '' local t = {} t.a = 1 t.b = 2 for k, v in pairs(t) do result = result .. k .. v end"), "pairs in insertion order");
        Assert.Equal("4", Text("result = 0 repeat result = result + 1 until result >= 4"), "repeat");
        Assert.Equal("3", Text("result = 0 while true do result = result + 1 if result == 3 then break end end"), "break");
        Assert.Equal("ok", Text("local t = {x = {y = 'ok'}} result = t.x.y"), "nested fields");
        Assert.Equal("HALLO", Text("local s = 'hallo' result = s:upper()"), "string method");
        Assert.Equal("all", Text("result = ('hallo'):sub(2, 4)"), "string.sub via method");
        Assert.Equal("10", Text("local obj = {v = 4} function obj:add(n) self.v = self.v + n return self end result = obj:add(6).v"), "method definition");
        Assert.Equal("007 3.50 x", Text("result = string.format('%03d %.2f %s', 7, 3.5, 'x')"), "string.format");
        Assert.Equal("1,2,3", Text("local t = {3, 1, 2} table.sort(t) result = table.concat(t, ',')"), "table.sort");
        Assert.Equal("c,b,a", Text("local t = {'a', 'c', 'b'} table.sort(t, function(a, b) return a > b end) result = table.concat(t, ',')"), "sort comparator");
        Assert.Equal("1,9,2", Text("local t = {1, 2} table.insert(t, 2, 9) result = table.concat(t, ',')"), "table.insert at");
        Assert.Equal("2", Text("local t = {1, 2} result = table.remove(t)"), "table.remove");
        Assert.Equal("false|kaputt", Text("local ok, e = pcall(function() error('kaputt') end) result = tostring(ok) .. '|' .. e"), "pcall catches error()");
        Assert.Equal("4", Text("result = math.max(1, 4, 2) + math.floor(0.7)"), "math");
        Assert.Equal("nil", Text("result = tonumber('abc')"), "tonumber");
        Assert.Equal("table", Text("result = type({})"), "type");
        Assert.Equal("2", Text("result = 0 --[[ long\ncomment ]] result = 2 -- line comment"), "comments");
        Assert.Equal("a\nb", Text("result = [[a\nb]]"), "long string");
        Assert.Equal("3", Text("local a, b = 1, 2 a, b = b, a result = a + b"), "multiple assignment");
    }

    static void Sandbox()
    {
        foreach (var name in new[] { "io", "os", "debug", "load", "loadstring", "dofile", "require", "setmetatable", "getmetatable", "collectgarbage", "coroutine", "package", "game" })
            Assert.Equal("nil", Text($"result = type({name})"), $"{name} not reachable");
        var e1 = Catch(() => Run("os.execute('rm -rf /')"));
        Assert.True(e1 is ScriptError && e1.Message.Contains("Index auf nil") && e1.Message.Contains("'os'"), $"os.execute is an error: {e1?.Message}");
        var e2 = Catch(() => Run("local x = = 1"));
        Assert.True(e2 is ScriptError && e2.Message.StartsWith("Zeile 1: Syntaxfehler"), $"syntax error in German: {e2?.Message}");
        var e3 = Catch(() => Run("local t = nil\nresult = t.x"));
        Assert.True(e3 is ScriptError && e3.Message.StartsWith("Zeile 2"), $"runtime error with line: {e3?.Message}");
        var e4 = Catch(() => Run("result = {} + 1"));
        Assert.True(e4 is ScriptError && e4.Message.Contains("addieren"), $"arithmetic on table: {e4?.Message}");
        var e5 = Catch(() => Run("function f(...) end"));
        Assert.True(e5 is ScriptError && e5.Message.Contains("nicht unterstützt"), $"varargs refused: {e5?.Message}");
        var e6 = Catch(() => Run("result = string.dump"));
        Assert.True(e6 == null, "string.dump just nil");
    }

    static Exception Catch(Action a)
    {
        try
        {
            a();
            return null;
        }
        catch (Exception e)
        {
            return e;
        }
    }

    static void Limits()
    {
        var loop = Catch(() => Run("while true do end"));
        Assert.True(loop is ScriptLimitError && loop.Message.Contains("Rechenbudget"), $"endless loop stopped: {loop?.Message}");
        var loop2 = Catch(() => Run("local ok = pcall(function() while true do end end) result = ok"));
        Assert.True(loop2 is ScriptLimitError, $"pcall cannot catch the budget: {loop2?.GetType().Name}");
        var rec = Catch(() => Run("local function f() return f() + 1 end f()"));
        Assert.True(rec is ScriptLimitError && rec.Message.Contains("Rekursion"), $"recursion depth: {rec?.Message}");
        var mem = Catch(() => Run("local s = 'x' while true do s = s .. s end"));
        Assert.True(mem is ScriptLimitError && mem.Message.Contains("Speichergrenze"), $"string doubling hits memory: {mem?.Message}");
        var rep = Catch(() => Run("result = string.rep('x', 1e9)"));
        Assert.True(rep is ScriptLimitError && rep.Message.Contains("Speichergrenze"), $"string.rep refused: {rep?.Message}");
        // State cap: a global table that grows over several calls (each call within its budget).
        var vm = new ScriptVm(new ScriptLimits { StateBytes = 64 * 1024 });
        vm.Load("big = {} function grow() for i = 1, 500 do big[#big + 1] = 'eintrag ' .. i end end");
        var state = Catch(() =>
        {
            for (int i = 0; i < 20; i++) vm.Call("grow");
        });
        Assert.True(state is ScriptLimitError && state.Message.Contains("Skriptdaten"), $"state cap: {state?.Message}");
        // Deep nesting is refused by the parser (no stack overflow).
        var deep = Catch(() => Run("result = " + new string('(', 5000) + "1" + new string(')', 5000)));
        Assert.True(deep is ScriptError && deep.Message.Contains("verschachtelt"), $"deep nesting: {deep?.Message}");
        var chain = Catch(() => Run("result = 1" + string.Concat(Enumerable.Repeat(" + 1", 5000))));
        Assert.True(chain is ScriptError, $"long operator chain refused: {chain?.Message}");
        var big = Catch(() => Run(new string(' ', 70 * 1024)));
        Assert.True(big is ScriptError && big.Message.Contains("zu groß"), $"source size: {big?.Message}");
        // A long but finite script stays within the budget.
        Assert.Equal("5000", Text("result = 0 for i = 1, 5000 do result = result + 1 end"), "5000 loop rounds fit");
    }

    static void Determinism()
    {
        string code = "out = '' local t = {} for i = 1, 20 do t['k' .. math.random(1, 50)] = i end for k, v in pairs(t) do out = out .. k .. '=' .. v .. ';' end";
        var a = new ScriptVm(null, 42);
        a.Load(code);
        var b = new ScriptVm(null, 42);
        b.Load(code);
        Assert.Equal(ScriptVm.ToText(a.Globals.Get("out")), ScriptVm.ToText(b.Globals.Get("out")), "same output");
        Assert.Equal(a.Steps, b.Steps, "same step count");
        var c = new ScriptVm(null, 43);
        c.Load(code);
        Assert.True(ScriptVm.ToText(a.Globals.Get("out")) != ScriptVm.ToText(c.Globals.Get("out")), "other seed, other numbers");
        Assert.Equal(ScriptRuntime.StableHash("abc"), ScriptRuntime.StableHash("abc"), "stable hash");
    }

    // ---------------------------------------------------------------- authority

    const string Recorder = @"
seen = {}
local function add(s) seen[#seen + 1] = s end
function on_building_finished(b) add('building:' .. b.def .. ':' .. tostring(b.id)) end
function on_unit_spawned(u) add('unit:' .. u.kind .. ':' .. tostring(u.enemy)) end
function on_item_crafted(c) add('crafted:' .. c.recipe .. ':' .. c.count) end
function on_enemy_killed(e) add('killed:' .. e.kind) end
function on_event_fired(e) add('event:' .. e.event) end
function on_day_start(day) add('day:' .. day) end
ticks = 0
function on_tick(s) ticks = ticks + 1 end
";

    static List<string> Seen(ScriptUnit u)
    {
        var t = (ScriptTable)u.Vm.Globals.Get("seen");
        return Enumerable.Range(1, t.Length).Select(i => ScriptVm.ToText(t.Get((double)i))).ToList();
    }

    static void Hooks()
    {
        var w = Setup(hour: 5.9);
        var u = Load(w, Recorder);
        Assert.Equal(7, u.Hooks.Count, "all seven hooks found");
        Assert.False(u.Disabled, "loaded");

        // A building placed without a site and a finished construction site.
        w.A.ConstructionSites = def => def.Id == VillageRules.House;
        var house = w.A.Buildings.Add(new Building { Def = VillageRules.House, X = 20, Z = 0, Team = Team, Construction = 0 });
        w.A.AddBuildWork(house.Id, 1e6);
        w.A.Events.Publish(new ItemsCrafted(Me, "recipe.planks", "item.planks", 2));
        long worker = w.A.SpawnWorker(Team, 5, 5);
        long wolf = w.A.SpawnEnemy(CombatRules.Wolf, 40, 40, 40, 40);
        w.A.FireEvent("event.wolf_tracks");
        Assert.Equal(0, Seen(u).Count, "hooks wait for the next tick");
        w.A.Tick(0.1);
        var seen = Seen(u);
        Assert.True(seen.Contains($"building:{VillageRules.House}:{house.Id}"), $"on_building_finished: {string.Join(" ", seen)}");
        Assert.True(seen.Contains("unit:worker:false") && seen.Contains("unit:wolf:true"), $"on_unit_spawned for worker and wolf: {string.Join(" ", seen)}");
        Assert.True(seen.Contains("crafted:recipe.planks:2"), "on_item_crafted");
        Assert.True(seen.Contains("event:event.wolf_tracks"), "on_event_fired");
        Assert.True(worker != 0 && wolf != 0, "units spawned");

        // Enemy killed: the hero hits the wolf until it dies is long; the combat rule's event is the source.
        int before = Seen(u).Count;
        w.A.ClearEnemies();
        w.A.Tick(0.1);
        Assert.Equal(before, Seen(u).Count, "removing enemies (debug) is no kill");

        // on_tick once per second, on_day_start once at dawn (6:00).
        double ticks0 = (double)u.Vm.Globals.Get("ticks");
        for (int i = 0; i < 10; i++) w.A.Tick(0.5); // 5 s; clock 5.9 h + 5 s × 1/60 h → past 6:00
        double ticks = (double)u.Vm.Globals.Get("ticks") - ticks0;
        Assert.True(ticks >= 4 && ticks <= 5, $"on_tick about once per second: {ticks}");
        Assert.True(Seen(u).Count(s => s.StartsWith("day:")) == 0, "no dawn before 6:00 is crossed: " + w.A.Clock.HourOfDay);
        for (int i = 0; i < 10; i++) w.A.Tick(1.0);
        Assert.Equal(1, Seen(u).Count(s => s == $"day:{w.A.Clock.Day}"), $"on_day_start once at dawn: {string.Join(" ", Seen(u))} hour {w.A.Clock.HourOfDay}");
        for (int i = 0; i < 30; i++) w.A.Tick(1.0);
        Assert.Equal(1, Seen(u).Count(s => s.StartsWith("day:")), "only once per day");

        // Enemy killed through the combat rules' event.
        w.A.EnemyMode = EnemyMode.Normal;
        long wolf2 = w.A.SpawnEnemy(CombatRules.Wolf, 3, 0, 3, 0);
        var wu = w.A.Units.Get(wolf2);
        Assert.True(wu != null, "second wolf");
        w.A.Handle(Me, new UnitOrderCommand(new List<long> { worker }, UnitOrder.Attack, wu.X, wu.Z, null, wolf2)); // 0.36: workers fight only on an order
        for (int i = 0; i < 200 && w.A.Units.Get(wolf2) != null; i++)
        {
            w.A.UpdatePosition(Me, wu.X - 1, wu.Z, false);
            w.A.Handle(Me, new HitEnemyCommand(wolf2));
            w.A.Tick(1.0);
        }
        w.A.Tick(0.1);
        Assert.True(w.A.Units.Get(wolf2) == null, "wolf killed by the hero (and the ordered worker)");
        Assert.True(Seen(u).Contains("killed:wolf"), $"on_enemy_killed: {string.Join(" ", Seen(u))}");
        Assert.False(u.Disabled, "the recorder never failed");
    }

    static void TakeWater()
    {
        var w = Setup();
        w.A.Village.Add(Team, VillageRules.Water, 10);
        int before = w.A.VillageCount(Team, VillageRules.Water);
        var u = Load(w, @"
function on_tick()
  taken = game.take('water', 3)
  on_tick = nil
end");
        w.A.Tick(1.0);
        Assert.False(u.Disabled, "water is known (docs/MODDING.md): " + u.Error);
        Assert.Equal(3.0, u.Vm.Globals.Get("taken"), "3 taken");
        Assert.Equal(before - 3, w.A.VillageCount(Team, VillageRules.Water), "gone from the stock");
    }

    static void Actions()
    {
        var w = Setup();
        int apples0 = w.A.VillageCount(Team, "item.apple");
        var u = Load(w, @"
function on_tick()
  got = game.give('apple', 5)
  taken = game.take('item.apple', 2)
  pop = game.population()
  stock = game.stock('apple')
  t = game.time()
  weather = game.weather()
  list = game.buildings()
  game.notify('Hallo\nDorf')
  prio = game.set_job_priority('wood', 3)
  spawned = game.spawn_enemy('wolf', 2)
  fired = game.fire_event('event.wolf_tracks')
  fired_again = game.fire_event('event.wolf_tracks')
  on_tick = nil
end");
        w.A.EnemyMode = EnemyMode.Off;
        w.A.Tick(1.0);
        Assert.False(u.Disabled, "no error: " + u.Error);
        var g = u.Vm.Globals;
        Assert.Equal(5.0, g.Get("got"), "give added 5");
        Assert.Equal(2.0, g.Get("taken"), "take took 2");
        Assert.Equal(apples0 + 3, w.A.VillageCount(Team, "item.apple"), "stock changed by +5 −2");
        Assert.Equal((double)(apples0 + 3), g.Get("stock"), "stock read");
        Assert.True(w.Sink.Of<VillageEvent>().Any(), "stock synced to the players");
        Assert.Equal(0.0, g.Get("pop"), "population");
        Assert.Equal((double)w.A.Clock.Day, ((ScriptTable)g.Get("t")).Get("day"), "time.day");
        Assert.True(g.Get("weather") is string s && s.Length > 0, "weather");
        Assert.Equal(1, ((ScriptTable)g.Get("list")).Length, "building list (town centre)");
        Assert.True(w.Sink.Of<NoticeEvent>().Any(n => n.Text == "HalloDorf" && !n.Warning), "notice broadcast, control characters removed");
        Assert.Equal(true, g.Get("prio"), "job priority set");
        Assert.Equal(3, w.A.JobPriority(Team, JobCategory.Wood), "through the player command");
        Assert.Equal(0.0, g.Get("spawned"), "no enemies when they are off");
        Assert.Equal(true, g.Get("fired"), "event fired");
        Assert.Equal(false, g.Get("fired_again"), "cooldown/open question respected");
        Assert.Equal(1, w.A.WorldEvents.Data.Log.Count(e => e.Event == "event.wolf_tracks"), "fired once");

        w.A.EnemyMode = EnemyMode.Normal;
        var u2 = Load(w, "function on_tick() n = game.spawn_enemy('wolf', 2) on_tick = nil end", "spawn.lua");
        w.A.Tick(1.0);
        Assert.Equal(2.0, u2.Vm.Globals.Get("n"), "two wolves when enemies are on");
        Assert.Equal(2, w.A.Units.All.Count(x => x.Kind == CombatRules.Wolf), "wolves exist");

        // Invalid actions: each switches its script off with a German message; the others run on.
        (string Code, string Expect)[] bad =
        {
            ("game.give('item.unknown_thing', 5)", "Dorflager"),
            ("game.give('apple', 0)", "Menge"),
            ("game.give('apple', 1e6)", "Menge"),
            ("game.take('nothing_here', 1)", "unbekannter Gegenstand"),
            ("game.notify('   ')", "leerer Text"),
            ("game.spawn_enemy('dragon', 1)", "Gegnerart"),
            ("game.spawn_enemy('wolf', 50)", "Anzahl"),
            ("game.set_job_priority('dance', 1)", "unbekannte Arbeit"),
            ("game.set_job_priority('wood', 99)", "Stufe"),
            ("game.fire_event('event.nope')", "unbekanntes Ereignis"),
            ("for i = 1, 30 do game.notify('x' .. i) end", "zu viele Aktionen"),
            ("game.give()", "Argument 1"),
        };
        int i0 = 0;
        foreach (var (code, expect) in bad)
        {
            var b = Load(w, $"function on_tick() {code} end", $"bad{i0++}.lua");
            Assert.False(b.Disabled, "loads fine: " + code);
            w.A.Tick(1.0);
            Assert.True(b.Disabled && b.Error.Contains(expect), $"'{code}' switches the script off with '{expect}': {b.Error}");
        }
        Assert.Equal(bad.Length, w.Messages.Count(m => m.StartsWith("Skript „Test-Mod“") && m.Contains("abgeschaltet")), "German message per script");
        Assert.True(w.Sink.Of<NoticeEvent>().Count(n => n.Warning && n.Text.Contains("abgeschaltet")) == bad.Length, "players get the message");
        Assert.True(w.A.Scripts.Runtime.Units.Single(x => x.Source.File == "test.lua").Disabled == false, "the good script stays on");
        Assert.True(w.A.Scripts.Status().Any(l => l.Contains("abgeschaltet")), "status lines");

        // Without the debug switch the test command does nothing.
        int n0 = w.A.Scripts.Runtime.Units.Count;
        w.A.Scripts.Catalogue = id => new[] { new ScriptSource { ModId = id, File = "x.lua", Code = "" } };
        w.A.Handle(Me, new DebugScriptCommand("load", "other"));
        Assert.Equal(n0, w.A.Scripts.Runtime.Units.Count, "debug load refused without debug commands");
        w.A.AllowDebugCommands = true;
        w.A.Handle(Me, new DebugScriptCommand("load", "other"));
        Assert.Equal(n0 + 1, w.A.Scripts.Runtime.Units.Count, "debug load with debug commands");
        w.A.Handle(Me, new DebugScriptCommand("unload", "other"));
        Assert.Equal(n0, w.A.Scripts.Runtime.Units.Count, "debug unload");
    }

    static string ModsFolder => Path.Combine(Path.GetDirectoryName(Program.DataFolder.TrimEnd('/', '\\')), "mods");

    /// <summary>0.49: the error example lives with the test mods, players do not get it.</summary>
    static string TestScriptsFolder => Path.Combine(Path.GetDirectoryName(Program.DataFolder.TrimEnd('/', '\\')), "tools", "testmods_scripts");

    static ScriptSource Example(string mod, string file, string folder = null) => new()
    {
        ModId = mod, ModName = mod, File = file, Code = File.ReadAllText(Path.Combine(folder ?? ModsFolder, mod, "scripts", file)),
    };

    static void ExampleMods()
    {
        var w = Setup(hour: 5.98);
        w.A.Village.Take(Team, "item.bread", 1000);
        int apples0 = w.A.VillageCount(Team, "item.apple");
        var good = w.A.Scripts.Load(new[] { Example("script_example", "dawn.lua") }).Single();
        var bad = w.A.Scripts.Load(new[] { Example("script_runaway", "runaway.lua", TestScriptsFolder) }).Single();
        Assert.True(!good.Disabled && !bad.Disabled, "both load");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 5; i++) w.A.Tick(1.0); // dawn
        watch.Stop();
        Assert.Equal(apples0 + 5, w.A.VillageCount(Team, "item.apple"), "5 apples at dawn");
        Assert.True(w.Sink.Of<NoticeEvent>().Any(n => n.Text.Contains("Brot") && n.Text.Contains("5 Äpfel")), "notice: " + string.Join(" | ", w.Sink.Of<NoticeEvent>().Select(n => n.Text)));
        Assert.True(bad.Disabled && bad.Error.Contains("Rechenbudget") && bad.Error.Contains("on_day_start"), "endless loop switched off: " + bad.Error);
        Assert.True(w.Messages.Any(m => m.Contains("Endlosschleife")), "German message names the reason");
        // 0.38: "the game goes on quickly" as a step count (load-independent); the time is info only.
        Console.WriteLine($"  5 ticks with the runaway script: {watch.ElapsedMilliseconds} ms (info only)");
        long budget = ScriptLimits.Default.Instructions;
        Assert.True(bad.Vm.Steps > budget && bad.Vm.Steps <= budget + 16, $"the endless loop stopped right at its step budget ({bad.Vm.Steps} steps, budget {budget})");
        Assert.False(good.Disabled, "the good script runs on");
        // Next dawn: bread is enough now → nothing.
        w.A.Village.Add(Team, "item.bread", 20);
        int apples1 = w.A.VillageCount(Team, "item.apple");
        for (int i = 0; i < 24 * 60 + 5; i++) w.A.Tick(1.0);
        Assert.Equal(apples1, w.A.VillageCount(Team, "item.apple"), "no apples with enough bread");
        Assert.Equal(2L, good.Calls, "two dawns");
        var manifest = ModRules.ParseManifest(File.ReadAllText(Path.Combine(ModsFolder, "script_example", "mod.json")), "x", new List<string>());
        Assert.True(manifest != null && !manifest.Enabled && manifest.Scripts?.Single() == "dawn.lua", "example manifest: switched off, scripts field");
    }

    static void Manifest()
    {
        var w = new List<string>();
        var m = ModRules.ParseManifest("{\"id\": \"s\", \"scripts\": [\"b.lua\", \"missing.lua\", \"a.lua\"]}", "x", w);
        var src = new ModSource { ManifestJson = "", ScriptFiles = { ["a.lua"] = "x = 1", ["b.lua"] = "y = 2", ["c.lua"] = "z = 3" } };
        var list = ScriptRules.SourcesOf(m, src, w);
        Assert.Equal("b.lua,a.lua", string.Join(",", list.Select(s => s.File)), "manifest order, missing file skipped");
        Assert.True(w.Any(x => x.Contains("missing.lua")), "warning for a missing file");
        var m2 = ModRules.ParseManifest("{\"id\": \"s\"}", "x", w);
        Assert.Equal("a.lua,b.lua,c.lua", string.Join(",", ScriptRules.SourcesOf(m2, src).Select(s => s.File)), "without the field: all by name");

        var data = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["items.json"] = "{\"items\": []}" };
        var plain = new ModSource { ManifestJson = "{\"id\": \"p\"}", DataFiles = data };
        var withScript = new ModSource { ManifestJson = "{\"id\": \"p\"}", DataFiles = data, ScriptFiles = { ["a.lua"] = "x = 1" } };
        var changed = new ModSource { ManifestJson = "{\"id\": \"p\"}", DataFiles = data, ScriptFiles = { ["a.lua"] = "x = 2" } };
        string h0 = ModRules.Resolve(new[] { plain }, w).Single().Hash;
        Assert.Equal(ModRules.Hash(ModRules.ParseManifest("{\"id\": \"p\"}", "x", w), data), h0, "mods without scripts keep their hash");
        string h1 = ModRules.Resolve(new[] { withScript }, w).Single().Hash;
        string h2 = ModRules.Resolve(new[] { changed }, w).Single().Hash;
        Assert.True(h0 != h1 && h1 != h2, "scripts are part of the content hash");

        var opts = NetCodec.Options;
        var cmd = JsonSerializer.Deserialize<GameCommand>(JsonSerializer.Serialize<GameCommand>(new DebugScriptCommand("hook", null, ScriptHooks.DayStart), opts), opts);
        Assert.True(cmd is DebugScriptCommand { Op: "hook", Hook: ScriptHooks.DayStart }, "debug command round trip");
    }
}
