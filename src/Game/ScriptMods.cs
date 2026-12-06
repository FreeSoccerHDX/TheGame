using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Game;

// 0.18 script mods (roadmap stage 46): the scripts of the active mods, one sandbox (ScriptVm) per script file. The
// authority (GameAuthority.Scripts.cs) owns the runtime, installs the "game" API into every sandbox and calls the hooks.
// Scripts run only where the rules run (single player, host, dedicated server); clients never load them.
// A script that fails (syntax or runtime error, error(), instruction budget, memory, call depth) is switched off with a
// German message; the game goes on. Pure C# (compiled into tools/CoreTests).

/// <summary>Hook names a script defines as global functions.</summary>
public static class ScriptHooks
{
    public const string BuildingFinished = "on_building_finished";
    public const string UnitSpawned = "on_unit_spawned";
    public const string DayStart = "on_day_start";
    public const string ItemCrafted = "on_item_crafted";
    public const string EnemyKilled = "on_enemy_killed";
    public const string EventFired = "on_event_fired";
    /// <summary>Periodic hook, once per second of game time.</summary>
    public const string Tick = "on_tick";

    public static readonly string[] All = { BuildingFinished, UnitSpawned, DayStart, ItemCrafted, EnemyKilled, EventFired, Tick };

    /// <summary>Hour of the day when on_day_start fires (dawn).</summary>
    public const double DawnHour = 6.0;
}

/// <summary>One script file of a mod.</summary>
public sealed class ScriptSource
{
    public string ModId { get; init; }
    public string ModName { get; init; }
    /// <summary>File name inside the mod's scripts/ folder ("dawn.lua").</summary>
    public string File { get; init; }
    public string Code { get; init; }
}

/// <summary>A loaded script: its sandbox, hooks and state.</summary>
public sealed class ScriptUnit
{
    public ScriptSource Source { get; init; }
    public ScriptVm Vm { get; init; }
    public bool Disabled { get; internal set; }
    /// <summary>German reason when disabled.</summary>
    public string Error { get; internal set; }
    /// <summary>Hooks the script defines.</summary>
    public IReadOnlyList<string> Hooks { get; internal set; } = Array.Empty<string>();
    public long Calls { get; internal set; }
    public long Steps { get; internal set; }
    public string Label => $"{Source.ModId}/{Source.File}";
    public string ModName => string.IsNullOrWhiteSpace(Source.ModName) ? Source.ModId : Source.ModName;

    /// <summary>German status line ("Dämmerungs-Mod (dawn.lua): läuft – Hooks on_day_start, 3 Aufrufe").</summary>
    public string Status => Disabled
        ? $"{ModName} ({Source.File}): abgeschaltet – {Error}"
        : $"{ModName} ({Source.File}): läuft – {(Hooks.Count == 0 ? "keine Hooks" : "Hooks " + string.Join(", ", Hooks))}, {Calls} Aufrufe";
}

/// <summary>The scripts of a world (authority side).</summary>
public sealed class ScriptRuntime
{
    readonly List<ScriptUnit> _units = new();
    readonly List<string> _messages = new();

    public ScriptLimits Limits { get; set; } = ScriptLimits.Default;
    /// <summary>Puts the host API into a new sandbox (before the main chunk runs).</summary>
    public Action<ScriptUnit> InstallApi { get; set; }
    /// <summary>Log output ("[scripts] …" lines without the prefix).</summary>
    public Action<string> Log { get; set; }
    /// <summary>A script was switched off: the unit and the German message for the players.</summary>
    public event Action<ScriptUnit, string> Disabled;
    /// <summary>World seed (math.random of every script is seeded from it and the file).</summary>
    public int Seed { get; set; }

    /// <summary>The script that runs right now (host functions count its actions), or null.</summary>
    public ScriptUnit Current { get; private set; }
    /// <summary>Host actions of the running call.</summary>
    public int Actions { get; set; }
    /// <summary>Host actions one call may make (give, take, notify, spawn, …).</summary>
    public int MaxActionsPerCall { get; set; } = 20;

    public IReadOnlyList<ScriptUnit> Units => _units;
    public int Running => _units.Count(u => !u.Disabled);
    /// <summary>The last German messages (errors, switched-off scripts), newest last.</summary>
    public IReadOnlyList<string> Messages => _messages;

