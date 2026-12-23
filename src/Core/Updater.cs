using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Gnomeworks.Game;

namespace Gnomeworks.Core;

/// <summary>Where the information about the latest release came from.</summary>
public enum ReleaseSource { LocalZip, GitHubCli, GitHubApi }

/// <summary>The latest published release, as far as the updater needs it.</summary>
public sealed class ReleaseInfo
{
    public string Tag { get; init; }
    /// <summary>Tag without the leading "v" ("0.4.0").</summary>
    public string Version { get; init; }
    public string Title { get; init; }
    /// <summary>Release notes (Markdown as written on GitHub).</summary>
    public string Notes { get; init; }
    public DateTimeOffset? PublishedAt { get; init; }
    /// <summary>
    /// The asset this copy installs, or null if the release has no such asset: "Gnomeworks-&lt;version&gt;.zip"
    /// for a source install, "Gnomeworks-&lt;version&gt;-windows.zip" / "-linux.zip" for a player build (0.35).
    /// </summary>
    public string AssetName { get; init; }
    /// <summary>Browser download URL of the asset (GitHub sources only).</summary>
    public string AssetUrl { get; init; }
    /// <summary>0.35: REST API URL of the asset (download with a token and "Accept: application/octet-stream"), or null.</summary>
    public string AssetApiUrl { get; init; }
    /// <summary>Size in bytes, 0 if unknown.</summary>
    public long AssetSize { get; init; }
    /// <summary>0.43: SHA-256 of the asset from GitHub's digest (hex), or null (then SHA256SUMS decides).</summary>
    public string AssetSha256 { get; init; }
    /// <summary>0.43: browser and REST API URL of the release's SHA256SUMS asset, or null.</summary>
    public string SumsUrl { get; init; }
    public string SumsApiUrl { get; init; }
    public ReleaseSource Source { get; init; }
    /// <summary>0.49: format of the worlds this release loads (UpdateRules.FormatInNotes), null = it does not say.</summary>
    public int? WorldFormat { get; init; }
    /// <summary>Path of the zip when the source is a local test package.</summary>
    public string LocalZip { get; init; }

    public string PageUrl => $"https://github.com/{Updater.Repo}/releases/tag/{Tag}";
}

public enum CheckStatus { UpToDate, UpdateAvailable, NoReleases, Unreachable, Failed }

public sealed class CheckResult
{
    public CheckStatus Status { get; }
    /// <summary>Latest release (null for NoReleases, Unreachable and Failed).</summary>
    public ReleaseInfo Release { get; }
    /// <summary>Short German text for the state line, or null for the dialog's default.</summary>
    public string Message { get; }
    /// <summary>German explanation shown below the state line, or null.</summary>
    public string Detail { get; }
    public CheckResult(CheckStatus status, ReleaseInfo release = null, string message = null, string detail = null)
    {
        Status = status;
        Release = release;
        Message = message;
        Detail = detail;
    }
}

/// <summary>Everything the helper script needs, produced by <see cref="Updater.PrepareAsync"/>.</summary>
public sealed class PreparedUpdate
{
    public string OldVersion { get; init; }
    public string NewVersion { get; init; }
    public string StagingDir { get; init; }
    public string BackupZip { get; init; }
    public string HelperScript { get; init; }
    public IReadOnlyList<string> StaleFiles { get; init; }
    /// <summary>0.49: world format of the unpacked version, null if the package does not say.</summary>
    public int? WorldFormat { get; init; }
}

/// <summary>An expected failure with a German message that can be shown as is.</summary>
public sealed class UpdaterException : Exception
{
    public UpdaterException(string message, Exception inner = null) : base(message, inner) { }
}

/// <summary>
/// In-game updater (UI-free): finds the latest release of the game's GitHub repository
/// (anonymous REST API; 0.49: only a copy run from its source folder asks the GitHub CLI when that fails),
/// downloads the release asset "Gnomeworks-&lt;version&gt;.zip" into the update folder,
/// extracts it safely into a staging folder, backs up the installed files and writes a
/// PowerShell helper that – after the game has quit – copies the new version over the
/// source folder without deleting other files, removes stale source files listed by the
/// release manifests, re-imports the assets and starts "Spiel starten.cmd" again.
/// Everything is logged to update.log in the update folder.
/// 0.35: an exported player build (Gnomeworks.exe / Gnomeworks.x86_64) installs
/// "Gnomeworks-&lt;version&gt;-&lt;platform&gt;.zip" instead: the helper (PowerShell on Windows, sh on Linux)
/// waits for the game to quit, copies the new build over the program folder and starts the new binary.
/// Saves, settings and user mods live in user:// and are never touched.
/// Only <see cref="FromEngine"/> touches Godot; all work runs off the main thread.
/// </summary>
public sealed class Updater
{
    public const string Repo = "FreeSoccerHDX/TheGame";
    public const string UserAgent = "Gnomeworks-Updater";
    /// <summary>File list written into every release by tools/make_release.ps1.</summary>
    public const string ManifestFile = "release_manifest.txt";
    public const string LauncherFile = "Spiel starten.cmd";
    public const string ProjectFile = "project.godot";

    public static string AssetNameFor(string version) => ReleaseAssets.SourceZip(version);
    public static string ReleasesUrl => $"https://github.com/{Repo}/releases";

    // Folders of the install that are backed up (plus every top-level folder the new version brings).
    static readonly string[] BackupFolders = { "src", "data", "assets", "shaders", "scenes", "tools", "docs" };
    // Never extracted, backed up or copied: Godot cache, build output, tool caches.
    static readonly HashSet<string> ExcludedDirs = new(StringComparer.OrdinalIgnoreCase) { ".godot", "bin", "obj", "__pycache__", ".vs" };

    const int MaxZipEntries = 20000;
    const long MaxUnpackedBytes = 2L << 30;
    static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(30);
    static readonly TimeSpan ApiTimeout = TimeSpan.FromSeconds(20);
    static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(90);
    static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(30);
    static readonly UTF8Encoding Utf8NoBom = new(false);

    public string InstalledVersion { get; }
    /// <summary>Folder of the running project (res://), without trailing separator.</summary>
    public string InstallDir { get; }
    /// <summary>Working folder of the updater (user://update unless overridden).</summary>
    public string UpdateDir { get; }
    public string GodotExecutable { get; }
    public int GameProcessId { get; }
    public string GameProcessName { get; }
    public bool IsExportedBuild { get; }
    /// <summary>0.35: "windows"/"linux" for an exported player build, null for a source install (or an unknown OS).</summary>
    public string BuildPlatform => IsExportedBuild ? ReleaseAssets.CurrentPlatform : null;
    /// <summary>0.35: the release asset this copy installs.</summary>
    public string WantedAssetName(string version) => ReleaseAssets.WantedAsset(version, BuildPlatform);

    /// <summary>Test hook --update-test-zip: use this local zip as the "latest release".</summary>
    public string TestZip { get; init; }
    /// <summary>Test hook --update-dry-run: the helper only logs what it would do.</summary>
    public bool DryRun { get; init; }
    /// <summary>Test hook --update-no-restart: the helper installs but does not start the game.</summary>
    public bool NoRestart { get; init; }
    /// <summary>0.35 test hook --update-test-url=URL (with --update-test-zip): fetch the package over HTTP from this URL.</summary>
    public string TestUrl { get; init; }
    /// <summary>0.35 test hook --update-test-mbps=N: the local test package is copied at about N MB/s (visible progress).</summary>
    public double TestMbps { get; init; }
    /// <summary>Test hook --update-no-gh: never ask the GitHub CLI.</summary>
    public bool SkipGitHubCli { get; set; }
    /// <summary>Address of the question for the newest release (tests answer it themselves).</summary>
    public string ApiUrl { get; init; } = $"https://api.github.com/repos/{Repo}/releases/latest";

    /// <summary>Receives every log line (e.g. GD.Print); may be called from worker threads.</summary>
    public Action<string> LogSink { get; set; }

    public string LogPath => Path.Combine(UpdateDir, "update.log");
    public string StagingDir => Path.Combine(UpdateDir, "staging");
    public string DownloadDir => Path.Combine(UpdateDir, "download");
    /// <summary>Test runs never wait for a key press and hide the helper window.</summary>
    public bool Unattended => DryRun || NoRestart;

    long _progressDone;
    long _progressTotal;
    volatile string _step = "";
    readonly object _logLock = new();
    bool _logRotated;

    public Updater(string installedVersion, string installDir, string updateDir, string godotExecutable,
                   int processId, string processName, bool exportedBuild)
    {
        InstalledVersion = string.IsNullOrWhiteSpace(installedVersion) ? "0.0.0" : installedVersion.Trim();
        InstallDir = NormalizeDir(installDir);
        UpdateDir = NormalizeDir(updateDir);
        GodotExecutable = string.IsNullOrEmpty(godotExecutable) ? "" : Path.GetFullPath(godotExecutable);
        GameProcessId = processId;
        GameProcessName = processName ?? "";
        IsExportedBuild = exportedBuild;
    }

    /// <summary>Creates the updater for the running game. Main thread only (reads Godot state).</summary>
    public static Updater FromEngine(CmdArgs args)
    {
        string version = Godot.ProjectSettings.GetSetting("application/config/version", "0.0.0").AsString();
        bool exported = Godot.OS.HasFeature("template");
        // 0.35: an exported build lives next to its binary (res:// is inside the pck there).
        string install = exported ? Path.GetDirectoryName(Godot.OS.GetExecutablePath()) : Godot.ProjectSettings.GlobalizePath("res://");
        string updateDir = args?.Get("update-dir");
        if (string.IsNullOrWhiteSpace(updateDir)) updateDir = DefaultUpdateDir();
        string testZip = args?.Get("update-test-zip");
        string processName;
        using (var self = Process.GetCurrentProcess()) processName = self.ProcessName;
        return new Updater(version, install, updateDir, Godot.OS.GetExecutablePath(), Godot.OS.GetProcessId(),
                           processName, exported)
        {
            TestZip = string.IsNullOrWhiteSpace(testZip) ? null : Path.GetFullPath(testZip),
            DryRun = args?.Has("update-dry-run") ?? false,
            NoRestart = args?.Has("update-no-restart") ?? false,
            SkipGitHubCli = args?.Has("update-no-gh") ?? false,
            TestUrl = args?.Get("update-test-url"),
            TestMbps = double.TryParse(args?.Get("update-test-mbps"), NumberStyles.Float, CultureInfo.InvariantCulture, out var mbps) ? mbps : 0,
        };
    }

