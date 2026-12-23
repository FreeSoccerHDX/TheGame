using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.CoreTests;

/// <summary>0.18 mod manager (roadmap stage 44): versions, manifest fields, resolver, data check, join message.</summary>
public static class ModManagerTests
{
    public static void Register(Action<string, Action> add)
    {
        add("modmanager: semantic versions and version ranges", Versions);
        add("modmanager: optional manifest fields; old manifests keep working", ManifestFields);
        add("modmanager: dependency order, player order and load hints", Order);
        add("modmanager: missing, disabled and wrong-version dependencies cascade", DependencyErrors);
        add("modmanager: conflicts, cycles, game version and broken mod.json with line numbers", ConflictsAndCycles);
        add("modmanager: data check (unknown references, missing fields, broken JSON) with lines", DataCheck);
        add("modmanager: selections per world (json round trip, unlisted mods, moving)", Selections);
        add("modmanager: shipped test mods (chain, conflict, broken) resolve as documented", ShippedTestMods);
        add("modmanager: join message names mod, needed and present version", JoinMessage);
    }

    static ModSource Src(string manifest, string origin = "user", params (string File, string Json)[] files)
    {
        var s = new ModSource { Folder = "C:/mods/" + Guid.NewGuid().ToString("N")[..6], Origin = origin, ManifestJson = manifest };
        foreach (var (f, j) in files) s.DataFiles[f] = j;
        return s;
    }

    static string M(string id, string extra = "", string version = "1.0.0") => $"{{\"id\": \"{id}\", \"version\": \"{version}\"{(extra.Length > 0 ? ", " + extra : "")}}}";

    static void Versions()
    {
        Assert.True(SemVersion.Parse("1.0") == new SemVersion(1, 0, 0), "1.0 = 1.0.0");
        Assert.True(SemVersion.Parse("v2.3.4") == new SemVersion(2, 3, 4), "leading v");
        Assert.True(SemVersion.Parse("1.2.3-beta") < SemVersion.Parse("1.2.3"), "pre-release before release");
        Assert.True(SemVersion.Parse("1.10.0") > SemVersion.Parse("1.9.9"), "numeric compare");
        Assert.True(SemVersion.Parse("abc") == null && SemVersion.Parse("1..2") == null && SemVersion.Parse("") == null, "invalid");
        bool In(string range, string v) => VersionRange.TryParse(range, out var r) && r.Contains(v);
        Assert.True(In("", "0.1") && In("*", "9.9.9"), "any");
        Assert.True(In("1.2", "1.2.0") && In("1.2", "3.0") && !In("1.2", "1.1.9"), "bare = at least");
        Assert.True(In("^1.2", "1.9.0") && !In("^1.2", "2.0.0") && !In("^1.2", "1.1.0"), "caret");
        Assert.True(In("^0.3", "0.3.5") && !In("^0.3", "0.4.0"), "caret below 1.0");
        Assert.True(In("~1.2", "1.2.9") && !In("~1.2", "1.3.0"), "tilde");
        Assert.True(In(">=1.0 <2.0", "1.5") && !In(">=1.0 <2.0", "2.0") && In(">= 1.0, < 2", "1.0"), "and");
        Assert.True(In("<1.0 || >=3", "0.5") && In("<1.0 || >=3", "3.1") && !In("<1.0 || >=3", "2.0"), "or");
        Assert.True(In("=1.2.3", "1.2.3") && !In("=1.2.3", "1.2.4"), "exact");
        Assert.False(VersionRange.TryParse(">=banana", out _), "bad range refused");
        Assert.False(In(">=1.0", "kaputt"), "unparsable version only matches any");
    }

