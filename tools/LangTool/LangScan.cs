using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gnomeworks.Game;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Gnomeworks.LangTool;

/// <summary>A German player text: its key, where it stands, and the C# expressions behind {0}, {1} …</summary>
public sealed record LangText(string Key, string File, int Line, string[] Values);

/// <summary>
/// Collects the German texts of the game: string literals, interpolated strings and "a" + b chains of src (each as one key,
/// "{0} Häuser fertig"), and the text fields of data/*.json. Both words of an inline choice make their own key:
/// $"{n} {(n == 1 ? "Haus" : "Häuser")} fertig" gives "{0} Haus fertig" and "{0} Häuser fertig".
/// </summary>
public sealed class LangScan
{
    const int MaxVariants = 12;

    readonly LangConfig _config;
    public List<LangText> Texts { get; } = new();
    /// <summary>Single small words that may be a text or an internal name (config "words" decides).</summary>
    public SortedDictionary<string, string> Unsure { get; } = new(StringComparer.Ordinal);

    LangScan(LangConfig config) => _config = config;

    public static LangScan Run(string root, LangConfig config)
    {
        var scan = new LangScan(config);
        foreach (string file in Directory.GetFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
                     .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal))
            if (config.AreaOf(file) != null) scan.Code(file, File.ReadAllText(Path.Combine(root, file)));
        foreach (string file in Directory.GetFiles(Path.Combine(root, "data"), "*.json")
                     .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).OrderBy(f => f, StringComparer.Ordinal))
            if (config.AreaOf(file) != null) scan.Data(file, File.ReadAllText(Path.Combine(root, file)));
        return scan;
    }

    /// <summary>Only for tests: the texts of one piece of code.</summary>
    public static LangScan Of(string code, LangConfig config)
    {
        var scan = new LangScan(config);
        scan.Code("test.cs", code);
        return scan;
    }

    // ---- data ----

    void Data(string file, string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        Walk(doc.RootElement, "");
        void Walk(JsonElement e, string field)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object: foreach (var p in e.EnumerateObject()) Walk(p.Value, p.Name); break;
                case JsonValueKind.Array: foreach (var x in e.EnumerateArray()) Walk(x, field); break;
                case JsonValueKind.String when _config.DataFields.Contains(field):
                    string s = LangBook.Key(e.GetString());
                    bool id = field != "verb" && !s.Contains(' ') && s.All(c => char.IsAsciiLetterLower(c) || c == '_'); // "category": "tool"
                    if (s.Any(char.IsLetter) && !id) Texts.Add(new(s, file, 0, Array.Empty<string>()));
                    break;
            }
        }
    }

    // ---- code ----

    void Code(string file, string code)
    {
        // The player build decides: test code (#if !GW_PLAYER) has no player texts.
        var tree = CSharpSyntaxTree.ParseText(code, new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: new[] { "GW_PLAYER" }));
        var inside = new HashSet<SyntaxNode>(); // texts that are already part of a longer one (a text comes before those inside it)
        foreach (var node in tree.GetRoot().DescendantNodes())
        {
            if (node is not ExpressionSyntax e || !IsText(e) || inside.Contains(e) || IsText(e.Parent) || Skipped(e)) continue;
            int line = tree.GetLineSpan(e.Span).StartLinePosition.Line + 1;
            foreach (var parts in Variants(e, inside))
            {
                var values = new List<string>();
                string key = "";
                foreach (var (text, value) in parts)
                    if (value == null) key += text;
                    else { key += "{" + values.Count + "}"; values.Add(value); }
                Take(key, values, file, line, e);
            }
        }
    }

    static bool IsText(SyntaxNode n) => n switch
    {
        LiteralExpressionSyntax l => l.IsKind(SyntaxKind.StringLiteralExpression),
        InterpolatedStringExpressionSyntax => true,
        BinaryExpressionSyntax b when b.IsKind(SyntaxKind.AddExpression) => IsText(b.Left) || IsText(b.Right),
        _ => false,
    };

    /// <summary>The text as pieces (Text, null) and inserted values ("", Value), once for each inline choice.</summary>
    static List<List<(string Text, string Value)>> Variants(ExpressionSyntax e, HashSet<SyntaxNode> inside)
    {
        var all = new List<List<(string, string)>> { new() };
        void Add(ExpressionSyntax part)
        {
            var options = Options(part, inside);
            if (options == null || all.Count * options.Count > MaxVariants) foreach (var v in all) v.Add(("", part.ToString()));
            else
            {
                all = all.SelectMany(v => options.Select(o => v.Concat(o).ToList())).ToList();
                Mark(part);
            }
        }
        void Mark(ExpressionSyntax part)
        {
            while (part is ParenthesizedExpressionSyntax p) part = p.Expression;
            if (part is ConditionalExpressionSyntax c) { Mark(c.WhenTrue); Mark(c.WhenFalse); }
            else inside.Add(part);
        }
        switch (e)
        {
            case LiteralExpressionSyntax l: all[0].Add((l.Token.ValueText, null)); break;
            case BinaryExpressionSyntax b: Add(b.Left); Add(b.Right); break;
            case InterpolatedStringExpressionSyntax i:
                foreach (var c in i.Contents)
                    if (c is InterpolatedStringTextSyntax t) foreach (var v in all) v.Add((Unescape(t, i), null));
                    else if (c is InterpolationSyntax h) Add(h.Expression);
                break;
        }
        return all;
    }

    static string Unescape(InterpolatedStringTextSyntax t, InterpolatedStringExpressionSyntax i) =>
        i.StringStartToken.Text.Contains('@') || i.StringStartToken.Text.Contains("\"\"\"")
            ? t.TextToken.ValueText : t.TextToken.ValueText.Replace("{{", "{").Replace("}}", "}");

    /// <summary>What an inserted value can be if the code says so: a text, or one of the texts of a choice; null = any value.</summary>
    static List<List<(string, string)>> Options(ExpressionSyntax e, HashSet<SyntaxNode> inside)
    {
        while (e is ParenthesizedExpressionSyntax p) e = p.Expression;
        if (IsText(e)) return Variants(e, inside);
        if (e is ConditionalExpressionSyntax c && Options(c.WhenTrue, inside) is { } a && Options(c.WhenFalse, inside) is { } b) return a.Concat(b).ToList();
        return null;
    }

    /// <summary>Texts for the program or the log, by the code around them.</summary>
    bool Skipped(ExpressionSyntax e)
    {
        for (SyntaxNode child = e, n = e.Parent; n != null; child = n, n = n.Parent)
            switch (n)
            {
                case AttributeSyntax: return true;
                case CaseSwitchLabelSyntax or ConstantPatternSyntax: return true;
                case BinaryExpressionSyntax b when b.IsKind(SyntaxKind.EqualsExpression) || b.IsKind(SyntaxKind.NotEqualsExpression): return true;
                case ElementAccessExpressionSyntax or BracketedArgumentListSyntax: return true;
                case ObjectCreationExpressionSyntax o when _config.SkipCalls.Contains(o.Type.ToString().Split('.')[^1]) && child is ArgumentListSyntax: return true;
                case InvocationExpressionSyntax call when child is ArgumentListSyntax && _config.SkipCalls.Contains(NameOf(call.Expression)): return true;
                case AssignmentExpressionSyntax a when a.Right == child && _config.SkipFields.Contains(a.Left.ToString().Split('.')[^1]):
                    return !(e is LiteralExpressionSyntax shown && _config.Words.Contains(shown.Token.ValueText)); // "words": a name the player reads (boats)
                case VariableDeclaratorSyntax v when _config.SkipFields.Contains(v.Identifier.Text): return true;
                case MemberDeclarationSyntax m: return m is MethodDeclarationSyntax { Identifier.Text: var name } && _config.SkipCalls.Contains(name);
            }
        return false;
    }

    static string NameOf(ExpressionSyntax e) => e switch
    {
        MemberAccessExpressionSyntax m => m.Name.Identifier.Text,
        MemberBindingExpressionSyntax m => m.Name.Identifier.Text,
        SimpleNameSyntax s => s.Identifier.Text,
        _ => "",
    };

    static readonly Regex FileName = new(@"://|^/|^#|^--|\.(cs|json|png|ogg|wav|txt|md|tscn|gdshader|zip|exe|ps1|log|tmp|bak)$|^[\w.\-]+/[\w.\-/]+$", RegexOptions.CultureInvariant);
    static readonly Regex Markup = new(@"\[/?[a-z_]+(?:=[^\]]*)?\]|^\{0\}[A-Z][a-z]+$", RegexOptions.CultureInvariant);
    static readonly Regex Ident = new(@"^[\w.\-:/#%@=*+|]+$", RegexOptions.CultureInvariant);

    void Take(string key, List<string> values, string file, int line, ExpressionSyntax e)
    {
        key = Trimmed(LangBook.Key(key));
        // Values at the ends are of no use to a translator, but they tell the format; only values = nothing to translate.
        string words = Markup.Replace(LangBook.Placeholder.Replace(key, " "), " ");
        if (words.Count(char.IsLetter) < 2 || FileName.IsMatch(key) || _config.Ignore.Contains(key)) return;
        if (_config.IgnorePatterns.Any(r => r.IsMatch(key))) return;
        bool oneWord = !key.Contains(' ') && Ident.IsMatch(words.Trim()); // "{0} von {1}" is a format
        if (oneWord && !_config.Words.Contains(key))
        {
            string w = words.Trim();
            bool german = w.Any(c => "äöüÄÖÜß".Contains(c));
            bool name = !german && (!char.IsUpper(w[0]) || w.Split('-').Any(p => p.Skip(1).Any(char.IsUpper) && p.Any(char.IsLower)) || w.Any(c => char.IsDigit(c) || c is '_' or '='));
            if (name) { Unsure.TryAdd(key, $"{file}:{line}"); return; }
        }
        Texts.Add(new(key, file, line, values.ToArray()));
    }

    /// <summary>Without the signs that only join a piece to its neighbours: "Holz: " and " · Holz" are both "Holz".</summary>
    static string Trimmed(string s)
    {
        s = s.Trim().TrimStart('·', ',', ';', ':', '•', '–', '-', '+', '|', '→', ' ', '\n').TrimEnd('·', ',', ';', ':', '–', '|', '→', '(', ' ', '\n');
        if (s.StartsWith('(') && !s.Contains(')')) s = s[1..];
        if (s.EndsWith(')') && !s.Contains('(')) s = s[..^1];
        return s.Trim();
    }
}
