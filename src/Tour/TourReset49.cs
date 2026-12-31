using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.49: the frame of the tour. Every step starts from the same state, whatever ran before it:
// - Always: windows, dialogs, tools, held keys, settings, window size, game speed and test hooks go back to what they were when
//   the tour started. What a step left is named once: "[auto] leak: <step> left <what>" (a hint, no failed check).
// - Steps after "village" also get their own world: the save made right after "village" (or, without it, right before the first
//   such step) is put back and loaded. So a step in the middle of the tour sees what it sees with "workers,village,<key>".
//   --tour-fresh=all (default) | none | <keys> chooses the steps. Without a new world the running one is tidied
//   (enemies, weather, switches of the authority, the hero's place and health). "off" prepares nothing at all, as before
//   0.49: to see whether a step fails only because of the one before it.
// - The steps up to "village" build on each other: they keep their world and only the first point applies.
public partial class Main
{
    /// <summary>Last step of the common start: the steps up to it share one world.</summary>
    const string TourStartEnd = "village";

    /// <summary>Settings that are progress or notes of the game, not a choice a step has to put back.</summary>
    static readonly HashSet<string> TourSettingsKept = new() { nameof(GameSettings.Onboard), nameof(GameSettings.LastUpdateCheckUtc), nameof(GameSettings.FoundUpdate) };

    Dictionary<string, string> _tourSettings;
    (Vector2I Size, Window.ModeEnum Mode) _tourWindow;
    List<(string Name, Func<object> Get, Action<object> Set, object Value)> _tourHooks;
    HashSet<string> _tourStart, _tourFresh;
    TourWorldState _tourBefore;
    string _tourPrev, _tourSnapshot, _tourWorldFolder;

    /// <summary>What a step can leave in the world.</summary>
    sealed class TourWorldState
    {
        public int Buildings, Workers, Soldiers, Enemies, Backpack, Stock, Piles;
        public double X, Z;
        public float Health;
        public bool InCave;
        public WeatherKind? Weather;
        public bool ClockFrozen;
        public GameAuthority Authority;
        public Dictionary<string, bool> Flags;
    }

    /// <summary>Runs one step of the tour from the common starting state.</summary>
    async Task RunTourStep(string key, Func<string, Task> step, string dir)
    {
        GD.Print($"[auto] step {key}");
        TourHealthStep(key); // the preparation counts to the step's seconds
        await PrepareTourStep(key, dir);
        _tourBefore = CaptureTourWorld();
        _tourPrev = key;
        await step(dir);
    }

    /// <summary>Names what the step before left, tidies up and gives <paramref name="key"/> its world (null: the tour's end).</summary>
    async Task PrepareTourStep(string key, string dir)
    {
        if (_tourSettings == null) RememberTourStart();
        if (_tourFresh.Contains("off")) return;
        var left = new List<string>();
        await ResetTourUi(left);
        bool start = key == null || _tourStart.Contains(key);
        bool fresh = !start && (_tourFresh.Contains("all") || _tourFresh.Contains(key));
        CompareTourWorld(left);
        if (_tourPrev != null && left.Count > 0) GD.Print($"[auto] leak: {_tourPrev} left {string.Join(", ", left)}");
        if (start) return;
        if (_tourSnapshot == null) await SaveTourSnapshot(dir);
        if (!fresh || !await LoadTourSnapshot(key)) await TidyTourWorld();
    }

