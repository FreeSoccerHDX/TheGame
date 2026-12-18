using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.43 (agent A): player identity by a secret key per server (PlayerIdentities, ClientSecrets).</summary>
public static class Ident43Tests
{
    const string IdAnna = "a0000000000000000000000000000043", IdHost = "f0000000000000000000000000000043";

    public static void Register(Action<string, Action> add)
    {
        add("0.43 identity keys: 256 random bits as hex, the server checks the form, a Hello without a key is refused", Keys);
        add("0.43 identity binding: a new id is bound to its first key (only a salted hash is kept), the same key is the same player, the file survives a restart", Binding);
        add("0.43 identity spoofing: a public id with another key (or the host's id) gets an own identity, never the other's inventory file, admin rights or ban", Spoofing);
        add("0.43 client secrets: one key per server kept across starts, passwords encrypted (DPAPI) or plain with a note", Secrets);
    }

    static void Keys()
    {
        string a = PlayerIdentities.NewKey(), b = PlayerIdentities.NewKey();
        Assert.True(a.Length == 64 && a.All(Uri.IsHexDigit) && a != b, "64 hex characters, different every time");
        Assert.True(PlayerIdentities.IsValidKey(a), "own key valid");
        Assert.False(PlayerIdentities.IsValidKey("kurz"), "too short");
        Assert.False(PlayerIdentities.IsValidKey(new string('x', 31)), "31 characters");
        Assert.False(PlayerIdentities.IsValidKey(new string('x', 129)), "129 characters");
        Assert.False(PlayerIdentities.IsValidKey(new string('x', 40) + "/.."), "path characters");
        Assert.False(PlayerIdentities.IsValidKey(null), "null");
        var none = new HelloMsg(NetConst.ProtocolVersion, "0.43.0", IdAnna, null, "Anna");
        Assert.Equal(RejectReason.BadPlayerId, NetRules.CheckHello(none, new List<PlayerInfo>(), 8, "0.43.0")?.Reason, "no key: refused");
        var ok = new HelloMsg(NetConst.ProtocolVersion, "0.43.0", IdAnna, a, "Anna");
        Assert.True(NetRules.CheckHello(ok, new List<PlayerInfo>(), 8, "0.43.0") == null, "with key: accepted");
        var back = NetCodec.TryDecode(NetCodec.Encode(ok), out var msg, out _) ? msg as HelloMsg : null;
        Assert.Equal(a, back?.Key, "the key travels in the Hello");
    }

