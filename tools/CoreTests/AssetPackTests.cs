using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>Asset packs (roadmap stage 45): manifest section, hashing, override order, fallback, MP comparison, the example pack.</summary>
public static class AssetPackTests
{
    public static void Register(Action<string, Action> add)
    {
        add("assets: old mods without assets are no pack; section, unknown files and missing targets are warned", BuildRules);
        add("assets: content hash follows files, maps and version, not path spelling or order", Hashing);
        add("assets: overrides follow the load order (later pack wins), id map before path, sound sets", OverrideOrder);
        add("assets: broken or missing files fall back to the next pack and the game with a German warning", Fallback);
        add("assets: server/client comparison names pack and both versions; snapshot carries the packs", Compatibility);
        add("assets: the example pack in tools/testmods_assets builds without warnings", ExamplePack);
    }

    static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };

    static AssetPack Pack(string id, string manifest, Dictionary<string, byte[]> files, List<string> w = null) =>
        AssetRules.Build(id, id.ToUpperInvariant(), "1.0", "C:/mods/" + id, manifest, files.Keys, path =>
        {
            string rel = path.Replace('\\', '/')["C:/mods/".Length..].Split('/', 3)[2];
            return files.First(kv => AssetRules.Normalize(kv.Key) == AssetRules.Normalize(rel)).Value;
        }, w ?? new List<string>());

    static void BuildRules()
    {
        var w = new List<string>();
        Assert.True(AssetRules.Build("old", "Old", "1.0", "C:/mods/old", "{\"id\": \"old\"}", new string[0], _ => null, w) == null, "old mod: no pack");
        Assert.Equal(0, w.Count, "no warnings for old mods");

        var p = Pack("p", "// c\n{\"id\": \"p\", \"version\": \"2.0\", \"assets\": {\"sounds\": {\"chop_wood\": \"audio/x.ogg\", \"bad\": \"notes.txt\"}, \"models\": {\"building.hut\": \"models/gone.glb\"},},}",
            new Dictionary<string, byte[]> { ["Icons\\Flint.PNG"] = Png, ["audio/x.ogg"] = new byte[] { 1 }, ["readme.txt"] = new byte[] { 2 } }, w);
        Assert.Equal("1.0", p.Version, "version defaults to the mod version (given by the loader)");
        Assert.Equal("icons/flint.png,audio/x.ogg", string.Join(",", p.Files.Keys), "files normalized, unknown kinds left out");
        Assert.True(p.PathOf("assets/icons/flint.png") == "C:/mods/p/assets/Icons/Flint.PNG", "path on disk kept: " + p.PathOf("icons/flint.png"));
        Assert.True(w.Any(x => x.Contains("readme.txt") && x.Contains("unbekanntes Format")), "unknown file warned: " + string.Join("; ", w));
        Assert.True(w.Any(x => x.Contains("assets.sounds.bad") && x.Contains("keine passende Datei")), "wrong kind in map warned");
        Assert.True(w.Any(x => x.Contains("assets.models.building.hut") && x.Contains("fehlende Datei") && x.Contains("Standard-Asset")), "missing target warned");
        Assert.True(!p.Section.Models.ContainsKey("building.hut") && p.Section.Sounds["chop_wood"] == "audio/x.ogg", "maps cleaned");

        var sectionOnly = Pack("s", "{\"id\": \"s\", \"assets\": {\"version\": \"0.3\"}}", new Dictionary<string, byte[]>());
        Assert.True(sectionOnly != null && sectionOnly.Version == "0.3" && sectionOnly.Files.Count == 0, "a section alone makes a (versioned) pack");
        Assert.True(AssetRules.Normalize("../x.png") == null && AssetRules.Normalize("res://assets/Icons/A.png") == "icons/a.png", "normalize");
    }

    static void Hashing()
    {
        var sec = new AssetSection();
        string a = AssetRules.Hash("1.0", sec, new[] { ("icons/a.png", new byte[] { 1, 2 }), ("audio/b.ogg", new byte[] { 3 }) });
        string b = AssetRules.Hash("1.0", sec, new[] { ("AUDIO\\b.ogg", new byte[] { 3 }), ("icons/A.png", new byte[] { 1, 2 }) });
        string c = AssetRules.Hash("1.0", sec, new[] { ("icons/a.png", new byte[] { 1, 9 }), ("audio/b.ogg", new byte[] { 3 }) });
        string d = AssetRules.Hash("1.1", sec, new[] { ("icons/a.png", new byte[] { 1, 2 }), ("audio/b.ogg", new byte[] { 3 }) });
        var mapped = new AssetSection();
        mapped.Sounds["chop_wood"] = "audio/b.ogg";
        string e = AssetRules.Hash("1.0", mapped, new[] { ("icons/a.png", new byte[] { 1, 2 }), ("audio/b.ogg", new byte[] { 3 }) });
        string f = AssetRules.Hash("1.0", sec, new[] { ("icons/a.png", new byte[] { 1 }), ("audio/b.ogg", new byte[] { 2, 3 }) });
        Assert.Equal(12, a.Length, "12 hex digits");
        Assert.Equal(a, b, "path spelling and order do not matter");
        Assert.True(a != c && a != d && a != e && a != f, "bytes, version, maps and file boundaries change the hash");
        // Same files built twice (real reader) give the same hash.
        Assert.Equal(Pack("x", "{}", new Dictionary<string, byte[]> { ["icons/a.png"] = Png }).Hash, Pack("x", "{}", new Dictionary<string, byte[]> { ["icons/a.png"] = Png }).Hash, "stable");
    }

    static void OverrideOrder()
    {
        var first = Pack("a", "{\"assets\": {\"icons\": {\"item.flint\": \"icons/blue.png\"}}}",
            new Dictionary<string, byte[]> { ["icons/flint.png"] = Png, ["icons/blue.png"] = Png, ["audio/sfx/chop_wood_1.wav"] = new byte[1], ["audio/sfx/chop_wood_2.wav"] = new byte[1], ["models/hut.glb"] = new byte[1] });
        var second = Pack("b", "{\"assets\": {\"models\": {\"building.workbench\": \"m/bench.gltf\"}}}",
            new Dictionary<string, byte[]> { ["icons/flint.png"] = Png, ["textures/ground_00_gras.jpg"] = new byte[1], ["m/bench.gltf"] = new byte[1], ["audio/music/explore.ogg"] = new byte[1] });
        var table = new AssetTable(new[] { first, second }); // load order: a, then b
        string Packs(IEnumerable<AssetCandidate> l) => string.Join(",", l.Select(c => c.PackId + ":" + Path.GetFileName(c.File)));

        Assert.Equal("b:flint.png,a:flint.png", Packs(table.ForPath("res://assets/icons/flint.png")), "later pack first, game last");
        Assert.Equal("b:flint.png,a:blue.png,a:flint.png", Packs(table.Icon("item.flint", "flint.png")), "per pack: id map before path");
        Assert.Equal("", Packs(table.Icon("item.wood", "wood.png")), "untouched icon: none");
        Assert.Equal("b:ground_00_gras.jpg", Packs(table.ForPath("res://assets/textures/ground_00_gras.png")), "same kind, other extension replaces");
        Assert.Equal("b:explore.ogg", Packs(table.ForPath("res://assets/audio/music/explore.wav")), "ogg replaces wav");
        Assert.Equal("", Packs(table.ForPath("res://assets/audio/music/explore_x.wav")), "no partial names");
        var sounds = table.Sounds("chop_wood");
        Assert.True(sounds.Count == 1 && sounds[0].Pack.Id == "a" && Packs(sounds[0].Files) == "a:chop_wood_1.wav,a:chop_wood_2.wav", "sound variants form a set: " + Packs(sounds.SelectMany(s => s.Files)));
        Assert.Equal("a:hut.glb", Packs(table.Model("hut", "building.hut")), "model by path (model value)");
        Assert.Equal("b:bench.gltf", Packs(table.Model(null, "building.workbench")), "model by id map");
        Assert.Equal("", Packs(table.Model(null, "building.chest")), "no model: game model");
        var dotted = new AssetTable(new[] { Pack("c", "{}", new Dictionary<string, byte[]> { ["models/building.chest.glb"] = new byte[1], ["textures/buildings/building.chest.png"] = Png, ["models/building.glb"] = new byte[1] }) });
        Assert.Equal("c:building.chest.glb", Packs(dotted.Model(null, "building.chest")), "model by building id with dots in the path");
        Assert.Equal("c:building.chest.png", Packs(dotted.BuildingTexture("building.chest")), "texture by building id");
        Assert.Equal("", Packs(dotted.BuildingTexture("building.workbench")), "no texture for another building");
        Assert.True(new AssetTable(null).IsEmpty && new AssetTable(null).ForPath("icons/x.png").Count == 0, "empty table");

        // Reversed load order: the other pack wins.
        Assert.Equal("a:flint.png,b:flint.png", Packs(new AssetTable(new[] { second, first }).ForPath("icons/flint.png")), "order decides");
    }

    static void Fallback()
    {
        var list = new List<AssetCandidate> { new("b", "Paket B", "C:/mods/b/assets/icons/flint.png"), new("a", "Paket A", "C:/mods/a/assets/icons/flint.png") };
        var warnings = new List<string>();
        string got = AssetRules.FirstLoaded(list, f => f.Contains("/b/") ? null : "loaded " + f, warnings.Add, "Icon item.flint");
        Assert.Equal("loaded C:/mods/a/assets/icons/flint.png", got, "broken file of the later pack: the earlier pack's file");
        Assert.True(warnings.Single().StartsWith("Asset-Paket „Paket B“: assets/icons/flint.png (Icon item.flint) kann nicht geladen werden") && warnings[0].EndsWith("Standard wird verwendet"), warnings.Single());
        warnings.Clear();
        string none = AssetRules.FirstLoaded<string>(list, f => throw new IOException("kaputt"), warnings.Add, "Icon");
        Assert.True(none == null && warnings.Count == 2 && warnings[0].Contains("kaputt"), "all broken: null (game asset), no exception: " + string.Join("; ", warnings));
        Assert.True(AssetRules.FirstLoaded<string>(null, f => "x", warnings.Add, "y") == null, "no candidates");

        Assert.True(AssetRules.LooksValid("a.png", Png) && !AssetRules.LooksValid("a.png", Encoding.ASCII.GetBytes("not a png file")), "png magic");
        Assert.True(AssetRules.LooksValid("a.ogg", Encoding.ASCII.GetBytes("OggS\0\0")) && !AssetRules.LooksValid("a.ogg", Encoding.ASCII.GetBytes("RIFF0000WAVE")), "ogg magic");
        Assert.True(AssetRules.LooksValid("a.wav", Encoding.ASCII.GetBytes("RIFF0000WAVE")) && AssetRules.LooksValid("a.glb", Encoding.ASCII.GetBytes("glTF\x02\0\0\0")), "wav, glb magic");
        Assert.True(AssetRules.LooksValid("a.gltf", Encoding.UTF8.GetBytes("  {\"asset\"")) && !AssetRules.LooksValid("a.glb", new byte[2]), "gltf json, too short");
    }

    static void Compatibility()
    {
        var ex = new AssetPackRef("asset_example", "1.0", "abc123", "Asset-Beispiel", 4);
        Assert.True(AssetRules.Mismatch(new[] { ex }, new[] { ex with { Name = null, Files = 0 } }) == null, "same packs match");
        Assert.True(AssetRules.Mismatch(null, new AssetPackRef[0]) == null, "none on both sides (old server, old mods) match");
        string ver = AssetRules.Mismatch(new[] { ex }, new[] { ex with { Version = "1.1", Hash = "fff000" } });
        Assert.True(ver.StartsWith("Asset-Pakete passen nicht zum Server:") && ver.Contains("„Asset-Beispiel“: Server Version 1.0 [abc123], du Version 1.1 [fff000]"), ver);
        string hash = AssetRules.Mismatch(new[] { ex }, new[] { ex with { Hash = "999" } });
        Assert.True(hash.Contains("Server Version 1.0 [abc123], du Version 1.0 [999]"), hash);
        Assert.True(AssetRules.Mismatch(new[] { ex }, null).Contains("dir fehlt „Asset-Beispiel“ (Server Version 1.0)"), "missing pack");
        Assert.True(AssetRules.Mismatch(null, new[] { ex }).Contains("der Server hat „Asset-Beispiel“ nicht (du Version 1.0)"), "extra pack");
        Assert.Equal("asset_example 1.0 [abc123]", AssetRules.ListText(new[] { ex }), "list text");

        var snap = new WorldSnapshot { Now = 1, AssetPacks = new List<AssetPackRef> { ex } };
        var welcome = new WelcomeMsg(2, "0.18.0", new WorldInfo("W", 1, "1", 1000, 1000, 1), snap, new NetPlayerState(0, 0, 0, null), new List<PlayerInfo>(), 5);
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(welcome), out var msg, out string err), "decode: " + err);
        var back = ((WelcomeMsg)msg).Snapshot.AssetPacks.Single();
        Assert.True(back == ex, "pack ref survives the codec: " + back);
        var old = new WorldSnapshot { Now = 1 };
        Assert.True(old.AssetPacks == null && AssetRules.Mismatch(old.AssetPacks, AssetPackRegistry.Active) == null, "older server without packs, client without packs: join");
    }

    static void ExamplePack()
    {
        string dir = Path.Combine(Path.GetDirectoryName(Program.DataFolder), "tools", "testmods_assets", "asset_example");
        string root = Path.Combine(dir, "assets");
        var rel = Directory.GetFiles(root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f)).ToList();
        var w = new List<string>();
        string manifest = File.ReadAllText(Path.Combine(dir, "mod.json"));
        var m = ModRules.ParseManifest(manifest, dir, w);
        var pack = AssetRules.Build(m.Id, m.Name, m.Version, dir, manifest, rel, File.ReadAllBytes, w);
        Assert.Equal(0, w.Count, "warnings: " + string.Join("; ", w));
        Assert.True(pack != null && pack.Id == "asset_example" && pack.Version == "1.0" && pack.Files.Count == 4, "pack " + pack?.Ref);
        var table = new AssetTable(new[] { pack });
        Assert.True(table.Icon("item.flint", "flint.png").Count == 1 && table.Model("asset_hut", "building.asset_hut").Count == 1, "icon override and model");
        Assert.True(table.Sounds("chop_wood").Single().Files.Single().File.EndsWith("audio/chop.ogg"), "chop sound by id map");
        foreach (var f in pack.Files.Keys)
        {
            string path = pack.PathOf(f);
            var head = File.ReadAllBytes(path).Take(16).ToArray();
            Assert.True(AssetRules.LooksValid(path, head), "valid file " + f);
        }
        var again = AssetRules.Build(m.Id, m.Name, m.Version, dir, manifest, rel.AsEnumerable().Reverse(), File.ReadAllBytes, w);
        Assert.Equal(pack.Hash, again.Hash, "hash independent of listing order");
    }
}
