using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;

namespace Gnomeworks;

// Automated tour (--shots): 0.13 world list and server list in the main menu.
public partial class Main
{
    /// <summary>
    /// Saves, goes to the main menu and checks the Einzelspieler page: the saved worlds are
    /// listed next to the buttons (a second world is created for it), a selected world shows its
    /// details and map, renaming works (and refuses a duplicate) and survives a reread, deleting
    /// asks first and removes the folder. Then the Mehrspieler page: a server is added, shown
    /// with details, renamed in place and removed again. Screenshots of both pages at 1600×900
    /// and 1024×600 ("menus_*"). The skin editor opens from the menu and its look is worn in the game. Finally the tour world is loaded again. Prints "[auto] menus: … ok=…".
    /// </summary>
    async Task TourMenus(string dir)
    {
        if (_save == null || _state != State.Playing)
        {
            GD.Print("[auto] menus: setup ok=False (no single-player game)");
            return;
        }
        string folder = _save.FolderPath;
        string original = _save.Meta.Name;
        var window = GetWindow();
        var oldSize = window.Size;
        var lw = _loadWorld;
        try
        {
            SaveNow();
            var extra = SaveSystem.CreateWorld("Zweite Testwelt " + DateTime.Now.ToString("HHmmss"), new WorldConfig { Seed = 77, SeedText = "77", Width = 10000, Height = 10000 });
            EnterMenu();
            await Wait(0.5);
            _menu.ShowSinglePlayer();
            await Wait(0.3);
            int ownIndex = Enumerable.Range(0, lw.RowCount).FirstOrDefault(i => lw.RowTitle(i).StartsWith(original, StringComparison.Ordinal));
            lw.SelectIndex(ownIndex);
            await WaitUntil(() => lw.ThumbnailReady, 15);
            await Wait(0.3);
            var frame = lw.FrameRect;
            bool rightOfButtons = frame.Position.X > 96 + 360;
            bool listOk = _menu.IsSinglePlayerPage && lw.Visible && lw.RowCount >= 2 && lw.DetailsShown
                          && lw.SelectedSave?.FolderPath == folder && lw.DetailName == original && rightOfButtons;
            GD.Print($"[auto] menus: world list {lw.RowCount} rows, selected '{lw.DetailName}', details [{lw.DetailText}], map {lw.ThumbnailReady}, panel x {frame.Position.X:0} w {frame.Size.X:0} ok={listOk && lw.ThumbnailReady}");
            await Shot(dir, "menus_welten");

            // Rename round trip (and a duplicate is refused).
            string newName = "Umbenannte Testwelt";
            string dup = lw.RenameSelected(extra.Meta.Name);
            string r1 = lw.RenameSelected(newName);
            var reread = SaveSystem.ListWorlds().FirstOrDefault(s => s.FolderPath == folder);
            bool renamed = r1 == "" && reread?.Meta.Name == newName && lw.RowTitle(ownIndex) == newName && SaveSystem.FindWorld(newName)?.FolderPath == folder;
            await Wait(0.2);
            await Shot(dir, "menus_umbenannt");
            string r2 = lw.RenameSelected(original);
            reread = SaveSystem.ListWorlds().FirstOrDefault(s => s.FolderPath == folder);
            bool back = r2 == "" && reread?.Meta.Name == original && File.Exists(Path.Combine(folder, "players", "local.json"));
            GD.Print($"[auto] menus: rename '{original}' -> '{newName}' {renamed}, duplicate refused '{dup}', back {back} ok={renamed && back && dup.Length > 0}");

            // Delete with confirmation (the extra world).
            int extraIndex = Enumerable.Range(0, lw.RowCount).FirstOrDefault(i => lw.RowTitle(i) == extra.Meta.Name);
            lw.SelectIndex(extraIndex);
            int rowsBefore = lw.RowCount;
            lw.AskDeleteSelected();
            await Wait(0.2);
            bool asked = lw.ConfirmOpen && Directory.Exists(extra.FolderPath);
            await Shot(dir, "menus_loeschen");
            lw.ConfirmDelete();
            await Wait(0.2);
            bool deleted = !Directory.Exists(extra.FolderPath) && lw.RowCount == rowsBefore - 1 && !lw.ConfirmOpen;
            GD.Print($"[auto] menus: delete asks first {asked}, deleted {deleted} ({rowsBefore} -> {lw.RowCount} rows) ok={asked && deleted}");

            // Small window (UI scale Auto shrinks the UI, so the layout stays side by side): everything on screen.
            window.Size = new Vector2I(1024, 600);
            await Wait(0.6);
            var view = GetViewport().GetVisibleRect();
            frame = lw.FrameRect;
            bool fits = view.Encloses(frame) && lw.DetailsRect.Position.Y > frame.Position.Y + 60;
            GD.Print($"[auto] menus: 1024×600 world list fits {fits} (visible {view.Size.X:0}×{view.Size.Y:0}, panel {frame.Position.X:0},{frame.Position.Y:0} {frame.Size.X:0}×{frame.Size.Y:0}) ok={fits}");
            await Shot(dir, "menus_welten_1024");

            // Mehrspieler page: add a server, details, rename in place, remove.
            _menu.HandleCancel();
            await Wait(0.2);
            bool topAgain = !_menu.IsSinglePlayerPage && !lw.Visible;
            _menu.ShowMultiplayer();
            await Wait(0.3);
            int before = _mp.RowCount;
            _mp.OpenAddForm();
            _mp.FillForm("Testserver", "127.0.0.1:7777");
            _mp.SubmitForm();
            await Wait(0.3);
            int idx = _mp.SelectedIndex;
            bool added = _mp.RowCount == before + 1 && idx == before && _mp.DetailsShown && _mp.DetailTitle == "Testserver" && !_mp.OverlayOpen;
            await Shot(dir, "menus_server_1024");
            window.Size = oldSize;
            await Wait(0.6);
            await Shot(dir, "menus_server");
            _mp.FillDetails("Testserver Zwei", "127.0.0.1:7777");
            _mp.SaveDetails();
            await Wait(0.2);
            bool edited = GameSettings.Current.Servers[idx].Name == "Testserver Zwei" && _mp.RowTitle(idx) == "Testserver Zwei";
            _mp.AskRemoveSelected();
            _mp.ConfirmRemove();
            await Wait(0.2);
            bool removed = _mp.RowCount == before && GameSettings.Current.Servers.All(s => s.Name != "Testserver Zwei");
            GD.Print($"[auto] menus: server list back-to-top {topAgain}, added {added} [{_mp.DetailText}], edited {edited}, removed {removed} ok={topAgain && added && edited && removed}");
            _menu.HandleCancel(); // Esc: back to the top level
            await Wait(0.2);
            bool mpClosed = !_menu.IsMultiplayerPage && !_mp.Visible;

            // "Held gestalten": opened with the real button; cancel keeps the look, apply stores it and the hero wears it.
            string lookBefore = GameSettings.Current.Skin;
            var skins = GetTree().Root.FindChildren("SkinEditor", "Control", true, false).OfType<UI.SkinEditor>().Single();
            void PressSkins() => _menu.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == "Held gestalten").EmitSignal(BaseButton.SignalName.Pressed);
            PressSkins();
            await Wait(0.5);
            bool skinsOpen = skins.Visible && !_menu.Visible;
            skins.PressCostume(1);
            await Wait(0.5);
            await Shot(dir, "menus_held");
            skins.Cancel(); // 0.49: asks first, the look was changed
            bool asksLook = skins.AsksDiscard && skins.Visible;
            skins.Discard();
            bool kept = asksLook && !skins.Visible && _menu.Visible && GameSettings.Current.Skin == lookBefore;
            PressSkins();
            skins.PressCostume(1);
            skins.Apply();
            var wizard = Net.HeroSkin.Costumes[1].Skin;
            bool stored = !skins.Visible && _menu.Visible && GameSettings.Current.Skin == wizard.Code;
            GD.Print($"[auto] menus: skin editor opened {skinsOpen}, cancel keeps the look {kept}, apply stores it {stored} ok={skinsOpen && kept && stored}");

            // Play the tour world again from the list.
            _menu.ShowSinglePlayer();
            await Wait(0.3);
            lw.SelectIndex(Enumerable.Range(0, lw.RowCount).FirstOrDefault(i => lw.RowTitle(i) == original));
            lw.LoadSelected();
            await WaitUntil(() => _state == State.Playing, 60);
            await Wait(1.0);
            bool loaded = _state == State.Playing && _save?.FolderPath == folder && _save.Meta.Name == original;
            bool worn = _world?.Player?.HeroModel?.Skin.Equals(wizard) == true;
            GD.Print($"[auto] menus: the hero wears the new look ok={worn}");
            await Shot(dir, "menus_held_im_spiel");
            GameSettings.Current.Skin = lookBefore;
            _world?.Player?.HeroModel?.SetSkin(Net.HeroSkin.Parse(lookBefore));
            GD.Print($"[auto] menus: esc closes server list {mpClosed}, world loaded again {loaded} ok={mpClosed && loaded}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] menus failed: {e}");
            GD.Print("[auto] menus: exception ok=False");
        }
        finally
        {
            window.Size = oldSize;
        }
    }
}
