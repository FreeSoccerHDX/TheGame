using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.UI;

namespace ModularSandbox;

// Automated tour (--shots): 0.18 mod manager, dependencies and data check (roadmap stage 44).
public partial class Main
{
    /// <summary>
    /// The tour world got its own mod selection when it was created. In the main menu the test mods
    /// of tools/testmods are added and the mod manager is opened with the "Mods" button: statuses
    /// (chain aktiv, rival Fehler with the conflict, broken manifest Fehler with its line, data warnings),
    /// the dependency tree, switching the base off (the add-on fails with file and line), reordering
    /// (dependencies win), cancel keeps the profile. "Neue Welt" → "Mods wählen …" edits the new
    /// world's mods. Then the tour world's own selection switches the example mod off: loading the world
    /// reloads the game data without it and the world keeps running (its stone bench stays in the save);
    /// switching it on again brings everything back. Prints "[auto] modmanager: … ok=…", screenshots "modmanager_*".
    /// </summary>
    async Task TourModManager(string dir)
    {
        if (_save == null || _state != State.Playing)
        {
            GD.Print("[auto] modmanager: setup ok=False (no single-player game)");
            return;
        }
        string folder = _save.FolderPath;
        var mm = ModsUi.Manager;
        try
        {
            // ---- the world's own selection (written when the tour world was created)
            var own = ModLoader.WorldSelection(_save);
            bool worldFile = own != null && !own.NewModsEnabled && own.Find("example")?.Enabled == true;
            GD.Print($"[auto] modmanager: world selection ok={worldFile} (mods.json: {(own == null ? "none" : string.Join(", ", own.Mods.Select(m => $"{m.Id}={(m.Enabled ? "an" : "aus")}")))}; scope {ModLoader.ActiveScope}; order {ModLoader.Resolution.OrderText})");
            int benches = _session.Buildings.All.Count(b => b.Def == "building.stone_bench");
            string profileBefore = ModLoader.Profile.ToJson();

            SaveNow();
            EnterMenu();
            await Wait(0.5);

            // ---- test mods, opened with the real "Mods" button of the main menu
            ModLoader.ClearTestFolders(); // only this step's test mods (tools/testmods) in the list
            int added = ModLoader.AddTestFolder(ProjectSettings.GlobalizePath("res://tools/testmods"));
            _menu.ShowTop();
            var modsButton = _menu.FindChildren("*", "Button", true, false).OfType<Button>().FirstOrDefault(b => b.Text == "Mods");
            modsButton?.EmitSignal(BaseButton.SignalName.Pressed);
            await Wait(0.4);
            bool open = mm != null && mm.Visible && !_menu.Visible && mm.HasOpenFolderButton && mm.RowCount >= 6 && mm.ScopeText.StartsWith("Standard");
            string St(string id) => mm.RowStatus(id) ?? "-";
            bool statuses = St("example") == "aktiv" && St("test.chain.base") == "aktiv" && St("test.chain.addon") == "aktiv" && St("test.rival") == "Fehler"
                            && St("broken_json") == "Fehler" && St("test.broken.data").StartsWith("aktiv · ");
            bool order = mm.OrderText == "Ladereihenfolge: example → test.broken.data → test.chain.base → test.chain.addon";
            GD.Print($"[auto] modmanager: list ok={open && statuses && order && added == 5} (button {modsButton != null}, {mm?.RowCount} rows, test mods {added}, scope '{mm?.ScopeText}'; " +
                     $"example {St("example")}, base {St("test.chain.base")}, addon {St("test.chain.addon")}, rival {St("test.rival")}, broken {St("broken_json")}, data {St("test.broken.data")}; {mm?.OrderText})");

            mm.Select("test.chain.addon");
            await Wait(0.2);
            bool tree = mm.TreeText.Contains("benötigt test.chain.base ^1.2 – 1.2.0 aktiv") && mm.TreeText.Contains("optional example >=1.0") && mm.DetailText.Contains("Autor Testteam");
            GD.Print($"[auto] modmanager: details ok={tree} ({mm.DetailText.Replace("\n", " ")} | tree {mm.TreeText} | {mm.MessagesText})");
            await Shot(dir, "modmanager_liste");

            mm.Select("test.rival");
            bool conflict = mm.MessagesText.Contains("Konflikt: verträgt sich nicht mit „Kette: Basis“ (test.chain.base) 1.2.0") && mm.MessagesText.Contains("mod.json:");
            mm.Select("broken_json");
            bool broken = mm.MessagesText.Contains("mod.json ist kein gültiges JSON (Zeile 4") && mm.MessagesText.Contains("[mod.json:4]");
            mm.Select("test.broken.data");
            bool data = mm.MessagesText.Contains("„item.unobtainium“") && mm.MessagesText.Contains("[data/recipes.json:5]") && mm.MessagesText.Contains("ohne Pflichtfeld „name“");
            await Wait(0.2);
            await Shot(dir, "modmanager_pruefung");
            GD.Print($"[auto] modmanager: messages ok={conflict && broken && data} (conflict {conflict}, broken manifest {broken}, data check {data}: {mm.MessagesText})");

            // ---- the base off: the add-on fails, the rival may load; then reorder
            mm.SetEnabled("test.chain.base", false);
            mm.Select("test.chain.addon");
            await Wait(0.2);
            bool cascade = St("test.chain.addon") == "Fehler" && St("test.rival") == "aktiv" && St("test.chain.base") == "deaktiviert"
                           && mm.MessagesText.Contains("Abhängigkeit „Kette: Basis“ (test.chain.base) ist deaktiviert  [mod.json:8]");
            await Shot(dir, "modmanager_abhaengigkeit");
            mm.SetEnabled("test.chain.base", true);
            mm.SetEnabled("test.rival", false);
            mm.Move("test.chain.addon", -1); // above its base: the dependency still wins
            string order1 = mm.OrderText;
            mm.Move("test.broken.data", +1);
            string order2 = mm.OrderText;
            bool reorder = order1 == "Ladereihenfolge: example → test.broken.data → test.chain.base → test.chain.addon"
                           && order2 == "Ladereihenfolge: example → test.chain.base → test.broken.data → test.chain.addon";
            GD.Print($"[auto] modmanager: switch and reorder ok={cascade && reorder} (cascade {cascade}, addon {St("test.chain.addon")}, rival {St("test.rival")}; {order1} | {order2})");
            mm.Cancel();
            await Wait(0.2);
            bool cancelled = !mm.Visible && _menu.Visible && ModLoader.Profile.ToJson() == profileBefore;

            // ---- "Neue Welt" → "Mods wählen …"
            _menu.Visible = false;
            _newWorld.Open("Modwelt");
            await Wait(0.2);
            string before = _newWorld.ModsText;
            _newWorld.FindChild("ChooseMods", true, false)?.EmitSignal(BaseButton.SignalName.Pressed);
            await Wait(0.3);
            bool newScope = mm.Visible && mm.ScopeText == "Neue Welt" && !_newWorld.Visible;
            mm.SetEnabled("example", false);
            mm.SetEnabled("test.chain.base", false);
            mm.SetEnabled("test.broken.data", false);
            mm.SetEnabled("test.chain.addon", false);
            await Wait(0.2);
            await Shot(dir, "modmanager_neue_welt");
            mm.Apply();
            await Wait(0.2);
            string after = _newWorld.ModsText;
            bool newWorldOk = newScope && _newWorld.Visible && after.StartsWith("Eigene Auswahl · 1 aktiv") && !after.Contains("Beispiel-Mod") && before.Contains("Beispiel-Mod")
                              && _newWorld.Mods?.Find("example")?.Enabled == false;
            await Shot(dir, "modmanager_neue_welt_dialog");
            ShowMenuPanel();
            ModLoader.ClearTestFolders();
            GD.Print($"[auto] modmanager: cancel and new world ok={cancelled && newWorldOk} (cancel keeps profile {cancelled}; new world '{before}' -> '{after}')");

            // ---- this world without the example mod: data reloaded, the world keeps running
            _menu.ShowTop();
            modsButton?.EmitSignal(BaseButton.SignalName.Pressed);
            await Wait(0.3);
            int scope = mm.ScopeIndexOf(folder);
            mm.SelectScope(scope);
            mm.SetEnabled("example", false);
            mm.Apply();
            int reloads = ModLoader.Reloads;
            LoadWorld(SaveSystem.ListWorlds().First(s => s.FolderPath == folder));
            await WaitUntil(() => _state == State.Playing, 60);
            await Wait(2.5);
            bool without = _state == State.Playing && ModLoader.Reloads == reloads + 1 && ItemDatabase.Get("item.stone_slab") == null && BuildingDatabase.Get("building.stone_bench") == null
                           && !ModRegistry.Active.Any(m => m.Id == "example") && _session.Buildings.All.Count(b => b.Def == "building.stone_bench") == benches;
            GD.Print($"[auto] modmanager: world without mod ok={without} (scope {scope}, reloads {reloads} -> {ModLoader.Reloads}, active {ModRules.ListText(ModRegistry.Active)}, slab def {ItemDatabase.Get("item.stone_slab") != null}, benches kept {benches}, state {_state})");
            await Shot(dir, "modmanager_welt_ohne_mod");

            // ---- switched on again: back to the old data
            SaveNow(quiet: true);
            var sel = ModLoader.WorldSelection(_save);
            sel.Set("example", true);
            ModLoader.SaveWorldSelection(_save, sel);
            EnterMenu();
            await Wait(0.3);
            LoadWorld(SaveSystem.ListWorlds().First(s => s.FolderPath == folder));
            await WaitUntil(() => _state == State.Playing, 60);
            await Wait(1.0);
            bool back = _state == State.Playing && ItemDatabase.Get("item.stone_slab") != null && BuildingDatabase.Get("building.stone_bench") != null
                        && ModRegistry.Active.Any(m => m.Id == "example") && ModsUi.MenuLabel?.Text == ModLoader.Summary;
            GD.Print($"[auto] modmanager: mod back ok={back} (active {ModRules.ListText(ModRegistry.Active)}, reloads {ModLoader.Reloads}, menu '{ModsUi.MenuLabel?.Text}')");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] modmanager failed: {e}");
            GD.Print("[auto] modmanager: exception ok=False");
        }
        finally
        {
            ModLoader.ClearTestFolders();
        }
    }
}
