using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>Data mods: manifest, order, merge/override, hash, compatibility, the shipped example mod (roadmap stage 5).</summary>
public static class ModTests
{
    public static void Register(Action<string, Action> add)
    {
        add("mods: manifest parsing (defaults, bad id, broken JSON, disabled)", Manifest);
        add("mods: merge adds new ids and overrides existing ones, later mod wins, other fields kept", MergeRules);
        add("mods: broken mod files are skipped with a warning, icons become absolute paths", MergeWarningsAndIcons);
        add("mods: content hash ignores line endings and changes with the content", Hash);
        add("mods: server/client comparison gives a German reason", Compatibility);
        add("mods: the shipped example mod loads into the databases without warnings", ExampleMod);
        add("mods: snapshot carries mods and entities through the JSON codec", SnapshotCarriesMods);
    }

    static ModSource Src(string manifest, string origin = "user", params (string File, string Json)[] files)
    {
        var s = new ModSource { Folder = "C:/mods/" + Guid.NewGuid().ToString("N")[..6], Origin = origin, ManifestJson = manifest };
        foreach (var (f, j) in files) s.DataFiles[f] = j;
        return s;
    }

    static void Manifest()
    {
        var w = new List<string>();
        var m = ModRules.ParseManifest("// comment\n{\"id\": \"my.mod\",}", "x", w);
        Assert.True(m != null && m.Id == "my.mod" && m.Name == "my.mod" && m.Version == "1.0" && m.Enabled, "defaults");
        Assert.True(ModRules.ParseManifest("{\"id\": \"bad id!\"}", "x", w) == null, "bad id");
        Assert.True(ModRules.ParseManifest("{ nope", "x", w) == null, "broken json");
        Assert.True(ModRules.ParseManifest(null, "x", w) == null, "missing");
        Assert.Equal(3, w.Count, "three warnings");

        var disabled = new List<ModDescriptor>();
        var mods = ModRules.Resolve(new[]
        {
            Src("{\"id\": \"zeta\"}"),
            Src("{\"id\": \"alpha\", \"name\": \"Alpha\", \"version\": \"2.1\"}"),
            Src("{\"id\": \"off\", \"enabled\": false}"),
            Src("{\"id\": \"alpha\", \"version\": \"0.9\"}", "res"),
        }, w, disabled);
        Assert.Equal("alpha,zeta", string.Join(",", mods.Select(x => x.Id)), "ordered by id, disabled left out");
        Assert.Equal("2.1", mods[0].Manifest.Version, "user folder wins over bundled with the same id");
        Assert.Equal("off", disabled.Single().Id, "disabled listed");
        Assert.Equal("Mods: 2 geladen – Alpha 2.1, zeta 1.0", ModRules.Summary(mods), "menu summary");
        Assert.Equal("Mods: keine", ModRules.Summary(new List<LoadedMod>()), "empty summary");
    }

    const string Out = ", \"outputs\": [{\"item\": \"item.wood\", \"count\": 1}]";
    const string BaseRecipes = "// base\n{ \"handcraftMultiplier\": 3, \"recipes\": [ {\"id\": \"r.a\", \"duration\": 1" + Out + "}, {\"id\": \"r.b\", \"duration\": 2" + Out + "}, ] }";

