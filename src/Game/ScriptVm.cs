using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;

namespace ModularSandbox.Game;

// 0.18 script mods (roadmap stage 46): the sandboxed interpreter of the Lua subset parsed in ScriptLang.cs.
// Values: null (nil), bool, double, string, ScriptTable, ScriptFunction. The only way out of the sandbox are the
// functions the host puts into the globals (GameAuthority.Scripts.cs: the "game" table). There is no IO, no
// reflection, no threads, no clock: every run is deterministic (tables iterate in insertion order, math.random is
// seeded by the host). Limits per call (ScriptLimits): an instruction budget (every statement, loop round and call
// costs one step; library functions pay for their work), a call depth, an allocation budget and a cap on the
// script's state after the call; a generous wall-clock limit is only a safety net. A limit throws ScriptLimitError,
// which pcall does not catch.

/// <summary>Sandbox limits of one script.</summary>
public sealed class ScriptLimits
{
    /// <summary>Steps one hook call may take.</summary>
    public int Instructions { get; set; } = 100_000;
    /// <summary>Steps the script's main chunk may take when it is loaded.</summary>
    public int LoadInstructions { get; set; } = 200_000;
    /// <summary>Deepest nesting of function calls.</summary>
    public int MaxCallDepth { get; set; } = 60;
    /// <summary>Bytes (estimated) one call may allocate.</summary>
    public long CallAllocBytes { get; set; } = 4L << 20;
    /// <summary>Bytes (estimated) the script's globals may hold after a call.</summary>
    public long StateBytes { get; set; } = 1L << 20;
    /// <summary>Safety net only: real milliseconds of one call (the step budget normally ends a runaway script long before).</summary>
#if CORE_TESTS
    // 0.38: CoreTests must not depend on machine load: under load this net could stop a script before its step
    // budget does (and a test expecting the budget message would fail). The step budget alone is deterministic.
    public int WallMilliseconds { get; set; } = 600_000;
#else
    public int WallMilliseconds { get; set; } = 500;
#endif
    /// <summary>Largest script file (characters).</summary>
    public int MaxSourceChars { get; set; } = 64 * 1024;

    public static ScriptLimits Default => new();
}

/// <summary>A Lua table: array part 1..n plus a hash part in insertion order (deterministic iteration).</summary>
public sealed class ScriptTable
{
    internal readonly List<object> Array = new();
    internal readonly Dictionary<object, object> Hash = new();
    internal readonly List<object> Order = new(); // keys of Hash in insertion order (removed keys are skipped lazily)

    public int Length => Array.Count;

    public object Get(object key)
    {
        key = ScriptVm.NormKey(key);
        if (key is double d && d >= 1 && d <= Array.Count && d == Math.Floor(d)) return Array[(int)d - 1];
        return key != null && Hash.TryGetValue(key, out var v) ? v : null;
    }

    public object Get(string key) => Hash.TryGetValue(key, out var v) ? v : null;

    /// <summary>Sets a field (nil removes). Returns true when a new key was added (memory accounting).</summary>
    public bool Set(object key, object value)
    {
        key = ScriptVm.NormKey(key);
        if (key == null) throw new ScriptError("Tabellenschlüssel ist nil");
        if (key is double d)
        {
            if (double.IsNaN(d)) throw new ScriptError("Tabellenschlüssel ist NaN");
            if (d >= 1 && d == Math.Floor(d) && d <= Array.Count + 1)
            {
                int i = (int)d - 1;
                if (i < Array.Count)
                {
                    Array[i] = value;
                    if (value == null && i == Array.Count - 1)
                        while (Array.Count > 0 && Array[^1] == null) Array.RemoveAt(Array.Count - 1);
                    return false;
                }
                if (value == null)
                {
                    RemoveHash(key);
                    return false;
                }
                Array.Add(value);
                bool added = !RemoveHash(key);
                // Migrate following keys from the hash part.
                while (Hash.TryGetValue((double)(Array.Count + 1), out var next))
                {
                    RemoveHash((double)(Array.Count + 1));
                    Array.Add(next);
                }
                return added;
            }
        }
        if (value == null)
        {
            RemoveHash(key);
            return false;
        }
        if (Hash.ContainsKey(key))
        {
            Hash[key] = value;
            return false;
        }
        Hash[key] = value;
        Order.Add(key);
        if (Order.Count > 32 && Order.Count > Hash.Count * 2) Order.RemoveAll(k => !Hash.ContainsKey(k));
        return true;
    }

    bool RemoveHash(object key) => Hash.Remove(key);

    /// <summary>Keys in iteration order (array part 1..n, then the hash part as inserted).</summary>
    public List<object> Keys()
    {
        var keys = new List<object>(Array.Count + Hash.Count);
        for (int i = 0; i < Array.Count; i++)
            if (Array[i] != null) keys.Add((double)(i + 1));
        var seen = new HashSet<object>();
        foreach (var k in Order)
            if (Hash.ContainsKey(k) && seen.Add(k)) keys.Add(k);
        return keys;
    }

    public int Count => Array.Count(v => v != null) + Hash.Count;
}

/// <summary>A callable value.</summary>
public abstract class ScriptFunction
{
    public string Name { get; init; } = "?";
}

/// <summary>A function written in the script.</summary>
sealed class ScriptClosure : ScriptFunction
{
    public SFunc Def;
    public Scope Env;
}

/// <summary>A function of the host (library or game API). Receives the arguments, returns the results (null = none).</summary>
public sealed class ScriptBuiltin : ScriptFunction
{
    public Func<ScriptVm, object[], object[]> Body { get; init; }
}

sealed class Ref
{
    public object V;
}

sealed class Scope
{
    public readonly Scope Parent;
    List<(string Name, Ref Ref)> _vars;

    public Scope(Scope parent) => Parent = parent;