    static void ManifestFields()
    {
        var msgs = new List<ModMessage>();
        string json = "{\n  \"id\": \"a\",\n  \"version\": \"1.0.0\",\n  \"author\": \"Tim\",\n  \"gameVersion\": \">=0.18\",\n" +
                      "  \"dependencies\": { \"lib\": \"^1.0\" },\n  \"optionalDependencies\": [\"opt@>=2\", \"opt2\"],\n" +
                      "  \"conflicts\": [ { \"id\": \"bad\", \"version\": \"<3\" } ],\n  \"loadBefore\": [\"z\"],\n  \"loadAfter\": \"y\"\n}";
        var info = ModManifestInfo.Parse(json, "a", "a/mod.json", msgs);
        Assert.Equal(0, msgs.Count, "no messages: " + string.Join("; ", msgs));
        Assert.Equal("Tim", info.Author, "author");
        Assert.True(info.GameVersion.Contains("0.18.0") && !info.GameVersion.Contains("0.17.0"), "game version");
        Assert.Equal("lib ^1.0", string.Join(",", info.Dependencies), "dependencies map");
        Assert.Equal(6, info.Dependencies[0].Line, "dependency line");
        Assert.Equal("opt >=2,opt2", string.Join(",", info.OptionalDependencies), "optional list");
        Assert.Equal("bad <3", string.Join(",", info.Conflicts), "conflict objects");
        Assert.Equal("z|y", string.Join(",", info.LoadBefore) + "|" + string.Join(",", info.LoadAfter), "hints");

        var bad = ModManifestInfo.Parse("{\"id\": \"a\",\n \"version\": \"eins\",\n \"dependencies\": {\"lib\": \">=x\"}}", "a", "f", msgs);
        Assert.True(msgs.Any(m => m.Severity == ModSeverity.Warning && m.Text.Contains("eins") && m.Line == 2), "bad version warned with line");
        Assert.True(msgs.Any(m => m.Severity == ModSeverity.Error && m.Text.Contains(">=x") && m.Line == 3), "bad range is an error with line");
        Assert.Equal(0, bad.Dependencies.Count, "bad dependency dropped");

        // Old manifest (0.8 fields only): resolves exactly like before.
        var r = ModResolver.Resolve(new[] { Src("{\"id\": \"old\", \"name\": \"Alt\", \"version\": \"1.0\"}"), Src("{\"id\": \"off\", \"enabled\": false}") }, null, "0.18.0");
        Assert.Equal("old", string.Join(",", r.Active.Select(m => m.Id)), "old mod active, disabled one off");
        Assert.Equal(ModStatus.Disabled, r.Get("off").Status, "disabled status");
        Assert.Equal("aktiv", r.Get("old").StatusText, "status text");
        Assert.Equal(0, r.Messages.Count(), "no messages for an old mod");
    }

    static void Order()
    {
        var sources = new[]
        {
            Src(M("a", "\"dependencies\": {\"c\": \"*\"}")),
            Src(M("b")),
            Src(M("c", "\"dependencies\": {\"d\": \">=1\"}")),
            Src(M("d")),
        };
        var r = ModResolver.Resolve(sources, null, "0.18.0");
        Assert.Equal("b,d,c,a", string.Join(",", r.Active.Select(m => m.Id)), "topological, ties by id");
        Assert.Equal("b → d → c → a", r.OrderText, "order text");

        var player = ModSelection.Exactly(new[] { "a", "c", "d", "b" });
        r = ModResolver.Resolve(sources, player, "0.18.0");
        Assert.Equal("d,c,a,b", string.Join(",", r.Active.Select(m => m.Id)), "player order where dependencies allow");

        // Hints: loadBefore / loadAfter / optional deps; a hint against a dependency is ignored with a warning.
        r = ModResolver.Resolve(new[]
        {
            Src(M("x", "\"loadAfter\": [\"y\"]")),
            Src(M("y", "\"loadBefore\": [\"w\"]")),
            Src(M("w", "\"optionalDependencies\": {\"v\": \"*\", \"missing\": \"*\"}")),
            Src(M("v", "\"dependencies\": {\"x\": \"*\"}, \"loadAfter\": [\"w\"]")),
        }, null, "0.18.0");
        Assert.Equal("y,x,v,w", string.Join(",", r.Active.Select(m => m.Id)), "hints and optional dependency: " + r.OrderText);
        Assert.True(r.Get("v").Messages.Any(m => m.Severity == ModSeverity.Warning && m.Text.Contains("loadAfter: w")), "contradicting hint warned");
        Assert.True(r.Entries.All(e => e.Status == ModStatus.Active), "hints never disable a mod");
    }

