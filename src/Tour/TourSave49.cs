using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.49: a world is never lost without a question, and nothing incomplete is called "Gespeichert".
public partial class Main
{
    /// <summary>
    /// Tour step "save49" (after workers,village): real write failures (a folder stands where metadata.json is written).
    /// Leaving asks and says why; trying again fails again; back into the game works; closing the window asks too; another
    /// place gets a complete world that is in the list; a part that cannot be captured is no "Gespeichert" and is asked
    /// about; a world with a destroyed metadata.json stays in the list with its reason and is saved by a backup; leaving
    /// keeps drawing. Pictures "save49_*". Prints "[auto] save49: … ok=…". Ends in the tour world.
    /// </summary>
    async Task TourSave49(string dir)
    {
        string folder = _save?.FolderPath;
        string block = folder == null ? null : Path.Combine(folder, "metadata.json.tmp");
        string outside = Path.Combine(Path.GetTempPath(), "gw_save49_" + Guid.NewGuid().ToString("N")[..8]);
        SaveInfo moved = null, lost = null;
        try
        {
            if (folder == null || _state != State.Playing)
            {
                GD.Print("[auto] save49: setup ok=False (no single-player game)");
                return;
            }
            SaveNow(quiet: true);
            await WaitSaved();
            string Stand() => File.ReadAllText(Path.Combine(folder, "entities", "buildings.json"));
            string stand = Stand();
            var dialog = _saveFailed;

            // 1) A failed save by hand: a red line, no "Gespeichert".
            Directory.CreateDirectory(block);
            _hud.Toast("-");
            SaveResult hand = null;
            SaveNow(done: r => hand = r);
            await WaitUntil(() => hand != null, 20);
            await Frames(2);
            await Shot(dir, "save49_hinweis");
            bool told = hand is { Ok: false } && _saveIndicator.Showing && _saveIndicator.Text.Contains("metadata.json") && _hud.ToastText == "-";
            GD.Print($"[auto] save49: save by hand fails: '{_saveIndicator.Text}', toast '{_hud.ToastText}' ok={told}");

            // 2) "Hauptmenü": the question instead of the menu; again; back into the game.
            Pause();
            await Frames(2);
            LeaveWorld(LeaveTarget.Menu);
            bool asked = await WaitUntilTrue(() => dialog.IsOpen, 30);
            await Wait(0.2);
            string text = dialog.Text.Replace('\n', ' ');
            await Shot(dir, "save49_frage");
            var window = GetWindow();
            var oldSize = window.Size;
            window.Size = new Vector2I(1280, 720);
            await Wait(0.4);
            await Shot(dir, "save49_frage_720p");
            bool inside = GetViewport().GetVisibleRect().Encloses(dialog.Panel.GetGlobalRect());
            window.Size = oldSize;
            await Wait(0.3);
            Click(dialog.RetryButton.GetGlobalRect().GetCenter());
            await Frames(3);
            bool again = await WaitUntilTrue(() => dialog.IsOpen, 30);
            Click(dialog.BackButton.GetGlobalRect().GetCenter());
            await Frames(3);
            bool back = !dialog.IsOpen && _state == State.Paused && _pause.Visible && !_loading.Visible && !Leaving && _session != null;
            Resume();
            await Frames(3);
            bool untouched = Stand() == stand;
            GD.Print($"[auto] save49: leaving asks {asked} ('{text}'), fits 1280x720 {inside}, fails again {again}, back in the paused game {back}, old files untouched {untouched} ok={asked && text.Contains("metadata.json") && inside && again && back && untouched && _state == State.Playing}");

            // 3) Closing the window asks the same; Esc goes back.
            Notification((int)NotificationWMCloseRequest);
            bool closeAsks = await WaitUntilTrue(() => dialog.IsOpen, 30);
            bool quitText = dialog.DiscardButton.Text == "Ohne Speichern beenden";
            PressKey(Key.Escape);
            await Frames(3);
            bool running = _state == State.Playing && !Leaving && !dialog.IsOpen;
            GD.Print($"[auto] save49: closing the window asks {closeAsks}, button '{dialog.DiscardButton.Text}', Esc back into the game {running} ok={closeAsks && quitText && running}");

            // 4) Another place: a complete world there, in the list, playable.
            int buildings = _session.Buildings.All.Count();
            Directory.CreateDirectory(outside);
            dialog.PickFolder = picked => picked(outside);
            LeaveWorld(LeaveTarget.Menu);
            await WaitUntil(() => dialog.IsOpen, 30);
            Click(dialog.ElsewhereButton.GetGlobalRect().GetCenter());
            bool toMenu = await WaitUntilTrue(() => _state == State.Menu && !Leaving, 60);
            dialog.PickFolder = null;
            moved = SaveSystem.ListWorlds().FirstOrDefault(s => s.FolderPath.StartsWith(outside, StringComparison.OrdinalIgnoreCase));
            bool whole = moved != null && WorldBackups.CheckWorld(moved.FolderPath).Count == 0;
            bool plays = false;
            if (moved != null)
            {
                LoadWorld(moved);
                await WaitUntil(() => _state == State.Playing, 90);
                plays = _state == State.Playing && _session.Buildings.All.Count() == buildings;
            }
            GD.Print($"[auto] save49: another place: menu {toMenu}, listed {moved != null}, healthy {whole}, plays with {buildings} buildings {plays} ok={toMenu && whole && plays}");
            Directory.Delete(block);

            // 5) Back in the tour world: one part cannot be captured.
            EnterMenu();
            await WaitSaved();
            LoadWorld(SaveSystem.ListWorlds().First(s => s.FolderPath == folder));
            await WaitUntil(() => _state == State.Playing, 90);
            _hud.Toast("-");
            SaveSystem.TestBreakPart = "buildings.json";
            SaveResult part = null;
            SaveNow(done: r => part = r);
            await WaitUntil(() => part != null, 20);
            await Frames(2);
            bool honest = part is { Ok: true, Complete: false } && _hud.ToastText == "-" && _saveIndicator.Showing && Stand() == stand;
            string partText = _saveIndicator.Text;
            LeaveWorld(LeaveTarget.Menu);
            bool partAsks = await WaitUntilTrue(() => dialog.IsOpen, 30);
            await Wait(0.2);
            await Shot(dir, "save49_teil");
            string partQuestion = dialog.Text.Replace('\n', ' ');
            SaveSystem.TestBreakPart = null;

            // 6) Trying again works now; the way to the menu keeps drawing.
            _stall.Start();
            Click(dialog.RetryButton.GetGlobalRect().GetCenter());
            bool menu = await WaitUntilTrue(() => _state == State.Menu && !Leaving, 60);
            _stall.Stop();
            GD.Print($"[auto] save49: a part not captured: '{partText}', leaving asks {partAsks} ('{partQuestion}'), then saved and in the menu {menu} ok={honest && partText.Contains("Gebäude") && partAsks && partQuestion.Contains("Gebäude") && menu}");
            GD.Print(System.FormattableString.Invariant($"[auto] save49: way to the menu: longest main-thread stall {_stall.WorstMs:0} ms in {_stall.Frames} frames (log only)"));

            // 7) A destroyed metadata.json: the world stays in the list, says why, and its backup brings it back.
            string meta = Path.Combine(folder, "metadata.json");
            string name = SaveSystem.ListWorlds().First(s => s.FolderPath == folder).Meta.Name;
            File.WriteAllText(meta, "");
            _menu.ShowSinglePlayer();
            await Wait(0.3);
            var lw = _loadWorld;
            int row = Enumerable.Range(0, lw.RowCount).Where(i => { lw.SelectIndex(i); return lw.SelectedSave?.FolderPath == folder; }).DefaultIfEmpty(-1).First();
            if (row >= 0) lw.SelectIndex(row);
            await Wait(0.2);
            string title2 = "none", title = row >= 0 ? lw.RowTitle(row) : "none", why = "";
            await Shot(dir, "save49_beschaedigt");
            string says = lw.Message;
            _backupsWindow.OpenList(lw.SelectedSave);
            await Wait(0.3);
            await Shot(dir, "save49_sicherungen");
            _backupsWindow.AskRestoreIndex(0);
            await Wait(0.1);
            _backupsWindow.ConfirmRestore();
            await Wait(0.3);
            _backupsWindow.Close();
            var healed = SaveSystem.ListWorlds().FirstOrDefault(s => s.FolderPath == folder);
            bool isBack = healed is { FormatProblem: null } && healed.Meta.Name == name;
            // The same without any backup and without world_config.json: still in the list, with the reason, and it cannot be started.
            lost = SaveSystem.CreateWorld("Verlorene Testwelt", new WorldConfig { Seed = 33, SeedText = "33", Width = 4000, Height = 4000 });
            File.Delete(Path.Combine(lost.FolderPath, "world_config.json"));
            _menu.ShowSinglePlayer();
            await Wait(0.3);
            int lostRow = Enumerable.Range(0, lw.RowCount).Where(i => { lw.SelectIndex(i); return lw.SelectedSave?.FolderPath == lost.FolderPath; }).DefaultIfEmpty(-1).First();
            await Wait(0.2);
            if (lostRow >= 0) (title2, why) = (lw.RowTitle(lostRow), lw.SelectedSave.FormatProblem ?? "");
            bool locked = lostRow >= 0 && !lw.PlayEnabled;
            await Shot(dir, "save49_verloren");
            GD.Print($"[auto] save49: damaged world: row '{title}', '{says}', restored from the backup {isBack}; without a backup: row '{title2}', '{why}', cannot be started {locked} ok={title.Contains(name) && title.Contains("beschädigt") && says.Contains("beschädigt") && isBack && title2.Contains("beschädigt") && why.Contains("world_config.json") && locked}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] save49 failed: {e}");
            GD.Print("[auto] save49: exception ok=False");
        }
        finally
        {
            SaveSystem.TestBreakPart = null;
            _saveFailed.PickFolder = null;
            if (_saveFailed.IsOpen) AnswerLeave(SaveFailedDialog.Choice.Discard, null);
            if (block != null && Directory.Exists(block)) Directory.Delete(block);
            await WaitUntil(() => !Leaving, 30);
            if (_state != State.Menu) EnterMenu();
            await WaitSaved();
            if (moved != null) SaveSystem.DeleteWorld(moved);
            if (lost != null) SaveSystem.DeleteWorld(lost);
            if (Directory.Exists(outside)) Directory.Delete(outside, true);
            if (folder != null)
            {
                LoadWorld(SaveSystem.ListWorlds().First(s => s.FolderPath == folder));
                await WaitUntil(() => _state == State.Playing, 90);
                await Wait(0.5);
                GD.Print($"[auto] save49: back in the tour world ok={_state == State.Playing && _save?.FolderPath == folder}");
            }
        }
    }

    async Task<bool> WaitUntilTrue(Func<bool> done, double seconds)
    {
        await WaitUntil(done, seconds);
        return done();
    }
}