    public Ref Declare(string name, object value)
    {
        _vars ??= new List<(string, Ref)>(2);
        var r = new Ref { V = value };
        _vars.Add((name, r));
        return r;
    }

    public Ref Find(string name)
    {
        for (var s = this; s != null; s = s.Parent)
        {
            var v = s._vars;
            if (v == null) continue;
            for (int i = v.Count - 1; i >= 0; i--)
                if (string.Equals(v[i].Name, name, StringComparison.Ordinal)) return v[i].Ref;
        }
        return null;
    }
}

/// <summary>One sandbox: globals, the standard library subset and the limits. Not thread-safe (authority thread only).</summary>
public sealed class ScriptVm
{
    enum Flow { Normal, Break, Return }

    static readonly object[] None = System.Array.Empty<object>();

    public ScriptTable Globals { get; } = new();
    public ScriptLimits Limits { get; }
    /// <summary>Output of print() (the host logs it).</summary>
    public Action<string> Print { get; set; }
    /// <summary>Steps of the running (or last) call.</summary>
    public long Steps { get; private set; }
    /// <summary>Estimated bytes the running (or last) call allocated.</summary>
    public long Allocated { get; private set; }
    /// <summary>Line of the statement that ran last (error messages).</summary>
    public int Line { get; private set; }

    readonly Random _rng;
    long _budget;
    int _depth;
    readonly Stopwatch _watch = new();
    object[] _returned = None;

    public ScriptVm(ScriptLimits limits = null, int seed = 1)
    {
        Limits = limits ?? ScriptLimits.Default;
        _rng = new Random(seed);
        OpenLibraries();
    }

    // ---------------------------------------------------------------- host interface

    /// <summary>Parses and runs the main chunk (defines the hooks). Throws ScriptError / ScriptLimitError.</summary>
    public void Load(string source)
    {
        if (source != null && source.Length > Limits.MaxSourceChars)
            throw new ScriptError($"Skript zu groß ({source.Length / 1024} KB, höchstens {Limits.MaxSourceChars / 1024} KB)");
        var body = ScriptParser.Parse(source);
        var main = new ScriptClosure { Def = new SFunc { Params = new(), Body = body, Name = "Hauptteil", Line = 1 }, Env = null, Name = "Hauptteil" };
        Run(main, None, Limits.LoadInstructions);
    }

    /// <summary>True when the global is a function.</summary>
    public bool HasFunction(string name) => Globals.Get(name) is ScriptFunction;

    /// <summary>Calls a global function with the instruction budget of one hook call; returns its first result.</summary>
    public object Call(string name, params object[] args)
    {
        if (Globals.Get(name) is not ScriptFunction f) return null;
        var r = Run(f, args ?? None, Limits.Instructions);
        return r.Length > 0 ? r[0] : null;
    }

    /// <summary>0.31: calls a stored function value (command handlers) with the budget of one hook call; returns its results.</summary>
    public object[] CallFunction(object fn, params object[] args)
    {
        if (fn is not ScriptFunction f) throw new ScriptError($"Aufruf eines {TypeName(fn)}-Werts");
        return Run(f, args ?? None, Limits.Instructions);
    }

    object[] Run(ScriptFunction f, object[] args, long budget)
    {
        Steps = 0;
        Allocated = 0;
        _budget = budget;
        _depth = 0;
        _watch.Restart();
        try
        {
            var r = Invoke(f, args, 0);
            long state = StateSize(Limits.StateBytes + 1);
            if (state > Limits.StateBytes)
                throw new ScriptLimitError($"Speichergrenze überschritten: Skriptdaten über {Limits.StateBytes / 1024} KB");
            return r;
        }
        catch (ScriptError e) when (!e.Message.StartsWith("Zeile", StringComparison.Ordinal))
        {
            throw new ScriptError($"Zeile {Line}: {e.Message}");
        }
        catch (InvalidCastException e) // a host function got a value of the wrong type
        {
            throw new ScriptError($"Zeile {Line}: falscher Wert ({e.Message})");
        }
        finally
        {
            _watch.Stop();
        }
    }

    /// <summary>One step of the budget (statement, loop round, call); also checks the wall clock every 4096 steps.</summary>
    void Step(int line)
    {
        Line = line;
        if (++Steps > _budget)
            throw new ScriptLimitError($"Zeile {line}: Rechenbudget von {_budget:N0} Schritten überschritten (Endlosschleife?)".Replace(',', '.'));
        if ((Steps & 4095) == 0 && _watch.ElapsedMilliseconds > Limits.WallMilliseconds)
            throw new ScriptLimitError($"Zeile {line}: Zeitlimit von {Limits.WallMilliseconds} ms überschritten");
    }

    /// <summary>Library functions pay for their work (n steps).</summary>
    public void Charge(long steps)
    {
        Steps += Math.Max(0, steps);
        if (Steps > _budget)
            throw new ScriptLimitError($"Zeile {Line}: Rechenbudget von {_budget:N0} Schritten überschritten (Endlosschleife?)".Replace(',', '.'));
    }

    /// <summary>Counts an allocation of about <paramref name="bytes"/> against the call's budget.</summary>
    public void Alloc(long bytes)
    {
        Allocated += bytes;
        if (Allocated > Limits.CallAllocBytes)
            throw new ScriptLimitError($"Zeile {Line}: Speichergrenze von {Limits.CallAllocBytes / 1024} KB pro Aufruf überschritten");
    }