    static void MergeRules()
    {
        var w = new List<string>();
        var mods = ModRules.Resolve(new[]
        {
            Src("{\"id\": \"b\"}", "user", ("recipes.json", "[ {\"id\": \"r.b\", \"duration\": 9" + Out + "}, {\"id\": \"r.new\", \"duration\": 4" + Out + "} ]")),
            Src("{\"id\": \"a\"}", "user", ("recipes.json", "{\"recipes\": [ {\"id\": \"r.b\", \"duration\": 5" + Out + "}, {\"ID\": \"r.c\"" + Out + "} ]}")),
        }, w);
        string merged = ModRules.Merge("recipes.json", BaseRecipes, mods, w);
        using var doc = JsonDocument.Parse(merged);
        Assert.Equal(3.0, doc.RootElement.GetProperty("handcraftMultiplier").GetDouble(), "other top-level field kept");
        var list = doc.RootElement.GetProperty("recipes").EnumerateArray().ToList();
        string Id(JsonElement e) => e.EnumerateObject().First(p => p.Name.Equals("id", StringComparison.OrdinalIgnoreCase)).Value.GetString();
        Assert.Equal("r.a,r.b,r.c,r.new", string.Join(",", list.Select(Id)), "override in place, new ids appended in mod order (a before b)");
        Assert.Equal(9.0, list[1].GetProperty("duration").GetDouble(), "mod b (later by id) wins over mod a");
        Assert.Equal(0, w.Count, "no warnings: " + string.Join("; ", w));

        Assert.Equal(BaseRecipes, ModRules.Merge("items.json", BaseRecipes, mods, w), "file without mod content stays unchanged");
        Assert.Equal(BaseRecipes, ModRules.Merge("balancing.json", BaseRecipes, mods, w), "balancing is not moddable");

        // The merged text loads into the real database: the override takes effect.
        RecipeDatabase.LoadFromJson(merged);
        Assert.Equal(9.0, RecipeDatabase.Get("r.b").Duration, "database sees the override");
        Assert.Equal(3f, RecipeDatabase.HandcraftMultiplier, "multiplier kept");
        Assert.False(RecipeDatabase.Warnings.Any(x => x.Contains("defined twice")), "no duplicate warnings after the merge");
    }

    static void MergeWarningsAndIcons()
    {
        var w = new List<string>();
        var good = Src("{\"id\": \"good\"}", "user", ("items.json", "{\"items\": [ {\"id\": \"item.x\", \"icon\": \"x.png\"}, {\"id\": \"item.y\", \"icon\": \"wood.png\"}, {\"name\": \"no id\"} ]}"));
        good.IconFiles.Add("x.png");
        var bad = Src("{\"id\": \"bad\"}", "user", ("items.json", "{ \"items\": [ oops"), ("weird.json", "[]"));
        var mods = ModRules.Resolve(new[] { good, bad }, w);
        Assert.True(w.Any(x => x.Contains("weird.json")), "unknown data file warned");
        string merged = ModRules.Merge("items.json", "{\"items\": [{\"id\": \"item.wood\", \"icon\": \"wood.png\"}]}", mods, w);
        Assert.True(w.Any(x => x.StartsWith("bad:") && x.Contains("not valid JSON")), "broken mod file warned: " + string.Join("; ", w));
        Assert.True(w.Any(x => x.StartsWith("good:") && x.Contains("without id")), "entry without id warned");
        ItemDatabase.LoadFromJson(merged);
        Assert.Equal(good.Folder + "/icons/x.png", ItemDatabase.Get("item.x").Icon, "icon of the mod folder: absolute path");
        Assert.Equal("wood.png", ItemDatabase.Get("item.y").Icon, "icon not in the mod: game icon name kept");
        Assert.True(ItemDatabase.Get("item.wood") != null, "base entries kept");
    }

    static void Hash()
    {
        var m = new ModDescriptor { Id = "h", Version = "1.0" };
        string a = ModRules.Hash(m, new Dictionary<string, string> { ["items.json"] = "[\n1\n]" });
        string b = ModRules.Hash(m, new Dictionary<string, string> { ["ITEMS.json"] = "[\r\n1\r\n]" });
        string c = ModRules.Hash(m, new Dictionary<string, string> { ["items.json"] = "[\n2\n]" });
        string d = ModRules.Hash(new ModDescriptor { Id = "h", Version = "1.1" }, new Dictionary<string, string> { ["items.json"] = "[\n1\n]" });
        Assert.Equal(12, a.Length, "12 hex digits");
        Assert.Equal(a, b, "line endings and file name case do not matter");
        Assert.True(a != c && a != d, "content and version change the hash");
    }

    static void Compatibility()
    {
        var ex = new ModRef("example", "1.0", "abc", "Beispiel-Mod");
        Assert.True(ModRules.Mismatch(new[] { ex }, new[] { ex with { Name = null } }) == null, "same mods match");
        Assert.True(ModRules.Mismatch(null, new ModRef[0]) == null, "none on both sides (old server) match");
        string missing = ModRules.Mismatch(new[] { ex }, null);
        Assert.True(missing.StartsWith("Mods passen nicht zum Server:") && missing.Contains("dir fehlt „Beispiel-Mod 1.0“"), missing);
        string extra = ModRules.Mismatch(new[] { ex }, new[] { ex, new ModRef("zz", "1.0", "f", "Extra") });
        Assert.True(extra.Contains("der Server hat „Extra 1.0“ nicht"), extra);
        Assert.True(ModRules.Mismatch(new[] { ex }, new[] { ex with { Version = "1.1" } }).Contains("andere Version"), "version");
        Assert.True(ModRules.Mismatch(new[] { ex }, new[] { ex with { Hash = "zzz" } }).Contains("anderen Inhalt"), "hash");
        Assert.Equal("example 1.0 [abc]", ModRules.ListText(new[] { ex }), "list text");
        Assert.Equal("none", ModRules.ListText(null), "empty list text");
    }

