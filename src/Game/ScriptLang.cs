using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ModularSandbox.Game;

// 0.18 script mods (roadmap stage 46, concept 13.2 "Skript-Mods", 13.3 K39 "Lua"): the language is a small Lua subset
// written in-house (no NuGet package, no native code, nothing of .NET reachable from a script). This file holds the
// lexer, the syntax tree and the parser; ScriptVm.cs runs the tree. Pure C# (compiled into tools/CoreTests).
//
// Supported: nil, booleans, numbers (double), strings, tables, functions/closures; local, assignment (also multiple),
// if/elseif/else, while, repeat-until, numeric and generic for (pairs/ipairs), break, return (several values),
// function declarations (also t.a.b and t:m), method calls (t:m(), s:upper()), operators + - * / // % ^ .. == ~= < <= >
// >= and or not #, comments (-- and --[[ ]]), long strings [[ ]]. Not supported: varargs (...), goto, metatables,
// coroutines, integer subtype (all numbers are doubles), load/require/io/os/debug.

/// <summary>A script error a script may catch with pcall (syntax errors, runtime errors, error()).</summary>
public class ScriptError : Exception
{
    public ScriptError(string message) : base(message) { }
}

/// <summary>A sandbox limit was hit (instruction budget, memory, call depth, time): never caught by pcall, the script is switched off.</summary>
public sealed class ScriptLimitError : Exception
{
    public ScriptLimitError(string message) : base(message) { }
}

// ---------------------------------------------------------------- lexer

enum Tok
{
    Eof, Name, Number, String,
    And, Break, Do, Else, Elseif, End, False, For, Function, If, In, Local, Nil, Not, Or, Repeat, Return, Then, True, Until, While,
    Plus, Minus, Star, Slash, SlashSlash, Percent, Caret, Hash, Eq, Ne, Le, Ge, Lt, Gt, Assign,
    LParen, RParen, LBrace, RBrace, LBracket, RBracket, Semi, Colon, Comma, Dot, DotDot, Ellipsis,
}

readonly record struct Token(Tok Kind, string Text, double Number, int Line);

static class ScriptLexer
{
    static readonly Dictionary<string, Tok> Keywords = new(StringComparer.Ordinal)
    {
        ["and"] = Tok.And, ["break"] = Tok.Break, ["do"] = Tok.Do, ["else"] = Tok.Else, ["elseif"] = Tok.Elseif, ["end"] = Tok.End,
        ["false"] = Tok.False, ["for"] = Tok.For, ["function"] = Tok.Function, ["if"] = Tok.If, ["in"] = Tok.In, ["local"] = Tok.Local,
        ["nil"] = Tok.Nil, ["not"] = Tok.Not, ["or"] = Tok.Or, ["repeat"] = Tok.Repeat, ["return"] = Tok.Return, ["then"] = Tok.Then,
        ["true"] = Tok.True, ["until"] = Tok.Until, ["while"] = Tok.While,
    };

