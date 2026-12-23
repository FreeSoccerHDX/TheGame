using System;
using System.IO;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.49: --self-check=DIR, the release check of the shipped build (tools/check_release.ps1, docs/TESTING.md). The tour is not in
// that build, so the game itself walks the way a player takes first: menu, licences, update page, new world, save, back to
// the menu, load. It needs its own --saves and --settings, never touches the player's worlds, writes pictures and
// "[check] … ok=…" lines and ends with exit code 0 or 1.
public partial class Main
{
    async Task RunSelfCheck49(string dir)
    {
        int bad = 0;
        void Note(string what, bool ok, string detail = "")
        {
            if (!ok) bad++;
            GD.Print($"[check] {what} ok={ok}{(detail.Length > 0 ? $" ({detail})" : "")}");
        }
        if (string.IsNullOrEmpty(_args.Get("saves")) || string.IsNullOrEmpty(_args.Get("settings")) || string.IsNullOrEmpty(dir))
        {
            GD.PrintErr("[check] --self-check=DIR needs --saves=DIR and --settings=FILE of its own ok=False");
            GetTree().Quit(2);
            return;
        }
        try
        {
            Directory.CreateDirectory(dir);
            async Task Picture(string name)
            {
                await Frames(3);
                if (DisplayServer.GetName() != "headless") GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
            }
            await Wait(4);
#if GW_PLAYER
            const bool player = true;
#else
            const bool player = false;
#endif
            Note("build", ModLoader.Mods.Count == 0 && _menu.Visible, $"version {SaveSystem.GameVersion()}, player build {player}, exported {!OS.HasFeature("editor")}, mods {ModLoader.Mods.Count}");
            await Picture("check_menu");
            _menu.Visible = false;
            _credits.Open();
            Note("licences", _credits.Visible && _credits.TextLength > 5000, $"{_credits.TextLength} characters");
            await Picture("check_credits");
            _credits.Close();
            CreateWorld(new NewWorldRequest("Prüfwelt", "4242", 4000, 4000));
            bool started = await WaitFor(() => _state == State.Playing, 120);
            await Wait(6);
            Note("new world", started && InGame);
            await Picture("check_world");
            bool saved = SaveNow();
            await WaitSaved();
            var save = SaveSystem.FindWorld("Prüfwelt");
            Note("save", saved && save != null && save.FormatProblem == null);
            EnterMenu();
            await Wait(1);
            if (save != null) LoadWorld(save);
            bool loaded = await WaitFor(() => _state == State.Playing, 120);
            await Wait(2);
            Note("load", loaded && InGame);
            await Picture("check_loaded");
        }
        catch (Exception e)
        {
            Note("run", false, $"{e.GetType().Name}: {e.Message}");
        }
        GD.Print($"[check] done, failures {bad} ok={bad == 0}");
        QuitWhenSaved(bad == 0 ? 0 : 1);
    }
}