    static void Binding()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gw43_ident_" + Guid.NewGuid().ToString("N"));
        try
        {
            string path = Path.Combine(dir, PlayerIdentities.FileName);
            var ids = PlayerIdentities.Load(path, out string err);
            Assert.True(err == null && File.Exists(path) && ids.Salt.Length == 64, $"a new file with a salt is written ({err})");
            string key = PlayerIdentities.NewKey();
            var first = ids.Resolve(IdAnna, key);
            Assert.True(first.PlayerId == IdAnna && !first.Known && !first.Foreign, "a new id is taken as named");
            Assert.Equal(null, ids.Bind(IdAnna, key, "Anna", DateTime.UtcNow), "bound");
            string text = File.ReadAllText(path);
            Assert.False(text.Contains(key), "the key itself is not stored");
            Assert.True(text.Contains(ids.Hash(key)) && ids.Hash(key) != key && ids.Hash(key).Length == 64, "only its salted SHA-256");
            var again = ids.Resolve(IdAnna.ToUpperInvariant(), key);
            Assert.True(again.Known && !again.Foreign && string.Equals(again.PlayerId, IdAnna, StringComparison.OrdinalIgnoreCase), "same key: same player");

            var reread = PlayerIdentities.Load(path, out err);
            Assert.True(err == null && reread.Salt == ids.Salt, "the salt survives a restart");
            Assert.True(reread.Resolve(IdAnna, key) is { Known: true, Foreign: false }, "the binding survives a restart");
            Assert.Equal(IdAnna, reread.FindByName("anna"), "found by the name of the last join");
            Assert.Equal(null, reread.FindByName("Niemand"), "unknown name");

            var other = new PlayerIdentities(); // another server: another salt
            Assert.True(other.Hash(key) != ids.Hash(key) && other.DerivedId(key) != ids.DerivedId(key), "hash and own id differ per server");

            var admin = new ServerAdmin(new ServerConfig(), Path.Combine(dir, ServerConfig.FileName));
            Assert.True(admin.Identities.Resolve(IdAnna, key).Known, "ServerAdmin reads identities.json beside server.json");
            Assert.Equal(IdAnna, admin.OfflineId("Anna"), "console/web: offline player by name");
            Assert.Equal("b0000000000000000000000000000043", admin.OfflineId("b0000000000000000000000000000043"), "console/web: by public id");
            Assert.Equal(null, admin.OfflineId("#5"), "a #NetId is no offline id");

            File.WriteAllText(path, "{ kaputt");
            var broken = PlayerIdentities.Load(path, out err);
            Assert.True(err != null && broken.Broken, "an unreadable file is reported");
            Assert.True(broken.Resolve(IdAnna, PlayerIdentities.NewKey()).Foreign, "unreadable file: no named id is trusted");
            Assert.True(File.ReadAllText(path) == "{ kaputt", "the broken file is not overwritten");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    static void Spoofing()
    {
        var admin = new ServerAdmin(new ServerConfig { Admins = new List<string> { IdAnna } });
        admin.Ban(new BanEntry("b0000000000000000000000000000043", "Bodo", "", "Test", DateTime.UtcNow));
        var ids = admin.Identities;
        string annaKey = PlayerIdentities.NewKey(), thiefKey = PlayerIdentities.NewKey();
        ids.Bind(IdAnna, annaKey, "Anna", DateTime.UtcNow);
        Assert.True(admin.IsAdminId(ids.Resolve(IdAnna, annaKey).PlayerId), "Anna with her key is admin");

        var thief = ids.Resolve(IdAnna, thiefKey);
        Assert.True(thief.Foreign && thief.PlayerId != null && !string.Equals(thief.PlayerId, IdAnna, StringComparison.OrdinalIgnoreCase), $"Anna's public id with another key: own identity {thief.PlayerId}");
        Assert.False(admin.IsAdminId(thief.PlayerId) || admin.InAdminGroup(thief.PlayerId), "the thief gets no admin rights");
        Assert.True(NetRules.IsValidPlayerId(thief.PlayerId) && thief.PlayerId != "local", "the own id is a valid player file name (not Anna's file)");
        Assert.Equal(thief.PlayerId, ids.Resolve(IdAnna, thiefKey).PlayerId, "the thief's own identity is stable (he keeps his own things)");
        Assert.Equal(null, ids.Bind(thief.PlayerId, thiefKey, "Dieb", DateTime.UtcNow), "his own identity is bound to his key");
        Assert.True(ids.Resolve(thief.PlayerId, thiefKey).Known, "and known on his next join");
        Assert.True(ids.Bind(IdAnna, thiefKey, "Dieb", DateTime.UtcNow) != null, "binding Anna's id to another key is refused");
        Assert.True(ids.Resolve(IdAnna, annaKey) is { Known: true, Foreign: false }, "Anna is still Anna");
        var stolenOwn = ids.Resolve(thief.PlayerId, PlayerIdentities.NewKey());
        Assert.True(stolenOwn.Foreign && stolenOwn.PlayerId != thief.PlayerId, "the thief's id cannot be taken over either");

        var host = ids.Resolve(IdHost, PlayerIdentities.NewKey(), new[] { IdHost });
        Assert.True(host.Foreign && host.PlayerId != IdHost, "the host's own id is reserved");

        string bodoKey = PlayerIdentities.NewKey();
        ids.Bind("b0000000000000000000000000000043", bodoKey, "Bodo", DateTime.UtcNow);
        Assert.True(admin.BanText(ids.Resolve("b0000000000000000000000000000043", bodoKey).PlayerId) != null, "the banned player with his key stays banned");
        Assert.True(admin.BanText(ids.Resolve("b0000000000000000000000000000043", PlayerIdentities.NewKey()).PlayerId) == null, "another key naming his id is not him (and not banned as him)");

        Assert.True(ids.Resolve(IdAnna, "zu-kurz").PlayerId == null, "an invalid key resolves to nothing");
    }

    static void Secrets()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gw43_secrets_" + Guid.NewGuid().ToString("N"));
        try
        {
            string settings = Path.Combine(dir, "anna.settings.json");
            string path = ClientSecrets.PathFor(settings);
            Assert.Equal(Path.Combine(dir, "anna.settings" + ClientSecrets.Suffix), path, "secrets beside the settings file");
            var s = ClientSecrets.Load(path);
            string k1 = s.KeyFor("Example.org", 7777);
            Assert.True(PlayerIdentities.IsValidKey(k1) && File.Exists(path), "a key is made and saved on the first join");
            Assert.Equal(k1, s.KeyFor("example.org", 7777), "same server (any case): same key");
            Assert.True(s.KeyFor("example.org", 7778) != k1, "another server: another key");
            Assert.Equal(null, s.RememberPassword("example.org", 7777, "geheim-passwort"), "password kept");
            var re = ClientSecrets.Load(path);
            Assert.Equal(k1, re.KeyFor("example.org", 7777), "the key survives a restart");
            Assert.Equal("geheim-passwort", re.PasswordFor("example.org", 7777), "the password survives a restart");
            string text = File.ReadAllText(path);
            if (OperatingSystem.IsWindows())
                Assert.True(!text.Contains("geheim-passwort") && !text.Contains(k1) && text.Contains("dpapi:"), "Windows: nothing readable in the file (DPAPI)");
            re.RememberPassword("example.org", 7777, null);
            Assert.Equal(null, ClientSecrets.Load(path).PasswordFor("example.org", 7777), "forgotten");

            var plain = ClientSecrets.Load(Path.Combine(dir, "plain" + ClientSecrets.Suffix));
            plain.UseDpapi = false;
            plain.RememberPassword("h", 1, "pw-xyz");
            Assert.True(File.ReadAllText(Path.Combine(dir, "plain" + ClientSecrets.Suffix)).Contains("plain:pw-xyz") && plain.Hinweis == ClientSecrets.PlainNote,
                "without DPAPI: plain, with a note");
            if (!OperatingSystem.IsWindows())
                Assert.True(File.GetUnixFileMode(Path.Combine(dir, "plain" + ClientSecrets.Suffix)) == (UnixFileMode.UserRead | UnixFileMode.UserWrite), "rights 600");
            Assert.Equal(null, ClientSecrets.Unprotect("dpapi:kaputt"), "an undecryptable value counts as missing");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