    static void DependencyErrors()
    {
        var sources = new[]
        {
            Src("{\n\"id\": \"top\",\n\"dependencies\": {\n  \"mid\": \">=1\"\n}\n}"),
            Src(M("mid", "\"dependencies\": {\"low\": \"^2.0\"}")),
            Src(M("low", version: "1.5.0")),
            Src(M("needsmissing", "\"dependencies\": {\"ghost\": \">=1.0\"}")),
            Src(M("needsoff", "\"dependencies\": {\"off\": \"*\"}")),
            Src(M("off", "\"enabled\": false")),
        };
        var r = ModResolver.Resolve(sources, null, "0.18.0");
        Assert.Equal("low", string.Join(",", r.Active.Select(m => m.Id)), "only low loads: " + r.OrderText);
        var mid = r.Get("mid");
        Assert.True(mid.Status == ModStatus.Error && mid.Messages.Any(m => m.Text.Contains("Falsche Version") && m.Text.Contains("1.5.0") && m.Text.Contains("^2.0")), "wrong version: " + string.Join("; ", mid.Messages));
        var top = r.Get("top");
        var tm = top.Messages.Single(m => m.Severity == ModSeverity.Error);
        Assert.True(top.Status == ModStatus.Error && tm.Text.Contains("„mid“") && tm.Text.Contains("hat Fehler") && tm.Line == 4 && tm.File.EndsWith("mod.json"), "cascade with line: " + tm);
        Assert.True(r.Get("needsmissing").Messages.Any(m => m.Text.StartsWith("Fehlende Abhängigkeit: „ghost“ (>=1.0)")), "missing");
        Assert.True(r.Get("needsoff").Messages.Any(m => m.Text.Contains("ist deaktiviert")), "disabled dependency");
        Assert.Equal("Fehler", top.StatusText, "status text");

        // Switching the disabled dependency on fixes its dependent.
        var sel = new ModSelection();
        sel.Set("off", true);
        r = ModResolver.Resolve(sources, sel, "0.18.0");
        Assert.True(r.Get("needsoff").Status == ModStatus.Active && r.Active.FindIndex(m => m.Id == "off") < r.Active.FindIndex(m => m.Id == "needsoff"), "enabled dependency loads first");
        var tree = r.DependencyTree("top");
        Assert.True(tree.Count >= 3 && tree[1].Contains("benötigt mid >=1") && tree[2].Contains("benötigt low ^2.0") && tree[2].Contains("passt nicht"), "tree: " + string.Join(" | ", tree));
    }

