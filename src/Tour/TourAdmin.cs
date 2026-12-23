using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.19 (roadmap stage 48): tour step "backups" and the multiplayer roles "admin"/"user" (tools/mp_test.ps1, group "admin").
public partial class Main
{
    /// <summary>
    /// Chat commands in single player (/backup, /time), backup rotation, the backup before loading an older
    /// version, the "Sicherungen" window (list, restore with confirmation, undo), and a damaged save that
    /// offers its newest backup. Screenshots "backups_*". Prints "[auto] backups: … ok=…".
    /// </summary>
    async Task TourBackups(string dir)
    {
        if (_save == null || _state != State.Playing)
        {
            GD.Print("[auto] backups: setup ok=False (no single-player game)");
            return;
        }
        string folder = _save.FolderPath;
        string original = _save.Meta.Name;
        int keepBefore = GameSettings.Current.BackupsKept;
        SaveInfo old = null, broken = null;
        try
        {
            // 1. Chat: commands as the single-player admin.
            SaveNow(quiet: true);
            int Manual() => WorldBackups.List(folder, false).Count(b => b.Reason == WorldBackups.Manual); // 0.49: a save may add a rolling copy
            int before = Manual();
            _chat.Open();
            await Wait(0.2);
            _chat.Send("/backup");
            _chat.Send("/time 12:30");
            _chat.Send("Hallo Welt");
            _chat.Send("/kick Niemand");
            await Wait(0.4);
            await WaitFor(() => _chat.LineTexts.Any(l => l.Contains("Sicherung angelegt") || l.Contains("Sicherung fehlgeschlagen")), 20); // 0.20: zipped in the background
            var lines = _chat.LineTexts.ToList();
            bool backedUp = Manual() == before + 1 && lines.Any(l => l.StartsWith("System:") && l.Contains("Sicherung angelegt"));
            bool timeSet = Math.Abs((_session.Clock?.HourOfDay ?? 0) - 12.5) < 0.05;
            bool chatLine = lines.Any(l => l.StartsWith("Player:") && l.EndsWith("Hallo Welt"));
            bool kickRefused = lines.Any(l => l.StartsWith("Error:"));
            await Shot(dir, "backups_chat");
            _chat.Close();
            GD.Print($"[auto] backups: chat /backup {backedUp}, /time {timeSet}, chat line {chatLine}, /kick refused {kickRefused} [{string.Join(" | ", lines.TakeLast(4))}] ok={backedUp && timeSet && chatLine && kickRefused}");

            // 2. Rotation: keep 3 automatic backups.
            GameSettings.Current.BackupsKept = 3;
            for (int i = 0; i < 5; i++) MakeBackup(WorldBackups.Auto);
            await WaitSaved(); // 0.20: the zips are made in the background
            var list = WorldBackups.List(folder, false);
            int rotating = list.Count(b => WorldBackups.IsRotating(b.Reason));
            bool manualKept = list.Any(b => b.Reason == WorldBackups.Manual);
            GD.Print($"[auto] backups: rotation {rotating} automatic kept of 5 (keep 3), manual kept {manualKept} ok={rotating == 3 && manualKept}");

            // 3. A world of an older game version gets a backup before it is loaded.
            old = SaveSystem.CreateWorld("Alte Testwelt " + DateTime.Now.ToString("HHmmss"), new WorldConfig { Seed = 31, SeedText = "31", Width = 4000, Height = 4000 });
            string metaPath = Path.Combine(old.FolderPath, "metadata.json");
            File.WriteAllText(metaPath, File.ReadAllText(metaPath).Replace($"\"{SaveSystem.GameVersion()}\"", "\"0.17.0\""));
            old = SaveSystem.ListWorlds().First(s => s.FolderPath == old.FolderPath);
            bool checkedOk = FindProblems(old).Problems.Count == 0;
            BackupBeforeUpdate(old); // 0.39: the two steps of CheckSave (MainLoading.cs)
            var upd = WorldBackups.List(old.FolderPath).FirstOrDefault(b => b.Reason == WorldBackups.BeforeUpdate);
            GD.Print($"[auto] backups: world of 0.17.0 -> backup before update {upd?.FileName ?? "none"} (version {upd?.GameVersion}) ok={checkedOk && upd?.GameVersion == "0.17.0"}");

            // 4. "Sicherungen" in the world details: list, restore with confirmation, undo.
            SaveNow();
            EnterMenu();
            await Wait(0.5);
            _menu.ShowSinglePlayer();
            await Wait(0.3);
            var lw = _loadWorld;
            lw.SelectIndex(Enumerable.Range(0, lw.RowCount).FirstOrDefault(i => lw.RowTitle(i).StartsWith(original, StringComparison.Ordinal)));
            await Wait(0.2);
            var bw = _backupsWindow;
            bw.OpenList(lw.SelectedSave);
            await Wait(0.4);
            int rows = bw.RowCount;
            string first = bw.RowText(0);
            await Shot(dir, "backups_liste");
            string playerFile = Path.Combine(folder, "players", "local.json");
            string current = File.ReadAllText(playerFile);
            int oldest = rows - 1;
            string oldestText = bw.RowText(oldest);
            bw.AskRestoreIndex(oldest);
            await Wait(0.2);
            bool asked = bw.ConfirmOpen;
            await Shot(dir, "backups_bestaetigen");
            bw.ConfirmRestore();
            await Wait(0.3);
            var after = WorldBackups.List(folder);
            var safety = after.FirstOrDefault(b => b.Reason == WorldBackups.BeforeRestore);
            bool restored = bw.Message.StartsWith("Wiederhergestellt") && safety != null && !bw.ConfirmOpen;
            await Shot(dir, "backups_wiederhergestellt");
            GD.Print($"[auto] backups: window {rows} rows (newest: {first}), asks first {asked}, restored '{oldestText}' {restored}, safety backup {safety?.FileName} ok={rows >= 4 && asked && restored}");
            // Undo: restore the safety backup (the newest row).
            int safetyRow = Enumerable.Range(0, bw.RowCount).First(i => bw.RowText(i).Contains("Vor Wiederherstellung"));
            bw.AskRestoreIndex(safetyRow);
            bw.ConfirmRestore();
            await Wait(0.2);
            bool undone = File.ReadAllText(playerFile) == current && WorldBackups.CheckWorld(folder).Count == 0;
            bw.Close();
            GD.Print($"[auto] backups: undo by restoring the safety backup {undone} ok={undone}");

            // 5. A damaged save offers its newest backup instead of crashing.
            broken = SaveSystem.CreateWorld("Kaputte Testwelt " + DateTime.Now.ToString("HHmmss"), new WorldConfig { Seed = 32, SeedText = "32", Width = 4000, Height = 4000 });
            SaveSystem.Save(broken, PlayerState.At(2000, 2000), 0);
            SaveSystem.WaitForWrites("tour"); // 0.20
            WorldBackups.Create(broken.FolderPath, WorldBackups.Auto, 3);
            string bpath = Path.Combine(broken.FolderPath, "players", "local.json");
            string text = File.ReadAllText(bpath);
            File.WriteAllText(bpath, text[..(text.Length / 2)]); // truncated JSON
            broken = SaveSystem.ListWorlds().First(s => s.FolderPath == broken.FolderPath);
            LoadWorld(broken);
            await WaitUntil(() => bw.CorruptOpen, 20); // 0.39: checked behind the loading screen
            await Wait(0.2);
            bool offered = bw.CorruptOpen && bw.CorruptText.Contains("players/local.json") && _state == State.Menu;
            await Shot(dir, "backups_beschaedigt");
            bw.ChooseNewestBackup();
            await WaitUntil(() => _state == State.Playing, 60);
            await Wait(0.5);
            bool loadedBroken = _state == State.Playing && _save?.FolderPath == broken.FolderPath && WorldBackups.CheckWorld(broken.FolderPath).Count == 0
                && WorldBackups.List(broken.FolderPath).Any(b => b.Reason == WorldBackups.BeforeRestore);
            GD.Print($"[auto] backups: damaged save asks {offered}, loaded from the newest backup {loadedBroken} ok={offered && loadedBroken}");

            // Back to the tour world.
            SaveNow(quiet: true);
            EnterMenu();
            await Wait(0.3);
            var tour = SaveSystem.ListWorlds().First(s => s.FolderPath == folder);
            LoadWorld(tour);
            await WaitUntil(() => _state == State.Playing, 60);
            await Wait(1.0);
            bool back = _state == State.Playing && _save?.FolderPath == folder;
            GD.Print($"[auto] backups: tour world loaded again {back} ok={back}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] backups failed: {e}");
            GD.Print("[auto] backups: exception ok=False");
        }
        finally
        {
            GameSettings.Current.BackupsKept = keepBefore;
            foreach (var extra in new[] { old, broken })
            {
                if (extra == null || _save?.FolderPath == extra.FolderPath) continue;
                try { SaveSystem.DeleteWorld(extra); } catch (Exception) { }
            }
        }
    }