    public static List<Token> Lex(string src)
    {
        var list = new List<Token>();
        int i = 0, line = 1, n = src.Length;
        while (true)
        {
            // whitespace and comments
            while (i < n)
            {
                char c = src[i];
                if (c == '\n') { line++; i++; }
                else if (char.IsWhiteSpace(c)) i++;
                else if (c == '-' && i + 1 < n && src[i + 1] == '-')
                {
                    i += 2;
                    if (i < n && src[i] == '[' && LongBracket(src, i, out int level))
                    {
                        ReadLong(src, ref i, ref line, level);
                    }
                    else while (i < n && src[i] != '\n') i++;
                }
                else break;
            }
            if (i >= n)
            {
                list.Add(new Token(Tok.Eof, "<Ende>", 0, line));
                return list;
            }
            char ch = src[i];
            int start = i;
            if (char.IsLetter(ch) || ch == '_')
            {
                while (i < n && (char.IsLetterOrDigit(src[i]) || src[i] == '_')) i++;
                string word = src[start..i];
                list.Add(new Token(Keywords.TryGetValue(word, out var kw) ? kw : Tok.Name, word, 0, line));
                continue;
            }
            if (char.IsDigit(ch) || (ch == '.' && i + 1 < n && char.IsDigit(src[i + 1])))
            {
                list.Add(new Token(Tok.Number, null, ReadNumber(src, ref i, line), line));
                continue;
            }
            if (ch == '"' || ch == '\'')
            {
                list.Add(new Token(Tok.String, ReadString(src, ref i, line), 0, line));
                continue;
            }
            if (ch == '[' && LongBracket(src, i, out int lv))
            {
                int l0 = line;
                string s = ReadLong(src, ref i, ref line, lv);
                list.Add(new Token(Tok.String, s, 0, l0));
                continue;
            }
            Tok t;
            int len = 1;
            string two = i + 1 < n ? src.Substring(i, 2) : "";
            if (i + 2 < n && src.Substring(i, 3) == "...") { t = Tok.Ellipsis; len = 3; }
            else if (two == "==") { t = Tok.Eq; len = 2; }
            else if (two == "~=") { t = Tok.Ne; len = 2; }
            else if (two == "<=") { t = Tok.Le; len = 2; }
            else if (two == ">=") { t = Tok.Ge; len = 2; }
            else if (two == "..") { t = Tok.DotDot; len = 2; }
            else if (two == "//") { t = Tok.SlashSlash; len = 2; }
            else
            {
                t = ch switch
                {
                    '+' => Tok.Plus, '-' => Tok.Minus, '*' => Tok.Star, '/' => Tok.Slash, '%' => Tok.Percent, '^' => Tok.Caret,
                    '#' => Tok.Hash, '<' => Tok.Lt, '>' => Tok.Gt, '=' => Tok.Assign, '(' => Tok.LParen, ')' => Tok.RParen,
                    '{' => Tok.LBrace, '}' => Tok.RBrace, '[' => Tok.LBracket, ']' => Tok.RBracket, ';' => Tok.Semi,
                    ':' => Tok.Colon, ',' => Tok.Comma, '.' => Tok.Dot,
                    _ => throw new ScriptError($"Zeile {line}: unerwartetes Zeichen '{ch}'"),
                };
            }
            list.Add(new Token(t, src.Substring(i, len), 0, line));
            i += len;
        }
    }

    static bool LongBracket(string src, int i, out int level)
    {
        level = 0;
        int j = i + 1;
        while (j < src.Length && src[j] == '=') { level++; j++; }
        return j < src.Length && src[j] == '[';
    }

    static string ReadLong(string src, ref int i, ref int line, int level)
    {
        int startLine = line;
        i += level + 2;
        if (i < src.Length && src[i] == '\r') i++;
        if (i < src.Length && src[i] == '\n') { line++; i++; }
        string close = "]" + new string('=', level) + "]";
        int end = src.IndexOf(close, i, StringComparison.Ordinal);
        if (end < 0) throw new ScriptError($"Zeile {startLine}: langer Text/Kommentar ohne Ende");
        string s = src[i..end];
        foreach (char c in s) if (c == '\n') line++;
        i = end + close.Length;
        return s;
    }