    static void ConflictsAndCycles()
    {
        var r = ModResolver.Resolve(new[]
        {
            Src(M("p", "\"conflicts\": {\"q\": \"<2\"}")),
            Src(M("q")),
            Src(M("q2", "\"conflicts\": {\"p\": \">=5\"}")), // range does not match p 1.0.0: no conflict
            Src(M("c1", "\"dependencies\": {\"c2\": \"*\"}")),
            Src(M("c2", "\"dependencies\": {\"c3\": \"*\"}")),
            Src(M("c3", "\"dependencies\": {\"c1\": \"*\"}")),
            Src(M("self", "\"dependencies\": {\"self\": \"*\"}")),
            Src(M("aftercycle", "\"dependencies\": {\"c1\": \"*\"}")),
            Src(M("future", "\"gameVersion\": \">=0.19\"")),
            Src("{\n  \"id\": \"broken\",\n  \"name\": \"x\"\n  \"version\": \"1\"\n}"),
            Src("{\"id\": \"bad id!\"}"),
        }, null, "0.18.0");
        Assert.Equal("q,q2", string.Join(",", r.Active.Select(m => m.Id)), "loaded: " + r.OrderText);
        Assert.True(r.Get("p").Messages.Any(m => m.Text.StartsWith("Konflikt: verträgt sich nicht mit") && m.Text.Contains("(q) 1.0.0")), "conflict");
        foreach (var id in new[] { "c1", "c2", "c3" })
            Assert.True(r.Get(id).Messages.Any(m => m.Text == "Abhängigkeitskreis: c1 → c2 → c3 → c1"), "cycle on " + id + ": " + string.Join("; ", r.Get(id).Messages));
        Assert.True(r.Get("self").Messages.Any(m => m.Text.StartsWith("Abhängigkeitskreis: self → self")), "self cycle");
        Assert.True(r.Get("aftercycle").Status == ModStatus.Error, "dependent of a cycle");
        Assert.True(r.Get("future").Messages.Any(m => m.Text == "benötigt Spielversion >=0.19, installiert ist 0.18.0"), "game version");
        var broken = r.Entries.Single(e => e.Manifest == null && e.Messages.Any(m => m.Text.Contains("kein gültiges JSON")));
        var bm = broken.Messages.Single();
        Assert.True(bm.Line == 4 && bm.Text.Contains("Zeile 4") && bm.Where.EndsWith("mod.json:4") && broken.Status == ModStatus.Error, "broken json line: " + bm);
        Assert.True(r.Entries.Any(e => e.Manifest == null && e.Messages.Any(m => m.Text.Contains("keine gültige „id“"))), "bad id");
    }

    static readonly Dictionary<string, string> Base = new()
    {
        ["items.json"] = "// base\n{ \"items\": [ {\"id\": \"item.wood\", \"name\": \"Holz\"}, ] }",
        ["techs.json"] = "{ \"techs\": [ {\"id\": \"tech.a\", \"name\": \"A\"} ] }",
    };

