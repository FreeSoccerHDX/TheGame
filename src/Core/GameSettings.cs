using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.Core;

/// <summary>
/// Player options (not per world): audio, display, gameplay and key bindings. Stored as JSON
/// in user://settings.json (or the file given with --settings=FILE). Applied at start and
/// whenever the options menu changes something.
/// </summary>
/// <remarks>
/// File format (camelCase, unknown fields ignored, missing fields = defaults):
/// <code>
/// { "masterVolume": 0.75, "musicVolume": 0.5, "ambienceVolume": 0.75, "sfxVolume": 0.55, "volumeCurve": 2,
///   "fullscreen": true, "monitor": 0, "window": { "x": 100, "y": 80, "width": 1600, "height": 900, "maximized": false }, "vSyncMode": 1, "limitFps": false, "fpsLimit": 60,
///   "shadows": true, "canopyFade": true, "showFps": true,
///   "detailRange": 2, "uiScale": 0, "autosaveMinutes": 5, "keyBindings": { "move_forward": ["key:Z", "key:Up"] },
///   "playerName": "Spieler", "playerId": "3f2b9c0e5d7a4e1b8c6d2a9f0e1b2c3d",
///   "servers": [ { "name": "Tims PC", "address": "192.168.0.12" }, { "name": "Keller", "address": "192.168.0.20:7778" } ],
///   "lastServer": 0, "lastJoinAddress": "192.168.0.12:7777", "hostPort": 7777 }
/// </code>
/// keyBindings only lists changed actions (see <see cref="InputSetup"/> for the codes).
/// playerId is created on first start and must not change (it names the player file on servers). It is public: a server
/// only accepts it together with this player's secret key for that server (0.43, settings.secrets.json, Net.ClientSecrets).
/// servers is the list in "Mehrspieler" (lastServer = index of the last joined or selected one,
/// -1 = none); lastJoinAddress only prefills "Direkt verbinden".
/// </remarks>
public sealed class GameSettings
{
    public const float DefaultMasterVolume = 0.75f, DefaultMusicVolume = 0.5f, DefaultAmbienceVolume = 0.75f, DefaultSfxVolume = 0.55f;
    public const string DefaultPath = "user://settings.json";
    /// <summary>Choices of the autosave option in minutes (0 = off).</summary>
    public static readonly int[] AutosaveChoices = { 0, 2, 5, 10, 15 };
    /// <summary>0.19: choices of the world backup interval in minutes (0 = off) and of the number of backups kept.</summary>
    public static readonly int[] BackupChoices = { 0, 10, 15, 30, 60 };
    public static readonly int[] BackupsKeptChoices = { 3, 5, 10, 20 };

    public float MasterVolume { get; set; } = DefaultMasterVolume;
    public float MusicVolume { get; set; } = DefaultMusicVolume;
    /// <summary>Nature bed (wind, birds) on the bus "Ambience".</summary>
    public float AmbienceVolume { get; set; } = DefaultAmbienceVolume;
    public float SfxVolume { get; set; } = DefaultSfxVolume;
    /// <summary>0.19: interface sounds (clicks) on the bus "UI".</summary>
    public float UiVolume { get; set; } = 1f;
    /// <summary>0.49: how the sliders work (2 = gain is their square, AudioRules.SliderGain); missing in older files (gain = slider).</summary>
    public int VolumeCurve { get; set; } = 2;

    /// <summary>Sliders of a file from before 0.49: as loud as before; the old start values become the new ones (the music could not be heard).</summary>
    void FromLinearVolumes(string text)
    {
        // A slider that is not in the file already has its new start value.
        float Of(string name, float value, float oldStart, float start) =>
            text.Contains($"\"{name}\"", StringComparison.OrdinalIgnoreCase) ? AudioRules.FromLinear(value, oldStart, start) : value;
        MasterVolume = Of("masterVolume", MasterVolume, 0.6f, DefaultMasterVolume);
        MusicVolume = Of("musicVolume", MusicVolume, 0.1f, DefaultMusicVolume);
        AmbienceVolume = Of("ambienceVolume", AmbienceVolume, 0.6f, DefaultAmbienceVolume);
        SfxVolume = Of("sfxVolume", SfxVolume, 0.3f, DefaultSfxVolume);
        UiVolume = Of("uiVolume", UiVolume, 1f, 1f);
    }

