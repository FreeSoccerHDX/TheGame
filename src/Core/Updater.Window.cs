using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Gnomeworks.Game;

namespace Gnomeworks.Core;

/// <summary>The parts of an update, in order (steps of the update window).</summary>
public enum UpdateStage { Download, Unpack, Backup, Install, Done }

/// <summary>What the running game hands over to the update window (update_job.json in the update folder).</summary>
public sealed class UpdateJob
{
    public string InstallDir { get; set; }
    public string InstalledVersion { get; set; }
    public int GamePid { get; set; }
    public string GameProcessName { get; set; }
    public ReleaseInfo Release { get; set; }
    /// <summary>Worlds that load now, and whether the player already agreed to lose them (UpdateRules.BreaksWorlds).</summary>
    public int Worlds { get; set; }
    public bool Confirmed { get; set; }
    /// <summary>Arguments the game was started with (after "--"): the new version gets the same.</summary>
    public string[] GameArgs { get; set; } = Array.Empty<string>();
}

// The update of a player build, without any script or console: the running game copies its own program files into the
// update folder and starts that copy with --update-window=<job>. The copy is the update window (MainUpdateWindow.cs): the
// program folder is not in use any more, so it can download, unpack, back up and replace the files itself.
// Replacing is all or nothing: every new file is first written beside the old one, only then they are swapped by renaming;
// if one cannot be swapped, all go back.
public sealed partial class Updater
{
    public const string WindowSwitch = "update-window";
    const string NewSuffix = FileSwap.NewSuffix, OldSuffix = FileSwap.OldSuffix;

    public string WindowDir => Path.Combine(UpdateDir, "window");
    string JobFile => Path.Combine(UpdateDir, "update_job.json");
    string ReadyFile => Path.Combine(UpdateDir, "window.ready");
    static string LockFile(string updateDir) => Path.Combine(updateDir, "window.lock");

    public UpdateStage Stage { get; private set; }

    // ---------------------------------------------------------------- the game's side

    /// <summary>Copies the program into the update folder and starts it as the update window (off the main thread).</summary>
    public Task<Process> OpenWindowAsync(UpdateJob job, bool hidden, CancellationToken ct)
    {
        _step = "Öffne das Update-Fenster …";
        SetProgress(0, 0);
        return Task.Run(() => OpenWindow(job, hidden, ct), ct);
    }