    void RememberTourStart()
    {
        var keys = TourSteps().Select(s => s.Key).ToList();
        _tourStart = keys.Take(keys.IndexOf(TourStartEnd) + 1).ToHashSet();
        _tourFresh = KeyList(_args.Get("tour-fresh") ?? "all");
        _tourSettings = TourSettingsNow();
        _tourWindow = (GetWindow().Size, GetWindow().Mode);
        _tourHooks = new();
        void Hook(string name, Func<object> get, Action<object> set) => _tourHooks.Add((name, get, set, get()));
        Hook("UiScale.TestFactor", () => UiScale.TestFactor, v => UiScale.TestFactor = (float?)v);
        Hook("DebugAccess49.Scripted", () => DebugAccess49.Scripted, v => DebugAccess49.Scripted = (bool)v);
        Hook("SaveSystem.TestBreakPart", () => SaveSystem.TestBreakPart, v => SaveSystem.TestBreakPart = (string)v);
        Hook("JobRules.RestMinSeconds", () => JobRules.RestMinSeconds, v => JobRules.RestMinSeconds = (double)v);
        Hook("JobRules.RestMaxSeconds", () => JobRules.RestMaxSeconds, v => JobRules.RestMaxSeconds = (double)v);
        Hook("StaticBatch.Enabled", () => StaticBatch.Enabled, v => StaticBatch.Enabled = (bool)v);
        Hook("GraphicsQuality.Legacy", () => GraphicsQuality.Legacy, v => GraphicsQuality.Legacy = (bool)v);
        Hook("inventory folded", () => HeroInventoryDock.Collapsed, v => HeroInventoryDock.Collapsed = (bool)v);
        Hook("Engine.TimeScale", () => Engine.TimeScale, v => Engine.TimeScale = (double)v);
    }

    static Dictionary<string, string> TourSettingsNow() =>
        TourSettingProperties().ToDictionary(p => p.Name, p => JsonSerializer.Serialize(p.GetValue(GameSettings.Current), p.PropertyType));

    static IEnumerable<PropertyInfo> TourSettingProperties() => typeof(GameSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanRead && p.CanWrite && !TourSettingsKept.Contains(p.Name) && p.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>() == null);

    /// <summary>Everything that outlives a world: dialogs, windows, tools, held keys, settings, window, speed, test hooks.</summary>
    async Task ResetTourUi(List<string> left)
    {
        if (_state == State.Loading) await WaitUntil(() => _state != State.Loading, 60);
        if (_overlay.IsOpen)
        {
            left.Add("a dialog open");
            _overlay.HandleCancel();
        }
        if (_options.IsOpen)
        {
            left.Add("the options open");
            for (int i = 0; i < 5 && _options.IsOpen; i++) _options.HandleCancel();
        }
        if (_state == State.Paused)
        {
            left.Add("the pause menu open");
            Resume();
        }
        else if (_state != State.Playing) left.Add($"state {_state}");

        var keys = InputMap.GetActions().Select(a => a.ToString()).Where(a => Input.IsActionPressed(a)).ToList();
        foreach (string action in keys) Input.ActionRelease(action);
        if (keys.Count > 0) left.Add($"held keys {string.Join("+", keys)}");

        var build = _hud.Build;
        if (build.IsOpen && build.Current != BuildMenu.Mode.None) left.Add($"build mode {build.Current}");
        build.PointerOverride = null;
        foreach (var window in OpenTourWindows(_hud).ToList())
        {
            // An open question of the world (event, clan) has no Close: it goes with its world.
            var close = window.GetType().GetMethod("Close", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, Type.EmptyTypes);
            left.Add(close != null ? $"window {window.Name}" : $"question {window.Name}");
            close?.Invoke(window, null);
        }
        if (EventPanel.Find(_hud) is { } events)
        {
            events.CapturedTest = null;
            if (events.LogOpen)
            {
                left.Add("the chronicle open");
                events.ToggleLog();
                events.Fold();
            }
        }
        if (build.BuildRotation != 0)
        {
            left.Add($"the build menu turned ({build.BuildRotation})");
            build.SetRotation(0);
        }
        if (_world?.Player is { } p)
        {
            if (p.AimOverride != null) left.Add("a fixed aim");
            p.AimOverride = null;
        }
        if (_speedWanted != 1)
        {
            left.Add($"game speed {_speedWanted}");
            SetGameSpeed(1);
        }

        foreach (var (name, get, set, value) in _tourHooks)
        {
            if (Equals(get(), value)) continue;
            left.Add($"{name} {get() ?? "null"}");
            set(value);
            if (name.StartsWith("UiScale")) UiScale.Refresh();
        }
        bool changed = false;
        var now = TourSettingsNow();
        foreach (var p2 in TourSettingProperties())
        {
            string was = _tourSettings[p2.Name];
            if (now[p2.Name] == was) continue;
            left.Add($"setting {p2.Name} {Short(was)} -> {Short(now[p2.Name])}");
            p2.SetValue(GameSettings.Current, JsonSerializer.Deserialize(was, p2.PropertyType));
            changed = true;
        }
        if (changed) GameSettings.Current.Apply();
        var w = GetWindow();
        if (w.Mode != _tourWindow.Mode || w.Size != _tourWindow.Size)
        {
            left.Add($"window {w.Size.X}×{w.Size.Y} {w.Mode}");
            w.Mode = _tourWindow.Mode;
            w.Size = _tourWindow.Size;
        }
        if (left.Count > 0) await Frames(2);

        static string Short(string s) => s.Length > 40 ? s[..40] + "…" : s;
    }