    /// <summary>0.49: language of the game ("de", "en"; Core.LangService); null = not chosen yet: the one of the system.</summary>
    public string Language { get; set; }

    /// <summary>Borderless fullscreen; 0.49: the start of a new player (Core/WindowKeeper49.cs), F11 and Alt+Enter switch it.</summary>
    public bool Fullscreen { get; set; } = true;
    /// <summary>0.49: the monitor of the window, 0 = first; -1 = where the system opens it.</summary>
    public int Monitor { get; set; } = -1;
    /// <summary>0.49: size and place of the window outside fullscreen; null = not moved yet.</summary>
    public Game.WindowPlace Window { get; set; }
    /// <summary>0.49: "Maus im Fenster halten" (Game.MouseHoldRules).</summary>
    public int MouseHold { get; set; } = Game.MouseHoldRules.InFullscreen;
    /// <summary>0.49: while another program has the focus: the world stands still (alone only), no sound, 30 frames per second.</summary>
    public bool BackgroundPause { get; set; } = true;
    public bool BackgroundMute { get; set; } = true;
    public bool BackgroundSlow { get; set; } = true;

    /// <summary>Names of the VSync choices; index = <see cref="VSyncMode"/>.</summary>
    public static readonly string[] VSyncNames = { "Aus", "An", "Adaptiv", "Mailbox" };
    /// <summary>0 = off, 1 = on, 2 = adaptive, 3 = mailbox (DisplayServer.VSyncMode).</summary>
    public int VSyncMode { get; set; } = 1;
    public const int MinFpsLimit = 5, MaxFpsLimit = 1000;
    /// <summary>Caps the frame rate at <see cref="FpsLimit"/>; off = unlimited (VSync may still cap it at the monitor's rate).</summary>
    public bool LimitFps { get; set; }
    /// <summary>Frame rate cap in frames per second, any whole number from <see cref="MinFpsLimit"/> to <see cref="MaxFpsLimit"/>.</summary>
    public int FpsLimit { get; set; } = 60;