    /// <summary>
    /// Working folder. 0.49: on Windows below %LOCALAPPDATA% (downloads and program backups of some 100 MB do not belong into the
    /// roaming profile); elsewhere user://update as before. Main thread only.
    /// </summary>
    public static string DefaultUpdateDir()
    {
        string local = OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) : "";
        return string.IsNullOrEmpty(local) ? OldUpdateDir() : Path.Combine(local, "Gnomeworks", "update");
    }

    /// <summary>The updater's folder up to 0.48.</summary>
    public static string OldUpdateDir() => Godot.ProjectSettings.GlobalizePath("user://update");

    // ---------------------------------------------------------------- progress (polled by the UI)

    /// <summary>Bytes (download) or items (unpack, backup) done of the current step.</summary>
    public long ProgressDone => Interlocked.Read(ref _progressDone);
    /// <summary>Total of the current step, 0 if unknown.</summary>
    public long ProgressTotal => Interlocked.Read(ref _progressTotal);
    /// <summary>German description of the current installation step.</summary>
    public string ProgressStep => _step;

    void SetProgress(long done, long total)
    {
        Interlocked.Exchange(ref _progressDone, done);
        Interlocked.Exchange(ref _progressTotal, total);
    }

    void SetStep(string step)
    {
        _step = step;
        SetProgress(0, 0);
        Log(step);
    }

    // ---------------------------------------------------------------- log

    public void Log(string message)
    {
        LogSink?.Invoke(message);
        string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [game] {message}\r\n";
        lock (_logLock)
        {
            try
            {
                Directory.CreateDirectory(UpdateDir);
                if (!_logRotated)
                {
                    _logRotated = true;
                    var info = new FileInfo(LogPath);
                    if (info.Exists && info.Length > 1_000_000) File.Move(LogPath, LogPath + ".old", true);
                }
                File.AppendAllText(LogPath, line, Utf8NoBom);
            }
            catch (Exception)
            {
                // Logging must never break the update itself.
            }
        }
    }

    // ---------------------------------------------------------------- versions

    /// <summary>"v0.4.1" / "0.4" / "1.2.3-beta" → numeric parts, or null if not a version.</summary>
    public static int[] ParseVersion(string version)
    {
        if (string.IsNullOrWhiteSpace(version)) return null;
        string v = version.Trim();
        if (v.StartsWith('v') || v.StartsWith('V')) v = v[1..];
        int cut = v.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut >= 0) v = v[..cut];
        var parts = v.Split('.');
        var numbers = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i])) return null;
        return numbers;
    }

    /// <summary>Numeric comparison (leading v ignored, missing parts = 0); a pre-release is older than its release.</summary>
    public static int CompareVersions(string a, string b)
    {
        var x = ParseVersion(a) ?? Array.Empty<int>();
        var y = ParseVersion(b) ?? Array.Empty<int>();
        for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            int xi = i < x.Length ? x[i] : 0, yi = i < y.Length ? y[i] : 0;
            if (xi != yi) return xi < yi ? -1 : 1;
        }
        bool preA = IsPreRelease(a), preB = IsPreRelease(b);
        return preA == preB ? 0 : preA ? -1 : 1;
    }

    static bool IsPreRelease(string v) => v != null && v.Trim().Contains('-');

    public static string StripV(string tag)
    {
        string t = (tag ?? "").Trim();
        return t.StartsWith('v') || t.StartsWith('V') ? t[1..] : t;
    }

    /// <summary>Reads application/config/version from the text of a project.godot, or null.</summary>
    public static string ReadProjectVersion(string projectGodot)
    {
        if (projectGodot == null) return null;
        string section = "";
        foreach (var raw in projectGodot.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']')) { section = line[1..^1]; continue; }
            if (section != "application" || !line.StartsWith("config/version")) continue;
            int eq = line.IndexOf('=');
            if (eq < 0) continue;
            if (line[..eq].Trim() != "config/version") continue;
            return line[(eq + 1)..].Trim().Trim('"');
        }
        return null;
    }

    // ---------------------------------------------------------------- install target

    public static bool IsSourceFolder(string dir) =>
        !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, ProjectFile)) && File.Exists(Path.Combine(dir, LauncherFile));

    /// <summary>Null if this copy can update itself; otherwise a German explanation why not.</summary>
    public string InstallBlocker()
    {
        if (IsExportedBuild)
        {
            // 0.35: player builds update themselves on Windows and Linux.
            if (BuildPlatform == null)
                return $"Für dieses Betriebssystem gibt es keine fertige Version. Bitte manuell aktualisieren: {ReleasesUrl}";
            if (IsInside(UpdateDir, InstallDir) || IsInside(InstallDir, UpdateDir))
                return "Der Update-Ordner liegt im Spielordner (oder umgekehrt) – Installation nicht möglich.";
            if (!File.Exists(Path.Combine(InstallDir, ReleaseAssets.Binary(BuildPlatform))))
                return $"Im Spielordner fehlt „{ReleaseAssets.Binary(BuildPlatform)}“ – hier kann nicht automatisch installiert werden. Bitte manuell aktualisieren: {ReleasesUrl}";
            return null;
        }
        if (!OperatingSystem.IsWindows())
            return "Automatisches Installieren gibt es nur unter Windows. Bitte die neue Version manuell von der Release-Seite herunterladen.";
        if (IsExportedBuild || !IsSourceFolder(InstallDir))
            return $"Das Spiel läuft nicht aus seinem Quellordner (mit „{LauncherFile}“) – hier kann nicht automatisch installiert werden. " +
                   $"Bitte die neue Version manuell herunterladen: {ReleasesUrl}";
        if (IsInside(UpdateDir, InstallDir) || IsInside(InstallDir, UpdateDir))
            return "Der Update-Ordner liegt im Spielordner (oder umgekehrt) – Installation nicht möglich.";
        if (string.IsNullOrEmpty(GodotExecutable) || !File.Exists(GodotExecutable))
            return "Die Godot-Programmdatei wurde nicht gefunden – Installation nicht möglich.";
        return null;
    }

    // ---------------------------------------------------------------- check

    /// <summary>Finds the latest release and compares it with the installed version (off the main thread).</summary>
    public Task<CheckResult> CheckAsync(CancellationToken ct) => Task.Run(() => CheckCore(ct), ct);

    async Task<CheckResult> CheckCore(CancellationToken ct)
    {
        Log($"Suche nach Updates – installiert: {InstalledVersion}, Ordner: {InstallDir}");
        if (TestZip != null)
        {
            try
            {
                return Evaluate(ReadTestZip(TestZip));
            }
            catch (UpdaterException e)
            {
                Log("Testpaket: " + e.Message);
                return new CheckResult(CheckStatus.Failed, null, e.Message);
            }
        }

        var api = await QueryWithApi(ct);
        if (api.Release != null) return Evaluate(api.Release);
        // 0.49: the GitHub CLI is a tool of developers; players never see it. It helps when the anonymous limit is used up.
        string gh = IsExportedBuild || SkipGitHubCli || api.Offline ? null : FindGitHubCli();
        if (gh == null) return api.Result;
        var cli = await QueryWithCli(gh, ct);
        if (cli.Release != null) return Evaluate(cli.Release);
        Log("GitHub CLI: " + (cli.NoReleases ? "kein veröffentlichtes Release." : cli.Problem));
        return cli.NoReleases ? new CheckResult(CheckStatus.NoReleases) : api.Result;
    }

    CheckResult Evaluate(ReleaseInfo release)
    {
        if (ParseVersion(release.Version) == null)
        {
            Log($"Unbekanntes Versionsformat im Release-Tag „{release.Tag}“.");
            return new CheckResult(CheckStatus.Failed, null, $"Unbekanntes Versionsformat „{release.Tag}“",
                "Release-Tags müssen wie „v0.4.0“ aufgebaut sein.");
        }
        int cmp = CompareVersions(release.Version, InstalledVersion);
        Log($"Neuestes Release: {release.Tag} ({release.Source}), Paket: {release.AssetName ?? "fehlt"} – Vergleich mit {InstalledVersion}: {cmp}");
        if (cmp <= 0)
        {
            string detail = cmp < 0
                ? $"Installiert ist {InstalledVersion} – neuer als die neueste Veröffentlichung {release.Version}."
                : null;
            return new CheckResult(CheckStatus.UpToDate, release, null, detail);
        }
        string missing = release.AssetName == null
            ? $"Das Release {release.Tag} enthält kein Paket „{WantedAssetName(release.Version)}“ – bitte manuell aktualisieren: {release.PageUrl}"
            : null;
        return new CheckResult(CheckStatus.UpdateAvailable, release, null, missing);
    }

    ReleaseInfo ReadTestZip(string path)
    {
        if (!File.Exists(path)) throw new UpdaterException($"Testpaket nicht gefunden: {path}");
        string version;
        int? format = null;
        try
        {
            using var zip = ZipFile.OpenRead(path);
            // 0.35: a player build carries build_info.txt, a source package project.godot.
            string marker = IsExportedBuild ? ReleaseAssets.BuildInfoFile : ProjectFile;
            string root = FindPackageRoot(zip, marker);
            var entry = zip.Entries.First(e => NormalizeEntry(e.FullName).Equals(root + marker, StringComparison.OrdinalIgnoreCase));
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            string text = reader.ReadToEnd();
            version = IsExportedBuild ? ReleaseAssets.ParseBuildInfo(text).Version : ReadProjectVersion(text);
            if (IsExportedBuild) format = ReleaseAssets.ParseWorldFormat(text);
        }
        catch (InvalidDataException e)
        {
            throw new UpdaterException($"Testpaket ist kein gültiges Zip: {e.Message}", e);
        }
        if (ParseVersion(version) == null) throw new UpdaterException($"Testpaket ohne gültige Version (project.godot: „{version}“).");
        Log($"Testpaket {path}: Version {version}");
        return new ReleaseInfo
        {
            Tag = "v" + version,
            Version = version,
            Title = $"Testpaket {version}",
            Notes = $"## Lokales Testpaket\n\nGestartet mit `--update-test-zip`. Statt GitHub wird dieses Paket verwendet:\n\n- {Path.GetFileName(path)}\n- {UiSize(new FileInfo(path).Length)}",
            PublishedAt = File.GetLastWriteTime(path),
            AssetName = Path.GetFileName(path),
            AssetSize = new FileInfo(path).Length,
            Source = string.IsNullOrEmpty(TestUrl) ? ReleaseSource.LocalZip : ReleaseSource.GitHubApi,
            AssetUrl = string.IsNullOrEmpty(TestUrl) ? null : TestUrl,
            WorldFormat = format,
            LocalZip = path,
        };
    }

    sealed class CliOutcome
    {
        public ReleaseInfo Release;
        public bool NoReleases;
        public string Problem;
    }

    async Task<CliOutcome> QueryWithCli(string gh, CancellationToken ct)
    {
        Log($"Frage GitHub CLI ({gh}) …");
        ProcessResult view;
        try
        {
            view = await RunProcess(gh, new[] { "release", "view", "--repo", Repo, "--json", "tagName,name,body,publishedAt,assets" }, CheckTimeout, ct);
        }
        catch (TimeoutException)
        {
            return new CliOutcome { Problem = "Die GitHub CLI hat nicht rechtzeitig geantwortet." };
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return new CliOutcome { Problem = "Die GitHub CLI ließ sich nicht starten: " + e.Message };
        }

        if (view.ExitCode == 0)
        {
            try
            {
                return new CliOutcome { Release = ParseRelease(view.StdOut, ReleaseSource.GitHubCli, WantedAssetName) };
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
            {
                return new CliOutcome { Problem = "Unerwartete Antwort der GitHub CLI: " + e.Message };
            }
        }

        string error = FirstLine(view.StdErr + "\n" + view.StdOut);
        if (view.ExitCode == 4 || Contains(error, "gh auth login") || Contains(error, "not logged"))
            return new CliOutcome { Problem = "Die GitHub CLI ist auf diesem PC nicht angemeldet." };
        if (Contains(error, "release not found"))
        {
            // "releases/latest" answers 404 both for "no release yet" and for "no access";
            // the release list (GraphQL) tells the two apart.
            ProcessResult list;
            try
            {
                list = await RunProcess(gh, new[] { "release", "list", "--repo", Repo, "--limit", "1" }, CheckTimeout, ct);
            }
            catch (TimeoutException)
            {
                return new CliOutcome { Problem = "Die GitHub CLI hat nicht rechtzeitig geantwortet." };
            }
            if (list.ExitCode == 0) return new CliOutcome { NoReleases = true };
            error = FirstLine(list.StdErr + "\n" + list.StdOut);
        }
        if (Contains(error, "Could not resolve to a Repository") || Contains(error, "HTTP 404") || Contains(error, "Not Found"))
            return new CliOutcome { Problem = "Die GitHub CLI hat mit dem angemeldeten Konto keinen Zugriff auf das Repository." };
        return new CliOutcome { Problem = $"GitHub CLI: {error} (Code {view.ExitCode})" };
    }

    sealed class ApiOutcome
    {
        public ReleaseInfo Release;
        public CheckResult Result;
        /// <summary>No connection at all: asking another way is pointless.</summary>
        public bool Offline;
    }

    async Task<ApiOutcome> QueryWithApi(CancellationToken ct)
    {
        Log("Frage GitHub nach der neuesten Version …");
        static ApiOutcome Failed(string message, string detail, bool offline = false) =>
            new() { Result = new CheckResult(CheckStatus.Unreachable, null, message, detail), Offline = offline };
        const string Later = "Versuche es später noch einmal oder öffne die Download-Seite im Browser.";
        try
        {
            using var http = CreateHttp();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ApiTimeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, ApiUrl);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            using var response = await http.SendAsync(request, timeout.Token);
            Log($"GitHub-API: HTTP {(int)response.StatusCode}");
            if (response.IsSuccessStatusCode)
            {
                string json = await response.Content.ReadAsStringAsync(timeout.Token);
                return new ApiOutcome { Release = ParseRelease(json, ReleaseSource.GitHubApi, WantedAssetName) };
            }
            if (response.StatusCode == HttpStatusCode.NotFound) return new ApiOutcome { Result = new CheckResult(CheckStatus.NoReleases) };
            if (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429)
                return Failed("GitHub nimmt gerade keine Anfrage an", "Von deinem Internetanschluss kamen in der letzten Stunde zu viele Anfragen. " + Later);
            return Failed("GitHub ist gerade nicht erreichbar", $"Die Antwort war HTTP {(int)response.StatusCode}. {Later}");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Failed("GitHub antwortet nicht", Later);
        }
        catch (HttpRequestException e)
        {
            Log($"GitHub-API: {e.HttpRequestError}: {e.Message}");
            return e.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError
                ? Failed("Keine Internetverbindung", "Das Spiel erreicht GitHub nicht. Prüfe deine Verbindung und versuche es noch einmal.", offline: true)
                : Failed("GitHub ist gerade nicht erreichbar", Later);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            Log("GitHub-API: " + e.Message);
            return new ApiOutcome { Result = new CheckResult(CheckStatus.Failed, null, "Unerwartete Antwort von GitHub", Later) };
        }
    }

    /// <summary>
    /// Parses "gh release view --json" output or a REST release object. <paramref name="assetNameFor"/> names the
    /// asset to install for a version (default: the source package).
    /// </summary>
    public static ReleaseInfo ParseRelease(string json, ReleaseSource source, Func<string, string> assetNameFor = null)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string tag = Str(root, "tagName") ?? Str(root, "tag_name") ?? throw new InvalidOperationException("Release ohne Tag.");
        string version = StripV(tag);
        string wanted = (assetNameFor ?? AssetNameFor)(version);
        DateTimeOffset? published = null;
        string date = Str(root, "publishedAt") ?? Str(root, "published_at");
        if (DateTimeOffset.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d)) published = d;

        string assetName = null, assetUrl = null, apiUrl = null, sha = null, sumsUrl = null, sumsApi = null;
        long assetSize = 0;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                string name = Str(a, "name");
                if (string.Equals(name, ReleaseChecksums.SumsAsset, StringComparison.Ordinal)) // 0.43
                {
                    sumsUrl = Str(a, "browser_download_url") ?? Str(a, "url");
                    sumsApi = Str(a, "apiUrl") ?? (Str(a, "browser_download_url") != null ? Str(a, "url") : null);
                    continue;
                }
                if (assetName != null || !string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase)) continue;
                assetName = name;
                assetUrl = Str(a, "browser_download_url") ?? Str(a, "url");
                // gh: "apiUrl"; REST: "url" is the API address (browser_download_url the public one).
                apiUrl = Str(a, "apiUrl") ?? (Str(a, "browser_download_url") != null ? Str(a, "url") : null);
                if (a.TryGetProperty("size", out var size) && size.ValueKind == JsonValueKind.Number) assetSize = size.GetInt64();
                sha = ReleaseChecksums.FromDigest(Str(a, "digest")); // 0.43
            }
        }
        return new ReleaseInfo
        {
            Tag = tag,
            Version = version,
            Title = Str(root, "name"),
            Notes = Str(root, "body") ?? "",
            WorldFormat = UpdateRules.FormatInNotes(Str(root, "body")),
            PublishedAt = published,
            AssetName = assetName,
            AssetUrl = assetUrl,
            AssetApiUrl = apiUrl,
            AssetSize = assetSize,
            AssetSha256 = sha,
            SumsUrl = sumsUrl,
            SumsApiUrl = sumsApi,
            Source = source,
        };
    }

    static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    // ---------------------------------------------------------------- download

    /// <summary>Downloads the release asset into the update folder; returns the zip path (off the main thread).</summary>
    public Task<string> DownloadAsync(ReleaseInfo release, CancellationToken ct)
    {
        // Reset synchronously so the UI never shows the previous step's progress.
        _step = "Lade herunter …";
        SetProgress(0, release?.AssetSize ?? 0);
        return Task.Run(() => DownloadCore(release, ct), ct);
    }

    async Task<string> DownloadCore(ReleaseInfo release, CancellationToken ct)
    {
        if (release?.AssetName == null) throw new UpdaterException("Das Release enthält kein Installationspaket.");
        ResetOwnDir(DownloadDir);
        string target = Path.Combine(DownloadDir, SafeFileName(release.AssetName));
        Log($"Download {release.AssetName} ({release.Source}) nach {target}");
        try
        {
            switch (release.Source)
            {
                case ReleaseSource.LocalZip:
                    await CopyWithProgress(release.LocalZip, target, ct);
                    break;
                case ReleaseSource.GitHubCli:
                    await DownloadWithCli(release, target, ct);
                    break;
                default:
                    if (string.IsNullOrEmpty(release.AssetUrl)) throw new UpdaterException("Keine Download-Adresse für das Paket.");
                    await DownloadWithHttp(release.AssetUrl, null, release.AssetSize, target, ct);
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            Log("Download abgebrochen.");
            TryDeleteDir(DownloadDir);
            throw;
        }
        long length = new FileInfo(target).Length;
        if (release.AssetSize > 0 && length != release.AssetSize)
            throw new UpdaterException($"Download unvollständig: {UiSize(length)} statt {UiSize(release.AssetSize)}.");
        Log($"Download fertig: {UiSize(length)}");
        await VerifyChecksum(release, target, ct);
        return target;
    }

    /// <summary>
    /// 0.43: the download must match GitHub's digest or the release's SHA256SUMS, else it is deleted and the update
    /// stops. A local test package is checked against a SHA256SUMS beside it (without one: logged, not checked).
    /// </summary>
    async Task VerifyChecksum(ReleaseInfo release, string target, CancellationToken ct)
    {
        string want = release.AssetSha256, from = "GitHub";
        if (want == null)
        {
            want = ReleaseChecksums.Find(await FetchSums(release, ct), release.AssetName);
            from = ReleaseChecksums.SumsAsset;
        }
        if (want == null)
        {
            if (!string.IsNullOrEmpty(release.LocalZip))
            {
                Log($"Testpaket ohne {ReleaseChecksums.SumsAsset} daneben – Prüfsumme nicht geprüft.");
                return;
            }
            Log("Prüfsumme fehlt – Update abgebrochen.");
            TryDeleteDir(DownloadDir);
            throw new UpdaterException(ReleaseChecksums.TextMissing);
        }
        string have = ReleaseChecksums.OfFile(target);
        if (!string.Equals(have, want, StringComparison.OrdinalIgnoreCase))
        {
            Log($"Prüfsumme falsch ({from}): erwartet {want}, Download {have} – Update abgebrochen.");
            TryDeleteDir(DownloadDir);
            throw new UpdaterException(ReleaseChecksums.TextMismatch);
        }
        Log($"Prüfsumme stimmt ({from}): {want}");
    }

    /// <summary>0.43: text of the release's SHA256SUMS (test package: the file beside the zip), or null.</summary>
    async Task<string> FetchSums(ReleaseInfo release, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(release.LocalZip))
        {
            string beside = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(release.LocalZip)) ?? "", ReleaseChecksums.SumsAsset);
            return File.Exists(beside) ? await File.ReadAllTextAsync(beside, ct) : null;
        }
        try
        {
            if (release.Source == ReleaseSource.GitHubCli && FindGitHubCli() is { } gh)
            {
                string token = release.SumsApiUrl != null ? await GitHubCliToken(gh, ct) : null;
                if (token != null) return await FetchSmallText(release.SumsApiUrl, token, ct);
                string tmp = Path.Combine(DownloadDir, "sums");
                Directory.CreateDirectory(tmp);
                var r = await RunProcess(gh, new[] { "release", "download", release.Tag, "--repo", Repo, "--pattern", ReleaseChecksums.SumsAsset, "--dir", tmp, "--clobber" },
                                         CheckTimeout, ct);
                string file = Path.Combine(tmp, ReleaseChecksums.SumsAsset);
                string text = r.ExitCode == 0 && File.Exists(file) ? await File.ReadAllTextAsync(file, ct) : null;
                TryDeleteDir(tmp);
                return text;
            }
            return release.SumsUrl != null ? await FetchSmallText(release.SumsUrl, null, ct) : null;
        }
        catch (Exception e) when (e is UpdaterException or HttpRequestException or IOException or TimeoutException
                                      or InvalidOperationException or System.ComponentModel.Win32Exception
                                      || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            Log($"{ReleaseChecksums.SumsAsset} nicht geladen: {e.Message}");
            return null;
        }
    }

    /// <summary>0.43: a small text asset (at most 1 MB) over HTTP; with a token through the REST API.</summary>
    async Task<string> FetchSmallText(string url, string token, CancellationToken ct)
    {
        using var http = CreateHttp();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ApiTimeout);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd("application/octet-stream");
        if (token != null)
        {
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        }
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (!response.IsSuccessStatusCode) throw new UpdaterException($"HTTP {(int)response.StatusCode}");
        if (response.Content.Headers.ContentLength > 1 << 20) throw new UpdaterException("zu groß");
        string text = await response.Content.ReadAsStringAsync(timeout.Token);
        return text.Length > 1 << 20 ? null : text;
    }

    async Task CopyWithProgress(string source, string target, CancellationToken ct)
    {
        if (!File.Exists(source)) throw new UpdaterException($"Paket nicht gefunden: {source}");
        long total = new FileInfo(source).Length, done = 0;
        var buffer = new byte[1 << 16];
        var clock = Stopwatch.StartNew();
        await using (var src = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
        await using (var dst = new FileStream(target + ".part", FileMode.Create, FileAccess.Write))
        {
            int n;
            while ((n = await src.ReadAsync(buffer, ct)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, n), ct);
                done += n;
                ReportDownload(done, total);
                if (TestMbps > 0)
                {
                    double ahead = done / (TestMbps * 1024 * 1024) - clock.Elapsed.TotalSeconds;
                    if (ahead > 0.005) await Task.Delay(TimeSpan.FromSeconds(ahead), ct);
                }
            }
        }
        File.Move(target + ".part", target, true);
    }

    int _loggedDecile = -1;

    /// <summary>0.35: download progress in bytes; every further 10 % also goes into update.log (proof of a smooth bar).</summary>
    void ReportDownload(long done, long total)
    {
        SetProgress(done, total);
        if (total <= 0) return;
        int decile = (int)Math.Clamp(done * 10 / total, 0, 10);
        if (done == 0) _loggedDecile = 0;
        if (decile <= _loggedDecile) return;
        _loggedDecile = decile;
        Log($"Download {decile * 10} % ({UiSize(done)} von {UiSize(total)})");
    }

    /// <summary>The token the GitHub CLI is signed in with (never logged), or null.</summary>
    async Task<string> GitHubCliToken(string gh, CancellationToken ct)
    {
        try
        {
            var r = await RunProcess(gh, new[] { "auth", "token", "--hostname", "github.com" }, CheckTimeout, ct);
            string token = r.ExitCode == 0 ? r.StdOut.Trim() : null;
            return string.IsNullOrEmpty(token) || token.Contains(' ') || token.Contains('\n') ? null : token;
        }
        catch (Exception e) when (e is TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    async Task DownloadWithCli(ReleaseInfo release, string target, CancellationToken ct)
    {
        string gh = FindGitHubCli() ?? throw new UpdaterException("Die GitHub CLI (gh) wurde nicht gefunden.");
        // 0.35: real byte progress – fetch the asset through the REST API with the CLI's token (works for a private
        // repository too); "gh release download" only as the fallback (its progress is the growing file).
        if (!string.IsNullOrEmpty(release.AssetApiUrl))
        {
            string token = await GitHubCliToken(gh, ct);
            if (token != null)
            {
                try
                {
                    Log("Download über die GitHub-API mit der Anmeldung der GitHub CLI …");
                    await DownloadWithHttp(release.AssetApiUrl, token, release.AssetSize, target, ct);
                    return;
                }
                catch (UpdaterException e)
                {
                    Log("Download über die API fehlgeschlagen: " + e.Message + " – versuche „gh release download“.");
                    SetProgress(0, release.AssetSize);
                }
            }
        }
        string tmp = Path.Combine(DownloadDir, "gh");
        Directory.CreateDirectory(tmp);
        using var run = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var task = RunProcess(gh, new[] { "release", "download", release.Tag, "--repo", Repo, "--pattern", release.AssetName, "--dir", tmp, "--clobber" },
                              DownloadTimeout, run.Token);
        // gh shows no machine-readable progress: watch the file grow instead.
        long last = -1;
        var quiet = Stopwatch.StartNew();
        bool stalled = false;
        while (!task.IsCompleted)
        {
            await Task.WhenAny(task, Task.Delay(250, CancellationToken.None));
            long size = DirectorySize(tmp);
            ReportDownload(size, release.AssetSize);
            if (size != last)
            {
                last = size;
                quiet.Restart();
            }
            else if (!stalled && quiet.Elapsed > StallTimeout)
            {
                stalled = true;
                run.Cancel();
            }
        }
        ProcessResult result;
        try
        {
            result = await task;
        }
        catch (OperationCanceledException) when (stalled && !ct.IsCancellationRequested)
        {
            throw new UpdaterException($"Der Download kommt seit {StallTimeout.TotalSeconds:0} s nicht voran – abgebrochen.");
        }
        catch (TimeoutException)
        {
            throw new UpdaterException("Der Download hat zu lange gedauert – abgebrochen.");
        }
        if (result.ExitCode != 0) throw new UpdaterException("GitHub CLI: " + FirstLine(result.StdErr + "\n" + result.StdOut));
        string file = Path.Combine(tmp, release.AssetName);
        if (!File.Exists(file)) throw new UpdaterException($"Die GitHub CLI hat „{release.AssetName}“ nicht geliefert.");
        File.Move(file, target, true);
        TryDeleteDir(tmp);
    }

    /// <summary>
    /// Streams <paramref name="url"/> into <paramref name="target"/> with byte progress. With a token (API asset URL)
    /// the request is authorized; .NET drops the header on the redirect to GitHub's storage host.
    /// </summary>
    async Task DownloadWithHttp(string url, string token, long expectedSize, string target, CancellationToken ct)
    {
        using var http = CreateHttp();
        using var watchdog = CancellationTokenSource.CreateLinkedTokenSource(ct);
        watchdog.CancelAfter(StallTimeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.ParseAdd("application/octet-stream");
            if (token != null)
            {
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            }
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, watchdog.Token);
            if (!response.IsSuccessStatusCode) throw new UpdaterException($"Download fehlgeschlagen: HTTP {(int)response.StatusCode}.");
            long total = response.Content.Headers.ContentLength ?? expectedSize, done = 0;
            ReportDownload(0, total);
            var buffer = new byte[1 << 16];
            await using (var src = await response.Content.ReadAsStreamAsync(watchdog.Token))
            await using (var dst = new FileStream(target + ".part", FileMode.Create, FileAccess.Write))
            {
                while (true)
                {
                    watchdog.CancelAfter(StallTimeout); // restarts the stall timer for every chunk
                    int n = await src.ReadAsync(buffer, watchdog.Token);
                    if (n == 0) break;
                    await dst.WriteAsync(buffer.AsMemory(0, n), ct);
                    done += n;
                    ReportDownload(done, total);
                }
            }
            File.Move(target + ".part", target, true);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new UpdaterException($"Der Download kommt seit {StallTimeout.TotalSeconds:0} s nicht voran – abgebrochen.");
        }
        catch (HttpRequestException e)
        {
            throw new UpdaterException("Download fehlgeschlagen: " + e.Message, e);
        }
    }

    // ---------------------------------------------------------------- install preparation

    /// <summary>
    /// Extracts and verifies the package, backs up the installed files and writes the helper
    /// script (off the main thread). Nothing in the install folder is changed yet.
    /// </summary>
    public Task<PreparedUpdate> PrepareAsync(ReleaseInfo release, string zipPath, CancellationToken ct)
    {
        _step = "Bereite die Installation vor …";
        SetProgress(0, 0);
        return Task.Run(() => PrepareCore(release, zipPath, ct), ct);
    }

    PreparedUpdate PrepareCore(ReleaseInfo release, string zipPath, CancellationToken ct)
    {
        string blocker = InstallBlocker();
        if (blocker != null) throw new UpdaterException(blocker);
        Log($"Installation vorbereiten: {InstalledVersion} -> {release.Version}{(DryRun ? " (Probelauf)" : "")}{(NoRestart ? " (ohne Neustart)" : "")}");
        EnsureWritable(InstallDir);
        if (IsExportedBuild) return PrepareBuild(release, zipPath, ct);

        SetStep("Entpacke das Paket …");
        ResetOwnDir(StagingDir);
        int files = ExtractPackage(zipPath, StagingDir, ct, SetProgress);
        Log($"{files} Dateien nach {StagingDir} entpackt");

        SetStep("Prüfe das Paket …");
        string project = Path.Combine(StagingDir, ProjectFile);
        if (!File.Exists(project)) throw new UpdaterException("Das Paket enthält keine project.godot.");
        string packaged = ReadProjectVersion(File.ReadAllText(project, Encoding.UTF8));
        if (ParseVersion(packaged) == null || CompareVersions(packaged, release.Version) != 0)
            throw new UpdaterException($"Versionskonflikt: Das Paket enthält Version {packaged ?? "?"}, das Release heißt {release.Tag}.");
        if (!File.Exists(Path.Combine(StagingDir, LauncherFile)))
            throw new UpdaterException($"Das Paket enthält kein „{LauncherFile}“.");
        if (!File.Exists(Path.Combine(StagingDir, "Gnomeworks.csproj")))
            Log("Warnung: Das Paket enthält keine Gnomeworks.csproj.");
        var stale = FindStaleFiles(StagingDir);

        SetStep("Sichere die installierte Version …");
        var topDirs = Directory.GetDirectories(StagingDir).Select(Path.GetFileName);
        string backup = CreateBackup(topDirs, ct);

        SetStep("Bereite die Installation vor …");
        string staleList = Path.Combine(UpdateDir, "stale_files.txt");
        File.WriteAllLines(staleList,
            new[] { $"# Veraltete Quelldateien ({InstalledVersion} -> {release.Version}), vom Update-Helfer entfernt" }.Concat(stale), Utf8NoBom);
        string helper = WriteHelperScript(packaged, backup, staleList);
        Log($"Hilfsskript geschrieben: {helper}");
        return new PreparedUpdate
        {
            OldVersion = InstalledVersion,
            NewVersion = packaged,
            StagingDir = StagingDir,
            BackupZip = backup,
            StaleFiles = stale,
            WorldFormat = SourceWorldFormat(StagingDir),
            HelperScript = helper,
        };
    }

    /// <summary>0.49: the world format of an unpacked source package.</summary>
    static int? SourceWorldFormat(string dir)
    {
        string file = Path.Combine(dir, "src", "Game", "WorldFormat45.cs");
        return File.Exists(file) ? UpdateRules.FormatInSource(File.ReadAllText(file, Encoding.UTF8)) : null;
    }

    /// <summary>
    /// 0.35: player build. Extracts the platform zip, checks build_info.txt (version and platform) and the binary,
    /// backs up the installed program files (not user data: that lives in user://) and writes the helper.
    /// </summary>
    PreparedUpdate PrepareBuild(ReleaseInfo release, string zipPath, CancellationToken ct)
    {
        string platform = BuildPlatform ?? throw new UpdaterException("Für dieses Betriebssystem gibt es keine fertige Version.");
        SetStep("Entpacke das Paket …");
        ResetOwnDir(StagingDir);
        int files = ExtractPackage(zipPath, StagingDir, ct, SetProgress, ReleaseAssets.BuildInfoFile);
        Log($"{files} Dateien nach {StagingDir} entpackt");

        SetStep("Prüfe das Paket …");
        var (packaged, packagedPlatform) = ReleaseAssets.ParseBuildInfo(File.ReadAllText(Path.Combine(StagingDir, ReleaseAssets.BuildInfoFile), Encoding.UTF8));
        if (ParseVersion(packaged) == null || CompareVersions(packaged, release.Version) != 0)
            throw new UpdaterException($"Versionskonflikt: Das Paket enthält Version {packaged ?? "?"}, das Release heißt {release.Tag}.");
        if (packagedPlatform != platform)
            throw new UpdaterException($"Das Paket ist für „{packagedPlatform ?? "?"}“, dieses Spiel läuft unter „{platform}“.");
        foreach (var required in ReleaseAssets.Binaries(platform).Append(ReleaseAssets.PackFile))
            if (!File.Exists(Path.Combine(StagingDir, required))) throw new UpdaterException($"Das Paket enthält kein „{required}“.");
        if (!Directory.Exists(Path.Combine(StagingDir, ReleaseAssets.DotnetFolder(platform))))
            throw new UpdaterException($"Das Paket enthält keinen Ordner „{ReleaseAssets.DotnetFolder(platform)}“.");
        if (!OperatingSystem.IsWindows())
        {
            // Zip extraction keeps no executable bit on every system: set it on the staged binaries and scripts.
            foreach (var f in ReleaseAssets.Binaries(platform).Concat(new[] { "start.sh", "start-server.sh" }))
            {
                string path = Path.Combine(StagingDir, f);
                if (File.Exists(path))
                    File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
            }
        }

        SetStep("Sichere die installierte Version …");
        string backup = CreateBuildBackup(Directory.GetDirectories(StagingDir).Select(Path.GetFileName), ct);

        SetStep("Bereite die Installation vor …");
        string helper = OperatingSystem.IsWindows() ? WriteHelperScript(packaged, backup, "", platform) : WriteLinuxHelper(packaged, backup, platform);
        Log($"Hilfsskript geschrieben: {helper}");
        return new PreparedUpdate
        {
            OldVersion = InstalledVersion,
            NewVersion = packaged,
            StagingDir = StagingDir,
            BackupZip = backup,
            StaleFiles = Array.Empty<string>(),
            WorldFormat = ReleaseAssets.ParseWorldFormat(File.ReadAllText(Path.Combine(StagingDir, ReleaseAssets.BuildInfoFile), Encoding.UTF8)),
            HelperScript = helper,
        };
    }

    /// <summary>
    /// 0.35: zips the program files of a player build (top-level files, the .NET folder, mods and every folder the new
    /// build brings) into backup_&lt;version&gt;.zip; only folders that exist next to the binary.
    /// </summary>
    string CreateBuildBackup(IEnumerable<string> newDirs, CancellationToken ct)
    {
        var files = new List<(string Full, string Rel)>();
        foreach (var file in Directory.GetFiles(InstallDir))
        {
            string name = Path.GetFileName(file);
            if (!name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) files.Add((file, name));
        }
        foreach (var dir in newDirs.Append("mods").Distinct(StringComparer.OrdinalIgnoreCase))
            files.AddRange(EnumerateFiles(Path.Combine(InstallDir, dir), dir + "/"));
        string path = Path.Combine(UpdateDir, $"backup_{SafeFileName(InstalledVersion)}.zip");
        string tmp = path + ".tmp";
        using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            for (int i = 0; i < files.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                zip.CreateEntryFromFile(files[i].Full, "Gnomeworks/" + files[i].Rel, CompressionLevel.Fastest);
                SetProgress(i + 1, files.Count);
            }
        }
        File.Move(tmp, path, true);
        Log($"Sicherung: {files.Count} Dateien in {path} ({UiSize(new FileInfo(path).Length)})");
        return path;
    }

    void EnsureWritable(string dir)
    {
        string probe = Path.Combine(dir, ".update_write_test.tmp");
        try
        {
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new UpdaterException($"Keine Schreibrechte im Spielordner {dir}: {e.Message}", e);
        }
    }

    /// <summary>
    /// Extracts a release zip into <paramref name="destDir"/>. The package may contain the project
    /// directly or inside one top-level folder ("Gnomeworks/"). Rejects absolute paths, ".."
    /// and anything that would end up outside the destination (zip slip); skips .godot/bin/obj.
    /// Returns the number of extracted files.
    /// </summary>
    public static int ExtractPackage(string zipPath, string destDir, CancellationToken ct, Action<long, long> progress = null,
                                     string marker = ProjectFile)
    {
        string root = Path.GetFullPath(destDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            string prefix = FindPackageRoot(zip, marker);
            var entries = zip.Entries.Where(e => NormalizeEntry(e.FullName).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
            if (entries.Count > MaxZipEntries) throw new UpdaterException($"Das Paket enthält zu viele Einträge ({entries.Count}).");
            long totalBytes = entries.Sum(e => e.Length);
            if (totalBytes > MaxUnpackedBytes) throw new UpdaterException("Das Paket ist entpackt zu groß.");

            int files = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var entry = entries[i];
                string rel = NormalizeEntry(entry.FullName)[prefix.Length..];
                bool isDir = rel.EndsWith('/');
                rel = rel.TrimEnd('/');
                if (rel.Length == 0) continue;
                if (!IsSafeRelative(rel)) throw new UpdaterException($"Unsicherer Pfad im Paket: „{entry.FullName}“.");
                if (ExcludedDirs.Contains(rel.Split('/')[0])) continue;
                string dest = Path.GetFullPath(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    throw new UpdaterException($"Unsicherer Pfad im Paket: „{entry.FullName}“.");
                if (isDir)
                {
                    Directory.CreateDirectory(dest);
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                entry.ExtractToFile(dest, true);
                files++;
                progress?.Invoke(i + 1, entries.Count);
            }
            return files;
        }
        catch (InvalidDataException e)
        {
            throw new UpdaterException("Das Paket ist beschädigt: " + e.Message, e);
        }
    }

    /// <summary>
    /// "" if the marker (project.godot, or build_info.txt of a player build) is at the zip root, "Folder/" if it is
    /// inside one top-level folder.
    /// </summary>
    static string FindPackageRoot(ZipArchive zip, string marker = ProjectFile)
    {
        string nested = null;
        foreach (var entry in zip.Entries)
        {
            string name = NormalizeEntry(entry.FullName);
            if (name.Equals(marker, StringComparison.OrdinalIgnoreCase)) return "";
            var parts = name.Split('/');
            if (parts.Length == 2 && parts[1].Equals(marker, StringComparison.OrdinalIgnoreCase) && IsSafeRelative(parts[0]))
                nested ??= parts[0] + "/";
        }
        return nested ?? throw new UpdaterException(marker == ProjectFile
            ? "Das Paket enthält keine project.godot – kein Spielpaket."
            : $"Das Paket enthält keine {marker} – keine fertige Spielversion.");
    }

    static string NormalizeEntry(string name) => name.Replace('\\', '/');

    /// <summary>A relative path with "/" separators that cannot leave its base folder.</summary>
    public static bool IsSafeRelative(string rel)
    {
        if (string.IsNullOrEmpty(rel) || rel.StartsWith('/') || rel.Contains(':') || rel.Contains('\\')) return false;
        foreach (var segment in rel.Split('/'))
        {
            if (segment.Length == 0 || segment == "." || segment == "..") return false;
            if (segment.EndsWith('.') || segment.EndsWith(' ')) return false;
            if (segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
            if (segment.Any(char.IsControl)) return false;
        }
        return true;
    }

    /// <summary>
    /// Source files that the installed release shipped but the new one does not: only under src/,
    /// only if both versions carry a manifest, only files that still exist.
    /// </summary>
    List<string> FindStaleFiles(string stagingDir)
    {
        var newer = ReadManifest(Path.Combine(stagingDir, ManifestFile));
        var older = ReadManifest(Path.Combine(InstallDir, ManifestFile));
        if (newer == null)
        {
            Log("Das neue Paket hat keine Dateiliste – veraltete Dateien werden nicht entfernt.");
            return new List<string>();
        }
        if (older == null)
        {
            // Unknown origin of the installed files: delete nothing, only report what looks stale.
            var suspects = EnumerateFiles(Path.Combine(InstallDir, "src"), "src/")
                .Select(f => f.Rel).Where(rel => !newer.Contains(rel)).OrderBy(r => r, StringComparer.Ordinal).ToList();
            Log("Die installierte Version hat keine Dateiliste – es werden keine Dateien entfernt." +
                (suspects.Count > 0 ? " Nicht mehr im Paket enthalten: " + string.Join(", ", suspects) : ""));
            return new List<string>();
        }
        var stale = older
            .Where(rel => rel.StartsWith("src/", StringComparison.OrdinalIgnoreCase) && !newer.Contains(rel) && IsSafeRelative(rel))
            .Where(rel => File.Exists(Path.Combine(InstallDir, rel.Replace('/', Path.DirectorySeparatorChar))))
            .OrderBy(r => r, StringComparer.Ordinal).ToList();
        Log(stale.Count == 0 ? "Keine veralteten Quelldateien." : "Veraltete Quelldateien: " + string.Join(", ", stale));
        return stale;
    }

    /// <summary>Relative paths ("src/Main/Main.cs") listed in a manifest file, or null if there is none.</summary>
    public static HashSet<string> ReadManifest(string path)
    {
        if (!File.Exists(path)) return null;
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
        {
            string line = raw.Trim().Replace('\\', '/');
            if (line.Length == 0 || line.StartsWith('#')) continue;
            set.Add(line);
        }
        return set;
    }

    /// <summary>
    /// Zips the install's own files (top-level files and the game folders, without .godot/bin/obj)
    /// into backup_&lt;version&gt;.zip in the update folder.
    /// </summary>
    string CreateBackup(IEnumerable<string> extraDirs, CancellationToken ct)
    {
        var files = new List<(string Full, string Rel)>();
        foreach (var file in Directory.GetFiles(InstallDir))
        {
            string name = Path.GetFileName(file);
            if (!name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) files.Add((file, name));
        }
        foreach (var dir in BackupFolders.Concat(extraDirs).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (ExcludedDirs.Contains(dir)) continue;
            files.AddRange(EnumerateFiles(Path.Combine(InstallDir, dir), dir + "/"));
        }

        string path = Path.Combine(UpdateDir, $"backup_{SafeFileName(InstalledVersion)}.zip");
        string tmp = path + ".tmp";
        using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            for (int i = 0; i < files.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                zip.CreateEntryFromFile(files[i].Full, "Gnomeworks/" + files[i].Rel, CompressionLevel.Fastest);
                SetProgress(i + 1, files.Count);
            }
        }
        File.Move(tmp, path, true);
        Log($"Sicherung: {files.Count} Dateien in {path} ({UiSize(new FileInfo(path).Length)})");
        return path;
    }

    /// <summary>Files below <paramref name="dir"/> with "/"-relative names; skips excluded folders and links.</summary>
    static IEnumerable<(string Full, string Rel)> EnumerateFiles(string dir, string relPrefix)
    {
        if (!Directory.Exists(dir)) yield break;
        foreach (var file in Directory.GetFiles(dir).OrderBy(f => f, StringComparer.Ordinal))
            yield return (file, relPrefix + Path.GetFileName(file));
        foreach (var sub in Directory.GetDirectories(dir).OrderBy(d => d, StringComparer.Ordinal))
        {
            string name = Path.GetFileName(sub);
            if (ExcludedDirs.Contains(name)) continue;
            if (new DirectoryInfo(sub).Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            foreach (var f in EnumerateFiles(sub, relPrefix + name + "/")) yield return f;
        }
    }

    // ---------------------------------------------------------------- helper script

    /// <summary>Writes apply_update.ps1; <paramref name="buildPlatform"/> set (0.35) = player build: no import, restarts the binary.</summary>
    string WriteHelperScript(string newVersion, string backupZip, string staleList, string buildPlatform = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Gnomeworks – Update-Helfer. Vom Spiel erzeugt und bei jedem Update neu geschrieben.");
        sb.AppendLine("# Wartet auf das Ende des Spiels, kopiert die neue Version über den Spielordner (ohne andere");
        sb.AppendLine("# Dateien zu löschen), entfernt veraltete Quelldateien, importiert die Assets neu und startet das Spiel.");
        sb.AppendLine($"$GamePid         = {GameProcessId}");
        sb.AppendLine($"$GameProcessName = {Ps(GameProcessName)}");
        sb.AppendLine($"$InstallDir      = {Ps(InstallDir)}");
        sb.AppendLine($"$StagingDir      = {Ps(StagingDir)}");
        sb.AppendLine($"$UpdateDir       = {Ps(UpdateDir)}");
        sb.AppendLine($"$LogFile         = {Ps(LogPath)}");
        sb.AppendLine($"$StaleList       = {Ps(staleList)}");
        sb.AppendLine($"$BackupZip       = {Ps(backupZip)}");
        sb.AppendLine($"$GodotExe        = {Ps(GodotExecutable)}");
        sb.AppendLine($"$Launcher        = {Ps(LauncherFile)}");
        sb.AppendLine($"$OldVersion      = {Ps(InstalledVersion)}");
        sb.AppendLine($"$NewVersion      = {Ps(newVersion)}");
        sb.AppendLine($"$DryRun          = {PsBool(DryRun)}");
        sb.AppendLine($"$NoRestart       = {PsBool(NoRestart)}");
        sb.AppendLine($"$Unattended      = {PsBool(Unattended)}");
        sb.AppendLine($"$IsBuild         = {PsBool(buildPlatform != null)}");
        sb.AppendLine($"$BuildBinary     = {Ps(buildPlatform != null ? ReleaseAssets.Binary(buildPlatform) : "")}");
        sb.Append(HelperBody);
        string path = Path.Combine(UpdateDir, "apply_update.ps1");
        // BOM: Windows PowerShell 5.1 reads BOM-less scripts as ANSI (umlauts in paths and texts).
        File.WriteAllText(path, sb.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n"), new UTF8Encoding(true));
        return path;
    }

    /// <summary>0.35: apply_update.sh for a Linux player build (waits for the game, copies, sets +x, restarts).</summary>
    string WriteLinuxHelper(string newVersion, string backupZip, string platform)
    {
        var sb = new StringBuilder();
        sb.Append("#!/bin/sh\n");
        sb.Append("# Gnomeworks – Update-Helfer (Linux). Vom Spiel erzeugt und bei jedem Update neu geschrieben.\n");
        sb.Append($"GAME_PID={GameProcessId}\n");
        sb.Append($"INSTALL_DIR={Sh(InstallDir)}\n");
        sb.Append($"STAGING_DIR={Sh(StagingDir)}\n");
        sb.Append($"UPDATE_DIR={Sh(UpdateDir)}\n");
        sb.Append($"LOG_FILE={Sh(LogPath)}\n");
        sb.Append($"BACKUP_ZIP={Sh(backupZip)}\n");
        sb.Append($"BINARY={Sh(ReleaseAssets.Binary(platform))}\n");
        sb.Append($"OLD_VERSION={Sh(InstalledVersion)}\n");
        sb.Append($"NEW_VERSION={Sh(newVersion)}\n");
        sb.Append($"DRY_RUN={(DryRun ? 1 : 0)}\n");
        sb.Append($"NO_RESTART={(NoRestart ? 1 : 0)}\n");
        sb.Append(LinuxHelperBody.Replace("\r\n", "\n"));
        string path = Path.Combine(UpdateDir, "apply_update.sh");
        File.WriteAllText(path, sb.ToString(), Utf8NoBom);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    /// <summary>Single-quoted POSIX shell literal.</summary>
    static string Sh(string value) => "'" + (value ?? "").Replace("'", "'\\''") + "'";

    const string LinuxHelperBody = """

        log() { printf '[%s] [helper] %s\n' "$(date '+%Y-%m-%d %H:%M:%S')" "$1" >> "$LOG_FILE"; echo "$1"; }
        fail() { log "FEHLER: $1"; log "Sicherung der alten Version: $BACKUP_ZIP"; exit 1; }

        log "Gnomeworks: Update $OLD_VERSION -> $NEW_VERSION (Linux)"
        log "Spielordner: $INSTALL_DIR"

        # 1) Wait until the game has quit (only while the PID still belongs to the game).
        i=0
        while kill -0 "$GAME_PID" 2>/dev/null; do
            comm=$(cat "/proc/$GAME_PID/comm" 2>/dev/null)
            case "$comm" in Gnomeworks*) ;; *) log "PID $GAME_PID gehört zu '$comm', nicht zum Spiel – wird nicht abgewartet."; break ;; esac
            i=$((i + 1))
            [ "$i" -gt 120 ] && fail "Das Spiel (PID $GAME_PID) wurde nach 2 Minuten nicht beendet. Es wurde nichts verändert."
            sleep 1
        done
        log 'Spiel ist beendet.'
        sleep 1

        # 2) Sanity checks before anything is touched.
        for f in "$BINARY" Gnomeworks.pck; do
            [ -f "$STAGING_DIR/$f" ] || fail "Neue Version unvollständig: $f fehlt in $STAGING_DIR. Es wurde nichts verändert."
        done
        [ -f "$INSTALL_DIR/$BINARY" ] || fail "$INSTALL_DIR ist kein Spielordner ($BINARY fehlt). Es wurde nichts verändert."
        [ -f "$BACKUP_ZIP" ] || fail "Sicherung fehlt: $BACKUP_ZIP. Es wurde nichts verändert."

        # 3) Copy the new build over the program folder (adds and replaces, deletes nothing).
        if [ "$DRY_RUN" = 1 ]; then
            log 'Probelauf: diese Dateien würden kopiert …'
            (cd "$STAGING_DIR" && find . -type f) | while read -r f; do log "  $f"; done
        else
            log 'Kopiere die neue Version …'
            cp -R "$STAGING_DIR/." "$INSTALL_DIR/" || fail "Kopieren fehlgeschlagen. Der Spielordner kann teilweise aktualisiert sein; die alte Version liegt in $BACKUP_ZIP."
            for f in "$BINARY" start.sh start-server.sh; do [ -f "$INSTALL_DIR/$f" ] && chmod +x "$INSTALL_DIR/$f"; done
            # 4) Clean up the unpacked files (only our own staging folder).
            [ "$STAGING_DIR" = "$UPDATE_DIR/staging" ] && rm -rf "$STAGING_DIR" && log 'Entpackte Dateien aufgeräumt.'
        fi

        # 5) Start the game again.
        if [ "$DRY_RUN" = 1 ] || [ "$NO_RESTART" = 1 ]; then
            log "Testmodus: Das Spiel wird nicht gestartet (würde starten: $INSTALL_DIR/$BINARY)."
        else
            log 'Starte das Spiel …'
            cd "$INSTALL_DIR" && nohup "./$BINARY" >/dev/null 2>&1 &
        fi
        if [ "$DRY_RUN" = 1 ]; then log 'Probelauf abgeschlossen.'; else log "Update auf $NEW_VERSION abgeschlossen."; fi
        exit 0
        """;

    /// <summary>Single-quoted PowerShell literal (PowerShell also treats typographic single quotes as quotes).</summary>
    static string Ps(string value)
    {
        var sb = new StringBuilder("'");
        foreach (char c in value ?? "")
        {
            if (c is '\'' or '‘' or '’' or '‚' or '‛') sb.Append(c);
            sb.Append(c);
        }
        return sb.Append('\'').ToString();
    }

    static string PsBool(bool b) => b ? "$true" : "$false";

    const string HelperBody = """

        $ErrorActionPreference = 'Continue'
        $Utf8 = New-Object System.Text.UTF8Encoding($false)

        function Write-Log([string]$Message) {
            $line = '[{0}] [helper] {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Message
            for ($i = 0; $i -lt 20; $i++) {
                try { [System.IO.File]::AppendAllText($LogFile, $line + "`r`n", $Utf8); return } catch { Start-Sleep -Milliseconds 100 }
            }
        }
        function Say([string]$Message) { Write-Host $Message; Write-Log $Message }
        function Stop-Update([string]$Message) {
            Write-Log ('FEHLER: ' + $Message)
            Write-Host ''
            Write-Host ('Update fehlgeschlagen: ' + $Message) -ForegroundColor Red
            Write-Host ('Sicherung der alten Version: ' + $BackupZip)
            Write-Host ('Protokoll: ' + $LogFile)
            if (-not $Unattended) { [void](Read-Host 'Enter drücken zum Schließen') }
            exit 1
        }

        try {
            try { $Host.UI.RawUI.WindowTitle = "Gnomeworks – Update auf $NewVersion" } catch { }
            $mode = if ($DryRun) { ' (Probelauf: es wird nichts verändert)' } elseif ($NoRestart) { ' (Test: ohne Neustart)' } else { '' }
            Say "Gnomeworks: Update $OldVersion -> $NewVersion$mode"
            Write-Log "Spielordner: $InstallDir"
            Write-Log "Neue Dateien: $StagingDir"

            # 1) Wait until the game has quit (it holds files open and must not run old code during the copy).
            $game = Get-Process -Id $GamePid -ErrorAction SilentlyContinue
            if ($game -and $GameProcessName -and $game.ProcessName -ne $GameProcessName) {
                Write-Log "PID $GamePid gehört zu '$($game.ProcessName)', nicht zum Spiel – wird nicht abgewartet."
                $game = $null
            }
            if ($game) {
                Say 'Warte, bis das Spiel beendet ist …'
                if (-not $game.WaitForExit(120000)) { Stop-Update "Das Spiel (PID $GamePid) wurde nach 2 Minuten nicht beendet. Es wurde nichts verändert." }
            }
            Write-Log 'Spiel ist beendet.'
            Start-Sleep -Milliseconds 500

            # 2) Sanity checks before anything is touched (0.35: a player build needs its binary and pck instead).
            $requiredFiles = if ($IsBuild) { @($BuildBinary, 'Gnomeworks.pck') } else { @('project.godot', $Launcher) }
            foreach ($required in $requiredFiles) {
                if (-not (Test-Path -LiteralPath (Join-Path $StagingDir $required) -PathType Leaf)) { Stop-Update "Neue Version unvollständig: $required fehlt in $StagingDir. Es wurde nichts verändert." }
                if (-not (Test-Path -LiteralPath (Join-Path $InstallDir $required) -PathType Leaf)) { Stop-Update "$InstallDir ist kein Spielordner ($required fehlt). Es wurde nichts verändert." }
            }
            if (-not (Test-Path -LiteralPath $BackupZip -PathType Leaf)) { Stop-Update "Sicherung fehlt: $BackupZip. Es wurde nichts verändert." }

            # 2b) Player build (0.35): a program file that is still locked (e.g. Gnomeworks.console.exe, whose console
            #     wrapper lives as long as this helper holds its output) is renamed to *.old - Windows allows renaming
            #     a running exe - so that the copy below can put the new one in place.
            $renamed = @()
            if ($IsBuild -and -not $DryRun) {
                foreach ($f in @(Get-ChildItem -LiteralPath $StagingDir -File | Where-Object { $_.Extension -in @('.exe', '.dll', '.pck') })) {
                    $dest = Join-Path $InstallDir $f.Name
                    $old = $dest + '.old'
                    if (Test-Path -LiteralPath $old) { Remove-Item -LiteralPath $old -Force -ErrorAction SilentlyContinue }
                    if (-not (Test-Path -LiteralPath $dest -PathType Leaf)) { continue }
                    $locked = $false
                    try { $h = [System.IO.File]::Open($dest, 'Open', 'ReadWrite', 'None'); $h.Dispose() } catch { $locked = $true }
                    if (-not $locked) { continue }
                    try { [System.IO.File]::Move($dest, $old); $renamed += $f.Name; Write-Log "$($f.Name) ist noch in Benutzung: umbenannt in $($f.Name).old" }
                    catch { Write-Log ("konnte $($f.Name) nicht umbenennen: " + $_.Exception.Message) }
                }
            }

            # 3) Copy the new version over the install. Adds and replaces files, deletes nothing.
            $rcArgs = @($StagingDir, $InstallDir, '/E', '/XD', '.godot', 'bin', 'obj', '/XJ', '/R:3', '/W:2', '/NP', '/NDL', '/FP', '/NJH')
            if ($DryRun) { $rcArgs += '/L'; Say 'Probelauf: diese Dateien würden kopiert …' } else { Say 'Kopiere die neue Version …' }
            $rcOut = & robocopy.exe @rcArgs
            $rcCode = $LASTEXITCODE
            foreach ($l in $rcOut) { $t = "$l".Trim(); if ($t) { Write-Log ('  ' + $t) } }
            Write-Log "robocopy beendet mit Code $rcCode (0-7 = in Ordnung)"
            if ($rcCode -ge 8) {
                foreach ($n in $renamed) {
                    $dest = Join-Path $InstallDir $n
                    if (-not (Test-Path -LiteralPath $dest)) { try { [System.IO.File]::Move($dest + '.old', $dest) } catch { } }
                }
                Stop-Update "Kopieren fehlgeschlagen (robocopy-Code $rcCode). Der Spielordner kann teilweise aktualisiert sein; die alte Version liegt in $BackupZip."
            }
            foreach ($n in $renamed) { Remove-Item -LiteralPath (Join-Path $InstallDir ($n + '.old')) -Force -ErrorAction SilentlyContinue }

            # 4) Remove source files the old release shipped but the new one does not (only under src\).
            $srcRoot = [System.IO.Path]::GetFullPath((Join-Path $InstallDir 'src')) + '\'
            if ($StaleList -and (Test-Path -LiteralPath $StaleList)) {
                foreach ($entry in (Get-Content -LiteralPath $StaleList -Encoding UTF8)) {
                    $rel = "$entry".Trim()
                    if (-not $rel -or $rel.StartsWith('#')) { continue }
                    if (-not $rel.StartsWith('src/') -or $rel.Contains('..') -or $rel.Contains(':') -or $rel.Contains('\')) { Write-Log "übersprungen (unsicherer Pfad): $rel"; continue }
                    $full = [System.IO.Path]::GetFullPath((Join-Path $InstallDir ($rel -replace '/', '\')))
                    if (-not $full.StartsWith($srcRoot, [System.StringComparison]::OrdinalIgnoreCase)) { Write-Log "übersprungen (außerhalb von src): $rel"; continue }
                    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { continue }
                    if ($DryRun) { Write-Log "Probelauf: würde veraltete Datei entfernen: $rel"; continue }
                    try { Remove-Item -LiteralPath $full -Force -ErrorAction Stop; Write-Log "veraltete Datei entfernt: $rel" }
                    catch { Write-Log ("konnte $rel nicht entfernen: " + $_.Exception.Message); continue }
                    # Godot's sidecar of a removed script (X.cs.uid) would only produce warnings.
                    if (Test-Path -LiteralPath ($full + '.uid') -PathType Leaf) {
                        Remove-Item -LiteralPath ($full + '.uid') -Force -ErrorAction SilentlyContinue
                        Write-Log "zugehörige UID-Datei entfernt: $rel.uid"
                    }
                }
            }

            # 5) Re-import the assets (Spiel starten.cmd only imports when .godot\imported is missing).
            $consoleExe = Join-Path (Split-Path -Parent $GodotExe) ([System.IO.Path]::GetFileNameWithoutExtension($GodotExe) + '_console.exe')
            $importExe = if (Test-Path -LiteralPath $consoleExe -PathType Leaf) { $consoleExe } else { $GodotExe }
            $importArgs = '--headless --path "' + $InstallDir + '" --import'
            if ($IsBuild) {
                Write-Log 'Fertige Version: kein Import nötig.'
            } elseif ($DryRun) {
                Write-Log "Probelauf: würde Assets importieren: `"$importExe`" $importArgs"
            } elseif (-not (Test-Path -LiteralPath $importExe -PathType Leaf)) {
                Write-Log "Godot nicht gefunden ($importExe) – Import übersprungen."
            } else {
                Say 'Importiere die Assets neu (das kann etwas dauern) …'
                $impOut = Join-Path $UpdateDir 'import_stdout.txt'
                $impErr = Join-Path $UpdateDir 'import_stderr.txt'
                try {
                    $proc = Start-Process -FilePath $importExe -ArgumentList $importArgs -WorkingDirectory $InstallDir -PassThru -NoNewWindow -RedirectStandardOutput $impOut -RedirectStandardError $impErr
                    $null = $proc.Handle
                    if ($proc.WaitForExit(900000)) { Write-Log "Import beendet (Code $($proc.ExitCode))" }
                    else { try { $proc.Kill() } catch { }; Write-Log 'Import nach 15 Minuten abgebrochen.' }
                } catch { Write-Log ('Import fehlgeschlagen: ' + $_.Exception.Message) }
                foreach ($f in @($impOut, $impErr)) {
                    if (Test-Path -LiteralPath $f) {
                        foreach ($l in (Get-Content -LiteralPath $f -Encoding UTF8 -Tail 40)) {
                            $t = ("$l" -replace '\x1b\[[0-9;]*[A-Za-z]', '').Trim()
                            if ($t) { Write-Log ('  godot: ' + $t) }
                        }
                        Remove-Item -LiteralPath $f -Force -ErrorAction SilentlyContinue
                    }
                }
            }

            # 6) Clean up the unpacked files (only our own staging folder).
            if (-not $DryRun) {
                $ownStaging = [System.IO.Path]::GetFullPath((Join-Path $UpdateDir 'staging'))
                if ([System.IO.Path]::GetFullPath($StagingDir) -eq $ownStaging) {
                    Remove-Item -LiteralPath $StagingDir -Recurse -Force -ErrorAction SilentlyContinue
                    Write-Log 'Entpackte Dateien aufgeräumt.'
                }
            }

            # 7) Start the game again (source install: the launcher builds the C# code first; player build: the binary).
            $startFile = if ($IsBuild) { Join-Path $InstallDir $BuildBinary } else { Join-Path $InstallDir $Launcher }
            if ($DryRun -or $NoRestart) {
                Say "Testmodus: Das Spiel wird nicht gestartet (würde starten: $startFile)."
            } else {
                Say 'Starte das Spiel …'
                Start-Process -FilePath $startFile -WorkingDirectory $InstallDir
            }
            if ($DryRun) { Say 'Probelauf abgeschlossen.' } else { Say "Update auf $NewVersion abgeschlossen." }
            if (-not $Unattended) { Start-Sleep -Seconds 3 }
            exit 0
        } catch {
            Stop-Update ('Unerwarteter Fehler: ' + $_.Exception.Message)
        }
        """;

    /// <summary>Starts the helper script; the game must quit right afterwards.</summary>
    public void LaunchHelper(PreparedUpdate prepared)
    {
        if (!OperatingSystem.IsWindows())
        {
            LaunchLinuxHelper(prepared);
            return;
        }
        string powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        if (!File.Exists(powershell)) powershell = "powershell.exe";
        var psi = new ProcessStartInfo(powershell)
        {
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{prepared.HelperScript}\"",
            UseShellExecute = true, // own console window, independent of the game process
            WorkingDirectory = UpdateDir,
            WindowStyle = Unattended ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal,
        };
        Log($"Starte Update-Helfer: {psi.FileName} {psi.Arguments}");
        try
        {
            using var process = Process.Start(psi) ?? throw new UpdaterException("Der Update-Helfer ließ sich nicht starten.");
            Log($"Update-Helfer läuft (PID {process.Id}); das Spiel (PID {GameProcessId}) wird beendet.");
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new UpdaterException("Der Update-Helfer ließ sich nicht starten: " + e.Message, e);
        }
    }

    /// <summary>0.35: runs apply_update.sh detached from the game (setsid when available), so it survives the quit.</summary>
    void LaunchLinuxHelper(PreparedUpdate prepared)
    {
        if (!prepared.HelperScript.EndsWith(".sh", StringComparison.Ordinal)) throw new UpdaterException("Der Update-Helfer läuft hier nur für fertige Versionen.");
        string setsid = new[] { "/usr/bin/setsid", "/bin/setsid" }.FirstOrDefault(File.Exists);
        var psi = new ProcessStartInfo(setsid ?? "/bin/sh") { UseShellExecute = false, WorkingDirectory = UpdateDir };
        if (setsid != null) psi.ArgumentList.Add("/bin/sh");
        psi.ArgumentList.Add(prepared.HelperScript);
        Log($"Starte Update-Helfer: {psi.FileName} {string.Join(' ', psi.ArgumentList)}");
        try
        {
            using var process = Process.Start(psi) ?? throw new UpdaterException("Der Update-Helfer ließ sich nicht starten.");
            Log($"Update-Helfer läuft (PID {process.Id}); das Spiel (PID {GameProcessId}) wird beendet.");
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new UpdaterException("Der Update-Helfer ließ sich nicht starten: " + e.Message, e);
        }
    }

    /// <summary>
    /// 0.35: removes "*.old" program files the update helper renamed because they were still in use (player builds);
    /// files that are still locked stay for the next start.
    /// </summary>
    public static void RemoveOldBinaries(string installDir)
    {
        try
        {
            if (string.IsNullOrEmpty(installDir) || !Directory.Exists(installDir)) return;
            foreach (var file in Directory.GetFiles(installDir, "Gnomeworks*.old"))
            {
                try { File.Delete(file); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* still in use */ }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* not readable: nothing to clean */ }
    }

    /// <summary>
    /// 0.49: first start after an update (off the main thread): removes the download, the helper and older backups, also in the
    /// folder used up to 0.48, whose newest backup moves over, and brings the version in the Windows settings up to date.
    /// </summary>
    public static void AfterUpdate(string updateDir, string oldDir, string installDir, string version, bool exported, Action<string> log)
    {
        bool same = string.Equals(NormalizeDir(updateDir), NormalizeDir(oldDir), StringComparison.OrdinalIgnoreCase);
        bool fresh = UpdateRules.CleanUp(updateDir, version, log);
        if (!same && UpdateRules.CleanUp(oldDir, version, log))
        {
            fresh = true;
            try
            {
                Directory.CreateDirectory(updateDir);
                foreach (string zip in Directory.GetFiles(oldDir, "backup_*.zip"))
                {
                    string to = Path.Combine(updateDir, Path.GetFileName(zip));
                    var written = File.GetLastWriteTimeUtc(zip);
                    File.Move(zip, to, true);
                    File.SetLastWriteTimeUtc(to, written);
                }
                foreach (string f in new[] { "update.log", "update.log.old" }.Select(f => Path.Combine(oldDir, f)).Where(File.Exists)) File.Delete(f);
                if (!Directory.EnumerateFileSystemEntries(oldDir).Any()) Directory.Delete(oldDir);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                log?.Invoke("Aufräumen: " + e.Message);
            }
            UpdateRules.KeepNewestBackup(new[] { updateDir }, log);
        }
        if (fresh && exported && OperatingSystem.IsWindows() && ShowInstalledVersion(installDir, version)) log?.Invoke($"Windows zeigt jetzt Version {version} an.");
    }

    /// <summary>Uninstall key of tools/installer/gnomeworks.iss (AppId + "_is1", current user).</summary>
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{6F0B7C52-2C2B-4F0A-9B7E-8D1B5A0E41C7}_is1";

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static bool ShowInstalledVersion(string installDir, string version)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(UninstallKey, writable: true);
            return key != null && UpdateRules.ShowVersion(installDir, version, n => key.GetValue(n) as string, (n, v) => key.SetValue(n, v));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    /// <summary>Path of the GitHub CLI, or null.</summary>
    public static string FindGitHubCli()
    {
        string exe = OperatingSystem.IsWindows() ? "gh.exe" : "gh";
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            try
            {
                string d = dir.Trim().Trim('"');
                if (d.Length == 0) continue;
                string candidate = Path.Combine(d, exe);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException)
            {
                // Malformed PATH entry.
            }
        }
        if (!OperatingSystem.IsWindows()) return null;
        foreach (var root in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
                 })
        {
            if (string.IsNullOrEmpty(root)) continue;
            string candidate = Path.Combine(root, "GitHub CLI", "gh.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    readonly record struct ProcessResult(int ExitCode, string StdOut, string StdErr);

    /// <summary>Runs a console program without window; kills it on timeout (TimeoutException) or cancellation.</summary>
    static async Task<ProcessResult> RunProcess(string exe, IEnumerable<string> args, TimeSpan timeout, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["GH_PROMPT_DISABLED"] = "1";
        psi.Environment["GH_NO_UPDATE_NOTIFIER"] = "1";
        psi.Environment["GH_SPINNER_DISABLED"] = "1";
        psi.Environment["NO_COLOR"] = "1";

        using var process = new Process { StartInfo = psi };
        process.Start();
        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(true);
            }
            catch (Exception)
            {
                // Already gone.
            }
            ct.ThrowIfCancellationRequested();
            throw new TimeoutException($"{Path.GetFileName(exe)} antwortet nicht.");
        }
        return new ProcessResult(process.ExitCode, await stdout, await stderr);
    }

    static HttpClient CreateHttp()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            AutomaticDecompression = DecompressionMethods.All,
        };
        var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        return http;
    }

    static string NormalizeDir(string dir)
    {
        if (string.IsNullOrEmpty(dir)) return "";
        string full = Path.GetFullPath(dir);
        string trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return trimmed.EndsWith(':') ? full : trimmed;
    }

    static bool IsInside(string path, string folder)
    {
        if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(folder)) return false;
        string p = path.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string f = folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return p.StartsWith(f, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Deletes and recreates one of the updater's own folders (never anything outside UpdateDir).</summary>
    void ResetOwnDir(string dir)
    {
        if (!IsInside(dir, UpdateDir) || string.Equals(NormalizeDir(dir), UpdateDir, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Refusing to reset {dir} outside {UpdateDir}.");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
    }

    void TryDeleteDir(string dir)
    {
        try
        {
            if (IsInside(dir, UpdateDir) && Directory.Exists(dir)) Directory.Delete(dir, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log($"Konnte {dir} nicht löschen: {e.Message}");
        }
    }

    internal static long DirectorySize(string dir)
    {
        try
        {
            return new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(LiveLength);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>
    /// 0.34: the real size of a file that another process is still writing. On NTFS the size in the directory
    /// entry (what FileInfo.Length of an enumeration reports) is only updated now and then while the file is
    /// open, so the gh download looked stuck at 0 % and then jumped; the size read through an own handle is current.
    /// </summary>
    internal static long LiveLength(FileInfo f)
    {
        try
        {
            using var s = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return s.Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return f.Length;
        }
    }

    static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder();
        foreach (char c in name ?? "") sb.Append(invalid.Contains(c) ? '_' : c);
        return sb.Length == 0 ? "unbekannt" : sb.ToString();
    }

    static bool Contains(string text, string part) => text?.Contains(part, StringComparison.OrdinalIgnoreCase) ?? false;

    static string FirstLine(string text)
    {
        foreach (var line in (text ?? "").Split('\n'))
            if (line.Trim().Length > 0) return line.Trim();
        return "keine Ausgabe";
    }

    /// <summary>"12,3 MB" (German number format).</summary>
    public static string UiSize(long bytes)
    {
        var de = global::Gnomeworks.Game.GermanFormat.Culture;
        if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.#", de) + " KB";
        return (bytes / (1024.0 * 1024.0)).ToString("0.0", de) + " MB";
    }
}
