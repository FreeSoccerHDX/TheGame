using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.49 delivery: step "delivery49". Everything stays on this computer: a small answering socket on 127.0.0.1 plays GitHub,
// clipboard and browser are replaced, the updater works in its own temporary folder.
public partial class Main
{
    /// <summary>Answers every request with <paramref name="body"/> until it is disposed (HTTP on a free port of 127.0.0.1).</summary>
    sealed class FakeGitHub49 : IDisposable
    {
        readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        public int Asked;
        public string Url => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/latest";

        public FakeGitHub49(string body)
        {
            _listener.Start();
            _ = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        using var client = await _listener.AcceptTcpClientAsync();
                        using var stream = client.GetStream();
                        var buffer = new byte[4096];
                        string head = "";
                        while (!head.Contains("\r\n\r\n"))
                        {
                            int n = await stream.ReadAsync(buffer);
                            if (n <= 0) break;
                            head += Encoding.ASCII.GetString(buffer, 0, n);
                        }
                        Asked++;
                        byte[] data = Encoding.UTF8.GetBytes(body);
                        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {data.Length}\r\nConnection: close\r\n\r\n"));
                        await stream.WriteAsync(data);
                    }
                }
                catch (Exception e) when (e is SocketException or ObjectDisposedException or IOException)
                {
                    // closed
                }
            });
        }

        public void Dispose() => _listener.Stop();

        /// <summary>The part of GitHub's answer the updater reads.</summary>
        public static string Release(string version, int format) => JsonSerializer.Serialize(new
        {
            tag_name = "v" + version,
            name = "Gnomeworks " + version,
            html_url = $"https://github.com/{Updater.Repo}/releases/tag/v{version}",
            body = $"- Neue Wege\r\n- Weltformat: {format}\r\n",
            published_at = "2027-01-05T10:00:00Z",
            assets = new[] { ReleaseAssets.SourceZip(version), ReleaseAssets.BuildZip(version, ReleaseAssets.Windows), ReleaseAssets.BuildZip(version, ReleaseAssets.Linux) }
                .Select(n => new { name = n, size = 1000, url = "http://127.0.0.1:9/none", browser_download_url = "http://127.0.0.1:9/none", digest = (string)null }).ToArray(),
        });
    }

    async Task TourDelivery49(string dir)
    {
        var s = GameSettings.Current;
        var (check0, last0, found0, scale0) = (s.CheckUpdates, s.LastUpdateCheckUtc, s.FoundUpdate, s.UiScale);
        var window = GetWindow();
        var size0 = window.Size;
        bool scripted0 = DebugAccess49.Scripted;
        var (copy0, page0) = (_bugReport.CopyText, _bugReport.OpenPage);
        var (openPage0, worlds0) = (_update.OpenPage, _update.PlayableWorlds);
        var (crashCopy0, crashPage0) = (_crashDialog.CopyText, _crashDialog.OpenPage);
        // Not below the pictures: in a worker copy of test_parallel they lie in the game folder, and an update folder there blocks the update.
        string folder = Path.Combine(Path.GetTempPath(), $"gnomeworks_delivery49_{System.Environment.ProcessId}"), installed = SaveSystem.GameVersion();
        string next = "99.0.0";
        string copied = null, opened = null;
        Updater Fake(string url) => new(installed, ProjectSettings.GlobalizePath("res://"), folder, OS.GetExecutablePath(), 0, "", false) { ApiUrl = url, SkipGitHubCli = true };
        void Note(string what, bool ok, string detail = "") => GD.Print($"[auto] delivery49: {what}{(detail.Length > 0 ? $" ({detail})" : "")} ok={ok}");
        try
        {
            // 1) 0.52.1: F2 opens and closes the debug window for every player, above other windows.
            DebugAccess49.Scripted = false;
            async Task F2()
            {
                foreach (bool down in new[] { true, false })
                {
                    Input.ParseInputEvent(new InputEventKey { Keycode = Key.F2, PhysicalKeycode = Key.F2, Pressed = down });
                    await Frames(2);
                }
            }
            bool shown0 = _hud.Debug.Visible;
            var over = ResearchWindow.Ensure(_hud, _session);
            over.Open();
            await Frames(3);
            await F2();
            bool openedNow = _hud.Debug.Visible, top = over.IsOpen && _hud.Debug.ZIndex > over.ZIndex;
            await Frames(10);
            await Shot(dir, "delivery49_debug");
            await F2();
            bool closes = !_hud.Debug.Visible;
            over.Close();
            Note("F2 opens the debug window above the others", !shown0 && openedNow && top && closes, $"opens {openedNow}, on top {top}, closes {closes}");
            DebugAccess49.Scripted = scripted0;

            // 2) "Fehler melden" in the pause menu, 1280×720.
            window.Size = new Vector2I(1280, 720);
            UiScale.Refresh();
            await Wait(0.4);
            Pause();
            await Frames(4);
            var report = _pause.FindChildren("*", "Button", true, false).OfType<Button>().FirstOrDefault(b => b.Text == "Fehler melden");
            bool inView = report != null && _pause.FindChildren("*", "Button", true, false).OfType<Button>().Where(b => b.IsVisibleInTree()).All(b => UiDialogs.InView(b));
            await Shot(dir, "delivery49_pause_720");
            _bugReport.CopyText = t => copied = t;
            _bugReport.OpenPage = u => opened = u;
            if (report != null) Click(report.GetGlobalRect().GetCenter());
            await Frames(4);
            string text = _bugReport.ReportText, home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
            bool full = text.Contains("Version: " + installed) && text.Contains("Letzte Aktionen") && text.Contains("Welt: ");
            bool clean = !text.Contains(home, StringComparison.OrdinalIgnoreCase) && BugReport.Scrub(text, home) == text;
            bool fits = UiDialogs.InView(_bugReport.CopyButton) && UiDialogs.InView(_bugReport.CloseButton);
            await Shot(dir, "delivery49_report_720");
            Click(_bugReport.CopyButton.GetGlobalRect().GetCenter());
            await Frames(3);
            bool sent = copied == text && opened == BugReport.IssueUrl;
            bool back = _bugReport.HandleCancel() && _pause.Visible;
            Note("bug report", inView && full && clean && fits && sent && back, $"pause menu in view {inView}, complete {full}, no user folder {clean}, dialog in view {fits}, copied and page without content {sent}, back to the pause menu {back}");
            Resume();
            await Frames(3);

            // 3) The same button after a crash.
            string crashText = $"Gnomeworks – Absturzbericht\nPfad {home}\\x, Server 192.168.1.5:7777\n";
            copied = opened = null;
            _crashDialog.CopyText = t => copied = t;
            _crashDialog.OpenPage = u => opened = u;
            _crashDialog.Open(new CrashReport(Path.Combine(dir, "x.txt"), crashText, "Test", DateTime.Now, "Testwelt"));
            await Frames(4);
            bool crashFits = UiDialogs.InView(_crashDialog.ReportButton) && UiDialogs.InView(_crashDialog.CloseButton);
            await Shot(dir, "delivery49_crash_720");
            Click(_crashDialog.ReportButton.GetGlobalRect().GetCenter());
            await Frames(3);
            bool crashOk = opened == BugReport.IssueUrl && copied != null && !copied.Contains(home) && !copied.Contains("192.168") && copied.Contains("Absturzbericht");
            _crashDialog.HandleCancel();
            Note("crash dialog", crashFits && crashOk, $"buttons in view {crashFits}, copied without private data {crashOk}");

            // 4) The main menu over the game: licences and the known update.
            _hud.Visible = false;
            _menu.Visible = true;
            _credits.Open();
            _menu.Visible = false;
            await Frames(4);
            bool licence = _credits.Shown.Contains("FreeSoccerHDX") && _credits.Shown.Contains(installed);
            await Shot(dir, "delivery49_credits_720");
            Click(_credits.Tab(1).GetGlobalRect().GetCenter());
            await Frames(2);
            bool others = _credits.Shown.Contains(".NET") && _credits.Shown.Contains("Permission is hereby granted");
            Click(_credits.Tab(2).GetGlobalRect().GetCenter());
            await Frames(2);
            bool parts = _credits.Shown.Contains("FreeType") && _credits.Shown.Contains("©");
            await Shot(dir, "delivery49_credits_parts_720");
            Click(_credits.Tab(3).GetGlobalRect().GetCenter());
            await Frames(2);
            bool texts = _credits.Shown.Contains("Expat") && _credits.Shown.Contains("Juan Linietsky");
            bool creditsFit = UiDialogs.InView(_credits.CloseButton) && UiDialogs.InView(_credits.Tab(0));
            _credits.Visible = false;
            Note("Über das Spiel", licence && others && parts && texts && creditsFit, $"terms {licence}, other software {others}, engine parts {parts}, licence texts {texts}, in view {creditsFit}");

            // 0.55.2: no button moves or cuts its text under the mouse or while it is pressed, in any window.
            static string Owner(Node n)
            {
                while (n != null && n.GetType().Namespace == "Godot") n = n.GetParent();
                return n?.GetType().Name;
            }
            int buttons = 0;
            var uneven = new List<string>();
            foreach (var b in GetTree().Root.FindChildren("*", "Button", true, false).OfType<Button>())
            {
                buttons++;
                if (b.Text == "" && b.Icon == null) continue; // nothing that could move
                foreach (string state in new[] { "hover", "pressed", "hover_pressed", "disabled" })
                    if (b.HasThemeStylebox(state) && !UiTheme.SameSpace(b.GetThemeStylebox(state), b.GetThemeStylebox("normal")))
                        uneven.Add($"{Owner(b)} '{b.Text}' {state} {b.GetThemeStylebox("normal").GetMargin(Side.Left)}/{b.GetThemeStylebox(state).GetMargin(Side.Left)}");
            }
            Note("button texts stay in place", buttons > 100 && uneven.Count == 0, $"{buttons} buttons, uneven {uneven.Count}: {string.Join("; ", uneven.Take(60))}");

            // 5) The quiet check: finds a newer version, says so in the menu, installs nothing; offline changes nothing.
            s.FoundUpdate = null;
            s.LastUpdateCheckUtc = null;
            ShowKnownUpdate49();
            _menu.Visible = true;
            bool quiet = _menu.UpdateButton.Text == "Nach Updates suchen";
            await QuietUpdateCheck49(Fake("http://127.0.0.1:9/latest"));
            bool offline = s.LastUpdateCheckUtc == null && s.FoundUpdate == null && !_update.Visible;
            using (var github = new FakeGitHub49(FakeGitHub49.Release(next, WorldFormat.Current + 1)))
            {
                await QuietUpdateCheck49(Fake(github.Url));
                bool found = s.FoundUpdate == next && _menu.UpdateButton.Text == $"Version {next} verfügbar" && !_update.Visible && github.Asked == 1;
                bool notAgain = !UpdateRules.CheckDue(s.LastUpdateCheckUtc, DateTime.UtcNow);
                await Frames(4);
                bool menuFits = UiDialogs.InView(_menu.UpdateButton);
                await Shot(dir, "delivery49_menu_720");
                foreach (var (button, picture) in new[] { (_menu.UpdateButton, "delivery49_hover_update"),
                    (_menu.FindChildren("*", "Button", true, false).OfType<Button>().First(x => x.Text == "Über das Spiel"), "delivery49_hover_about") })
                {
                    var at = button.GetGlobalRect().GetCenter();
                    MoveMouse(at);
                    await Frames(3);
                    Note($"hover '{button.Text}'", button.IsHovered(), $"width {button.Size.X}, needs {button.GetCombinedMinimumSize().X}");
                    await Shot(dir, picture);
                }
                Note("quiet check", quiet && offline && found && notAgain && menuFits && !Directory.Exists(Path.Combine(folder, "download")), $"nothing known {quiet}, offline silent {offline}, found {found}, once a day {notAgain}, button in view {menuFits}");

                // 6) The dialog: a version that does not load the worlds asks first.
                _update.UseUpdater(Fake(github.Url));
                _update.PlayableWorlds = () => 3;
                _update.OpenPage = u => opened = u;
                _menu.Visible = false;
                _update.Open();
                bool available = await WaitFor(() => _update.Shown == UpdateDialog.Phase.Available, 20);
                await Frames(3);
                await Shot(dir, "delivery49_available_720");
                _update.StartInstall();
                await Frames(4);
                bool asks = _update.Shown == UpdateDialog.Phase.Confirm && _update.InstallButton.Text == "Trotzdem aktualisieren" && _update.CloseButton.Text == "Bei dieser Version bleiben"
                    && _update.StateText.Contains("3 Welten") && _update.DetailText.Contains(installed);
                bool askFits = UiDialogs.InView(_update.InstallButton) && UiDialogs.InView(_update.CloseButton);
                await Shot(dir, "delivery49_confirm_720");
                bool nothing = !Directory.Exists(Path.Combine(folder, "download")) && !Directory.Exists(Path.Combine(folder, "staging"));
                Click(_update.CloseButton.GetGlobalRect().GetCenter());
                await Frames(3);
                bool stays = _update.Shown == UpdateDialog.Phase.Available && _update.Visible;
                _update.HandleCancel();
                Note("warning before an update", available && asks && askFits && nothing && stays, $"available {available} asks {asks} '{_update.StateText}', in view {askFits}, nothing downloaded {nothing}, stays {stays}");
            }

            // 7) No connection: a plain sentence, check again, download page.
            opened = null;
            _update.UseUpdater(Fake("http://127.0.0.1:9/latest"));
            _update.Open();
            bool ended = await WaitFor(() => _update.Shown == UpdateDialog.Phase.Error, 30);
            await Frames(3);
            bool says = _update.StateText.Contains("Keine Internetverbindung") && !_update.DetailText.Contains("gh ") && _update.RecheckButton.Visible && _update.PageButton.Visible;
            await Shot(dir, "delivery49_offline_720");
            Click(_update.PageButton.GetGlobalRect().GetCenter());
            await Frames(2);
            bool page = opened == Updater.ReleasesUrl;
            _update.HandleCancel();
            Note("no connection", ended && says && page, $"ended {ended}, '{_update.StateText}', download page {page}");

            // 8) The mod building of docs/MODDING.md style: "model" of a building of the game, the bench of the base game.
            var bench = World.BuildingModels.Create(new BuildingDef { Id = "building.x", Model = "building.stone_bench", SizeX = 2, SizeZ = 1, Height = 0.5f });
            var ornate = BuildingDatabase.Get("building.ornate_bench");
            var own = ornate == null ? null : World.BuildingModels.Create(ornate);
            Note("models for mods", bench != null && own != null && BuildingDatabase.Get("building.stone_bench") != null, $"by id {bench != null}, example mod {own != null}");
            bench?.Free();
            own?.Free();
            if (_args.Has("readme-pictures")) await ReadmePictures49(dir);
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] delivery49 failed: {e}");
            Note("run", false, e.Message);
        }
        finally
        {
            DebugAccess49.Scripted = scripted0;
            (_bugReport.CopyText, _bugReport.OpenPage) = (copy0, page0);
            (_update.OpenPage, _update.PlayableWorlds) = (openPage0, worlds0);
            (_crashDialog.CopyText, _crashDialog.OpenPage) = (crashCopy0, crashPage0);
            _update.UseUpdater(null);
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            _update.Visible = _credits.Visible = _bugReport.Visible = _menu.Visible = false;
            if (_crashDialog.Visible) _crashDialog.HandleCancel();
            if (_state == State.Paused) Resume();
            _hud.Visible = true;
            (s.CheckUpdates, s.LastUpdateCheckUtc, s.FoundUpdate, s.UiScale) = (check0, last0, found0, scale0);
            s.Save();
            ShowKnownUpdate49();
            _hud.OnSettingsChanged();
            window.Size = size0;
            UiScale.Refresh();
            await Wait(0.4);
        }
    }
}