    // ---------------------------------------------------------------- multiplayer (tools/mp_test.ps1, group "admin")

    /// <summary>
    /// Role "user": a player without rights tries admin commands (refused in German, "[mp] admin-refused:"),
    /// then stays until an admin throws him out. Role "admin": waits for Udo, saves (/save), kicks him, waits for
    /// his rejoin, bans him, makes a backup and lists the players ("[mp] admin-…: … ok=…").
    /// </summary>
    async Task MpAdmin(string role, IPlayerDirectory dir, Func<double> left)
    {
        _session.Actions.EventReceived += e =>
        {
            if (e is ChatEvent c) GD.Print($"[mp] chat: {c.Kind} {c.Name}: {c.Text}");
            if (e is AdminStateEvent a) GD.Print($"[mp] admins: {string.Join(",", a.Admins ?? new())}");
        };
        // Lines that arrived with the join (message of the day) came before this handler: log them from the chat box.
        foreach (var line in _chat.LineTexts.ToList())
        {
            int colon = line.IndexOf(':');
            GD.Print($"[mp] chat: {line[..colon]} {line[(colon + 1)..]}");
        }
        if (role == "user")
        {
            await Wait(2.0);
            _chat.Send("/kick Alma");
            await WaitFor(() => _chat.LineTexts.Any(l => l.StartsWith("Error:")), 15);
            _chat.Send("/save");
            await Wait(1.5);
            var errors = _chat.LineTexts.Where(l => l.StartsWith("Error:")).ToList();
            bool ok = errors.Count >= 2 && errors.All(l => l.Contains("Dazu fehlen dir die Rechte"));
            GD.Print($"[mp] admin-refused: {errors.Count} refusals [{string.Join(" | ", errors)}] ok={ok}");
            await MpCommandView("user");
            _chat.Send("Hallo vom Spieler");
            // Stay until kicked (the connection ends) or the time is up.
            await WaitFor(() => !InGame, Math.Max(1, left() - 3));
            return;
        }

        // role "admin"
        bool udo = await WaitFor(() => dir.Players.Any(p => p.Name == "Udo") || !InGame, Math.Max(1, left() - 5));
        GD.Print($"[mp] admin: Udo there {udo}, I am admin {_chat.LocalIsAdmin}");
        await MpCommandView("admin");
        // Udo tries his commands first and then says hello. 0.45 fix (r45b, shard M1): under load six seconds were too short,
        // the kick came before his /hilfe was answered.
        await WaitFor(() => !InGame || _chat.LineTexts.Any(l => l.Contains("Hallo vom Spieler")), 45);
        await Wait(1.0);
        int lines = _chat.LineTexts.Count();
        _chat.Send("/save");
        await WaitFor(() => _chat.LineTexts.Skip(lines).Any(l => l.Contains("gespeichert")), 20);
        bool saved = _chat.LineTexts.Skip(lines).Any(l => l.StartsWith("System:") && l.Contains("gespeichert"));
        GD.Print($"[mp] admin-save: {_chat.LastLineText} ok={saved}");

        _chat.Send("/kick Udo Testgrund");
        bool gone = await WaitFor(() => dir.Players.All(p => p.Name != "Udo"), 20);
        GD.Print($"[mp] admin-kick: Udo gone {gone} players=[{string.Join(", ", dir.Players.Select(p => p.Name))}] ok={gone && udo}");

        bool back = await WaitFor(() => dir.Players.Any(p => p.Name == "Udo") || !InGame, 120);
        await Wait(4.0);
        _chat.Send("/ban Udo Spam im Chat");
        bool banned = await WaitFor(() => dir.Players.All(p => p.Name != "Udo"), 20);
        GD.Print($"[mp] admin-ban: Udo rejoined {back}, removed {banned} ok={back && banned}");

        lines = _chat.LineTexts.Count();
        _chat.Send("/backup");
        await WaitFor(() => _chat.LineTexts.Skip(lines).Any(l => l.Contains("Sicherung")), 30);
        bool backup = _chat.LineTexts.Skip(lines).Any(l => l.StartsWith("System:") && l.Contains("Sicherung angelegt"));
        GD.Print($"[mp] admin-backup: {_chat.LastLineText} ok={backup}");
        // Stay until Udo's rejoin attempt was refused (the server rotates its backups meanwhile).
        await Wait(Math.Min(25, Math.Max(1, left() - 8)));
        _chat.Send("/players");
        await Wait(1.0);
        GD.Print($"[mp] admin-players: {_chat.LastLineText}");
    }