    /// <summary>Estimated bytes reachable from the globals (stops counting above <paramref name="cap"/>).</summary>
    public long StateSize(long cap)
    {
        long size = 0;
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<object>();
        stack.Push(Globals);
        while (stack.Count > 0 && size <= cap)
        {
            var o = stack.Pop();
            switch (o)
            {
                case string s:
                    size += 24 + s.Length * 2;
                    break;
                case ScriptTable t when seen.Add(t):
                    size += 64;
                    foreach (var v in t.Array)
                    {
                        size += 16;
                        if (v is string or ScriptTable or ScriptClosure) stack.Push(v);
                    }
                    foreach (var (k, v) in t.Hash)
                    {
                        size += 48;
                        if (k is string or ScriptTable) stack.Push(k);
                        if (v is string or ScriptTable or ScriptClosure) stack.Push(v);
                    }
                    break;
                case ScriptClosure c when seen.Add(c):
                    size += 64;
                    break;
            }
        }
        return size;
    }

    // ---------------------------------------------------------------- calls

    object[] Invoke(ScriptFunction f, object[] args, int line)
    {
        if (++_depth > Limits.MaxCallDepth)
            throw new ScriptLimitError($"Zeile {line}: zu tiefe Rekursion (mehr als {Limits.MaxCallDepth} Aufrufe ineinander)");
        try
        {
            Step(line == 0 ? Line : line);
            if (f is ScriptBuiltin b) return b.Body(this, args) ?? None;
            var c = (ScriptClosure)f;
            var scope = new Scope(c.Env);
            var ps = c.Def.Params;
            for (int i = 0; i < ps.Count; i++) scope.Declare(ps[i], i < args.Length ? args[i] : null);
            var flow = ExecBlock(c.Def.Body, scope, newScope: false);
            if (flow == Flow.Return)
            {
                var r = _returned;
                _returned = None;
                return r;
            }
            return None;
        }
        finally
        {
            _depth--;
        }
    }

    /// <summary>Calls a script value as a function (pcall, sort comparators, iterators).</summary>
    public object[] CallValue(object fn, object[] args)
    {
        if (fn is not ScriptFunction f) throw new ScriptError($"Aufruf eines {TypeName(fn)}-Werts");
        return Invoke(f, args, Line);
    }

    // ---------------------------------------------------------------- statements

    Flow ExecBlock(List<SStmt> body, Scope parent, bool newScope = true)
    {
        var scope = newScope ? new Scope(parent) : parent;
        foreach (var st in body)
        {
            var flow = Exec(st, scope);
            if (flow != Flow.Normal) return flow;
        }
        return Flow.Normal;
    }

    Flow Exec(SStmt st, Scope s)
    {
        Step(st.Line);
        switch (st)
        {
            case SLocal l:
            {
                var values = EvalList(l.Values, s, l.Names.Count);
                for (int i = 0; i < l.Names.Count; i++) s.Declare(l.Names[i], values[i]);
                Alloc(32L * l.Names.Count);
                return Flow.Normal;
            }
            case SLocalFunction lf:
            {
                var r = s.Declare(lf.Name, null);
                r.V = MakeClosure(lf.Func, s);
                return Flow.Normal;
            }
            case SAssign a:
            {
                if (a.Targets.Count == 1 && a.Values.Count == 1)
                {
                    Assign(a.Targets[0], Eval(a.Values[0], s), s);
                    return Flow.Normal;
                }
                var values = EvalList(a.Values, s, a.Targets.Count);
                for (int i = 0; i < a.Targets.Count; i++) Assign(a.Targets[i], values[i], s);
                return Flow.Normal;
            }
            case SCallStmt c:
                EvalCall(c.Call, s);
                return Flow.Normal;
            case SDo d:
                return ExecBlock(d.Body, s);
            case SWhile w:
                while (Truthy(Eval(w.Cond, s)))
                {
                    var flow = ExecBlock(w.Body, s);
                    if (flow == Flow.Break) break;
                    if (flow == Flow.Return) return flow;
                    Step(w.Line);
                }
                return Flow.Normal;
            case SRepeat r:
                while (true)
                {
                    var scope = new Scope(s);
                    Flow flow = Flow.Normal;
                    foreach (var x in r.Body)
                    {
                        flow = Exec(x, scope);
                        if (flow != Flow.Normal) break;
                    }
                    if (flow == Flow.Break) break;
                    if (flow == Flow.Return) return flow;
                    if (Truthy(Eval(r.Cond, scope))) break;
                    Step(r.Line);
                }
                return Flow.Normal;
            case SIf i:
                foreach (var (cond, body) in i.Branches)
                    if (Truthy(Eval(cond, s))) return ExecBlock(body, s);
                return i.Else != null ? ExecBlock(i.Else, s) : Flow.Normal;
            case SNumFor f:
            {
                double start = ToNumber(Eval(f.Start, s), "'for'-Startwert");
                double limit = ToNumber(Eval(f.Limit, s), "'for'-Grenze");
                double step = f.Step == null ? 1 : ToNumber(Eval(f.Step, s), "'for'-Schrittweite");
                if (step == 0) throw new ScriptError($"Zeile {f.Line}: 'for'-Schrittweite ist 0");
                for (double v = start; step > 0 ? v <= limit : v >= limit; v += step)
                {
                    var scope = new Scope(s);
                    scope.Declare(f.Var, v);
                    var flow = ExecBlock(f.Body, scope, newScope: false);
                    if (flow == Flow.Break) break;
                    if (flow == Flow.Return) return flow;
                    Step(f.Line);
                }
                return Flow.Normal;
            }
            case SGenFor g:
            {
                var init = EvalList(g.Exprs, s, 3);
                object fn = init[0], state = init[1], ctl = init[2];
                while (true)
                {
                    var r = CallValue(fn, new[] { state, ctl });
                    object first = r.Length > 0 ? r[0] : null;
                    if (first == null) break;
                    ctl = first;
                    var scope = new Scope(s);
                    for (int k = 0; k < g.Vars.Count; k++) scope.Declare(g.Vars[k], k < r.Length ? r[k] : null);
                    var flow = ExecBlock(g.Body, scope, newScope: false);
                    if (flow == Flow.Break) break;
                    if (flow == Flow.Return) return flow;
                    Step(g.Line);
                }
                return Flow.Normal;
            }
            case SReturn ret:
                _returned = ret.Values.Count == 0 ? None
                    : ret.Values.Count == 1 && ret.Values[0] is SCall tail ? EvalCall(tail, s)
                    : EvalList(ret.Values, s, -1);
                return Flow.Return;
            case SBreak:
                return Flow.Break;
            default:
                throw new ScriptError($"Zeile {st.Line}: unbekannte Anweisung");
        }
    }