    public bool Shadows { get; set; } = true;
    /// <summary>Tree crowns near the character turn transparent (CanopyFade).</summary>
    public bool CanopyFade { get; set; } = true;
    /// <summary>Small frame rate counter in the top right corner (the full values are in the debug window, F2).</summary>
    public bool ShowFps { get; set; }
    /// <summary>0.15: frame profiler overlay (F2 + F): what each part of a frame costs.</summary>
    public bool ProfilerFrame { get; set; }
    /// <summary>0.15: tick profiler overlay (F2 + T): what each system of the authority tick costs.</summary>
    public bool ProfilerTick { get; set; }
    /// <summary>0.49: the debug window and the profiler overlays may be opened (UI.DebugAccess49).</summary>
    public bool DebugWindow { get; set; }
    /// <summary>0.49: looks for a new version at the start, at most once a day (Main.QuietUpdateCheck49); installs nothing.</summary>
    public bool CheckUpdates { get; set; } = true;
    /// <summary>0.49: time of the last quiet check (UTC) and the version it found (null = nothing newer).</summary>
    public DateTime? LastUpdateCheckUtc { get; set; }
    public string FoundUpdate { get; set; }
    /// <summary>0.33: tab the town centre window opens on ("Dorf" or "Lager"; UI.VillageWindow), kept across starts.</summary>
    public string TownCentreTab { get; set; } = "Dorf";
    /// <summary>Weather effects (stage 29): clouds, fog, rain particles and sound; off = always clear sky.</summary>
    public bool WeatherEffects { get; set; } = true;
    /// <summary>UI size: 0 = Auto, else a share of it from 75 to 200 % (index of Game.UiFactorRules.ChoiceNames).</summary>
    public int UiScale { get; set; }
    /// <summary>How far trees and rocks are shown: 0..3 = TerrainStreamer.DetailRangeNames ("Niedrig" … "Sehr hoch").</summary>
    public int DetailRange { get; set; } = 2;
    /// <summary>0.47: graphics preset 0..3 = GraphicsQuality.Names ("Niedrig" … "Ultra"): detail levels of gnomes and buildings.</summary>
    public int GraphicsPreset { get; set; } = GraphicsQuality.Default;
    /// <summary>0.49: resolution of the 3D picture in percent of the window (50–100); the UI stays sharp.</summary>
    public int RenderScale { get; set; } = 100;
    public static readonly int[] RenderScaleChoices = { 50, 60, 70, 80, 90, 100 };
    /// <summary>0.49: edge smoothing, index of GraphicsQuality.SmoothingNames; -1 (no choice yet) = that of the preset.</summary>
    public int Smoothing { get; set; } = -1;
    /// <summary>0.49: "Farben für Rot-Grün-Schwäche": blue and orange on maps and building lines (Game.MapColors).</summary>
    public bool ColorHelp { get; set; }
    /// <summary>Small dots along the found path while walking to a clicked target (stage 30).</summary>
    public bool ShowWaypoints { get; set; } = true;
    /// <summary>0.33: the corner minimap below the compass ("toggle_minimap", N).</summary>
    public bool ShowMinimap { get; set; } = true;
    /// <summary>0.33: minimap north up (true) or turned with the camera.</summary>
    public bool MinimapNorthUp { get; set; } = true;
    /// <summary>0.33: minimap zoom (metres per pixel, snapped to Game.MinimapRules.ZoomSteps).</summary>
    public float MinimapMetresPerPixel { get; set; } = Game.MinimapRules.DefaultMetresPerPixel;
    /// <summary>0.33: map waypoints shown on map, minimap, compass and in the world (the map switch "Wegpunkte"; saved).</summary>
    public bool ShowMapWaypoints { get; set; } = true;
    /// <summary>0.36: an idle hero starts building construction sites within a few metres by himself (MainHeroAutoBuild.cs).</summary>
    public bool HeroAutoBuild { get; set; } = true;
    /// <summary>0.49: hit while he stands without a task the hero fights back, and takes the next enemy close by (PlayerDefend49.cs).</summary>
    public bool HeroFightsBack { get; set; } = true;
    /// <summary>0.49: less flashing and shaking: hits on the hero redden the screen edge only faintly, no flinch.</summary>
    public bool ReducedEffects { get; set; }
    /// <summary>0.49: "Alles einlagern" leaves provisions, weapons and the best tools with the hero (HeroKeepRules).</summary>
    public bool KeepProvisions { get; set; } = true;
    /// <summary>0.49: a selection box over soldiers and workers takes only the soldiers (Ctrl takes all; UnitView.BoxSelect).</summary>
    public bool BoxPrefersSoldiers { get; set; } = true;

    /// <summary>
    /// 0.34: mouse sensitivity for turning the camera (middle mouse) and looking around in first person, as a factor:
    /// 1.0 = the default, which is <see cref="MouseLookBase"/> (80 %) of the speed before 0.34.
    /// </summary>
    public float MouseSensitivity { get; set; } = 1f;
    /// <summary>0.34: sprint key toggles (press once: the hero sprints whenever he can) instead of being held (false).</summary>
    public bool SprintToggle { get; set; }
    /// <summary>0.34: range of <see cref="MouseSensitivity"/>.</summary>
    public const float MinMouseSensitivity = 0.25f, MaxMouseSensitivity = 2.5f;
    /// <summary>0.34: the old mouse turning speed times this is sensitivity 1.0 (the new, slower default).</summary>
    public const float MouseLookBase = 0.8f;
    /// <summary>0.34: factor on the mouse turning speeds of before 0.34 (<see cref="MouseLookBase"/> × <see cref="MouseSensitivity"/>).</summary>
    public static float MouseLookFactor => MouseLookBase * Current.MouseSensitivity;