    static IEnumerable<Control> OpenTourWindows(Node root)
    {
        foreach (var n in root.GetChildren())
        {
            if (n is Control { Visible: false }) continue;
            if (n is Control c and INeedsMouse { NeedsMouse: true }) yield return c;
            foreach (var inner in OpenTourWindows(n)) yield return inner;
        }
    }

    TourWorldState CaptureTourWorld()
    {
        if (_state != State.Playing || _session == null || _authority == null || _world?.Player is not { } p) return null;
        const int team = VillageRules.DefaultTeam;
        var units = _authority.Units.All;
        return new TourWorldState
        {
            Buildings = _session.Buildings.All.Count,
            Enemies = units.Count(CombatRules.IsHostile),
            Soldiers = units.Count(MilitaryRules.IsSoldier),
            Workers = units.Count(u => u.Team == team && !MilitaryRules.IsSoldier(u)),
            Backpack = _session.Inventory.ToData()?.Sum(s => s?.Count ?? 0) ?? 0,
            Stock = _session.Village.Of(team).Values.Sum(),
            Piles = _session.Piles.All.Count,
            X = p.WorldX, Z = p.WorldZ, InCave = p.InCave,
            Health = _session.Vitals?.Health ?? 0,
            Weather = _session.Clock.WeatherOverride, ClockFrozen = _session.Clock.Frozen,
            Authority = _authority,
            Flags = TourFlags().ToDictionary(f => f.Name, f => (bool)f.GetValue(_authority)),
        };
    }