    void Assign(SExpr target, object value, Scope s)
    {
        switch (target)
        {
            case SName n:
            {
                var r = s.Find(n.Name);
                if (r != null) r.V = value;
                else if (Globals.Set(n.Name, value)) Alloc(48);
                break;
            }
            case SIndex ix:
            {
                var obj = Eval(ix.Obj, s);
                if (obj is not ScriptTable t)
                    throw new ScriptError($"Zeile {ix.Line}: Feld von {TypeName(obj)} kann nicht gesetzt werden{Describe(ix.Obj)}");
                var key = Eval(ix.Key, s);
                if (t.Set(key, value)) Alloc(48);
                break;
            }
        }
    }

    // ---------------------------------------------------------------- expressions

    /// <summary>Values of an expression list, adjusted to <paramref name="want"/> (-1 = all; the last call expands).</summary>
    object[] EvalList(List<SExpr> exprs, Scope s, int want)
    {
        if (exprs.Count == 0) return want < 0 ? None : new object[want];
        var list = new List<object>(Math.Max(want, exprs.Count));
        for (int i = 0; i < exprs.Count; i++)
        {
            if (i == exprs.Count - 1 && exprs[i] is SCall c) list.AddRange(EvalCall(c, s));
            else list.Add(Eval(exprs[i], s));
        }
        if (want < 0) return list.ToArray();
        var r = new object[want];
        for (int i = 0; i < want && i < list.Count; i++) r[i] = list[i];
        return r;
    }

    object Eval(SExpr e, Scope s)
    {
        switch (e)
        {
            case SConst c:
                return c.Value;
            case SName n:
            {
                var r = s.Find(n.Name);
                return r != null ? r.V : Globals.Get(n.Name);
            }
            case SIndex ix:
            {
                var obj = Eval(ix.Obj, s);
                var key = Eval(ix.Key, s);
                if (obj is ScriptTable t) return t.Get(key);
                if (obj is string && key is string k && Globals.Get("string") is ScriptTable str) return str.Get(k);
                throw new ScriptError($"Zeile {ix.Line}: Index auf {TypeName(obj)}{Describe(ix.Obj)}");
            }
            case SCall call:
            {
                var r = EvalCall(call, s);
                return r.Length > 0 ? r[0] : null;
            }
            case SFunc f:
                return MakeClosure(f, s);
            case SParen p:
                return Eval(p.Inner, s);
            case SUnary u:
            {
                var a = Eval(u.A, s);
                return u.Op switch
                {
                    Tok.Not => !Truthy(a),
                    Tok.Minus => -Arith(a, "negieren", u.Line),
                    _ => a switch
                    {
                        string str => (double)str.Length,
                        ScriptTable t => (double)t.Length,
                        _ => throw new ScriptError($"Zeile {u.Line}: Länge von {TypeName(a)} gibt es nicht"),
                    },
                };
            }
            case SBinary b:
                return Binary(b, s);
            case STable t:
                return MakeTable(t, s);
            default:
                throw new ScriptError($"Zeile {e.Line}: unbekannter Ausdruck");
        }
    }

    ScriptClosure MakeClosure(SFunc f, Scope s)
    {
        Alloc(64);
        return new ScriptClosure { Def = f, Env = s, Name = f.Name ?? "Funktion" };
    }

    ScriptTable MakeTable(STable t, Scope s)
    {
        var table = new ScriptTable();
        Alloc(64);
        double next = 1;
        for (int i = 0; i < t.Items.Count; i++)
        {
            var (k, v) = t.Items[i];
            if (k != null)
            {
                var key = Eval(k, s);
                if (key == null) throw new ScriptError($"Zeile {t.Line}: Tabellenschlüssel ist nil");
                table.Set(key, Eval(v, s));
            }
            else if (i == t.Items.Count - 1 && v is SCall c)
            {
                foreach (var x in EvalCall(c, s)) table.Set(next++, x);
            }
            else table.Set(next++, Eval(v, s));
            Alloc(32);
        }
        return table;
    }

    object[] EvalCall(SCall c, Scope s)
    {
        object fn;
        object[] args;
        if (c.Method != null)
        {
            var self = Eval(c.Fn, s);
            if (self is ScriptTable t) fn = t.Get(c.Method);
            else if (self is string && Globals.Get("string") is ScriptTable str) fn = str.Get(c.Method);
            else throw new ScriptError($"Zeile {c.Line}: Methode '{c.Method}' auf {TypeName(self)}{Describe(c.Fn)}");
            var rest = EvalList(c.Args, s, -1);
            args = new object[rest.Length + 1];
            args[0] = self;
            System.Array.Copy(rest, 0, args, 1, rest.Length);
            if (fn is not ScriptFunction)
                throw new ScriptError($"Zeile {c.Line}: Methode '{c.Method}' gibt es nicht ({TypeName(fn)})");
        }
        else
        {
            fn = Eval(c.Fn, s);
            args = EvalList(c.Args, s, -1);
            if (fn is not ScriptFunction)
                throw new ScriptError($"Zeile {c.Line}: Aufruf eines {TypeName(fn)}-Werts{Describe(c.Fn)}");
        }
        Alloc(16L * args.Length + 32);
        return Invoke((ScriptFunction)fn, args, c.Line);
    }

