using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.Core;

/// <summary>
/// 0.49: switches the language of the game. Loads data/lang/en/*.json (and lang/en.json of the mods) into a
/// <see cref="LangBook"/> and hangs it into Godot's TranslationServer, so every control, tooltip and Label3D translates its
/// German text when it shows it. Switching works at once: Godot asks for all texts again.
/// </summary>
public static partial class LangService
{
    public const string Folder = "res://data/lang/";
    /// <summary>Codes and names of the languages, German first (options menu).</summary>
    public static readonly (string Code, string Name)[] Languages = { ("de", "Deutsch"), ("en", "English") };

    /// <summary>Asks <see cref="L"/> for every text Godot shows.</summary>
    sealed partial class LiveTranslation : Translation
    {
        public override StringName _GetMessage(StringName srcMessage, StringName context)
        {
            string german = srcMessage;
            string shown = L.T(german);
            return ReferenceEquals(shown, german) ? srcMessage : new StringName(shown);
        }
    }

    static LiveTranslation _live;
    static StreamWriter _report;

    /// <summary>
    /// The language of this run: --lang, else German for scripts (tours, tests, servers), else the player's choice, else the
    /// one of the system.
    /// </summary>
    public static string Wanted(CmdArgs args)
    {
        if (args.Get("lang") is { Length: > 0 } forced) return forced;
        if (!args.PlayerStart) return "de";
        return Languages.Any(x => x.Code == GameSettings.Current.Language) ? GameSettings.Current.Language : L.ForSystem(OS.GetLocaleLanguage());
    }

    /// <summary>First call of a run. Test runs with --lang-report=FILE write every untranslated text they show to this file.</summary>
    public static void Start(CmdArgs args)
    {
        string code = Wanted(args);
        if (args.PlayerStart) GameSettings.Current.Language = code;
#if !GW_PLAYER
        if (args.Get("lang-report") is { Length: > 0 } file) _report = new StreamWriter(file) { AutoFlush = true };
#endif
        Switch(code);
    }

    public static void Switch(string code)
    {
        if (code == L.Code) return;
        if (_live != null) TranslationServer.RemoveTranslation(_live);
        _live = null;
        L.Use(code == "de" ? null : Load(code));
        if (L.Translated)
        {
            _live = new LiveTranslation { Locale = code };
            TranslationServer.AddTranslation(_live);
        }
        TranslationServer.SetLocale(code);
        GD.Print($"[lang] {code}: {L.Book?.Count ?? 0} texts");
        (Engine.GetMainLoop() as SceneTree)?.Root?.PropagateCall(CanvasItem.MethodName.QueueRedraw); // texts drawn by hand
    }

    static LangBook Load(string code)
    {
        var book = new LangBook(code);
        string folder = Folder + code;
        foreach (string file in DirAccess.GetFilesAt(folder).Where(f => f.EndsWith(".json", StringComparison.Ordinal)).OrderBy(f => f, StringComparer.Ordinal))
            AddTo(book, $"{folder}/{file}", Godot.FileAccess.GetFileAsString($"{folder}/{file}"), false);
        foreach (string name in GnomeNames.FirstNames) book.Add(name, name);
        foreach (var mod in ModLoader.Mods)
        {
            string path = string.IsNullOrEmpty(mod.Source?.Folder) ? null : Path.Combine(mod.Source.Folder, "lang", code + ".json");
            if (path == null || !File.Exists(path)) continue;
            try { AddTo(book, path, File.ReadAllText(path), true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { GD.PushWarning($"[lang] {path}: {e.Message}"); }
        }
        if (_report != null)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            book.Missing = (text, gaps) =>
            {
                lock (seen) if (seen.Add(gaps)) _report.WriteLine($"{gaps.Replace("\n", "\\n")}\t{text.Replace("\n", "\\n")}");
            };
        }
        return book;
    }

    /// <summary>A line of the test report (--lang-report).</summary>
    public static void Report(string line) => _report?.WriteLine(line.Replace("\n", "\\n"));

    /// <summary>{ "German": "English" }, or the same in sections as in data/lang.</summary>
    static void AddTo(LangBook book, string path, string json, bool replace)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            foreach (var p in doc.RootElement.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.String) book.Add(p.Name, p.Value.GetString(), replace);
                else if (p.Value.ValueKind == JsonValueKind.Object)
                    foreach (var t in p.Value.EnumerateObject())
                        if (t.Value.ValueKind == JsonValueKind.String) book.Add(t.Name, t.Value.GetString(), replace);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { GD.PushWarning($"[lang] {path}: {e.Message}"); }
    }

    /// <summary>A control (or 3D text) with a text of a player – a name, a chat line – that is never translated, children included.</summary>
    public static T Raw<T>(this T node) where T : Node
    {
        node.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
        return node;
    }
}