    static void DataCheck()
    {
        string recipes = "{\n  \"recipes\": [\n    {\n      \"id\": \"recipe.x\",\n      \"inputs\": [ { \"item\": \"item.nope\", \"count\": 1 } ],\n" +
                         "      \"outputs\": [ { \"item\": \"item.mine\", \"count\": 1 } ]\n    },\n    { \"name\": \"no id\" },\n  ]\n}";
        string items = "{ \"items\": [\n {\"id\": \"item.mine\"},\n {\"id\": \"item.wood\", \"name\": \"Neues Holz\"},\n {\"id\": \"item.other\", \"name\": \"x\", \"workerStation\": \"building.from_b\"}\n] }";
        string buildings = "{ \"buildings\": [ {\"id\": \"building.from_b\", \"name\": \"B\", \"requires\": [\"tech.a\", \"tech.zzz\"], \"cost\": [{\"item\": \"village.food\", \"amount\": 3}]} ] }";
        var r = ModResolver.Resolve(new[]
        {
            Src(M("a"), "user", ("recipes.json", recipes), ("items.json", items), ("events.json", "{ \"events\": [ oops ] }")),
            Src(M("b"), "user", ("buildings.json", buildings)),
        }, null, "0.18.0", Base);
        var a = r.Get("a").Messages;
        string all = string.Join("\n", r.Messages);
        Assert.True(a.Any(m => m.Text.Contains("„recipe.x“ verweist auf Gegenstand „item.nope“ – nicht gefunden") && m.Line == 5 && m.File == "data/recipes.json"), "unknown item with line:\n" + all);
        Assert.False(a.Any(m => m.Text.Contains("item.mine\" ") || m.Text.Contains("„item.mine“ (")), "own new item is known");
        Assert.True(a.Any(m => m.Severity == ModSeverity.Error && m.Text.Contains("Eintrag Nr. 2 hat kein Pflichtfeld „id“")), "missing id");
        Assert.True(a.Any(m => m.Severity == ModSeverity.Warning && m.Text.Contains("„item.mine“ ohne Pflichtfeld „name“") && m.Line == 2), "missing name with line");
        Assert.True(a.Any(m => m.Severity == ModSeverity.Info && m.Text.Contains("„item.wood“ ersetzt")), "override noted");
        Assert.True(a.Any(m => m.Severity == ModSeverity.Error && m.Text.StartsWith("data/events.json ist kein gültiges JSON (Zeile 1")), "broken data json");
        Assert.False(a.Any(m => m.Text.Contains("building.from_b")), "building of another active mod is known");
        var b = r.Get("b").Messages;
        Assert.True(b.Count(m => m.Severity == ModSeverity.Warning) == 1 && b.Any(m => m.Text.Contains("Forschung „tech.zzz“")), "unknown tech only (village.food is fine): " + string.Join("; ", b));
        Assert.Equal(ModStatus.Active, r.Get("a").Status, "data problems keep the mod active");

        // Strange JSON (a property twice) and a manifest with a property twice never throw.
        var odd = ModResolver.Resolve(new[]
        {
            Src(M("dup"), "user", ("items.json", "{\"items\": [{\"id\": \"item.a\", \"ID\": \"item.b\", \"name\": \"x\"}]}")),
            Src("{\"id\": \"twice\", \"author\": \"a\", \"Author\": \"b\"}"),
        }, null, "0.18.0", Base);
        Assert.True(odd.Get("dup") != null && odd.Entries.Count == 2, "odd mods listed: " + string.Join("; ", odd.Messages));
        Assert.True(r.Get("a").StatusText.StartsWith("aktiv · 2 Fehler in Daten"), r.Get("a").StatusText);
    }

    static void Selections()
    {
        var s = new ModSelection { NewModsEnabled = false };
        s.Set("b", true);
        s.Set("a", false);
        var back = ModSelection.FromJson(s.ToJson());
        Assert.True(back != null && !back.NewModsEnabled && back.Mods.Count == 2 && back.Mods[0].Id == "b" && !back.Mods[1].Enabled, "round trip: " + s.ToJson());
        Assert.False(back.IsEnabled("new", true), "a world keeps unlisted mods off");
        Assert.True(new ModSelection().IsEnabled("new", true) && !new ModSelection().IsEnabled("new", false), "profile follows mod.json");
        Assert.True(ModSelection.FromJson("{ broken") == null && ModSelection.FromJson("") == null, "broken selection = none");
        Assert.Equal(1, ModSelection.FromJson("{\"mods\": [{\"id\": \"ok\"}, {\"id\": \"bad id!\"}, null]}").Mods.Count, "invalid ids dropped");

        var sources = new[] { Src(M("a")), Src(M("b")), Src(M("c")) };
        var sel = new ModSelection();
        var r = ModResolver.Resolve(sources, sel, null);
        sel.Move("c", -1, r.Entries);
        r = ModResolver.Resolve(sources, sel, null);
        Assert.Equal("a,c,b", string.Join(",", r.Active.Select(m => m.Id)), "moved up one place");
        sel.Move("a", -1, r.Entries); // already first: nothing happens
        sel.Set("b", false);
        r = ModResolver.Resolve(sources, sel, null);
        Assert.Equal("a,c|b", string.Join(",", r.Active.Select(m => m.Id)) + "|" + string.Join(",", r.Entries.Where(e => e.Status == ModStatus.Disabled).Select(e => e.Id)), "switched off");
    }