    /// <summary>Loads a script (replaces one with the same mod and file); a broken one stays in the list, switched off.</summary>
    public ScriptUnit Load(ScriptSource src)
    {
        Unload(src.ModId, src.File);
        var unit = new ScriptUnit
        {
            Source = src,
            Vm = new ScriptVm(Limits, StableHash($"{Seed}/{src.ModId}/{src.File}")),
        };
        unit.Vm.Print = text => Log?.Invoke($"{unit.Label}: {Clip(text, 300)}");
        _units.Add(unit);
        var prev = Current;
        Current = unit;
        Actions = 0;
        try
        {
            InstallApi?.Invoke(unit);
            unit.Vm.Load(src.Code ?? "");
            unit.Hooks = ScriptHooks.All.Where(unit.Vm.HasFunction).ToList();
            unit.Steps += unit.Vm.Steps;
            Log?.Invoke($"loaded {unit.Label}: hooks {(unit.Hooks.Count == 0 ? "none" : string.Join(",", unit.Hooks))}, {unit.Vm.Steps} steps");
        }
        catch (Exception e)
        {
            Fail(unit, "beim Laden", e);
        }
        finally
        {
            Current = prev;
        }
        return unit;
    }

    /// <summary>Removes the scripts of a mod (one file or all); returns how many.</summary>
    public int Unload(string modId, string file = null) =>
        _units.RemoveAll(u => string.Equals(u.Source.ModId, modId, StringComparison.OrdinalIgnoreCase)
                              && (file == null || string.Equals(u.Source.File, file, StringComparison.OrdinalIgnoreCase)));

    /// <summary>True when a running script defines the hook (cheap check before building the arguments).</summary>
    public bool Wants(string hook)
    {
        foreach (var u in _units)
            if (!u.Disabled && Contains(u.Hooks, hook)) return true;
        return false;
    }

    static bool Contains(IReadOnlyList<string> list, string s)
    {
        for (int i = 0; i < list.Count; i++)
            if (list[i] == s) return true;
        return false;
    }

    /// <summary>
    /// Calls the hook in every running script that defines it, in load order; <paramref name="args"/> builds the
    /// arguments inside each sandbox (tables belong to one sandbox). Returns how many scripts ran it without error.
    /// </summary>
    public int Dispatch(string hook, Func<ScriptVm, object[]> args = null)
    {
        int ok = 0;
        foreach (var u in _units.ToList())
        {
            if (u.Disabled || !Contains(u.Hooks, hook)) continue;
            var prev = Current;
            Current = u;
            Actions = 0;
            try
            {
                var a = args?.Invoke(u.Vm) ?? Array.Empty<object>();
                u.Vm.Call(hook, a);
                u.Calls++;
                u.Steps += u.Vm.Steps;
                ok++;
            }
            catch (Exception e)
            {
                u.Steps += u.Vm.Steps;
                Fail(u, $"in {hook}", e);
            }
            finally
            {
                Current = prev;
            }
        }
        return ok;
    }

    /// <summary>
    /// 0.31: calls a function value of a running script (a command handler) like a hook: budget, action count, a failure
    /// switches the script off. Returns the results, or null when the script is off or failed.
    /// </summary>
    public object[] Invoke(ScriptUnit u, object fn, Func<ScriptVm, object[]> args, string where)
    {
        if (u == null || u.Disabled) return null;
        var prev = Current;
        Current = u;
        Actions = 0;
        try
        {
            var r = u.Vm.CallFunction(fn, args?.Invoke(u.Vm) ?? Array.Empty<object>());
            u.Calls++;
            u.Steps += u.Vm.Steps;
            return r;
        }
        catch (Exception e)
        {
            u.Steps += u.Vm.Steps;
            Fail(u, where, e);
            return null;
        }
        finally
        {
            Current = prev;
        }
    }

    /// <summary>Counts one host action of the running script; too many in one call is an error.</summary>
    public void CountAction(string what)
    {
        if (++Actions > MaxActionsPerCall)
            throw new ScriptLimitError($"zu viele Aktionen in einem Aufruf (höchstens {MaxActionsPerCall}, zuletzt {what})");
    }

    void Fail(ScriptUnit u, string where, Exception e)
    {
        string reason = e switch
        {
            ScriptLimitError or ScriptError => e.Message,
            _ => $"interner Fehler ({e.GetType().Name}: {e.Message})",
        };
        u.Disabled = true;
        u.Error = $"{reason} ({where})";
        string text = $"Skript „{u.ModName}“ ({u.Source.File}) abgeschaltet: {Clip(u.Error, 240)}";
        _messages.Add(text);
        if (_messages.Count > 20) _messages.RemoveAt(0);
        Log?.Invoke($"disabled {u.Label} {where}: {u.Error}");
        Disabled?.Invoke(u, text);
    }

    static string Clip(string s, int max) => s == null ? "" : s.Length <= max ? s : s[..max] + "…";

    /// <summary>FNV-1a over the text (string.GetHashCode differs per process).</summary>
    public static int StableHash(string s)
    {
        unchecked
        {
            uint h = 2166136261;
            foreach (char c in s ?? "") h = (h ^ c) * 16777619;
            return (int)(h & 0x7FFFFFFF);
        }
    }
}