    static string Describe(SExpr e) => e switch
    {
        SName n => $" ('{n.Name}')",
        SIndex { Key: SConst { Value: string k } } => $" ('{k}')",
        _ => "",
    };

    object Binary(SBinary b, Scope s)
    {
        if (b.Op == Tok.And)
        {
            var l = Eval(b.A, s);
            return Truthy(l) ? Eval(b.B, s) : l;
        }
        if (b.Op == Tok.Or)
        {
            var l = Eval(b.A, s);
            return Truthy(l) ? l : Eval(b.B, s);
        }
        var x = Eval(b.A, s);
        var y = Eval(b.B, s);
        switch (b.Op)
        {
            case Tok.Plus: return Arith(x, "addieren", b.Line) + Arith(y, "addieren", b.Line);
            case Tok.Minus: return Arith(x, "subtrahieren", b.Line) - Arith(y, "subtrahieren", b.Line);
            case Tok.Star: return Arith(x, "multiplizieren", b.Line) * Arith(y, "multiplizieren", b.Line);
            case Tok.Slash: return Arith(x, "dividieren", b.Line) / Arith(y, "dividieren", b.Line);
            case Tok.SlashSlash: return Math.Floor(Arith(x, "dividieren", b.Line) / Arith(y, "dividieren", b.Line));
            case Tok.Percent:
            {
                double a = Arith(x, "teilen", b.Line), m = Arith(y, "teilen", b.Line);
                return a - Math.Floor(a / m) * m;
            }
            case Tok.Caret: return Math.Pow(Arith(x, "potenzieren", b.Line), Arith(y, "potenzieren", b.Line));
            case Tok.DotDot:
            {
                string r = ConcatPart(x, b.Line) + ConcatPart(y, b.Line);
                Alloc(24 + r.Length * 2L);
                return r;
            }
            case Tok.Eq: return RawEquals(x, y);
            case Tok.Ne: return !RawEquals(x, y);
            case Tok.Lt: return Compare(x, y, b.Line) < 0;
            case Tok.Le: return Compare(x, y, b.Line) <= 0;
            case Tok.Gt: return Compare(x, y, b.Line) > 0;
            case Tok.Ge: return Compare(x, y, b.Line) >= 0;
            default: throw new ScriptError($"Zeile {b.Line}: unbekannter Operator");
        }
    }

