using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.49: leaving a world (main menu, quit, closing the window) is one flow behind a screen that keeps drawing:
//   save → backup → menu or end.
// The world stays in memory until its save is complete on disk. When the save failed or left a part out, the player
// decides (SaveFailedDialog): try again, another place, leave without saving, back into the game. A quit nobody can
// answer (Ctrl+C, logout: MainSignals.cs) logs the problem and ends.
public partial class Main
{
    enum LeaveTarget { Menu, Quit }

    sealed class LeaveRun
    {
        public LeaveTarget Target;
        public State Back;
        /// <summary>Somebody is there to answer.</summary>
        public bool Ask;
    }

    LeaveRun _leave;
    SaveFailedDialog _saveFailed;
    /// <summary>When this world was last completely on disk (null = not since it was loaded).</summary>
    DateTime? _lastGoodSave;
    WorldGenerator _menuGenerator;

    /// <summary>A world is being left: saving, asking or clearing up.</summary>
    bool Leaving => _leave != null;

    void SetupLeave(Control root)
    {
        root.AddChild(_saveFailed = new SaveFailedDialog()); // over the loading screen
    }

    /// <summary>The running world belongs to this game and would be lost without a save.</summary>
    bool OwnsRunningWorld => _save != null && _world != null && _net != NetMode.Client && _state is State.Playing or State.Paused or State.Leaving;

    /// <summary>"Hauptmenü", "Speichern und beenden", closing the window. <paramref name="ask"/> false = nobody can answer.</summary>
    void LeaveWorld(LeaveTarget target, bool ask = true)
    {
        if (_leave != null)
        {
            if (target == LeaveTarget.Quit) _leave.Target = target; // the window is closed on the way to the menu
            if (!ask) _leave.Ask = false;
            if (!ask && _saveFailed.IsOpen) AnswerLeave(SaveFailedDialog.Choice.Discard, null);
            return;
        }
        if (!OwnsRunningWorld)
        {
            if (target == LeaveTarget.Menu) EnterMenu();
            else
            {
                StopNetwork();
                QuitWhenSaved();
            }
            return;
        }
        _leave = new LeaveRun { Target = target, Back = _state, Ask = ask };
        _ = RunLeave(_leave);
    }

    async Task RunLeave(LeaveRun run)
    {
        try
        {
            _state = State.Leaving; // no more ticks: what is saved is what the player saw last
            _world.InputEnabled = false;
            _pause.Visible = false;
            GetViewport().GuiReleaseFocus();
            _loading.Begin(_worldName, "", "Speichere Welt …", title: "Welt wird gespeichert");
            await Frames(2);
            bool saved = false;
            var result = await SaveAndWait();
            while (true)
            {
                saved = result.Complete;
                if (saved) break;
                if (!run.Ask)
                {
                    GD.PushError($"[save] '{_worldName}' left without a complete save: {result.Problem}");
                    break;
                }
                var (choice, folder) = await AskSaveFailed(result, run);
                GD.Print($"[save] save failed, the player chose {choice}{(folder != null ? " " + folder : "")}");
                if (choice == SaveFailedDialog.Choice.Back)
                {
                    BackIntoGame(run);
                    return;
                }
                if (choice == SaveFailedDialog.Choice.Discard) break;
                _loading.Begin(_worldName, "", "Speichere Welt …", title: "Welt wird gespeichert");
                await Frames(2);
                result = choice == SaveFailedDialog.Choice.Elsewhere ? await SaveElsewhereAndWait(folder) : await SaveAndWait();
                if (result.Complete && choice == SaveFailedDialog.Choice.Elsewhere)
                {
                    SaveSystem.DropUnsavedPlayers(_save);
                    break; // a complete copy; the old folder cannot be written, so no backup there
                }
            }
            if (saved)
            {
                _loading.SetProgress(0.5f, "Lege Sicherung an …");
                string problem = null;
                bool done = false;
                MakeBackup(WorldBackups.Shutdown, (text, failed) =>
                {
                    problem = failed ? text : null;
                    done = true;
                });
                while (!done) await Frames(1);
                if (problem != null) _saveIndicator?.ShowNotice(problem); // the world itself is safe
            }
            else SaveSystem.DropUnsavedPlayers(_save);
            if (run.Target == LeaveTarget.Quit)
            {
                _loading.SetProgress(1f, "Wird beendet …");
                StopNetwork();
                QuitWhenSaved();
                return;
            }
            await LeaveToMenu();
            _leave = null;
            if (run.Target == LeaveTarget.Quit) QuitWhenSaved(); // closed meanwhile
        }
        catch (Exception e)
        {
            GD.PushError($"[save] leaving failed: {e}");
            _leave = null;
            if (_state != State.Leaving) return;
            BackIntoGame(run);
            SaveFailed(e.Message);
        }
    }