    /// <summary>The switches of the authority (EnemySpawning, NightRestEnabled, …).</summary>
    static IEnumerable<PropertyInfo> TourFlags() => typeof(GameAuthority).GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.PropertyType == typeof(bool) && p.CanRead && p.GetSetMethod() != null);

    /// <summary>Adds to <paramref name="left"/> what the step changed in the world (small, normal changes of a running village are not named).</summary>
    void CompareTourWorld(List<string> left)
    {
        if (_tourBefore is not { } a || CaptureTourWorld() is not { } b) return;
        void Count(string what, int was, int now, int from = 1)
        {
            if (Math.Abs(now - was) >= from) left.Add($"{now - was:+0;-0} {what}");
        }
        Count("buildings", a.Buildings, b.Buildings);
        Count("workers", a.Workers, b.Workers);
        Count("soldiers", a.Soldiers, b.Soldiers);
        Count("enemies", a.Enemies, b.Enemies);
        Count("things in the backpack", a.Backpack, b.Backpack, 10);
        Count("goods in the store", a.Stock, b.Stock, 100);
        Count("piles", a.Piles, b.Piles, 3);
        if (b.InCave) left.Add("the hero in a cave");
        else if (Dist(a.X, a.Z, b.X, b.Z) > 60) left.Add($"the hero {Dist(a.X, a.Z, b.X, b.Z):0} m away");
        if (b.Health < a.Health - 10) left.Add($"the hero's health {b.Health:0}");
        if (a.Weather != b.Weather) left.Add($"weather {b.Weather?.ToString() ?? "schedule"}");
        if (a.ClockFrozen != b.ClockFrozen) left.Add($"clock frozen {b.ClockFrozen}");
        foreach (var (name, was) in a.Flags)
            if (b.Flags[name] != was) left.Add($"{name} {b.Flags[name]}");
    }

    /// <summary>Keeps the world as it is now: the start of every later step.</summary>
    async Task SaveTourSnapshot(string dir)
    {
        if (_state != State.Playing || _save == null) return;
        SaveResult result = null;
        SaveNow(quiet: true, r => result = r);
        await WaitUntil(() => result != null, 30);
        SaveSystem.WaitForWrites("tour start");
        if (result?.Complete != true)
        {
            GD.PushError("[auto] tour start: the world could not be saved, the steps share one world");
            return;
        }
        string to = Path.Combine(dir, "welt_start");
        ReplaceFolder(_save.FolderPath, to);
        _tourWorldFolder = _save.FolderPath;
        _tourSnapshot = to;
    }

    /// <summary>Puts the world's start back and loads it; false = not possible, the running world stays.</summary>
    async Task<bool> LoadTourSnapshot(string key)
    {
        if (_tourSnapshot == null) return false;
        ulong t0 = Time.GetTicksMsec();
        SaveSystem.WaitForWrites("tour start");
        try
        {
            ReplaceFolder(_tourSnapshot, _tourWorldFolder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushError($"[auto] tour start: {key} keeps the world of {_tourPrev ?? "the start"}: {e.Message}");
            return false;
        }
        LoadWorld(SaveSystem.ListWorlds().First(s => s.FolderPath == _tourWorldFolder)); // no frame since the copy: nothing saves in between
        await WaitUntil(() => _state == State.Playing, 180); // 0.54: a busy PC needed over 60 s and the whole shard broke off
        if (_state != State.Playing) throw new InvalidOperationException($"tour start: the world for {key} did not load, state {_state}");
        double loaded = (Time.GetTicksMsec() - t0) / 1000.0;
        await Wait(0.5);
        GD.Print(Inv($"[auto] tour start: own world for {key} after {loaded:0.0} s"));
        return true;
    }

    static void ReplaceFolder(string from, string to)
    {
        if (Directory.Exists(to)) Directory.Delete(to, recursive: true);
        Directory.CreateDirectory(to);
        foreach (string d in Directory.GetDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, d)));
        foreach (string f in Directory.GetFiles(from, "*", SearchOption.AllDirectories)) File.Copy(f, Path.Combine(to, Path.GetRelativePath(from, f)));
    }

    /// <summary>The running world without a reload: enemies, weather, switches, the hero (buildings, workers and goods stay).</summary>
    async Task TidyTourWorld()
    {
        if (_state != State.Playing || _authority == null || _tourBefore is not { } a || a.Authority != _authority) return;
        _authority.ClearEnemies();
        _world.Units?.ClearSelection();
        foreach (var f in TourFlags())
            if ((bool)f.GetValue(_authority) != a.Flags[f.Name]) f.SetValue(_authority, a.Flags[f.Name]);
        _authority.Clock.WeatherOverride = a.Weather;
        _authority.Clock.Frozen = a.ClockFrozen;
        var p = _world.Player;
        if (p.InCave || Dist(a.X, a.Z, p.WorldX, p.WorldZ) > 60) _world.TeleportPlayer(a.X, a.Z);
        if (_session.Vitals is { Health: > 0 } v && v.Health < a.Health) _session.Actions.Send(new DebugVitalsCommand(v.Food, v.Water, a.Health));
        _world.Rig.SetFreeMode(false);
        await Wait(0.5);
        await WaitUntil(() => _world.Terrain.IsSettled, 20);
    }
}