    /// <summary>0.44 (agent C): task list, first-time tips and key bar (Game/Onboarding44.cs).</summary>
    public Game.OnboardSettings Onboard { get; set; } = new();

    /// <summary>Autosave interval in minutes (0 = off).</summary>
    public int AutosaveMinutes { get; set; } = 5;
    /// <summary>0.19: minutes between automatic world backups (backups/*.zip in the world folder; 0 = off). A backup is also made when leaving a world.</summary>
    public int BackupMinutes { get; set; } = 15;
    /// <summary>0.19: automatic backups kept per world (older ones are removed).</summary>
    public int BackupsKept { get; set; } = 5;
    /// <summary>0.49: folders of worlds that were saved at another place because the usual one could not be written; the world list shows them too.</summary>
    public List<string> WorldFolders { get; set; } = new();

    /// <summary>Changed key bindings: action name → list of binding codes ("key:W", "mouse:1"; see InputSetup). Missing actions use the defaults; an empty list means unbound.</summary>
    public Dictionary<string, List<string>> KeyBindings { get; set; } = new();

    // ---------------------------------------------------------------- multiplayer

    public const string DefaultPlayerName = "Spieler";
    public const int MaxPlayerNameLength = 24;
    public const int MaxJoinAddressLength = 100;
    public const int MaxServers = 50, MaxServerNameLength = 32;
    /// <summary>Range of <see cref="HostPort"/> (no privileged ports below 1024).</summary>
    public const int MinHostPort = 1024, MaxHostPort = 65535;

    /// <summary>Name shown to other players (1–24 characters, see <see cref="CleanPlayerName"/>).</summary>
    public string PlayerName { get; set; } = DefaultPlayerName;
    /// <summary>Look of the hero from the skin editor (Net.HeroSkin code); null = the usual gnome. Other players see it too.</summary>
    public string Skin { get; set; }
    /// <summary>0.49: a clan of this player finished the wonder in some world: opens the costume and the world option "Erbe der Weltenuhr".</summary>
    public bool WonderFinished { get; set; }
    /// <summary>Stable id of this installation's player (GUID "N" format); created on first start.</summary>
    public string PlayerId { get; set; } = "";
    /// <summary>Saved servers of the "Mehrspieler" list, in list order (at most <see cref="MaxServers"/>).</summary>
    public List<SavedServer> Servers { get; set; } = new();
    /// <summary>Index in <see cref="Servers"/> of the last joined or selected server; -1 = none.</summary>
    public int LastServer { get; set; } = -1;
    /// <summary>Last address of "Direkt verbinden" ("host", "host:port" or "[ipv6]:port"); prefills that form.</summary>
    public string LastJoinAddress { get; set; } = "127.0.0.1";
    /// <summary>Port used by "Für Mitspieler öffnen" (<see cref="MinHostPort"/>..<see cref="MaxHostPort"/>).</summary>
    public int HostPort { get; set; } = Net.NetConst.DefaultPort;
    /// <summary>0.49: the host's internet address as typed into the host dialog (only shown and copied there).</summary>
    public string HostPublicAddress { get; set; } = "";
    /// <summary>
    /// 0.43: the PlayerId the server of the running client game gave this player (PlayerIdentities: another one than
    /// <see cref="PlayerId"/> when that id belongs to another key there); null outside a client game.
    /// </summary>
    [JsonIgnore] public string SessionPlayerId { get; set; }
    /// <summary>0.43: the own id in the running game: <see cref="SessionPlayerId"/> as a client, else <see cref="PlayerId"/>.</summary>
    [JsonIgnore] public string MyId => string.IsNullOrEmpty(SessionPlayerId) ? PlayerId : SessionPlayerId;

