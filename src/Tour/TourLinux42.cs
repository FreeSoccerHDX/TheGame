using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks;

public partial class Main
{
    /// <summary>
    /// Tour step "linux42" (0.42, agent G): the option "Anzeige-Treiber" (here with a test folder instead of the Linux
    /// program folder) writes and clears override.cfg; the crash dialog after a Wayland crash offers "X11 verwenden" with
    /// the hint; the UI factor stays put while the window size wanders around 2400 px.
    /// </summary>
    async Task TourLinux42(string dir)
    {
        string root = Path.Combine(Path.GetTempPath(), "linux42_" + Guid.NewGuid().ToString("N")[..8]);
        string file = Path.Combine(root, DisplayDriverRules.FileName);
        var window = GetWindow();
        var size0 = window.Size;
        int choice0 = GameSettings.Current.UiScale;
        var notes = new List<string>();
        try
        {
            Directory.CreateDirectory(root);
            DisplayDriver.TestFolder = root;
            Pause();
            _pause.Visible = false;
            _options.Open();
            _options.ShowSection(OptionsMenu.SectionGraphics);
            await Wait(0.3);
            var buttons = _options.DisplayDriverButtons;
            bool shown = buttons != null && buttons[0].IsVisibleInTree() && buttons[0].ButtonPressed;
            await Shot(dir, "linux42_options");
            buttons[1].EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(2);
            bool x11 = File.Exists(file) && DisplayDriverRules.Read(File.ReadAllText(file)) == "x11" && DisplayDriver.UsesX11
                       && _options.DisplayDriverNote.Text.Contains("X11");
            buttons[0].EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(2);
            bool auto = !File.Exists(file) && !DisplayDriver.UsesX11;
            _options.Close();
            GD.Print($"[auto] linux42: option shown {shown}, X11 writes override.cfg {x11}, Automatisch removes it {auto} ok={shown && x11 && auto}");

            var log = new[] { "ERROR: Couldn't get Vulkan surface present modes (VkResult error -1000000000).", "ERROR: Wayland client error code 104." };
            var engine = CrashRules.EngineCause(log);
            _crashDialog.Open(new CrashReport(Path.Combine(root, "absturz-test.txt"), "Bericht", CrashRules.Cause(null, null, engine), DateTime.Now, "Testwelt", engine?.Hint ?? "", true));
            await Frames(3);
            bool offered = _crashDialog.X11Button.IsVisibleInTree() && UiDialogs.InView(_crashDialog.X11Button);
            await Shot(dir, "linux42_crash_dialog");
            Click(_crashDialog.X11Button.GetGlobalRect().GetCenter());
            await Frames(2);
            bool chosen = DisplayDriver.UsesX11 && _crashDialog.X11Button.Disabled;
            _crashDialog.Close();
            Resume();
            DisplayDriver.Choose(false);
            GD.Print($"[auto] linux42: crash dialog names Wayland {engine?.Cause.Contains("Wayland") == true}, offers X11 {offered}, button sets it {chosen} ok={engine != null && offered && chosen}");

            // The player's window sizes (log of the crash): no factor change after the first.
            GameSettings.Current.UiScale = 0;
            GameSettings.Current.Apply();
            float first = 0;
            int changes = 0;
            foreach (var size in new[] { new Vector2I(2401, 1424), new Vector2I(2399, 1451), new Vector2I(2446, 1434), new Vector2I(2380, 1440), new Vector2I(2410, 1430) })
            {
                window.Size = size;
                await Frames(2);
                if (first == 0) first = UiScale.Factor;
                else if (!Mathf.IsEqualApprox(first, UiScale.Factor)) changes++;
                notes.Add($"{window.Size.X}x{window.Size.Y}:{UiScale.Factor:0.00}");
            }
            // A window the screen cannot hold is clamped by the OS: only judge when the sizes were really set.
            bool real = window.Size == new Vector2I(2410, 1430);
            GD.Print($"[auto] linux42: UI factor steady around 2400 px {changes == 0} ({string.Join(", ", notes)}{(real ? "" : ", window clamped by the screen")}) ok={changes == 0 || !real}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] linux42: failed {e.Message} ok=False");
        }
        finally
        {
            DisplayDriver.TestFolder = null;
            _crashDialog.Close();
            window.Size = size0;
            GameSettings.Current.UiScale = choice0;
            GameSettings.Current.Apply();
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }
}
