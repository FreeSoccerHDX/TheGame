using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.45 (agent A): seven ages in the research window and the build menu, and worlds of older versions. Tour step "ages45".
public partial class Main
{
    /// <summary>
    /// Tour step "ages45" (alone after workers, village): (1) at the last age every age has its tab inside the research
    /// window, also at 1280×720 with a bigger UI; (2) at every age the build menu shows the next age greyed and nothing
    /// later; (3) a world of save format 1 is listed with the reason, "Spielen" is off, loading it is refused with the
    /// message and no file of it changes; then the tour world is loaded again. Prints "[auto] ages45: … ok=…".
    /// </summary>
    async Task TourAges45(string dir)
    {
        if (_save == null || _session?.Tech == null || _authority == null)
        {
            GD.Print("[auto] ages45: setup ok=False");
            return;
        }
        int team = VillageRules.LocalTeam;
        string folder = _save.FolderPath, age0 = _session.Tech.Team(team).Age;
        var ages = TechDatabase.Ages;
        async Task SetAge(string id)
        {
            _session.Tech.Team(team).Age = id;
            _session.Tech.Raise(team);
            await Frames(3);
            if (_hud.GetNodeOrNull<AgeAnnouncement>("AgeAnnouncement") is { } banner) banner.Dismiss(); // the "Neues Zeitalter" banner (screenshots)
        }
        SaveInfo old = null;
        var layout0 = (Size: GetWindow().Size, Scale: GameSettings.Current.UiScale, Name: "before");
        try
        {
            // 1) Research window: a tab per age, all inside the window.
            var w = ResearchWindow.Ensure(_hud, _session);
            await SetAge(ages[^1].Id);
            bool tabsOk = true;
            string text = "";
            foreach (var l in Layouts38)
            {
                await SetLayout38(l);
                w.Open();
                w.ShowAge(ages.Count - 1);
                await Frames(5);
                var panel = w.PanelRect;
                var screen = GetViewport().GetVisibleRect();
                bool inside = ages.All(a => w.TabRect(a.Id) is { Size.X: > 0 } r && panel.Encloses(r)) && screen.Encloses(panel);
                tabsOk &= inside;
                text += $" {l.Name}={inside}";
                await Shot(dir, "ages45_research_" + l.Name);
                w.Close();
            }
            // 0.46: the trees of the late ages in the Labor and the Schule on the smallest layout (every node inside, texts not cut).
            await SetLayout38(Layouts38.First(l => l.Name == "1280x720_ui125"));
            foreach (var place in new[] { "building.laboratory", "building.school" })
            {
                w.OpenFor(place);
                foreach (var age in ages.Skip(6))
                {
                    w.ShowAge(age.Index);
                    await Frames(4);
                    await Shot(dir, $"ages45_{place[9..]}_{age.Index + 1}");
                }
                w.Close();
            }
            // The Kriegsakademie shows its ages side by side: the page scrolls, the window keeps its size and stays on the screen.
            w.OpenFor(TechRules.BuildingOf("tech.combat_drone"));
            await Frames(4);
            await Shot(dir, "ages45_academy");
            w.ShowEntry("tech.combat_drone");
            await Frames(4);
            await Shot(dir, "ages45_academy_last");
            var view45 = w.GetViewportRect().Size;
            var card45 = w.ButtonRect("tech.combat_drone");
            GD.Print($"[auto] ages45: Kriegsakademie window {w.PanelSize} on {view45}, last age scrolled in at {card45} ok={w.PanelSize.X <= view45.X - 40 && card45.Size.X > 0 && card45.Position.X > 0 && card45.End.X < view45.X - 20}");
            w.Close();
            await SetLayout38(layout0);
            GD.Print($"[auto] ages45: {ages.Count} tabs inside the research window:{text} ok={tabsOk && ages.Count >= 7}");

            // 2) Build menu: the next age grey ("ab …"), later ones hidden.
            var menu = _hud.Build;
            _tourRealGating = true;
            bool menuOk = true;
            foreach (var age in ages)
            {
                await SetAge(age.Id);
                menu.Open();
                menu.ShowCategory(age.Index < 3 ? "Produktion" : "Verteidigung");
                await Frames(3);
                foreach (var def in BuildingDatabase.All.Where(d => !string.IsNullOrEmpty(d.Age)))
                {
                    int step = TechDatabase.AgeIndex(def.Age) - age.Index;
                    bool grey = menu.CardLock(def.Id) == BuildMenuGroups.NextAgeText(TechRules.AgeName(def.Age));
                    if (menu.CardHidden(def.Id) == step > 1 && grey == (step == 1)) continue;
                    menuOk = false;
                    GD.Print($"[auto] ages45: {def.Id} at {age.Id}: hidden {menu.CardHidden(def.Id)}, lock '{menu.CardLock(def.Id)}'");
                }
                await Shot(dir, $"ages45_build_{age.Index + 1}");
                menu.Close();
            }
            GD.Print($"[auto] ages45: build menu shows only the next age, greyed, in every age ok={menuOk}");
            _tourRealGating = false;
            await SetAge(age0);

            // 3) A world of 0.44.
            old = SaveSystem.CreateWorld("Alte Welt 0.44", new WorldConfig { Seed = 45, SeedText = "45", Width = 4000, Height = 4000 });
            SaveSystem.Save(old, PlayerState.At(2000, 2000), 60);
            await WaitSaved();
            string meta = Path.Combine(old.FolderPath, "metadata.json");
            File.WriteAllText(meta, File.ReadAllText(meta).Replace($"\"schemaVersion\": {WorldFormat.Current}", "\"schemaVersion\": 1")
                .Replace($"\"gameVersion\": \"{SaveSystem.GameVersion()}\"", "\"gameVersion\": \"0.44.0\""));
            string before = FilesHash(old.FolderPath);
            SaveNow();
            EnterMenu();
            await Wait(0.5);
            _menu.ShowSinglePlayer();
            await Wait(0.3);
            var lw = _loadWorld;
            lw.SelectIndex(Enumerable.Range(0, lw.RowCount).FirstOrDefault(i => lw.RowTitle(i) == "Alte Welt 0.44"));
            await Wait(0.3);
            old = lw.SelectedSave;
            bool listed = old.Meta.SchemaVersion == 1 && !lw.PlayEnabled && lw.Message == old.FormatProblem && lw.Message.Contains("neue Welt");
            bool skipped = _menu.ContinueTarget != old.Meta.Name; // "Weiterspielen" takes the newest world that loads
            await Shot(dir, "ages45_old_world");
            LoadWorld(old); // the other ways into a world (--world, backups) end here
            bool refused = await WaitFor(() => _overlay.IsOpen && _state == State.Menu, 20) && _overlay.ShownText.Contains("älteren Spielversion (0.44.0)");
            await Wait(0.2);
            await Shot(dir, "ages45_old_world_refused");
            _overlay.Close();
            bool untouched = FilesHash(old.FolderPath) == before;
            GD.Print($"[auto] ages45: world of 0.44 listed with the reason {listed}, not continued {skipped}, loading refused {refused}, files unchanged {untouched} ok={listed && skipped && refused && untouched}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] ages45 failed: {e}");
            GD.Print("[auto] ages45: exception ok=False");
        }
        finally
        {
            _tourRealGating = false;
            if (GetWindow().Size != layout0.Size || GameSettings.Current.UiScale != layout0.Scale) await SetLayout38(layout0);
            if (_state != State.Playing)
            {
                LoadWorld(SaveSystem.ListWorlds().First(s => s.FolderPath == folder));
                await WaitUntil(() => _state == State.Playing, 60);
                await Wait(1.0);
                GD.Print($"[auto] ages45: tour world loaded again ok={_state == State.Playing && _save?.FolderPath == folder}");
            }
            else await SetAge(age0);
            if (old != null && _save?.FolderPath != old.FolderPath) SaveSystem.DeleteWorld(old); // the step's own test world
        }
    }

    /// <summary>Names and contents of every file of a folder as one hash.</summary>
    static string FilesHash(string folder)
    {
        using var all = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
        {
            all.AppendData(System.Text.Encoding.UTF8.GetBytes(Path.GetRelativePath(folder, file)));
            all.AppendData(File.ReadAllBytes(file));
        }
        return Convert.ToHexString(all.GetHashAndReset());
    }
}