    /// <summary>0.43: keys per server and kept join passwords, encrypted (Net.ClientSecrets, "&lt;settings&gt;.secrets.json").</summary>
    [JsonIgnore] public Net.ClientSecrets Secrets => _secrets ??= Net.ClientSecrets.Load(Net.ClientSecrets.PathFor(FilePath ?? Resolve(null)));
    Net.ClientSecrets _secrets;

    /// <summary>0.42: the kept password of a server, null = none (0.43: from the encrypted secrets file).</summary>
    public string PasswordFor(string host, int port) => Secrets.PasswordFor(host, port);

    /// <summary>0.42: keeps (or with null forgets) the password of a server; 0.43: written encrypted at once.</summary>
    public void RememberPassword(string host, int port, string password)
    {
        if (Secrets.RememberPassword(host, port, password) is { } problem) GD.PushWarning($"[settings] {problem}");
    }

    /// <summary>0.43: the secret key of this player for a server (made on the first join there).</summary>
    public string KeyFor(string host, int port) => Secrets.KeyFor(host, port);

    /// <summary>
    /// A player name as it is stored and sent: one line (tabs and line breaks become spaces,
    /// other control characters are removed, runs of spaces collapse), trimmed, at most
    /// <see cref="MaxPlayerNameLength"/> characters. Empty if nothing is left (callers decide
    /// whether that is an error or <see cref="DefaultPlayerName"/>).
    /// </summary>
    public static string CleanPlayerName(string name) => CleanName(name, MaxPlayerNameLength);

    /// <summary>A server name as it is stored: like <see cref="CleanPlayerName"/>, at most <see cref="MaxServerNameLength"/> characters.</summary>
    public static string CleanServerName(string name) => CleanName(name, MaxServerNameLength);

    static string CleanName(string name, int maxLength)
    {
        if (string.IsNullOrEmpty(name)) return "";
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
        {
            bool space = char.IsWhiteSpace(c); // includes tab, line breaks and line/paragraph separators
            if (!space && char.IsControl(c)) continue;
            if (space)
            {
                if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
                continue;
            }
            sb.Append(c);
        }
        string clean = sb.ToString().Trim();
        if (clean.Length > maxLength)
        {
            int cut = maxLength;
            if (char.IsHighSurrogate(clean[cut - 1])) cut--; // do not split an emoji or other pair
            clean = clean[..cut].TrimEnd();
        }
        return clean;
    }

    public static GameSettings Current { get; private set; } = new();

    /// <summary>Raised after Apply (e.g. Main updates the sun's shadows and the autosave timer).</summary>
    public static event Action Changed;

    /// <summary>Absolute path of the settings file (set by Load).</summary>
    public static string FilePath { get; private set; }

    static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    static readonly JsonSerializerOptions WriteOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    /// <summary>Loads the settings file (missing or broken file = defaults). Call once at start.</summary>
    public static void Load(string path = null)
    {
        FilePath = Resolve(path);
        var loaded = ReadFile(FilePath, out string problem);
        Current = loaded ?? new GameSettings();
        Current.Sanitize(); // a first start also gets its PlayerId here (saved with the next Save)
        if (problem != null) GD.PushWarning($"[settings] {problem} – using defaults ({FilePath})");
        else if (loaded != null) GD.Print($"[settings] loaded {FilePath}");
    }

