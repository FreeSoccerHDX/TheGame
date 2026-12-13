using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.UI;

namespace ModularSandbox;

public partial class Main
{
    /// <summary>
    /// Tour step "crash39" (0.39): markers as a crash leaves them in a folder of the test. The next start's check writes the
    /// report and the menu shows the dialog with its three buttons (also at 1280×720 and UI scale 1.5); the marker of a
    /// running game is left alone. Real crashes: --simulate-crash (docs/TESTING.md).
    /// </summary>
    async Task TourCrash39(string dir)
    {
        string root = Path.Combine(Path.GetTempPath(), "crash39_" + Guid.NewGuid().ToString("N")[..8]);
        string crashes = Path.Combine(root, "crashes"), logs = Path.Combine(root, "logs"), folder = _save?.FolderPath;
        var window = GetWindow();
        var size0 = window.Size;
        float scale0 = window.ContentScaleFactor;
        var open0 = _crashDialog.OpenFolder;
        var copy0 = _crashDialog.CopyText;
        try
        {
            bool quiet = !CrashLog.Active || _args.Has("crash-dir");
            GD.Print($"[auto] crash39: scripted runs keep no marker {quiet} ok={quiet}");
            Directory.CreateDirectory(logs);
            using var me = Process.GetCurrentProcess();
            SessionInfo Info(string id, int pid, DateTime start) => new()
            {
                Session = id, Pid = pid, ProcessStartUtc = start, StartedUtc = DateTime.UtcNow.AddHours(-1), BeatUtc = DateTime.UtcNow.AddMinutes(-30), Exe = "Sandbox.exe",
                Version = SaveSystem.GameVersion(), Os = "Windows 11", Gpu = "Testkarte", UiScale = 1, Scene = "Spiel", World = "Testwelt", Net = "Einzelspieler", X = 10, Z = 20, InCave = true,
            };
            var dead = Info("dead39", 4_000_000, DateTime.UtcNow.AddHours(-1));
            dead.AddAction("Linksklick (640, 360)", DateTime.Now);
            SessionMarker.Create(crashes, dead).Abandon();
            var alive = Info("alive39", me.Id, me.StartTime.ToUniversalTime());
            alive.BeatUtc = DateTime.UtcNow.AddMinutes(1); // a second game gives a sign of life every second
            SessionMarker.Create(crashes, alive).Abandon();
            File.WriteAllLines(Path.Combine(logs, "godot_old.log"), new[] { "Godot Engine", CrashRules.LogTag + "dead39", "[game] entered cave #0" });

            SaveNow(quiet: true);
            EnterMenu();
            await Wait(0.5);
            string opened = null, copied = null;
            _crashDialog.OpenFolder = d => opened = d;
            _crashDialog.CopyText = t => copied = t;
            var reports = await CheckEarlierCrash(crashes, logs);
            await Frames(3);
            var markers = Directory.GetFiles(crashes, "*" + SessionMarker.Extension).Select(Path.GetFileName).ToList();
            string text = reports.Count > 0 ? File.ReadAllText(reports[0].Path) : "";
            bool report = reports.Count == 1 && text.Contains("Testwelt") && text.Contains("in einer Höhle") && text.Contains("Linksklick (640, 360)") && text.Contains("entered cave #0");
            bool running = markers.Count == 1 && markers[0].Contains("alive39");
            GD.Print($"[auto] crash39: report {Path.GetFileName(reports.FirstOrDefault()?.Path)} complete {report}, running instance left alone {running}, dialog open {_crashDialog.IsOpen} ok={report && running && _crashDialog.IsOpen}");
            await Shot(dir, "crash39_dialog");

            bool fits = true;
            foreach (var (size, scale) in new[] { (new Vector2I(1280, 720), 1f), (new Vector2I(1280, 720), 1.5f) })
            {
                window.Size = size;
                window.ContentScaleFactor = scale;
                await Wait(0.5);
                fits &= UiScale.Fits(_crashDialog.Panel.GetGlobalRect(), GetViewport().GetVisibleRect())
                        && new Control[] { _crashDialog.FolderButton, _crashDialog.CopyButton, _crashDialog.CloseButton }.All(UiDialogs.InView);
            }
            await Shot(dir, "crash39_dialog_1280_x15");
            Click(_crashDialog.FolderButton.GetGlobalRect().GetCenter());
            await Frames(2);
            Click(_crashDialog.CopyButton.GetGlobalRect().GetCenter());
            await Frames(2);
            bool buttons = opened != null && Path.GetFullPath(opened) == Path.GetFullPath(crashes) && copied == text;
            Click(_crashDialog.CloseButton.GetGlobalRect().GetCenter());
            await Frames(2);
            bool closed = !_crashDialog.IsOpen && _state == State.Menu;
            var again = await CheckEarlierCrash(crashes, logs);
            bool once = again.Count == 0 && !_crashDialog.IsOpen;
            GD.Print($"[auto] crash39: fits 1280x720 and UI scale 1.5 {fits}, Ordner öffnen and Bericht kopieren {buttons}, Schließen {closed}, shown once {once} ok={fits && buttons && closed && once}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] crash39: failed {e.Message} ok=False");
        }
        finally
        {
            window.Size = size0;
            window.ContentScaleFactor = scale0;
            _crashDialog.OpenFolder = open0;
            _crashDialog.CopyText = copy0;
            _crashDialog.Close();
            try { Directory.Delete(root, true); } catch (IOException) { }
            await WaitSaved();
            LoadWorld(SaveSystem.ListWorlds().First(s => s.FolderPath == folder));
            await WaitUntil(() => _state == State.Playing, 90);
            await Wait(0.5);
            GD.Print($"[auto] crash39: back in the tour world ok={_state == State.Playing}");
        }
    }
}
