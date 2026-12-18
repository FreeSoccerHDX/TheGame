using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Gnomeworks.Core;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.43 (agent B): server hardening – packet limits, spam limits, password lockout per address, update checksums, atomic restore.</summary>
public static class Guard43Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("0.43 guard: packets above 64 KB before the login and above 4 MB after are refused, also when they unpack to more", PacketLimits);
        add("0.43 guard: chat 8 at once then 1 a second, warned every 5 s, a lasting flood kicks; commands are far more generous", Spam);
        add("0.43 guard: 5 wrong passwords per address are free, then the address waits 30 s, doubling; the right one clears it", PasswordLock);
        add("0.43 guard: at most 3 connections of one address log in at once (local ones free unless asked)", Pending);
        add("0.43 updater: SHA256SUMS lines and GitHub digests are read, a file matches only its own checksum", Checksums);
        add("0.43 backups: restore swaps the folders, keeps backups/, refuses a damaged backup unchanged; an interrupted swap is finished or undone", AtomicRestore);
    }

    static void PacketLimits()
    {
        Assert.Equal(64 * 1024, ConnectionGuard.PacketLimit(false), "before the login");
        Assert.Equal(4 * 1024 * 1024, ConnectionGuard.PacketLimit(true), "after the login");
        byte[] hello = NetCodec.Encode(new HelloMsg(NetConst.ProtocolVersion, "0.43.0", "abc", PlayerIdentities.NewKey(), "Name"));
        Assert.True(hello.Length < 1024 && NetCodec.TryDecode(hello, out _, out _, ConnectionGuard.PreLoginMaxBytes), "a Hello passes");
        var big = new byte[ConnectionGuard.PreLoginMaxBytes + 1];
        Assert.False(NetCodec.TryDecode(big, out _, out string error, ConnectionGuard.PreLoginMaxBytes), "too big before the login");
        Assert.True(error.Contains("too large"), error);
        // A small packed message that unpacks above the limit (zip bomb) is refused as well.
        string text = "{\"$type\":\"chat\",\"text\":\"" + new string('a', 200_000) + "\"}";
        using var ms = new MemoryStream();
        ms.WriteByte(0x01);
        using (var z = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(Encoding.UTF8.GetBytes(text));
        byte[] packed = ms.ToArray();
        Assert.True(packed.Length < 4096, $"packed {packed.Length} bytes");
        Assert.False(NetCodec.TryDecode(packed, out _, out error, ConnectionGuard.PreLoginMaxBytes), "unpacks above 64 KB");
        Assert.True(error.Contains("too large"), error);
    }

    static void Spam()
    {
        var s = new SpamLimiter();
        double t = 100;
        for (int i = 0; i < 8; i++) Assert.Equal(SpamVerdict.Ok, s.Take(SpamKind.Chat, t), $"chat line {i + 1} at once");
        Assert.Equal(SpamVerdict.DropWarn, s.Take(SpamKind.Chat, t), "the 9th is dropped with a warning");
        Assert.Equal(SpamVerdict.Drop, s.Take(SpamKind.Chat, t + 0.1), "no second warning within 5 s");
        Assert.Equal(SpamVerdict.Ok, s.Take(SpamKind.Chat, t + 1.2), "a second later one more passes");
        Assert.Equal(SpamVerdict.Drop, s.Take(SpamKind.Chat, t + 1.3), "still no second warning");
        int passed = 0;
        SpamVerdict v;
        while ((v = s.Take(SpamKind.Chat, t + 6.3)) == SpamVerdict.Ok) passed++;
        Assert.Equal(5, passed, "five seconds later five lines pass");
        Assert.Equal(SpamVerdict.DropWarn, v, "then warned again");
        Assert.Equal(4L, s.Dropped(SpamKind.Chat), "dropped lines counted");
        // Normal talk (one line every 2 s for a minute) never drops.
        var talk = new SpamLimiter();
        Assert.True(Enumerable.Range(0, 30).All(i => talk.Take(SpamKind.Chat, i * 2.0) == SpamVerdict.Ok), "normal talk passes");
        // A flood: kicked within the first hundred lines.
        var flood = new SpamLimiter();
        int kickAt = -1;
        for (int i = 0; i < 200 && kickAt < 0; i++) if (flood.Take(SpamKind.Chat, 10 + i * 0.01) == SpamVerdict.Kick) kickAt = i;
        Assert.True(kickAt > 30 && kickAt < 100, $"kicked at line {kickAt}");
        // Commands: 300 in one moment and 50 a second for a minute pass (scripted clients, fast building).
        var cmd = new SpamLimiter();
        Assert.True(Enumerable.Range(0, 300).All(_ => cmd.Take(SpamKind.Command, 0) == SpamVerdict.Ok), "300 commands at once");
        Assert.True(Enumerable.Range(0, 3000).All(i => cmd.Take(SpamKind.Command, 5 + i / 50.0) == SpamVerdict.Ok), "50 a second for a minute");
        Assert.Equal(SpamKind.Chat, SpamLimiter.KindOf(new ChatCommand("Hallo")), "plain chat");
        Assert.Equal(SpamKind.Command, SpamLimiter.KindOf(new ChatCommand(" /hilfe")), "slash commands count as commands");
        Assert.Equal(SpamKind.Command, SpamLimiter.KindOf(new ChatClickCommand("x")), "chat clicks too");
        // Chat and commands are separate: a chat flood does not block commands.
        var mixed = new SpamLimiter();
        for (int i = 0; i < 20; i++) mixed.Take(SpamKind.Chat, 0);
        Assert.Equal(SpamVerdict.Ok, mixed.Take(SpamKind.Command, 0), "commands still pass");
        // Bucket refill.
        var b = new TokenBucket(2, 4);
        Assert.True(b.TryTake(0) && b.TryTake(0) && !b.TryTake(0), "two at once");
        Assert.True(b.TryTake(0.26) && !b.TryTake(0.26), "one more after a quarter second");
        Assert.True(b.TryTake(100) && b.TryTake(100) && !b.TryTake(100), "never above the capacity");
    }

    static void PasswordLock()
    {
        var p = new PasswordLockout();
        const string ip = "203.0.113.7", other = "198.51.100.2";
        for (int i = 0; i < PasswordLockout.FreeTries - 1; i++) Assert.Equal(0.0, p.Wrong(ip, 10 + i), $"wrong {i + 1} is free");
        Assert.Equal(0.0, p.LockedFor(ip, 20), "not locked yet");
        Assert.Equal(30.0, p.Wrong(ip, 20), "the 5th locks for 30 s");
        Assert.Near(25, p.LockedFor(ip, 25), 0.001, "25 s left");
        Assert.Equal(0.0, p.LockedFor(other, 25), "another address is free");
        Assert.Equal(0.0, p.LockedFor(ip, 51), "free after 30 s");
        Assert.Equal(60.0, p.Wrong(ip, 51), "the next wrong one doubles");
        Assert.Equal(120.0, p.Wrong(ip, 120), "and again");
        for (int i = 0; i < 20; i++) p.Wrong(ip, 1000 + i);
        Assert.Equal(PasswordLockout.MaxLockSeconds, p.LockedFor(ip, 1019), "at most an hour");
        p.Right(ip);
        Assert.Equal(0.0, p.LockedFor(ip, 1020), "the right password clears the address");
        Assert.Equal(0, p.WrongCount(ip), "count cleared");
        Assert.True(ConnectionGuard.LockedText(29.2).Contains("30 s"), ConnectionGuard.LockedText(29.2));
    }

    static void Pending()
    {
        var g = new ConnectionGuard();
        Assert.True(g.AllowPending("203.0.113.7", 0) && g.AllowPending("203.0.113.7", 2), "up to three");
        Assert.False(g.AllowPending("203.0.113.7", 3), "the fourth is closed");
        Assert.True(g.AllowPending("127.0.0.1", 50) && g.AllowPending("::1", 50), "local test clients are free");
        g.ExemptLoopback = false;
        Assert.False(g.AllowPending("127.0.0.1", 3), "--guard-loopback limits them too");
        Assert.True(ConnectionGuard.IsLoopback("::ffff:127.0.0.1") && !ConnectionGuard.IsLoopback("10.0.0.1"), "loopback forms");
    }

    static void Checksums()
    {
        string dir = Program.NewTempFolder("sums43");
        string zip = Path.Combine(dir, "Gnomeworks-0.43.0.zip");
        File.WriteAllText(zip, "paket");
        string hash = ReleaseChecksums.OfFile(zip);
        Assert.Equal(64, hash.Length, "hex length");
        string sums = $"{new string('0', 64)}  Gnomeworks-0.43.0-linux.zip\r\n{hash.ToUpperInvariant()}  Gnomeworks-0.43.0.zip\r\n{new string('1', 64)} *SHA256SUMS\n";
        Assert.Equal(hash, ReleaseChecksums.Find(sums, "Gnomeworks-0.43.0.zip"), "found by name (lower case)");
        Assert.Equal(new string('1', 64), ReleaseChecksums.Find(sums, "SHA256SUMS"), "binary marker *");
        Assert.Equal(null, ReleaseChecksums.Find(sums, "Gnomeworks-0.43.0-windows.zip"), "missing asset");
        Assert.Equal(null, ReleaseChecksums.Find("zz  Gnomeworks-0.43.0.zip", "Gnomeworks-0.43.0.zip"), "no hex");
        Assert.Equal(hash, ReleaseChecksums.FromDigest("sha256:" + hash.ToUpperInvariant()), "GitHub digest");
        Assert.Equal(null, ReleaseChecksums.FromDigest("md5:abc"), "other digests");
        Assert.True(ReleaseChecksums.Matches(zip, hash), "matches");
        File.AppendAllText(zip, "!");
        Assert.False(ReleaseChecksums.Matches(zip, hash), "a changed file does not");
        Assert.False(ReleaseChecksums.Matches(zip, null), "no checksum never matches");
    }

    static string NewWorld(string root)
    {
        string w = Path.Combine(root, "World_001");
        Directory.CreateDirectory(Path.Combine(w, "players"));
        File.WriteAllText(Path.Combine(w, "metadata.json"), "{ \"name\": \"Testwelt\", \"gameVersion\": \"0.43.0\" }");
        File.WriteAllText(Path.Combine(w, "world_config.json"), "{ \"seed\": 5 }");
        File.WriteAllText(Path.Combine(w, "players", "local.json"), "{ \"playerX\": 1 }");
        return w;
    }

    static void AtomicRestore()
    {
        string root = Program.NewTempFolder("restore43");
        string w = NewWorld(root);
        var (b, _) = WorldBackups.Create(w, WorldBackups.Manual, 3);
        File.WriteAllText(Path.Combine(w, "players", "local.json"), "{ \"playerX\": 2 }");
        File.WriteAllText(Path.Combine(w, "new.json"), "{}");
        var safety = WorldBackups.Restore(w, b.Path, 3);
        Assert.True(File.ReadAllText(Path.Combine(w, "players", "local.json")).Contains("1"), "the backup's state is back");
        Assert.False(File.Exists(Path.Combine(w, "new.json")), "files made later are gone");
        Assert.True(File.Exists(b.Path) && File.Exists(safety.Path), "backups/ kept, safety backup in it");
        Assert.False(Directory.GetDirectories(root).Any(d => d != w), "no side folders left");

        // A damaged backup (valid zip, broken JSON): refused, nothing changed.
        string bad = Path.Combine(WorldBackups.BackupFolder(w), "20260101-000000-000_manuell.zip");
        using (var zip = ZipFile.Open(bad, ZipArchiveMode.Create))
        {
            using (var s = new StreamWriter(zip.CreateEntry("metadata.json").Open())) s.Write("{ \"name\": \"x\" }");
            using (var s = new StreamWriter(zip.CreateEntry("world_config.json").Open())) s.Write("{ broken");
        }
        Assert.Throws<InvalidDataException>(() => WorldBackups.Restore(w, bad, 3), "damaged backup refused");
        Assert.True(File.Exists(Path.Combine(w, "players", "local.json")), "world untouched");

        // Interrupted after the first rename: the world folder is missing, the old state comes back.
        Directory.Move(w, w + WorldBackups.RestoreOldSuffix);
        Assert.True(WorldBackups.RecoverRestore(w), "recovered");
        Assert.True(File.Exists(Path.Combine(w, "metadata.json")) && File.Exists(b.Path), "old state back with its backups");
        // Interrupted after the second rename: backups/ still in the old folder.
        string old = w + WorldBackups.RestoreOldSuffix;
        Directory.CreateDirectory(old);
        Directory.Move(WorldBackups.BackupFolder(w), Path.Combine(old, WorldBackups.FolderName));
        Directory.CreateDirectory(w + WorldBackups.RestoreNewSuffix);
        Assert.True(WorldBackups.RecoverRestore(w), "finished");
        Assert.True(File.Exists(b.Path), "backups moved into the world");
        Assert.False(Directory.Exists(old) || Directory.Exists(w + WorldBackups.RestoreNewSuffix), "side folders removed");
        Assert.False(WorldBackups.RecoverRestore(w), "nothing more to do");
    }
}