    /// <summary>
    /// Reads and validates a settings file. Returns null if it is missing or unreadable;
    /// <paramref name="problem"/> then says why (null for a missing file, which is normal on first start).
    /// </summary>
    public static GameSettings ReadFile(string path, out string problem)
    {
        problem = null;
        if (!File.Exists(path))
        {
            GD.Print($"[settings] no settings file yet, using defaults ({path})");
            return null;
        }
        try
        {
            string text = File.ReadAllText(path);
            var s = JsonSerializer.Deserialize<GameSettings>(text, ReadOptions);
            if (s == null)
            {
                problem = "settings file is empty";
                return null;
            }
            if (text.Contains("Volume\"", StringComparison.OrdinalIgnoreCase) && !text.Contains("\"volumeCurve\"", StringComparison.OrdinalIgnoreCase)) s.FromLinearVolumes(text); // 0.49
            s.Sanitize();
            return s;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            problem = $"settings file unreadable ({e.GetType().Name}: {e.Message})";
            return null;
        }
    }

    static string Resolve(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) path = DefaultPath;
        if (path.StartsWith("user://", StringComparison.Ordinal) || path.StartsWith("res://", StringComparison.Ordinal))
            path = ProjectSettings.GlobalizePath(path);
        return Path.GetFullPath(path);
    }

    /// <summary>Writes the file atomically: temp file, validate, replace. Errors are logged, not thrown.</summary>
    public void Save()
    {
        FilePath ??= Resolve(null);
        try
        {
            Sanitize();
            string json = JsonSerializer.Serialize(this, WriteOptions);
            string dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            // Validate before replacing the old file.
            if (JsonSerializer.Deserialize<GameSettings>(File.ReadAllText(tmp), ReadOptions) == null)
                throw new JsonException("written file does not read back");
            SaveWriter.Commit(tmp, FilePath); // retries while something else reads the old file
            GD.Print($"[settings] saved {FilePath}");
        }
        catch (Exception e)
        {
            GD.PushError($"[settings] save failed: {e.Message}");
        }
    }

    /// <summary>
    /// 0.47: chooses a graphics preset and sets the options it covers to its values (shadows, range of trees and rocks);
    /// 0.49: also edge smoothing; call <see cref="Apply"/> afterwards. The single options stay changeable.
    /// </summary>
    public void ChoosePreset(int preset)
    {
        GraphicsPreset = Math.Clamp(preset, 0, GraphicsQuality.Names.Length - 1);
        var p = GraphicsQuality.Of(GraphicsPreset);
        Shadows = p.Shadows;
        DetailRange = p.TreeRange;
        Smoothing = p.Smoothing;
    }

    /// <summary>Applies window, audio buses, canopy fade and key bindings, then raises Changed.</summary>
    public void Apply()
    {
        Sanitize();
        ApplyWindow();
        WindowKeeper.ApplyFps(this); // 0.49
        AudioManager.SetBusVolume(AudioManager.BusMaster, MasterVolume);
        AudioManager.SetBusVolume(AudioManager.BusMusic, MusicVolume);
        AudioManager.SetBusVolume(AudioManager.BusAmbience, AmbienceVolume);
        AudioManager.SetBusVolume(AudioManager.BusSfx, SfxVolume);
        AudioManager.SetBusVolume(AudioManager.BusUi, UiVolume); // 0.19
        global::Gnomeworks.World.CanopyFade.Enabled = CanopyFade;
        PlayerCharacter.ShowWaypoints = ShowWaypoints;
        TerrainStreamer.SetDetailRange(DetailRange);
        GraphicsQuality.Choose(GraphicsPreset); // 0.47
        GraphicsQuality.ApplyPicture(this); // 0.49
        Game.MapColors.ColorHelp = ColorHelp;
        InputSetup.ApplyBindings(KeyBindings);
        Changed?.Invoke();
    }

    void ApplyWindow()
    {
        if (DisplayServer.GetName() == "headless") return;
        WindowKeeper.ApplyMode(this); // 0.49
        var vsync = VSyncMode switch
        {
            0 => DisplayServer.VSyncMode.Disabled,
            2 => DisplayServer.VSyncMode.Adaptive,
            3 => DisplayServer.VSyncMode.Mailbox,
            _ => DisplayServer.VSyncMode.Enabled,
        };
        if (DisplayServer.WindowGetVsyncMode() != vsync) DisplayServer.WindowSetVsyncMode(vsync);
    }

    // ---------------------------------------------------------------- key bindings

    /// <summary>Bindings of an action: the player's override or the defaults (a new list).</summary>
    public List<string> BindingsFor(string action)
    {
        if (KeyBindings.TryGetValue(action, out var list) && list != null) return new List<string>(list);
        return new List<string>(InputSetup.DefaultBindings(action));
    }

    /// <summary>Sets an action's bindings; stores an override only if they differ from the defaults.</summary>
    public void SetBindings(string action, IEnumerable<string> codes)
    {
        var list = codes.Where(InputSetup.IsFreeCode).Distinct().Take(InputSetup.SlotsPerAction).ToList();
        if (list.SequenceEqual(InputSetup.DefaultBindings(action))) KeyBindings.Remove(action);
        else KeyBindings[action] = list;
    }

    public bool IsDefaultBinding(string action) => !KeyBindings.ContainsKey(action);

    /// <summary>Back to the default bindings: one action, or all with null.</summary>
    public void ResetBindings(string action = null)
    {
        if (action == null) KeyBindings.Clear();
        else KeyBindings.Remove(action);
    }

    // ---------------------------------------------------------------- validation

    /// <summary>
    /// Clamps values from the file into their valid ranges, drops unknown actions or codes,
    /// cleans name, address and port and creates the PlayerId if there is none.
    /// </summary>
    void Sanitize()
    {
        MasterVolume = Volume(MasterVolume, DefaultMasterVolume);
        MusicVolume = Volume(MusicVolume, DefaultMusicVolume);
        AmbienceVolume = Volume(AmbienceVolume, DefaultAmbienceVolume);
        SfxVolume = Volume(SfxVolume, DefaultSfxVolume);
        (Onboard ??= new Game.OnboardSettings()).Sanitize(); // 0.44
        UiVolume = Volume(UiVolume, 1f); // 0.19
        DetailRange = Math.Clamp(DetailRange, 0, TerrainStreamer.DetailRangeNames.Length - 1);
        GraphicsPreset = Math.Clamp(GraphicsPreset, 0, GraphicsQuality.Names.Length - 1); // 0.47
        MinimapMetresPerPixel = Game.MinimapRules.Clean(MinimapMetresPerPixel); // 0.33
        VSyncMode = Math.Clamp(VSyncMode, 0, VSyncNames.Length - 1);
        UiScale = Game.UiFactorRules.Clean(UiScale);
        MouseHold = Math.Clamp(MouseHold, 0, Game.MouseHoldRules.Names.Length - 1); // 0.49
        RenderScale = RenderScaleChoices.OrderBy(c => Math.Abs(c - RenderScale)).First();
        Smoothing = Smoothing < 0 ? GraphicsQuality.Of(GraphicsPreset).Smoothing : Math.Min(Smoothing, GraphicsQuality.SmoothingNames.Length - 1);
        if (Window is { Width: <= 0 } or { Height: <= 0 }) Window = null;
        FpsLimit = Math.Clamp(FpsLimit, MinFpsLimit, MaxFpsLimit);
        // Snap to the nearest menu choice (0 = off stays off).
        AutosaveMinutes = AutosaveMinutes <= 0 ? 0 : AutosaveChoices.Where(c => c > 0).OrderBy(c => Math.Abs(c - AutosaveMinutes)).First();
        BackupMinutes = BackupMinutes <= 0 ? 0 : BackupChoices.Where(c => c > 0).OrderBy(c => Math.Abs(c - BackupMinutes)).First(); // 0.19
        BackupsKept = BackupsKeptChoices.OrderBy(c => Math.Abs(c - BackupsKept)).First();
        if (TownCentreTab is not ("Lager" or "Arbeit" or "Ausbauten" or "Strom")) TownCentreTab = "Dorf"; // 0.33: VillageWindow.TabVillage / TabStock / 0.39 TabWork / 0.40 TabUpgrades
        MouseSensitivity = float.IsFinite(MouseSensitivity) ? Math.Clamp(MouseSensitivity, MinMouseSensitivity, MaxMouseSensitivity) : 1f; // 0.34

        var clean = new Dictionary<string, List<string>>();
        if (KeyBindings != null)
        {
            foreach (var (action, codes) in KeyBindings)
            {
                // Unknown action or null (= defaults) is dropped; an empty list stays (= unbound).
                if (!InputSetup.IsRebindable(action) || codes == null) continue;
                var list = codes.Where(InputSetup.IsFreeCode).Distinct().Take(InputSetup.SlotsPerAction).ToList();
                if (!list.SequenceEqual(InputSetup.DefaultBindings(action))) clean[action] = list;
            }
        }
        KeyBindings = clean;

        PlayerName = CleanPlayerName(PlayerName);
        if (PlayerName.Length == 0) PlayerName = DefaultPlayerName;
        Skin = Net.HeroSkin.Clean(Skin);
        // Keep a valid id in any GUID spelling (normalised to "N"); anything else gets a new one.
        PlayerId = Guid.TryParse(PlayerId?.Trim(), out var id) && id != Guid.Empty ? id.ToString("N") : Guid.NewGuid().ToString("N");
        LastJoinAddress = (LastJoinAddress ?? "").Trim();
        if (LastJoinAddress.Length > MaxJoinAddressLength) LastJoinAddress = LastJoinAddress[..MaxJoinAddressLength].Trim();
        HostPort = HostPort <= 0 ? Net.NetConst.DefaultPort : Math.Clamp(HostPort, MinHostPort, MaxHostPort);
        SanitizeServers();
    }

    /// <summary>
    /// Server list: drops entries whose address does not parse, keeps at most
    /// <see cref="MaxServers"/>, names 1–32 characters (empty = the address). LastServer follows
    /// its entry when earlier ones are dropped and becomes -1 if its own entry is gone.
    /// </summary>
    void SanitizeServers()
    {
        var clean = new List<SavedServer>();
        int last = -1;
        if (Servers != null)
        {
            for (int i = 0; i < Servers.Count && clean.Count < MaxServers; i++)
            {
                var entry = Servers[i];
                string address = (entry?.Address ?? "").Trim();
                if (address.Length > MaxJoinAddressLength) continue;
                if (!UI.JoinAddress.TryParse(address, Net.NetConst.DefaultPort, out _, out _, out _)) continue;
                string name = CleanServerName(entry.Name);
                if (name.Length == 0) name = CleanServerName(address);
                if (i == LastServer) last = clean.Count;
                clean.Add(new SavedServer
                {
                    Name = name, Address = address,
                    LastJoinedUtc = entry.LastJoinedUtc, LastWorld = entry.LastWorld, LastVersion = entry.LastVersion, LastPlayers = entry.LastPlayers,
                });
            }
        }
        Servers = clean;
        LastServer = last;
    }

    static float Volume(float v, float fallback) => float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : fallback;
}

/// <summary>One entry of the "Mehrspieler" server list.</summary>
public sealed class SavedServer
{
    /// <summary>Display name (1–32 characters; the address if none was given).</summary>
    public string Name { get; set; } = "";
    /// <summary>"host", "host:port" or "[ipv6]:port" as typed (see JoinAddress).</summary>
    public string Address { get; set; } = "";
    /// <summary>0.13: last successful join (null = never); shown in the server details.</summary>
    public DateTime? LastJoinedUtc { get; set; }
    /// <summary>0.13: world name, game version and player count seen at the last join (null = unknown).</summary>
    public string LastWorld { get; set; }
    public string LastVersion { get; set; }
    public int? LastPlayers { get; set; }
}