    /// <summary>../mods/example next to the data folder.</summary>
    static ModSource ExampleSource()
    {
        string dir = Path.Combine(Path.GetDirectoryName(Program.DataFolder), "mods", "example");
        var s = new ModSource { Folder = dir, Origin = "res", EnabledOverride = true, ManifestJson = File.ReadAllText(Path.Combine(dir, "mod.json")) }; // 0.49: off by default
        foreach (var f in Directory.GetFiles(Path.Combine(dir, "data"), "*.json")) s.DataFiles[Path.GetFileName(f)] = File.ReadAllText(f);
        foreach (var f in Directory.GetFiles(Path.Combine(dir, "icons"), "*.png")) s.IconFiles.Add(Path.GetFileName(f));
        return s;
    }

    static void ExampleMod()
    {
        var w = new List<string>();
        var mods = ModRules.Resolve(new[] { ExampleSource() }, w);
        Assert.Equal("example", mods.Single().Id, "example mod found");
        string Load(string file) => ModRules.Merge(file, File.ReadAllText(Path.Combine(Program.DataFolder, file)), mods, w);
        ItemDatabase.LoadFromJson(Load("items.json"));
        RecipeDatabase.LoadFromJson(Load("recipes.json"));
        BuildingDatabase.LoadFromJson(Load("buildings.json"));
        Assert.Equal(0, w.Count, "mod warnings: " + string.Join("; ", w));
        Assert.Equal(0, ItemDatabase.Warnings.Count + RecipeDatabase.Warnings.Count + BuildingDatabase.Warnings.Count,
            "database warnings: " + string.Join("; ", ItemDatabase.Warnings.Concat(RecipeDatabase.Warnings).Concat(BuildingDatabase.Warnings)));
        Assert.Equal(0, RecipeDatabase.CheckReferences().Count, "recipe references: " + string.Join("; ", RecipeDatabase.CheckReferences()));
        var slab = ItemDatabase.Get("item.ornate_slab");
        Assert.True(slab != null && slab.Name == "Zierplatte" && File.Exists(slab.Icon), "slab with icon " + slab?.Icon);
        Assert.True(RecipeDatabase.Get("recipe.ornate_slab")?.Handcraft == true, "slab recipe by hand");
        var bench = BuildingDatabase.Get("building.ornate_bench");
        Assert.True(bench != null && bench.Cost.Single().Item == "item.ornate_slab" && File.Exists(bench.Icon), "bench");
        Assert.True(ItemDatabase.Get("item.wood") != null && BuildingDatabase.Get("building.chest") != null, "base content still there");
    }

    static void SnapshotCarriesMods()
    {
        var snap = new WorldSnapshot { Now = 5, Mods = new List<ModRef> { new("example", "1.0", "abcdef012345", "Beispiel-Mod") } };
        snap.Entities.Add(new Entity { Id = 3, Type = "entity.signpost", X = 1.5, Z = -2.5, Facing = 0.6f });
        var welcome = new WelcomeMsg(2, "0.8.0", new WorldInfo("W", 1, "1", 1000, 1000, 1), snap, new NetPlayerState(0, 0, 0, null), new List<PlayerInfo>(), 5);
        var bytes = NetCodec.Encode(welcome);
        Assert.True(NetCodec.TryDecode(bytes, out var msg, out string err), "decode: " + err);
        var back = ((WelcomeMsg)msg).Snapshot;
        Assert.Equal("example 1.0 [abcdef012345]", ModRules.ListText(back.Mods), "mods");
        Assert.True(back.Entities.Single().Type == "entity.signpost" && back.Entities.Single().Z == -2.5, "entity");
    }
}
