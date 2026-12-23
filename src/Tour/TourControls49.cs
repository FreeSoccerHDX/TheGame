using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.49 package "Steuerung und Optionen", tour step "controls49": keys in the running game (defaults, F1 and the mouse,
// camera keys, look-away), full screen and background, the options pages with their defaults, map colours, small windows.
public partial class Main
{
    async Task TourControls49(string dir)
    {
        if (_session == null || _world?.Player == null || _authority == null)
        {
            GD.Print("[auto] controls49: SKIPPED (no session) ok=False");
            return;
        }
        var s = GameSettings.Current;
        string before = System.Text.Json.JsonSerializer.Serialize(s);
        var window = GetWindow();
        var size0 = window.Size;
        try
        {
            CloseWindows49();
            await Keys49(dir);
            await Background49(dir);
            await Colors49(dir);
            await Options49(dir);
            await SmallWindow49(dir);
        }
        finally
        {
            _window.Background = false;
            _onboardTest = false;
            _options.Visible = false;
            WikiWindow.Find(_hud)?.Close();
            var old = System.Text.Json.JsonSerializer.Deserialize<GameSettings>(before);
            foreach (var p in typeof(GameSettings).GetProperties().Where(p => p.CanWrite && p.CanRead && p.GetMethod is { IsStatic: false })) p.SetValue(s, p.GetValue(old));
            s.Apply();
            s.Save();
            window.Size = size0;
            UiScale.Refresh();
            await Wait(0.4);
        }
    }

    // ---------------------------------------------------------------- 1) keys and camera

    async Task Keys49(string dir)
    {
        var rig = _world.Rig;
        // The names in the defaults are the ones Godot gives back: else a default would never be found again.
        var wrong = InputSetup.Actions.Where(a => !InputSetup.CurrentBindings(a.Name).SequenceEqual(InputSetup.DefaultBindings(a.Name))).Select(a => a.Name).ToList();
        GD.Print($"[auto] controls49: default keys as bound: {InputSetup.Actions.Count - wrong.Count}/{InputSetup.Actions.Count} [{string.Join(",", wrong)}] ok={wrong.Count == 0}");

        // F1 opens the help and frees the mouse in first person.
        PressKey(Key.F1);
        await Frames(3);
        bool open = WikiWindow.Find(_hud) is { Visible: true };
        string blocker = CaveUiBlocker();
        PressKey(Key.F1);
        await Frames(3);
        bool closed = WikiWindow.Find(_hud) is not { Visible: true } && CaveUiBlocker() == null;
        GD.Print($"[auto] controls49: F1 help open {open}, frees the mouse '{blocker}', closed again {closed} ok={open && blocker == "Wiki" && closed}");

        // Turning and tilting by the default keys, without a middle button.
        float yaw = rig.TargetYaw, pitch = rig.TargetPitch;
        async Task Hold(string action)
        {
            Input.ActionPress(action);
            await Wait(0.3);
            Input.ActionRelease(action);
            await Frames(2);
        }
        await Hold("cam_rot_left");
        float turned = Mathf.Abs(rig.TargetYaw - yaw);
        await Hold("cam_rot_right");
        await Hold("cam_tilt_up");
        float tilted = Mathf.Abs(rig.TargetPitch - pitch);
        await Hold("cam_tilt_down");
        GD.Print(Inv($"[auto] controls49: camera keys turn {turned:0.00} rad, tilt {tilted:0.0}° ok={turned > 0.1f && tilted > 3f}"));

        // A jump to a far spot stays although the hero is moved; a movement key brings the camera back.
        var p = _world.Player;
        var (hx, hz) = (p.WorldX, p.WorldZ);
        rig.LookAway(() => new Vector3((float)(hx + 60 - _world.OriginX), 0f, (float)(hz - _world.OriginZ)));
        await Wait(1.0);
        p.WalkTo(hx + 5, hz);
        await Wait(1.5);
        bool stays = rig.LookingAway;
        Input.ActionPress("move_back");
        await Frames(3);
        Input.ActionRelease("move_back");
        await Frames(2);
        bool returned = !rig.LookingAway;
        rig.LookAway(() => new Vector3((float)(hx + 60 - _world.OriginX), 0f, (float)(hz - _world.OriginZ)));
        await Frames(2);
        PressKey(Key.H);
        await Frames(3);
        GD.Print($"[auto] controls49: jump stays while the hero walks {stays}, movement key returns {returned}, H returns {!rig.LookingAway} ok={stays && returned && !rig.LookingAway}");
        _world.TeleportPlayer(hx, hz);
        await Wait(0.5);

        // Full screen by both keys (scripted runs keep their window: only the setting changes).
        bool full = GameSettings.Current.Fullscreen;
        PressKey(Key.F11);
        await Frames(2);
        bool f11 = GameSettings.Current.Fullscreen != full;
        GetViewport().PushInput(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, AltPressed = true, Pressed = true });
        GetViewport().PushInput(new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, AltPressed = true, Pressed = false });
        await Frames(2);
        bool alt = GameSettings.Current.Fullscreen == full;
        GD.Print($"[auto] controls49: F11 {f11}, Alt+Enter {alt} ok={f11 && alt}");

        // The key bar names the camera.
        _onboardTest = true;
        GameSettings.Current.Onboard.KeyBar = OnboardRules.KeyBarOn;
        GameSettings.Current.Onboard.Tasks = GameSettings.Current.Onboard.Tips = false;
        await Wait(1.2);
        await Shot(dir, "controls49_keybar");
        GameSettings.Current.Onboard.KeyBar = OnboardRules.KeyBarOff;
    }

    // ---------------------------------------------------------------- 2) background

    async Task Background49(string dir)
    {
        var s = GameSettings.Current;
        s.BackgroundPause = s.BackgroundMute = s.BackgroundSlow = true;
        s.MouseHold = MouseHoldRules.Always;
        bool held = _window.HoldsMouse;
        _window.Background = true;
        await Frames(5);
        long t0 = _authority.SimTick;
        await Frames(20);
        bool stands = _window.Paused && _window.NoteShown && GameSpeedNow == 0 && _authority.SimTick == t0;
        bool rest = _window.Muted && !_window.HoldsMouse && Engine.MaxFps == BackgroundRules.Fps;
        await Shot(dir, "controls49_background");
        _window.Background = false;
        await Frames(5);
        bool runs = await WaitFor(() => GameSpeedNow > 0 && _authority.SimTick > t0, 3);
        GD.Print($"[auto] controls49: background: world stands {stands}, muted, slow and mouse free {rest}; in front it runs {runs}, held the mouse {held}, no note {!_window.NoteShown} ok={stands && rest && runs && held && !_window.NoteShown}");
        s.BackgroundPause = false;
        _window.Background = true;
        await Frames(3);
        bool on = !_window.Paused && GameSpeedNow > 0;
        _window.Background = false;
        GD.Print($"[auto] controls49: background without the option: world runs {on} ok={on}");
    }

    // ---------------------------------------------------------------- 3) map colours

    async Task Colors49(string dir)
    {
        const int ally = 41, enemy = 42, other = 43;
        var p = _world.Player;
        int me = VillageRules.LocalTeam;
        var added = new List<Building>();
        var def = BuildingDatabase.Get(VillageRules.House);
        var map = MapWindow.Ensure(_hud, _world, _session);
        try
        {
            _session.Teams.Relation(me, ally).Stance = DiplomacyStance.Alliance;
            _session.Teams.Relation(me, enemy).Stance = DiplomacyStance.War;
            var teams = new[] { me, ally, other, enemy };
            for (int i = 0; i < teams.Length; i++)
                for (int k = 0; k < 3; k++)
                {
                    if (FreeOfBuildings(p.WorldX - 30 + i * 18, p.WorldZ - 34 - k * 9, 4, 14) is not { } at) continue;
                    added.Add(_session.Buildings.Add(new Building { Def = def.Id, X = (int)Math.Floor(at.X), Z = (int)Math.Floor(at.Z), Team = teams[i], Owner = "farben-test" }));
                }
            foreach (bool help in new[] { false, true })
            {
                GameSettings.Current.ColorHelp = help;
                GameSettings.Current.Apply();
                Minimap.Find(_hud).RedrawNow();
                map.Open();
                await Wait(0.8);
                await Shot(dir, help ? "controls49_map_help" : "controls49_map");
                map.Close();
                await Frames(3);
                await Shot(dir, help ? "controls49_minimap_help" : "controls49_minimap");
                var got = teams.Select(t => MapPaint.Fill(MapPaint.SideOf(_session.Teams, t, me))).ToList();
                bool ok = got.Distinct().Count() == 4 && got[0].B > got[0].R && got[3] == MapPaint.Fill(MapSide.Enemy) && MapPaint.Good != MapPaint.Bad;
                GD.Print($"[auto] controls49: map colours help {help}: own #{got[0].ToHtml(false)}, ally #{got[1].ToHtml(false)}, neutral #{got[2].ToHtml(false)}, enemy #{got[3].ToHtml(false)}, houses {added.Count} ok={ok && added.Count >= 8}");
            }
        }
        finally
        {
            map.Close();
            foreach (var b in added) _session.Buildings.Remove(b.Id);
            _session.Teams.Relation(me, ally).Stance = DiplomacyStance.Neutral;
            _session.Teams.Relation(me, enemy).Stance = DiplomacyStance.Neutral;
            GameSettings.Current.ColorHelp = false;
            GameSettings.Current.Apply();
        }
    }

    // ---------------------------------------------------------------- 4) options

    static void ShowRow49(Control c)
    {
        Node n = c.GetParent();
        while (n is not (null or ScrollContainer)) n = n.GetParent();
        (n as ScrollContainer)?.EnsureControlVisible(c);
    }

    async Task<bool> Defaults49(string dir, string shot)
    {
        Click(_options.DefaultsButton.GetGlobalRect().GetCenter());
        await Frames(3);
        if (_options.Question is not { IsOpen: true } ask) return false;
        if (shot != null) await Shot(dir, shot);
        PressKey(Key.Escape); // the question, not the menu
        await Frames(3);
        if (ask.IsOpen || !_options.Visible) return false;
        Click(_options.DefaultsButton.GetGlobalRect().GetCenter());
        await Frames(3);
        ask = _options.Question;
        Click(ask.Yes.GetGlobalRect().GetCenter());
        await Frames(3);
        return !ask.IsOpen;
    }

    async Task Options49(string dir)
    {
        var s = GameSettings.Current;
        _options.Open();
        _options.ShowSection(OptionsMenu.SectionGraphics);
        await Wait(0.3);
        await Shot(dir, "controls49_options_graphics");
        ShowRow49(_options.SmoothingButtons[0]);
        await Frames(3);
        await Shot(dir, "controls49_options_picture");
        ShowRow49(_options.Toggle("colorhelp"));
        await Frames(3);
        await Shot(dir, "controls49_options_colorhelp");

        // Render resolution and smoothing reach the picture.
        _options.RenderScaleButtons[0].EmitSignal(BaseButton.SignalName.Pressed);
        _options.SmoothingButtons[2].EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(2);
        var vp = GetViewport();
        bool low = Mathf.IsEqualApprox(vp.Scaling3DScale, GameSettings.RenderScaleChoices[0] / 100f) && vp.Msaa3D == Viewport.Msaa.Msaa4X;
        string picture = Inv($"{vp.Scaling3DScale:0.00} {vp.Scaling3DMode} {vp.Msaa3D}");
        _options.RenderScaleButtons[^1].EmitSignal(BaseButton.SignalName.Pressed);
        _options.SmoothingButtons[0].EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(2);
        bool fullRes = Mathf.IsEqualApprox(vp.Scaling3DScale, 1f) && vp.Msaa3D == Viewport.Msaa.Disabled;
        GD.Print($"[auto] controls49: picture {picture}, back to full {fullRes} ok={low && fullRes}");

        // UI size: 200 % in this window is cut and says so; Auto is the sharp default.
        _options.UiScaleButton(6).EmitSignal(BaseButton.SignalName.Pressed);
        await Wait(0.4);
        bool capped = _options.UiScaleDetail.Contains("Größer geht es");
        float big = UiScale.Factor;
        await Shot(dir, "controls49_options_ui200");
        _options.UiScaleButton(0).EmitSignal(BaseButton.SignalName.Pressed);
        await Wait(0.4);
        GD.Print(Inv($"[auto] controls49: UI 200 % gives {big:0.00} against Auto {UiScale.Factor:0.00}, note {capped} ok={big > UiScale.Factor && capped && !_options.UiScaleDetail.Contains("Größer geht es")}"));

        // F11 with the page open: the switch follows.
        bool was = _options.Toggle("fullscreen").ButtonPressed;
        PressKey(Key.F11);
        await Frames(3);
        bool follows = _options.Toggle("fullscreen").ButtonPressed != was;
        PressKey(Key.F11);
        await Frames(3);

        // Defaults of one page: the others stay.
        s.ColorHelp = true;
        s.ShowFps = true;
        s.MasterVolume = 0.31f;
        s.MouseSensitivity = 1.7f;
        s.SetBindings("jump", new[] { "key:J" });
        s.Apply();
        bool asked = await Defaults49(dir, "controls49_defaults");
        bool page = !s.ColorHelp && !s.ShowFps && Mathf.IsEqualApprox(s.MasterVolume, 0.31f) && s.BindingsFor("jump").Contains("key:J");
        GD.Print($"[auto] controls49: switch follows F11 {follows}, defaults asked {asked}, only the page {page} ok={follows && asked && page}");

        // Keys: digits are refused with the reason, fixed keys are listed and found, defaults of the page.
        _options.ShowSection(OptionsMenu.SectionKeys);
        await Wait(0.3);
        await Shot(dir, "controls49_options_keys");
        _options.Capture("jump", 0);
        await Frames(2);
        PressKey(Key.Key3);
        await Frames(2);
        string note = _options.NoteText;
        bool refused = s.BindingsFor("jump").SequenceEqual(new[] { "key:J" }) && note.Contains("fest vergeben") && !note.Contains('{');
        await Shot(dir, "controls49_digit_refused");
        var (info, _) = _options.SearchKeys("3");
        var digits = _options.FixedShown;
        await Frames(2);
        await Shot(dir, "controls49_search_digit");
        _options.SearchKeys("");
        int all = _options.FixedShown.Count;
        GD.Print($"[auto] controls49: digit refused {refused} '{note}', search '{info}' shows {digits.Count} of {all} fixed keys ok={refused && info.Contains("fest vergeben") && digits.Count > 0 && all == FixedKeys.List.Count}");
        bool keysAsked = await Defaults49(dir, null);
        bool keysBack = s.KeyBindings.Count == 0 && Mathf.IsEqualApprox(s.MouseSensitivity, new GameSettings().MouseSensitivity) && Mathf.IsEqualApprox(s.MasterVolume, 0.31f);
        GD.Print($"[auto] controls49: keys back to defaults {keysBack} ok={keysAsked && keysBack}");
        _options.Visible = false;
        await Frames(2);
    }

    // ---------------------------------------------------------------- 5) 1280 × 720

    async Task SmallWindow49(string dir)
    {
        GetWindow().Size = new Vector2I(1280, 720);
        UiScale.Refresh();
        GameSettings.Current.Onboard.KeyBar = OnboardRules.KeyBarOn;
        await Wait(1.5);
        await Shot(dir, "controls49_keybar_720");
        var view = GetViewport().GetVisibleRect();
        bool all = true;
        foreach (int section in new[] { OptionsMenu.SectionGraphics, OptionsMenu.SectionGame, OptionsMenu.SectionKeys })
        {
            _options.Open();
            _options.ShowSection(section);
            await Wait(0.3);
            if (section == OptionsMenu.SectionGraphics)
            {
                ShowRow49(_options.SmoothingButtons[0]);
                await Frames(3);
            }
            await Shot(dir, $"controls49_720_page{section}");
            all &= UiScale.Fits(_options.DefaultsButton.GetGlobalRect(), view);
        }
        _options.Visible = false;
        GD.Print($"[auto] controls49: 1280×720: footer buttons on screen {all} ok={all}");
    }
}