    static double ReadNumber(string src, ref int i, int line)
    {
        int start = i, n = src.Length;
        if (src[i] == '0' && i + 1 < n && (src[i + 1] == 'x' || src[i + 1] == 'X'))
        {
            i += 2;
            int h = i;
            while (i < n && Uri.IsHexDigit(src[i])) i++;
            if (i == h || !long.TryParse(src[h..i], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out long hv))
                throw new ScriptError($"Zeile {line}: ungültige Zahl");
            return hv;
        }
        while (i < n && (char.IsDigit(src[i]) || src[i] == '.')) i++;
        if (i < n && (src[i] == 'e' || src[i] == 'E'))
        {
            i++;
            if (i < n && (src[i] == '+' || src[i] == '-')) i++;
            while (i < n && char.IsDigit(src[i])) i++;
        }
        if (i < n && (char.IsLetter(src[i]) || src[i] == '_')) throw new ScriptError($"Zeile {line}: ungültige Zahl");
        if (!double.TryParse(src[start..i], NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
            throw new ScriptError($"Zeile {line}: ungültige Zahl '{src[start..i]}'");
        return d;
    }

    static string ReadString(string src, ref int i, int line)
    {
        char q = src[i++];
        var sb = new StringBuilder();
        while (true)
        {
            if (i >= src.Length || src[i] == '\n') throw new ScriptError($"Zeile {line}: Text ohne schließendes {q}");
            char c = src[i++];
            if (c == q) return sb.ToString();
            if (c != '\\')
            {
                sb.Append(c);
                continue;
            }
            if (i >= src.Length) throw new ScriptError($"Zeile {line}: Text ohne Ende");
            char e = src[i++];
            switch (e)
            {
                case 'n': sb.Append('\n'); break;
                case 't': sb.Append('\t'); break;
                case 'r': sb.Append('\r'); break;
                case '\\': sb.Append('\\'); break;
                case '"': sb.Append('"'); break;
                case '\'': sb.Append('\''); break;
                case '\n': sb.Append('\n'); break;
                default:
                    if (char.IsDigit(e))
                    {
                        int v = e - '0';
                        for (int k = 0; k < 2 && i < src.Length && char.IsDigit(src[i]); k++) v = v * 10 + (src[i++] - '0');
                        if (v > 255) throw new ScriptError($"Zeile {line}: ungültiges Escape \\{v}");
                        sb.Append((char)v);
                    }
                    else throw new ScriptError($"Zeile {line}: ungültiges Escape \\{e}");
                    break;
            }
        }
    }
}

// ---------------------------------------------------------------- syntax tree

abstract class SExpr
{
    public int Line;
}

sealed class SConst : SExpr { public object Value; }
sealed class SName : SExpr { public string Name; }
sealed class SIndex : SExpr { public SExpr Obj, Key; }
sealed class SCall : SExpr { public SExpr Fn; public List<SExpr> Args; public string Method; }
sealed class SFunc : SExpr { public List<string> Params; public List<SStmt> Body; public string Name; }
sealed class SBinary : SExpr { public Tok Op; public SExpr A, B; }
sealed class SUnary : SExpr { public Tok Op; public SExpr A; }
sealed class SParen : SExpr { public SExpr Inner; }
sealed class STable : SExpr { public List<(SExpr Key, SExpr Value)> Items; }

abstract class SStmt
{
    public int Line;
}

sealed class SLocal : SStmt { public List<string> Names; public List<SExpr> Values; }
sealed class SLocalFunction : SStmt { public string Name; public SFunc Func; }
sealed class SAssign : SStmt { public List<SExpr> Targets; public List<SExpr> Values; }
sealed class SCallStmt : SStmt { public SCall Call; }
sealed class SDo : SStmt { public List<SStmt> Body; }
sealed class SWhile : SStmt { public SExpr Cond; public List<SStmt> Body; }
sealed class SRepeat : SStmt { public List<SStmt> Body; public SExpr Cond; }
sealed class SIf : SStmt { public List<(SExpr Cond, List<SStmt> Body)> Branches; public List<SStmt> Else; }
sealed class SNumFor : SStmt { public string Var; public SExpr Start, Limit, Step; public List<SStmt> Body; }
sealed class SGenFor : SStmt { public List<string> Vars; public List<SExpr> Exprs; public List<SStmt> Body; }
sealed class SReturn : SStmt { public List<SExpr> Values; }
sealed class SBreak : SStmt { }

// ---------------------------------------------------------------- parser

sealed class ScriptParser
{
    /// <summary>Deepest nesting of blocks and expressions (keeps the C# stack small; deeper code is refused).</summary>
    public const int MaxDepth = 120;

    readonly List<Token> _t;
    int _p;
    int _depth;

    ScriptParser(List<Token> tokens) => _t = tokens;

    public static List<SStmt> Parse(string source)
    {
        var p = new ScriptParser(ScriptLexer.Lex(source ?? ""));
        var block = p.Block();
        if (p.Peek.Kind != Tok.Eof) p.Fail($"'{p.Peek.Text}' unerwartet");
        return block;
    }

    Token Peek => _t[_p];
    Token Next() => _t[_p++];
    bool Is(Tok k) => _t[_p].Kind == k;

    bool Accept(Tok k)
    {
        if (!Is(k)) return false;
        _p++;
        return true;
    }

    Token Expect(Tok k, string what)
    {
        if (!Is(k)) Fail($"'{what}' erwartet, '{Peek.Text}' gefunden");
        return Next();
    }

    void Fail(string text) => throw new ScriptError($"Zeile {Peek.Line}: Syntaxfehler: {text}");

    void Enter()
    {
        if (++_depth > MaxDepth) Fail("zu tief verschachtelt");
    }

    static bool BlockEnd(Tok k) => k is Tok.Eof or Tok.End or Tok.Else or Tok.Elseif or Tok.Until;

    List<SStmt> Block()
    {
        Enter();
        var list = new List<SStmt>();
        while (!BlockEnd(Peek.Kind))
        {
            if (Accept(Tok.Semi)) continue;
            if (Is(Tok.Return))
            {
                int line = Next().Line;
                var values = BlockEnd(Peek.Kind) || Is(Tok.Semi) ? new List<SExpr>() : ExprList();
                Accept(Tok.Semi);
                list.Add(new SReturn { Line = line, Values = values });
                if (!BlockEnd(Peek.Kind)) Fail("'return' muss am Ende eines Blocks stehen");
                break;
            }
            list.Add(Statement());
        }
        _depth--;
        return list;
    }

    SStmt Statement()
    {
        int line = Peek.Line;
        switch (Peek.Kind)
        {
            case Tok.Break:
                Next();
                return new SBreak { Line = line };
            case Tok.Do:
            {
                Next();
                var body = Block();
                Expect(Tok.End, "end");
                return new SDo { Line = line, Body = body };
            }
            case Tok.While:
            {
                Next();
                var cond = Expr();
                Expect(Tok.Do, "do");
                var body = Block();
                Expect(Tok.End, "end");
                return new SWhile { Line = line, Cond = cond, Body = body };
            }
            case Tok.Repeat:
            {
                Next();
                var body = Block();
                Expect(Tok.Until, "until");
                return new SRepeat { Line = line, Body = body, Cond = Expr() };
            }
            case Tok.If:
            {
                Next();
                var s = new SIf { Line = line, Branches = new() };
                var c = Expr();
                Expect(Tok.Then, "then");
                s.Branches.Add((c, Block()));
                while (Accept(Tok.Elseif))
                {
                    var c2 = Expr();
                    Expect(Tok.Then, "then");
                    s.Branches.Add((c2, Block()));
                }
                if (Accept(Tok.Else)) s.Else = Block();
                Expect(Tok.End, "end");
                return s;
            }
            case Tok.For:
            {
                Next();
                string first = Expect(Tok.Name, "Name").Text;
                if (Accept(Tok.Assign))
                {
                    var start = Expr();
                    Expect(Tok.Comma, ",");
                    var limit = Expr();
                    SExpr step = Accept(Tok.Comma) ? Expr() : null;
                    Expect(Tok.Do, "do");
                    var body = Block();
                    Expect(Tok.End, "end");
                    return new SNumFor { Line = line, Var = first, Start = start, Limit = limit, Step = step, Body = body };
                }
                var vars = new List<string> { first };
                while (Accept(Tok.Comma)) vars.Add(Expect(Tok.Name, "Name").Text);
                Expect(Tok.In, "in");
                var exprs = ExprList();
                Expect(Tok.Do, "do");
                var b = Block();
                Expect(Tok.End, "end");
                return new SGenFor { Line = line, Vars = vars, Exprs = exprs, Body = b };
            }
            case Tok.Function:
            {
                Next();
                string name = Expect(Tok.Name, "Name").Text;
                SExpr target = new SName { Line = line, Name = name };
                string full = name;
                bool method = false;
                while (Is(Tok.Dot) || Is(Tok.Colon))
                {
                    method = Next().Kind == Tok.Colon;
                    string key = Expect(Tok.Name, "Name").Text;
                    full += (method ? ":" : ".") + key;
                    target = new SIndex { Line = line, Obj = target, Key = new SConst { Line = line, Value = key } };
                    if (method) break;
                }
                var f = FuncBody(line, full, method);
                return new SAssign { Line = line, Targets = new() { target }, Values = new() { f } };
            }
            case Tok.Local:
            {
                Next();
                if (Accept(Tok.Function))
                {
                    string name = Expect(Tok.Name, "Name").Text;
                    return new SLocalFunction { Line = line, Name = name, Func = FuncBody(line, name, false) };
                }
                var names = new List<string> { Expect(Tok.Name, "Name").Text };
                while (Accept(Tok.Comma)) names.Add(Expect(Tok.Name, "Name").Text);
                var values = Accept(Tok.Assign) ? ExprList() : new List<SExpr>();
                return new SLocal { Line = line, Names = names, Values = values };
            }
            default:
            {
                var e = Suffixed();
                if (Is(Tok.Assign) || Is(Tok.Comma))
                {
                    var targets = new List<SExpr> { e };
                    while (Accept(Tok.Comma)) targets.Add(Suffixed());
                    Expect(Tok.Assign, "=");
                    foreach (var t in targets)
                        if (t is not (SName or SIndex)) Fail("hier kann nichts zugewiesen werden");
                    return new SAssign { Line = line, Targets = targets, Values = ExprList() };
                }
                if (e is not SCall call) { Fail("Anweisung erwartet"); return null; }
                return new SCallStmt { Line = line, Call = call };
            }
        }
    }

    SFunc FuncBody(int line, string name, bool method)
    {
        var ps = new List<string>();
        if (method) ps.Add("self");
        Expect(Tok.LParen, "(");
        if (!Is(Tok.RParen))
        {
            do
            {
                if (Is(Tok.Ellipsis)) Fail("'...' (variable Argumente) wird nicht unterstützt");
                ps.Add(Expect(Tok.Name, "Name").Text);
            }
            while (Accept(Tok.Comma));
        }
        Expect(Tok.RParen, ")");
        var body = Block();
        Expect(Tok.End, "end");
        return new SFunc { Line = line, Params = ps, Body = body, Name = name };
    }

    List<SExpr> ExprList()
    {
        var list = new List<SExpr> { Expr() };
        while (Accept(Tok.Comma)) list.Add(Expr());
        return list;
    }

    // Precedence (low → high): or; and; comparison; ..(right); + -; * / // %; unary; ^(right)
    static int LeftPrio(Tok k) => k switch
    {
        Tok.Or => 1, Tok.And => 2,
        Tok.Lt or Tok.Gt or Tok.Le or Tok.Ge or Tok.Ne or Tok.Eq => 3,
        Tok.DotDot => 9, Tok.Plus or Tok.Minus => 10,
        Tok.Star or Tok.Slash or Tok.SlashSlash or Tok.Percent => 11,
        Tok.Caret => 14,
        _ => -1,
    };

    static int RightPrio(Tok k) => k switch { Tok.DotDot => 8, Tok.Caret => 13, _ => LeftPrio(k) };

    const int UnaryPrio = 12;

    SExpr Expr(int limit = 0)
    {
        Enter();
        SExpr left;
        if (Is(Tok.Not) || Is(Tok.Minus) || Is(Tok.Hash))
        {
            var op = Next();
            left = new SUnary { Line = op.Line, Op = op.Kind, A = Expr(UnaryPrio) };
        }
        else left = Simple();
        int chain = 0;
        while (LeftPrio(Peek.Kind) > limit)
        {
            if (_depth + ++chain > MaxDepth) Fail("Ausdruck zu lang");
            var op = Next();
            var right = Expr(RightPrio(op.Kind));
            left = new SBinary { Line = op.Line, Op = op.Kind, A = left, B = right };
        }
        _depth--;
        return left;
    }

    SExpr Simple()
    {
        var t = Peek;
        switch (t.Kind)
        {
            case Tok.Number: Next(); return new SConst { Line = t.Line, Value = t.Number };
            case Tok.String: Next(); return new SConst { Line = t.Line, Value = t.Text };
            case Tok.Nil: Next(); return new SConst { Line = t.Line, Value = null };
            case Tok.True: Next(); return new SConst { Line = t.Line, Value = true };
            case Tok.False: Next(); return new SConst { Line = t.Line, Value = false };
            case Tok.Ellipsis: Fail("'...' (variable Argumente) wird nicht unterstützt"); return null;
            case Tok.Function: Next(); return FuncBody(t.Line, "anonyme Funktion", false);
            case Tok.LBrace: return Table();
            default: return Suffixed();
        }
    }

    SExpr Primary()
    {
        var t = Peek;
        if (t.Kind == Tok.Name)
        {
            Next();
            return new SName { Line = t.Line, Name = t.Text };
        }
        if (Accept(Tok.LParen))
        {
            var e = Expr();
            Expect(Tok.RParen, ")");
            return new SParen { Line = t.Line, Inner = e };
        }
        Fail($"Ausdruck erwartet, '{t.Text}' gefunden");
        return null;
    }

    SExpr Suffixed()
    {
        Enter();
        var e = Primary();
        int chain = 0;
        while (true)
        {
            int line = Peek.Line;
            if (Accept(Tok.Dot))
                e = new SIndex { Line = line, Obj = e, Key = new SConst { Line = line, Value = Expect(Tok.Name, "Name").Text } };
            else if (Accept(Tok.LBracket))
            {
                var k = Expr();
                Expect(Tok.RBracket, "]");
                e = new SIndex { Line = line, Obj = e, Key = k };
            }
            else if (Accept(Tok.Colon))
            {
                string m = Expect(Tok.Name, "Name").Text;
                e = new SCall { Line = line, Fn = e, Method = m, Args = CallArgs() };
            }
            else if (Is(Tok.LParen) || Is(Tok.String) || Is(Tok.LBrace))
                e = new SCall { Line = line, Fn = e, Args = CallArgs() };
            else break;
            if (_depth + ++chain > MaxDepth) Fail("zu tief verschachtelt");
        }
        _depth--;
        return e;
    }

    List<SExpr> CallArgs()
    {
        var t = Peek;
        if (t.Kind == Tok.String)
        {
            Next();
            return new List<SExpr> { new SConst { Line = t.Line, Value = t.Text } };
        }
        if (t.Kind == Tok.LBrace) return new List<SExpr> { Table() };
        Expect(Tok.LParen, "(");
        var args = Is(Tok.RParen) ? new List<SExpr>() : ExprList();
        Expect(Tok.RParen, ")");
        return args;
    }

    SExpr Table()
    {
        int line = Expect(Tok.LBrace, "{").Line;
        Enter();
        var items = new List<(SExpr, SExpr)>();
        while (!Is(Tok.RBrace))
        {
            if (Accept(Tok.LBracket))
            {
                var k = Expr();
                Expect(Tok.RBracket, "]");
                Expect(Tok.Assign, "=");
                items.Add((k, Expr()));
            }
            else if (Is(Tok.Name) && _t[_p + 1].Kind == Tok.Assign)
            {
                var name = Next();
                Next();
                items.Add((new SConst { Line = name.Line, Value = name.Text }, Expr()));
            }
            else items.Add((null, Expr()));
            if (!Accept(Tok.Comma) && !Accept(Tok.Semi)) break;
        }
        Expect(Tok.RBrace, "}");
        _depth--;
        return new STable { Line = line, Items = items };
    }
}