    /// <summary>
    /// 0.31: what the player's chat offers (command list from the server, completion, /hilfe): "[mp] admin-commands: …".
    /// A player without rights must not see /kick; the admin sees it and completes player names.
    /// </summary>
    async Task MpCommandView(string role)
    {
        await WaitFor(() => _chat.Commands.Count > 0, 15);
        _chat.Open();
        await Wait(0.2);
        _chat.TypeForTest("/");
        var all = _chat.Suggestions.Select(s => s.Label).ToList();
        _chat.TypeForTest("/k");
        var k = _chat.Suggestions.Select(s => s.Line).ToList();
        _chat.TypeForTest("/kick U");
        var names = _chat.Suggestions.Select(s => s.Label).ToList();
        _chat.TypeForTest("");
        _chat.Close();
        int before = _chat.LineTexts.Count();
        _chat.Send("/hilfe");
        await WaitFor(() => _chat.LineTexts.Skip(before).Any(l => l.Contains(" von ")), 10);
        if (role != "user") // 0.49: with /allow, /deny and /w the kick is on the second page
        {
            _chat.Send("/hilfe 2");
            await WaitFor(() => _chat.LineTexts.Skip(before).Any(l => l.Contains("/kick")), 10);
        }
        var help = _chat.LineTexts.Skip(before).ToList();
        bool helpKick = help.Any(l => l.Contains("/kick"));
        bool ok = role == "user"
            ? !_chat.CanUse("kick") && k.Count == 0 && all.Count == 5 && all.Contains("/w") && all.Contains("/help") && all.Contains("/waypoint") /* 0.32: /wegpunkt is public */ && !helpKick && help.Count >= 3
            : _chat.CanUse("kick") && k.SequenceEqual(new[] { "/kick " }) && all.Count >= 15 && names.Contains("Udo") && helpKick;
        GD.Print($"[mp] admin-commands: {role} {_chat.Commands.Count} commands [{string.Join(",", all.Take(6))}…], groups [{string.Join(",", _chat.Groups)}], '/k' -> [{string.Join(",", k)}], '/kick U' -> [{string.Join(",", names)}], /hilfe lists /kick {helpKick} ({help.Count} lines) ok={ok}");
    }
}