    Process OpenWindow(UpdateJob job, bool hidden, CancellationToken ct)
    {
        string platform = BuildPlatform ?? throw new UpdaterException("Für dieses Betriebssystem gibt es keine fertige Version.");
        try
        {
            if (WindowRuns(UpdateDir)) throw new UpdaterException("Ein Update-Fenster ist schon offen.");
            EnsureWritable(InstallDir);
            ResetOwnDir(WindowDir);
            string dotnet = ReleaseAssets.DotnetFolder(platform);
            var files = new[] { ReleaseAssets.Binary(platform), ReleaseAssets.PackFile }.Select(f => (Full: Path.Combine(InstallDir, f), Rel: f))
                .Concat(EnumerateFiles(Path.Combine(InstallDir, dotnet), dotnet + "/")).ToList();
            CopyAll(files, WindowDir, "", ct);
            job.InstallDir = InstallDir;
            job.InstalledVersion = InstalledVersion;
            job.GamePid = GameProcessId;
            job.GameProcessName = GameProcessName;
            File.WriteAllText(JobFile, JsonSerializer.Serialize(job), Utf8NoBom);
            File.Delete(ReadyFile);

            string exe = Path.Combine(WindowDir, ReleaseAssets.Binary(platform));
            string setsid = OperatingSystem.IsWindows() ? null : new[] { "/usr/bin/setsid", "/bin/setsid" }.FirstOrDefault(File.Exists); // survives a closed terminal
            var psi = new ProcessStartInfo(setsid ?? exe) { UseShellExecute = false, WorkingDirectory = WindowDir };
            if (setsid != null) psi.ArgumentList.Add(exe);
            foreach (string a in new[] { "--windowed", "--resolution", "1180x720" }) psi.ArgumentList.Add(a);
            if (hidden) foreach (string a in new[] { "--position", "3000,4000" }) psi.ArgumentList.Add(a);
            psi.ArgumentList.Add("--");
            foreach (string a in job.GameArgs.Where(a => !a.StartsWith("--update-dir", StringComparison.Ordinal))) psi.ArgumentList.Add(a);
            psi.ArgumentList.Add("--update-dir=" + UpdateDir);
            psi.ArgumentList.Add($"--{WindowSwitch}={JobFile}");
            Log($"Starte das Update-Fenster: {exe}");
            return Process.Start(psi) ?? throw new UpdaterException("Das Update-Fenster ließ sich nicht öffnen.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            throw new UpdaterException("Das Update-Fenster ließ sich nicht öffnen: " + e.Message, e);
        }
    }

    /// <summary>The update window is on the screen: the game may end.</summary>
    public bool WindowReady => File.Exists(ReadyFile);

    static bool WindowRuns(string updateDir)
    {
        string path = LockFile(updateDir);
        if (!File.Exists(path)) return false;
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>Start of the game: the copy that ran as the update window goes, unless it still runs (then the next start does it).</summary>
    static void RemoveWindowCopy(string updateDir, Action<string> log)
    {
        string dir = Path.Combine(updateDir, "window");
        if (!Directory.Exists(dir) || WindowRuns(updateDir)) return;
        try
        {
            Directory.Delete(dir, true);
            foreach (string f in new[] { "window.lock", "window.ready", "update_job.json" }) File.Delete(Path.Combine(updateDir, f));
            log?.Invoke("Kopie des Update-Fensters entfernt.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log?.Invoke("Aufräumen: " + e.Message);
        }
    }

    // ---------------------------------------------------------------- the window's side

    FileStream _windowLock;

    /// <summary>The updater of the update window: works on the game's folder, not on the copy it runs from. Main thread only.</summary>
    public static (Updater Updater, UpdateJob Job) FromJob(string jobFile, CmdArgs args)
    {
        var job = JsonSerializer.Deserialize<UpdateJob>(File.ReadAllText(jobFile, Encoding.UTF8));
        var engine = FromEngine(args);
        var updater = new Updater(job.InstalledVersion, job.InstallDir, Path.GetDirectoryName(Path.GetFullPath(jobFile)), engine.GodotExecutable,
            job.GamePid, job.GameProcessName, exportedBuild: true)
        {
            TestZip = engine.TestZip, DryRun = engine.DryRun, NoRestart = engine.NoRestart, SkipGitHubCli = engine.SkipGitHubCli, TestUrl = engine.TestUrl, TestMbps = engine.TestMbps,
        };
        updater._windowLock = new FileStream(LockFile(updater.UpdateDir), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        return (updater, job);
    }

    /// <summary>The window has drawn its first picture.</summary>
    public void ReportReady() => File.WriteAllText(ReadyFile, "ok");

    /// <summary>Puts the unpacked version into the program folder (off the main thread). Fails without having changed anything.</summary>
    public Task InstallAsync(PreparedUpdate prepared) => Task.Run(() => Install(prepared));

    void Install(PreparedUpdate prepared)
    {
        Stage = UpdateStage.Install;
        SetStep("Warte, bis das Spiel beendet ist …");
        WaitForGame();
        SetStep("Installiere die neue Version …");
        var files = EnumerateFiles(prepared.StagingDir, "").ToList();
        if (DryRun)
        {
            foreach (var f in files) Log($"Probelauf: würde kopieren: {f.Rel}");
            Stage = UpdateStage.Done;
            return;
        }
        try
        {
            CopyAll(files, InstallDir, NewSuffix, CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            foreach (var f in files) FileSwap.TryDelete(Path.Combine(InstallDir, f.Rel) + NewSuffix);
            throw new UpdaterException("Die neue Version ließ sich nicht kopieren, deine bisherige ist unverändert: " + e.Message, e);
        }
        if (FileSwap.Run(files.Select(f => Path.Combine(InstallDir, f.Rel)).ToList()) is { } problem) throw new UpdaterException(problem);
        File.WriteAllText(Path.Combine(UpdateDir, UpdateRules.InstalledFile), $"NEW_VERSION='{prepared.NewVersion}'\n", Utf8NoBom);
        TryDeleteDir(StagingDir);
        TryDeleteDir(DownloadDir);
        Log($"Update auf {prepared.NewVersion} abgeschlossen ({files.Count} Dateien).");
        Stage = UpdateStage.Done;
    }

    void WaitForGame()
    {
        try
        {
            using var game = Process.GetProcessById(GameProcessId);
            if (game.ProcessName != GameProcessName) return; // the number belongs to another program now
            if (!game.WaitForExit(120_000)) throw new UpdaterException("Das Spiel läuft noch. Bitte beende es und versuche es erneut. Es wurde nichts verändert.");
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            // has ended
        }
        Log("Spiel ist beendet.");
    }

    /// <summary>Copies files into a folder, each under its name + <paramref name="suffix"/>; the progress is in bytes.</summary>
    void CopyAll(IReadOnlyList<(string Full, string Rel)> files, string to, string suffix, CancellationToken ct)
    {
        long total = files.Sum(f => new FileInfo(f.Full).Length), done = 0;
        foreach (var (full, rel) in files)
        {
            ct.ThrowIfCancellationRequested();
            string target = Path.Combine(to, rel) + suffix;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(full, target, true); // keeps the executable bit on Linux
            done += new FileInfo(full).Length;
            SetProgress(done, total);
        }
    }

    /// <summary>"Spiel starten": the game in the program folder (the new version, or the old one after a failure).</summary>
    public void StartGame(UpdateJob job)
    {
        string exe = Path.Combine(InstallDir, ReleaseAssets.Binary(BuildPlatform));
        if (Unattended)
        {
            Log($"Testmodus: Das Spiel wird nicht gestartet (würde starten: {exe}).");
            return;
        }
        string setsid = OperatingSystem.IsWindows() ? null : new[] { "/usr/bin/setsid", "/bin/setsid" }.FirstOrDefault(File.Exists);
        var psi = new ProcessStartInfo(setsid ?? exe) { UseShellExecute = false, WorkingDirectory = InstallDir };
        if (setsid != null) psi.ArgumentList.Add(exe);
        var args = job.GameArgs.Where(a => !a.StartsWith("--update", StringComparison.Ordinal) || a.StartsWith("--update-dir", StringComparison.Ordinal)).ToList();
        if (args.Count > 0) psi.ArgumentList.Add("--");
        foreach (string a in args) psi.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(psi);
            Log($"Spiel gestartet: {exe}");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException)
        {
            throw new UpdaterException("Das Spiel ließ sich nicht starten: " + e.Message, e);
        }
    }
}