    /// <summary>tools/testmods next to the data folder's project.</summary>
    public static List<ModSource> TestMods()
    {
        string root = Path.Combine(Path.GetDirectoryName(Program.DataFolder), "tools", "testmods");
        var list = new List<ModSource>();
        foreach (var dir in Directory.GetDirectories(root).OrderBy(d => d, StringComparer.Ordinal))
        {
            var s = new ModSource { Folder = dir, Origin = "test", ManifestJson = File.ReadAllText(Path.Combine(dir, "mod.json")) };
            string data = Path.Combine(dir, "data");
            if (Directory.Exists(data))
                foreach (var f in Directory.GetFiles(data, "*.json")) s.DataFiles[Path.GetFileName(f)] = File.ReadAllText(f);
            list.Add(s);
        }
        return list;
    }

    static void ShippedTestMods()
    {
        var baseData = ModRules.DataFiles.Where(f => File.Exists(Path.Combine(Program.DataFolder, f)))
            .ToDictionary(f => f, f => File.ReadAllText(Path.Combine(Program.DataFolder, f)));
        string exampleDir = Path.Combine(Path.GetDirectoryName(Program.DataFolder), "mods", "example");
        var example = new ModSource { Folder = exampleDir, Origin = "res", EnabledOverride = true, ManifestJson = File.ReadAllText(Path.Combine(exampleDir, "mod.json")) }; // 0.49: off by default
        foreach (var f in Directory.GetFiles(Path.Combine(exampleDir, "data"), "*.json")) example.DataFiles[Path.GetFileName(f)] = File.ReadAllText(f);
        var sources = TestMods().Append(example).ToList();
        Assert.Equal(5, sources.Count - 1, "five test mods");

        // Default: chain, example and the data-broken mod load; the rival conflicts; the broken manifest fails.
        var r = ModResolver.Resolve(sources, null, "0.18.0", baseData);
        Assert.Equal("example → test.broken.data → test.chain.base → test.chain.addon", r.OrderText, "order");
        Assert.Equal(0, r.Get("example").Messages.Count, "example mod clean: " + string.Join("; ", r.Get("example").Messages));
        Assert.Equal(0, r.Get("test.chain.base").Messages.Count + r.Get("test.chain.addon").Messages.Count, "chain clean: " + string.Join("; ", r.Messages));
        Assert.True(r.Get("test.rival").Status == ModStatus.Error && r.Get("test.rival").Messages.Single().Text.Contains("„Kette: Basis“ (test.chain.base) 1.2.0"), "rival conflict");
        var bj = r.Entries.Single(e => e.Id == "broken_json");
        Assert.True(bj.Status == ModStatus.Error && bj.Messages.Single().Line == 4, "broken manifest at line 4: " + bj.Messages.Single());
        var bd = r.Get("test.broken.data").Messages;
        Assert.True(bd.Any(m => m.Text.Contains("„item.unobtainium“") && m.Line == 5) && bd.Any(m => m.Text.Contains("ohne Pflichtfeld „name“") && m.Line == 3), "data problems: " + string.Join("; ", bd));

        // Base switched off: the add-on fails with a clear reason, the rival now loads.
        var sel = new ModSelection();
        sel.Set("test.chain.base", false);
        r = ModResolver.Resolve(sources, sel, "0.18.0", baseData);
        Assert.True(r.Get("test.chain.addon").Messages.Any(m => m.Text == "Abhängigkeit „Kette: Basis“ (test.chain.base) ist deaktiviert" && m.Line == 8), "addon: " + string.Join("; ", r.Get("test.chain.addon").Messages));
        Assert.Equal(ModStatus.Active, r.Get("test.rival").Status, "rival without the base");

        // The merged data of the chain loads into the databases: the add-on's recipe sees the base's gear.
        r = ModResolver.Resolve(sources, ModSelection.Exactly(new[] { "test.chain.addon", "test.chain.base" }), "0.18.0", baseData);
        var w = new List<string>();
        ItemDatabase.LoadFromJson(ModRules.Merge("items.json", baseData["items.json"], r.Active, w));
        RecipeDatabase.LoadFromJson(ModRules.Merge("recipes.json", baseData["recipes.json"], r.Active, w));
        Assert.True(ItemDatabase.Get("item.test_gear") != null && ItemDatabase.Get("item.test_widget") != null && RecipeDatabase.CheckReferences().Count == 0, "chain data: " + string.Join("; ", RecipeDatabase.CheckReferences()));
        ItemDatabase.LoadFromJson(baseData["items.json"]);
        RecipeDatabase.LoadFromJson(baseData["recipes.json"]);
    }