    static double Arith(object v, string what, int line)
    {
        if (v is double d) return d;
        if (v is string s && double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double p)) return p;
        throw new ScriptError($"Zeile {line}: mit {TypeName(v)} kann man nicht {what}");
    }

    static string ConcatPart(object v, int line) => v switch
    {
        string s => s,
        double d => NumberText(d),
        _ => throw new ScriptError($"Zeile {line}: {TypeName(v)} kann nicht mit .. verkettet werden"),
    };

    static int Compare(object x, object y, int line)
    {
        if (x is double a && y is double b) return a < b ? -1 : a > b ? 1 : a == b ? 0 : 2; // NaN: every comparison false
        if (x is string s && y is string t) return string.CompareOrdinal(s, t);
        throw new ScriptError($"Zeile {line}: {TypeName(x)} kann nicht mit {TypeName(y)} verglichen werden");
    }

    // ---------------------------------------------------------------- values

    public static bool Truthy(object v) => v is not (null or false);

    public static bool RawEquals(object x, object y)
    {
        if (x == null || y == null) return x == null && y == null;
        if (x is double a && y is double b) return a == b;
        if (x is string s && y is string t) return string.Equals(s, t, StringComparison.Ordinal);
        if (x is bool p && y is bool q) return p == q;
        return ReferenceEquals(x, y);
    }

    internal static object NormKey(object key) => key is double d && d == 0 ? 0.0 : key;

    public static string TypeName(object v) => v switch
    {
        null => "nil",
        bool => "boolean",
        double => "number",
        string => "string",
        ScriptTable => "table",
        ScriptFunction => "function",
        _ => "userdata",
    };

    /// <summary>Lua's tostring for numbers: "3", "-2", "0.5", "1e+20".</summary>
    public static string NumberText(double d)
    {
        if (double.IsNaN(d)) return "nan";
        if (double.IsInfinity(d)) return d > 0 ? "inf" : "-inf";
        if (d == Math.Floor(d) && Math.Abs(d) < 1e15) return ((long)d).ToString(CultureInfo.InvariantCulture);
        return d.ToString("G14", CultureInfo.InvariantCulture);
    }

    public static string ToText(object v) => v switch
    {
        null => "nil",
        bool b => b ? "true" : "false",
        double d => NumberText(d),
        string s => s,
        ScriptTable => "table",
        ScriptFunction f => $"function: {f.Name}",
        _ => "?",
    };

    public static double ToNumber(object v, string what)
    {
        if (v is double d) return d;
        if (v is string s && double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double p)) return p;
        throw new ScriptError($"{what} muss eine Zahl sein (ist {TypeName(v)})");
    }

    // ---------------------------------------------------------------- argument helpers (library and host functions)

    public static object Arg(object[] a, int i) => i < a.Length ? a[i] : null;

    public static double NumArg(object[] a, int i, string fn)
    {
        var v = Arg(a, i);
        if (v is double d) return d;
        if (v is string s && double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double p)) return p;
        throw new ScriptError($"{fn}: Argument {i + 1} muss eine Zahl sein (ist {TypeName(v)})");
    }

    public static double NumArg(object[] a, int i, string fn, double fallback) => Arg(a, i) == null ? fallback : NumArg(a, i, fn);

    public static string StrArg(object[] a, int i, string fn)
    {
        var v = Arg(a, i);
        if (v is string s) return s;
        if (v is double d) return NumberText(d);
        throw new ScriptError($"{fn}: Argument {i + 1} muss ein Text sein (ist {TypeName(v)})");
    }

    public static ScriptTable TableArg(object[] a, int i, string fn) =>
        Arg(a, i) as ScriptTable ?? throw new ScriptError($"{fn}: Argument {i + 1} muss eine Tabelle sein (ist {TypeName(Arg(a, i))})");

    public static object[] One(object v) => new[] { v };

    /// <summary>A new table (counted against the call's memory budget).</summary>
    public ScriptTable NewTable()
    {
        Alloc(64);
        return new ScriptTable();
    }

    /// <summary>Sets a field of a host-made table (counted against the memory budget).</summary>
    public void Put(ScriptTable t, object key, object value)
    {
        t.Set(key is int i ? (double)i : key, value is int n ? (double)n : value is long l ? (double)l : value);
        Alloc(48 + (value is string s ? s.Length * 2L : 0));
    }

    /// <summary>Registers a host function as global or as field of a table.</summary>
    public static ScriptBuiltin Fn(string name, Func<ScriptVm, object[], object[]> body) => new() { Name = name, Body = body };

    string NewString(string s)
    {
        Alloc(24 + s.Length * 2L);
        return s;
    }

    // ---------------------------------------------------------------- standard library (safe subset)

    void OpenLibraries()
    {
        var g = Globals;
        g.Set("print", Fn("print", (vm, a) =>
        {
            vm.Print?.Invoke(string.Join("\t", a.Select(ToText)));
            return null;
        }));
        g.Set("type", Fn("type", (vm, a) => One(TypeName(Arg(a, 0)))));
        g.Set("tostring", Fn("tostring", (vm, a) => One(vm.NewString(ToText(Arg(a, 0))))));
        g.Set("tonumber", Fn("tonumber", (vm, a) =>
        {
            var v = Arg(a, 0);
            if (v is double) return One(v);
            return One(v is string s && double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : null);
        }));
        g.Set("error", Fn("error", (vm, a) => throw new ScriptError(ToText(Arg(a, 0)))));
        g.Set("assert", Fn("assert", (vm, a) =>
        {
            if (!Truthy(Arg(a, 0))) throw new ScriptError(Arg(a, 1) is string m ? m : "assert fehlgeschlagen");
            return a;
        }));
        g.Set("pcall", Fn("pcall", (vm, a) =>
        {
            int depth = vm._depth;
            try
            {
                var r = vm.CallValue(Arg(a, 0), a.Skip(1).ToArray());
                var all = new object[r.Length + 1];
                all[0] = true;
                System.Array.Copy(r, 0, all, 1, r.Length);
                return all;
            }
            catch (ScriptError e) // limits (ScriptLimitError) are not caught
            {
                vm._depth = depth;
                return new object[] { false, e.Message };
            }
        }));
        g.Set("select", Fn("select", (vm, a) =>
        {
            if (Arg(a, 0) is "#") return One((double)(a.Length - 1));
            int n = (int)NumArg(a, 0, "select");
            if (n < 1) throw new ScriptError("select: Index muss ab 1 sein");
            return a.Skip(n).ToArray();
        }));
        g.Set("pairs", Fn("pairs", (vm, a) =>
        {
            var t = TableArg(a, 0, "pairs");
            var keys = t.Keys();
            vm.Alloc(16L * keys.Count + 32);
            vm.Charge(keys.Count / 8);
            int i = 0;
            var iter = Fn("pairs-Iterator", (vm2, _) =>
            {
                while (i < keys.Count)
                {
                    var k = keys[i++];
                    var v = t.Get(k);
                    if (v != null) return new[] { k, v };
                }
                return One(null);
            });
            return new object[] { iter, t, null };
        }));
        g.Set("ipairs", Fn("ipairs", (vm, a) =>
        {
            var t = TableArg(a, 0, "ipairs");
            var iter = Fn("ipairs-Iterator", (vm2, b) =>
            {
                double i = (b.Length > 1 && b[1] is double d ? d : 0) + 1;
                var v = t.Get(i);
                return v == null ? One(null) : new[] { (object)i, v };
            });
            return new object[] { iter, t, 0.0 };
        }));
        g.Set("next", Fn("next", (vm, a) =>
        {
            var t = TableArg(a, 0, "next");
            var keys = t.Keys();
            vm.Charge(keys.Count / 4);
            int at = Arg(a, 1) == null ? 0 : keys.FindIndex(k => RawEquals(k, NormKey(Arg(a, 1)))) + 1;
            if (at <= 0 && Arg(a, 1) != null) return One(null);
            return at < keys.Count ? new[] { keys[at], t.Get(keys[at]) } : One(null);
        }));
        g.Set("rawget", Fn("rawget", (vm, a) => One(TableArg(a, 0, "rawget").Get(Arg(a, 1)))));
        g.Set("rawequal", Fn("rawequal", (vm, a) => One(RawEquals(Arg(a, 0), Arg(a, 1)))));
        g.Set("rawlen", Fn("rawlen", (vm, a) => One((double)(Arg(a, 0) is string s ? s.Length : TableArg(a, 0, "rawlen").Length))));
        g.Set("unpack", Fn("unpack", Unpack));

        var math = new ScriptTable();
        g.Set("math", math);
        math.Set("pi", Math.PI);
        math.Set("huge", double.PositiveInfinity);
        math.Set("floor", Fn("math.floor", (vm, a) => One(Math.Floor(NumArg(a, 0, "math.floor")))));
        math.Set("ceil", Fn("math.ceil", (vm, a) => One(Math.Ceiling(NumArg(a, 0, "math.ceil")))));
        math.Set("abs", Fn("math.abs", (vm, a) => One(Math.Abs(NumArg(a, 0, "math.abs")))));
        math.Set("sqrt", Fn("math.sqrt", (vm, a) => One(Math.Sqrt(NumArg(a, 0, "math.sqrt")))));
        math.Set("fmod", Fn("math.fmod", (vm, a) => One(NumArg(a, 0, "math.fmod") % NumArg(a, 1, "math.fmod"))));
        math.Set("min", Fn("math.min", (vm, a) =>
        {
            double m = NumArg(a, 0, "math.min");
            for (int i = 1; i < a.Length; i++) m = Math.Min(m, NumArg(a, i, "math.min"));
            return One(m);
        }));
        math.Set("max", Fn("math.max", (vm, a) =>
        {
            double m = NumArg(a, 0, "math.max");
            for (int i = 1; i < a.Length; i++) m = Math.Max(m, NumArg(a, i, "math.max"));
            return One(m);
        }));
        math.Set("random", Fn("math.random", (vm, a) =>
        {
            if (a.Length == 0) return One(vm._rng.NextDouble());
            double lo = a.Length >= 2 ? NumArg(a, 0, "math.random") : 1, hi = NumArg(a, a.Length >= 2 ? 1 : 0, "math.random");
            if (hi < lo) throw new ScriptError("math.random: leerer Bereich");
            return One(Math.Floor(lo) + vm._rng.NextInt64((long)Math.Floor(hi) - (long)Math.Floor(lo) + 1));
        }));

        var str = new ScriptTable();
        g.Set("string", str);
        str.Set("len", Fn("string.len", (vm, a) => One((double)StrArg(a, 0, "string.len").Length)));
        str.Set("upper", Fn("string.upper", (vm, a) => One(vm.NewString(StrArg(a, 0, "string.upper").ToUpperInvariant()))));
        str.Set("lower", Fn("string.lower", (vm, a) => One(vm.NewString(StrArg(a, 0, "string.lower").ToLowerInvariant()))));
        str.Set("sub", Fn("string.sub", (vm, a) =>
        {
            string s = StrArg(a, 0, "string.sub");
            int n = s.Length;
            int i = (int)NumArg(a, 1, "string.sub", 1), j = (int)NumArg(a, 2, "string.sub", -1);
            if (i < 0) i = Math.Max(1, n + i + 1);
            else if (i == 0) i = 1;
            if (j < 0) j = n + j + 1;
            else if (j > n) j = n;
            return One(i > j ? "" : vm.NewString(s.Substring(i - 1, j - i + 1)));
        }));
        str.Set("rep", Fn("string.rep", (vm, a) =>
        {
            string s = StrArg(a, 0, "string.rep");
            double n = Math.Floor(NumArg(a, 1, "string.rep"));
            string sep = Arg(a, 2) == null ? "" : StrArg(a, 2, "string.rep");
            if (n <= 0) return One("");
            double len = n * s.Length + (n - 1) * sep.Length;
            vm.Alloc((long)Math.Min(len * 2 + 24, long.MaxValue / 2));
            vm.Charge((long)(len / 64));
            var sb = new StringBuilder((int)len);
            for (int k = 0; k < n; k++)
            {
                if (k > 0) sb.Append(sep);
                sb.Append(s);
            }
            return One(sb.ToString());
        }));
        str.Set("find", Fn("string.find", (vm, a) =>
        {
            string s = StrArg(a, 0, "string.find"), p = StrArg(a, 1, "string.find");
            int init = (int)NumArg(a, 2, "string.find", 1);
            if (init < 0) init = Math.Max(1, s.Length + init + 1);
            if (init > s.Length + 1) return One(null);
            vm.Charge(s.Length / 16);
            int at = s.IndexOf(p, Math.Max(0, init - 1), StringComparison.Ordinal); // plain search only (no patterns)
            return at < 0 ? One(null) : new object[] { (double)(at + 1), (double)(at + p.Length) };
        }));
        str.Set("format", Fn("string.format", (vm, a) => One(vm.NewString(Format(StrArg(a, 0, "string.format"), a)))));
        str.Set("byte", Fn("string.byte", (vm, a) =>
        {
            string s = StrArg(a, 0, "string.byte");
            int i = (int)NumArg(a, 1, "string.byte", 1);
            return i >= 1 && i <= s.Length ? One((double)s[i - 1]) : None;
        }));
        str.Set("char", Fn("string.char", (vm, a) =>
        {
            var sb = new StringBuilder();
            for (int i = 0; i < a.Length; i++) sb.Append((char)Math.Clamp((int)NumArg(a, i, "string.char"), 0, 0xFFFF));
            return One(vm.NewString(sb.ToString()));
        }));

        var table = new ScriptTable();
        g.Set("table", table);
        table.Set("insert", Fn("table.insert", (vm, a) =>
        {
            var t = TableArg(a, 0, "table.insert");
            if (a.Length <= 2)
            {
                t.Set((double)(t.Length + 1), Arg(a, 1));
                vm.Alloc(32);
                return null;
            }
            int n = t.Length;
            int pos = (int)NumArg(a, 1, "table.insert");
            if (pos < 1 || pos > n + 1) throw new ScriptError("table.insert: Position außerhalb");
            vm.Charge(n - pos + 1);
            for (int i = n; i >= pos; i--) t.Set((double)(i + 1), t.Get((double)i));
            t.Set((double)pos, Arg(a, 2));
            vm.Alloc(32);
            return null;
        }));
        table.Set("remove", Fn("table.remove", (vm, a) =>
        {
            var t = TableArg(a, 0, "table.remove");
            int n = t.Length;
            if (n == 0) return One(null);
            int pos = (int)NumArg(a, 1, "table.remove", n);
            if (pos < 1 || pos > n) return One(null);
            var v = t.Get((double)pos);
            vm.Charge(n - pos);
            for (int i = pos; i < n; i++) t.Set((double)i, t.Get((double)(i + 1)));
            t.Set((double)n, null);
            return One(v);
        }));
        table.Set("concat", Fn("table.concat", (vm, a) =>
        {
            var t = TableArg(a, 0, "table.concat");
            string sep = Arg(a, 1) == null ? "" : StrArg(a, 1, "table.concat");
            var sb = new StringBuilder();
            for (int i = 1; i <= t.Length; i++)
            {
                if (i > 1) sb.Append(sep);
                var v = t.Get((double)i);
                if (v is not (string or double)) throw new ScriptError($"table.concat: Eintrag {i} ist {TypeName(v)}");
                sb.Append(ToText(v));
                vm.Alloc(2L * (ToText(v).Length + sep.Length));
            }
            vm.Charge(t.Length);
            return One(vm.NewString(sb.ToString()));
        }));
        table.Set("sort", Fn("table.sort", (vm, a) =>
        {
            var t = TableArg(a, 0, "table.sort");
            var cmp = Arg(a, 1);
            var items = new List<object>();
            for (int i = 1; i <= t.Length; i++) items.Add(t.Get((double)i));
            vm.Alloc(16L * items.Count);
            // Merge sort: stable and deterministic, and a broken comparator cannot throw the C# sort off.
            var sorted = MergeSort(items, (x, y) =>
            {
                vm.Charge(1);
                if (cmp != null)
                {
                    var r = vm.CallValue(cmp, new[] { x, y });
                    return r.Length > 0 && Truthy(r[0]);
                }
                return Compare(x, y, vm.Line) < 0;
            });
            for (int i = 0; i < sorted.Count; i++) t.Set((double)(i + 1), sorted[i]);
            return null;
        }));
        table.Set("unpack", Fn("table.unpack", Unpack));
    }

    static object[] Unpack(ScriptVm vm, object[] a)
    {
        var t = TableArg(a, 0, "unpack");
        int i = (int)NumArg(a, 1, "unpack", 1), j = (int)NumArg(a, 2, "unpack", t.Length);
        if (j - i >= 256) throw new ScriptError("unpack: zu viele Werte");
        var r = new List<object>();
        for (int k = i; k <= j; k++) r.Add(t.Get((double)k));
        return r.ToArray();
    }

    static List<object> MergeSort(List<object> items, Func<object, object, bool> less)
    {
        if (items.Count <= 1) return items;
        int mid = items.Count / 2;
        var left = MergeSort(items.GetRange(0, mid), less);
        var right = MergeSort(items.GetRange(mid, items.Count - mid), less);
        var result = new List<object>(items.Count);
        int i = 0, j = 0;
        while (i < left.Count && j < right.Count) result.Add(less(right[j], left[i]) ? right[j++] : left[i++]);
        while (i < left.Count) result.Add(left[i++]);
        while (j < right.Count) result.Add(right[j++]);
        return result;
    }

    /// <summary>string.format with %d %i %s %f %g %x %q-less subset (flags, width, precision), invariant culture.</summary>
    static string Format(string fmt, object[] a)
    {
        var sb = new StringBuilder();
        int arg = 1;
        for (int i = 0; i < fmt.Length; i++)
        {
            char c = fmt[i];
            if (c != '%')
            {
                sb.Append(c);
                continue;
            }
            if (++i >= fmt.Length) throw new ScriptError("string.format: '%' am Ende");
            if (fmt[i] == '%')
            {
                sb.Append('%');
                continue;
            }
            int start = i;
            while (i < fmt.Length && "-+ #0".IndexOf(fmt[i]) >= 0) i++;
            while (i < fmt.Length && char.IsDigit(fmt[i])) i++;
            int prec = -1;
            if (i < fmt.Length && fmt[i] == '.')
            {
                i++;
                int p0 = i;
                while (i < fmt.Length && char.IsDigit(fmt[i])) i++;
                prec = i > p0 ? int.Parse(fmt[p0..i], CultureInfo.InvariantCulture) : 0;
            }
            if (i >= fmt.Length) throw new ScriptError("string.format: unvollständiges Format");
            string flags = fmt[start..i];
            bool left = flags.Contains('-');
            bool zero = flags.Contains('0') && !left;
            int width = 0;
            var wdigits = new string(flags.TrimStart('-', '+', ' ', '#', '0').TakeWhile(char.IsDigit).ToArray());
            if (wdigits.Length > 0) width = Math.Min(99, int.Parse(wdigits, CultureInfo.InvariantCulture));
            prec = Math.Min(prec, 20);
            string text;
            switch (fmt[i])
            {
                case 'd':
                case 'i':
                    text = ((long)Math.Truncate(NumArg(a, arg++, "string.format"))).ToString(CultureInfo.InvariantCulture);
                    break;
                case 'f':
                    text = NumArg(a, arg++, "string.format").ToString("F" + (prec < 0 ? 6 : prec), CultureInfo.InvariantCulture);
                    break;
                case 'g':
                    text = NumArg(a, arg++, "string.format").ToString(prec < 0 ? "G6" : "G" + Math.Max(1, prec), CultureInfo.InvariantCulture);
                    break;
                case 'x':
                    text = ((long)NumArg(a, arg++, "string.format")).ToString("x", CultureInfo.InvariantCulture);
                    break;
                case 's':
                    text = ToText(Arg(a, arg++));
                    if (prec >= 0 && text.Length > prec) text = text[..prec];
                    break;
                default:
                    throw new ScriptError($"string.format: '%{fmt[i]}' wird nicht unterstützt");
            }
            if (text.Length < width)
            {
                if (left) text = text.PadRight(width);
                else if (zero && fmt[i] != 's') text = text.StartsWith('-') ? "-" + text[1..].PadLeft(width - 1, '0') : text.PadLeft(width, '0');
                else text = text.PadLeft(width);
            }
            sb.Append(text);
            if (sb.Length > 1 << 16) throw new ScriptError("string.format: Ergebnis zu lang");
        }
        return sb.ToString();
    }
}