    void BackIntoGame(LeaveRun run)
    {
        _leave = null;
        _loading.Visible = false;
        _state = run.Back;
        if (_state == State.Paused) _pause.Open();
        else _world.InputEnabled = !_overlay.IsOpen;
    }

    /// <summary>The menu's landscape and world list are prepared off the main thread, then the picture changes behind the screen.</summary>
    async Task LeaveToMenu()
    {
        _loading.SetProgress(0.7f, "Kehre ins Hauptmenü zurück …");
        await Frames(1);
        StopNetwork();
        var job = Task.Run(() =>
        {
            MenuGenerator();
            return SaveSystem.ListWorlds();
        });
        while (!job.IsCompleted) await Frames(1);
        if (job.IsFaulted) GD.PushWarning($"[save] world list: {job.Exception?.InnerException?.Message}");
        await EnterMenuBehindScreen(job.IsCompletedSuccessfully ? job.Result : new List<SaveInfo>());
    }

    /// <summary>The small world behind the menu: always the same, made once (the first start searches its spawn).</summary>
    WorldGenerator MenuGenerator()
    {
        if (_menuGenerator is { } known) return known;
        var gen = new WorldGenerator(DemoSeed, 10000, 10000);
        gen.FindSpawn();
        return _menuGenerator = gen;
    }

    // ---------------------------------------------------------------- saving with an answer

    /// <summary>Saves now and waits (frames go on) until the world and the guests' files are on disk or failed.</summary>
    async Task<SaveResult> SaveAndWait()
    {
        SaveResult result = null;
        if (!SaveNow(quiet: true, r => result = r)) return result ?? new SaveResult { Ok = false };
        while (result == null || SaveSystem.Writing) await Frames(1);
        SaveSystem.WaitForWrites("leave"); // the last completions (guests)
        if (result.Complete && SaveSystem.HasUnsavedPlayers(_save)) return new SaveResult { Ok = true, Missing = { "players" } };
        return result;
    }

    async Task<SaveResult> SaveElsewhereAndWait(string folder)
    {
        try
        {
            SaveResult result = null;
            double play = _unsavedPlay;
            _unsavedPlay = 0; // counted in the captured metadata
            SaveSystem.SaveElsewhere(_save, _world.CaptureState(), play, _session, folder, (r, _) => result = r);
            while (result == null) await Frames(1);
            return result;
        }
        catch (Exception e)
        {
            GD.PushWarning($"[save] another place '{folder}': {e}");
            return new SaveResult { Ok = false, Error = SaveProblems.Text(e) };
        }
    }

    TaskCompletionSource<(SaveFailedDialog.Choice, string)> _leaveAnswer;

    Task<(SaveFailedDialog.Choice Choice, string Folder)> AskSaveFailed(SaveResult result, LeaveRun run)
    {
        _leaveAnswer = new TaskCompletionSource<(SaveFailedDialog.Choice, string)>();
        _saveFailed.Chosen -= AnswerLeave;
        _saveFailed.Chosen += AnswerLeave;
        _saveIndicator?.ClearNotice(); // the dialog says it
        _saveFailed.Open(result.Problem, LossText(result.Ok, _lastGoodSave is { } t ? DateTime.UtcNow - t : null), run.Target == LeaveTarget.Quit);
        return _leaveAnswer.Task;
    }

    void AnswerLeave(SaveFailedDialog.Choice choice, string folder)
    {
        _saveFailed.Visible = false;
        _leaveAnswer?.TrySetResult((choice, folder));
    }

    /// <summary>What leaving without a save would cost, in whole sentences.</summary>
    static string LossText(bool restSaved, TimeSpan? since)
    {
        if (restSaved) return "Alles andere ist gespeichert. Wenn du jetzt gehst, fehlt nur das.";
        if (since is not { } s) return "Seit dem Laden der Welt wurde noch nicht gespeichert. Ohne Speichern geht alles aus dieser Sitzung verloren.";
        int minutes = (int)s.TotalMinutes;
        return minutes switch
        {
            <= 0 => "Zuletzt wurde vor weniger als einer Minute gespeichert. Ohne Speichern geht alles danach verloren.",
            1 => "Zuletzt wurde vor einer Minute gespeichert. Ohne Speichern geht alles danach verloren.",
            _ => $"Zuletzt wurde vor {minutes} Minuten gespeichert. Ohne Speichern geht alles danach verloren.",
        };
    }
}