    static void JoinMessage()
    {
        var ex = new ModRef("example", "1.0", "abc", "Beispiel-Mod");
        var lib = new ModRef("lib", "2.0.0", "def", "Bibliothek");
        Assert.True(ModCompat.Explain(new[] { ex, lib }, new[] { ex, lib }) == null, "same mods match");
        Assert.True(ModCompat.Explain(null, null) == null, "none match");
        string v = ModCompat.Explain(new[] { ex }, new[] { ex with { Version = "0.9" } });
        Assert.Equal("Mods passen nicht zum Server: „Beispiel-Mod“ (example): Server braucht Version 1.0, bei dir ist Version 0.9 aktiv.", v, "version");
        string missing = ModCompat.Explain(new[] { ex }, null);
        Assert.True(missing.Contains("„Beispiel-Mod“ (example): Server braucht Version 1.0, bei dir nicht installiert"), missing);
        string off = ModCompat.Explain(new[] { ex }, null, new[] { ex });
        Assert.True(off.Contains("installiert, aber deaktiviert – im Mod-Manager aktivieren"), off);
        string offOther = ModCompat.Explain(new[] { ex }, null, new[] { ex with { Version = "0.5" } });
        Assert.True(offOther.Contains("bei dir ist Version 0.5 installiert (deaktiviert)"), offOther);
        string extra = ModCompat.Explain(new[] { ex }, new[] { ex, new ModRef("zz", "0.1", "f", "Extra-Mod") });
        Assert.True(extra.Contains("„Extra-Mod“ (zz) 0.1: der Server nutzt diese Mod nicht"), extra);
        string content = ModCompat.Explain(new[] { ex }, new[] { ex with { Hash = "zzz" } });
        Assert.True(content.Contains("gleiche Version, aber anderer Inhalt (Server [abc], du [zzz])"), content);
        string order = ModCompat.Explain(new[] { ex, lib }, new[] { lib, ex });
        Assert.True(order.Contains("andere Ladereihenfolge (Server: example → lib; du: lib → example)"), order);
        Assert.True(ModRules.Mismatch(new[] { ex }, new[] { ex with { Version = "0.9" } }).StartsWith(ModCompat.Prefix.TrimEnd()), "same prefix as before");

        // 0.42 "Mods passend machen": only switching installed mods on or off, never a download.
        var zz = new ModRef("zz", "0.1", "f", "Extra-Mod");
        var fix = ModCompat.FixFor(new[] { ex }, new[] { ex, zz }, new[] { ex, zz });
        Assert.True(fix is { Count: 1 } && fix[0].Id == "zz" && !fix[0].Enabled, "extra mod goes off");
        Assert.Equal("„Extra-Mod“ ausschalten", ModCompat.FixText(fix, new[] { ex, zz }), "fix text");
        var on = ModCompat.FixFor(new[] { ex, lib }, new[] { ex }, new[] { ex, lib });
        Assert.True(on is { Count: 1 } && on[0].Id == "lib" && on[0].Enabled, "installed, switched off server mod goes on");
        Assert.True(ModCompat.FixFor(new[] { ex }, null, null) == null, "missing mod: no fix");
        Assert.True(ModCompat.FixFor(new[] { ex }, new[] { ex with { Version = "0.9" } }, null) == null, "other version: no fix");
        Assert.True(ModCompat.FixFor(new[] { ex }, new[] { ex }, new[] { ex }) == null, "nothing to switch");
    }
}
