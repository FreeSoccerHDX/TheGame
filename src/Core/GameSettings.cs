using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using ModularSandbox.World;

namespace ModularSandbox.Core;

/// <summary>
/// Player options (not per world): audio, display, gameplay and key bindings. Stored as JSON
/// in user://settings.json (or the file given with --settings=FILE). Applied at start and
/// whenever the options menu changes something.
/// </summary>
/// <remarks>
/// File format (camelCase, unknown fields ignored, missing fields = defaults):
/// <code>
/// { "version": 4, "masterVolume": 0.6, "musicVolume": 0.1, "ambienceVolume": 0.6, "sfxVolume": 0.3,
///   "fullscreen": false, "vSyncMode": 1, "limitFps": false, "fpsLimit": 60,
///   "shadows": true, "canopyFade": true, "showFps": true,
///   "detailRange": 2, "autosaveMinutes": 5, "keyBindings": { "move_forward": ["key:Z", "key:Up"] } }
/// </code>
/// keyBindings only lists changed actions (see <see cref="InputSetup"/> for the codes).
/// </remarks>
public sealed class GameSettings
{
    /// <summary>
    /// 2 (0.4.0): music default 0.5 -> 0.3. 3 (0.4.1): master default 0.8 -> 0.6, own ambience volume (0.8).
    /// 4 (0.4.3): music 0.3 -> 0.1, ambience 0.8 -> 0.6, effects 0.8 -> 0.3.
    /// Older files still at an old default move to the new one (see ReadFile).
    /// </summary>
    public const int FormatVersion = 4;
    public const float DefaultMasterVolume = 0.6f, DefaultMusicVolume = 0.1f, DefaultAmbienceVolume = 0.6f, DefaultSfxVolume = 0.3f;
    public const string DefaultPath = "user://settings.json";
    /// <summary>Choices of the autosave option in minutes (0 = off).</summary>
    public static readonly int[] AutosaveChoices = { 0, 2, 5, 10, 15 };

    public int Version { get; set; } = FormatVersion;

    public float MasterVolume { get; set; } = DefaultMasterVolume;
    public float MusicVolume { get; set; } = DefaultMusicVolume;
    /// <summary>Nature bed (wind, birds) on the bus "Ambience".</summary>
    public float AmbienceVolume { get; set; } = DefaultAmbienceVolume;
    public float SfxVolume { get; set; } = DefaultSfxVolume;

    public bool Fullscreen { get; set; }

    /// <summary>Names of the VSync choices; index = <see cref="VSyncMode"/>.</summary>
    public static readonly string[] VSyncNames = { "Aus", "An", "Adaptiv", "Mailbox" };
    /// <summary>0 = off, 1 = on, 2 = adaptive, 3 = mailbox (DisplayServer.VSyncMode).</summary>
    public int VSyncMode { get; set; } = 1;
    /// <summary>Settings files written before 0.4.0 stored "vSync": true/false. Read only, never written.</summary>
    [JsonPropertyName("vSync"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? LegacyVSync
    {
        get => null;
        set
        {
            if (value.HasValue) VSyncMode = value.Value ? 1 : 0;
        }
    }

    public const int MinFpsLimit = 5, MaxFpsLimit = 1000;
    /// <summary>Caps the frame rate at <see cref="FpsLimit"/>; off = unlimited (VSync may still cap it at the monitor's rate).</summary>
    public bool LimitFps { get; set; }
    /// <summary>Frame rate cap in frames per second, any whole number from <see cref="MinFpsLimit"/> to <see cref="MaxFpsLimit"/>.</summary>
    public int FpsLimit { get; set; } = 60;

    public bool Shadows { get; set; } = true;
    /// <summary>Tree crowns near the character turn transparent (CanopyFade).</summary>
    public bool CanopyFade { get; set; } = true;
    public bool ShowFps { get; set; } = true;
    /// <summary>How far trees and rocks are shown: 0..3 = TerrainStreamer.DetailRangeNames ("Niedrig" … "Sehr hoch").</summary>
    public int DetailRange { get; set; } = 2;

    /// <summary>Autosave interval in minutes (0 = off).</summary>
    public int AutosaveMinutes { get; set; } = 5;

    /// <summary>Changed key bindings: action name → list of binding codes ("key:W", "mouse:1"; see InputSetup). Missing actions use the defaults; an empty list means unbound.</summary>
    public Dictionary<string, List<string>> KeyBindings { get; set; } = new();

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
            var s = JsonSerializer.Deserialize<GameSettings>(File.ReadAllText(path), ReadOptions);
            if (s == null)
            {
                problem = "settings file is empty";
                return null;
            }
            // Old defaults that the player never changed move to the new defaults.
            if (s.Version < 2 && Same(s.MusicVolume, 0.5f)) s.MusicVolume = 0.3f;
            if (s.Version < 3 && Same(s.MasterVolume, 0.8f)) s.MasterVolume = DefaultMasterVolume;
            if (s.Version < 3) s.AmbienceVolume = 0.8f; // version 2 and older had no ambience slider
            if (s.Version < 4)
            {
                if (Same(s.MusicVolume, 0.3f)) s.MusicVolume = DefaultMusicVolume;
                if (Same(s.AmbienceVolume, 0.8f)) s.AmbienceVolume = DefaultAmbienceVolume;
                if (Same(s.SfxVolume, 0.8f)) s.SfxVolume = DefaultSfxVolume;
            }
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
            File.Move(tmp, FilePath, overwrite: true);
            GD.Print($"[settings] saved {FilePath}");
        }
        catch (Exception e)
        {
            GD.PushError($"[settings] save failed: {e.Message}");
        }
    }

    /// <summary>Applies window, audio buses, canopy fade and key bindings, then raises Changed.</summary>
    public void Apply()
    {
        Sanitize();
        ApplyWindow();
        Engine.MaxFps = LimitFps ? FpsLimit : 0;
        AudioManager.SetBusVolume(AudioManager.BusMaster, MasterVolume);
        AudioManager.SetBusVolume(AudioManager.BusMusic, MusicVolume);
        AudioManager.SetBusVolume(AudioManager.BusAmbience, AmbienceVolume);
        AudioManager.SetBusVolume(AudioManager.BusSfx, SfxVolume);
        global::ModularSandbox.World.CanopyFade.Enabled = CanopyFade;
        TerrainStreamer.SetDetailRange(DetailRange);
        InputSetup.ApplyBindings(KeyBindings);
        Changed?.Invoke();
    }

    void ApplyWindow()
    {
        if (DisplayServer.GetName() == "headless") return;
        var mode = DisplayServer.WindowGetMode();
        bool full = mode is DisplayServer.WindowMode.Fullscreen or DisplayServer.WindowMode.ExclusiveFullscreen;
        if (Fullscreen && !full) DisplayServer.WindowSetMode(DisplayServer.WindowMode.Fullscreen);
        else if (!Fullscreen && full) DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);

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
        var list = codes.Where(InputSetup.IsValidCode).Distinct().Take(InputSetup.SlotsPerAction).ToList();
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

    /// <summary>Clamps values from the file into their valid ranges and drops unknown actions or codes.</summary>
    void Sanitize()
    {
        Version = FormatVersion;
        MasterVolume = Volume(MasterVolume, DefaultMasterVolume);
        MusicVolume = Volume(MusicVolume, DefaultMusicVolume);
        AmbienceVolume = Volume(AmbienceVolume, DefaultAmbienceVolume);
        SfxVolume = Volume(SfxVolume, DefaultSfxVolume);
        DetailRange = Math.Clamp(DetailRange, 0, TerrainStreamer.DetailRangeNames.Length - 1);
        VSyncMode = Math.Clamp(VSyncMode, 0, VSyncNames.Length - 1);
        FpsLimit = Math.Clamp(FpsLimit, MinFpsLimit, MaxFpsLimit);
        // Snap to the nearest menu choice (0 = off stays off).
        AutosaveMinutes = AutosaveMinutes <= 0 ? 0 : AutosaveChoices.Where(c => c > 0).OrderBy(c => Math.Abs(c - AutosaveMinutes)).First();

        var clean = new Dictionary<string, List<string>>();
        if (KeyBindings != null)
        {
            foreach (var (action, codes) in KeyBindings)
            {
                // Unknown action or null (= defaults) is dropped; an empty list stays (= unbound).
                if (!InputSetup.IsRebindable(action) || codes == null) continue;
                var list = codes.Where(InputSetup.IsValidCode).Distinct().Take(InputSetup.SlotsPerAction).ToList();
                if (!list.SequenceEqual(InputSetup.DefaultBindings(action))) clean[action] = list;
            }
        }
        KeyBindings = clean;
    }

    static float Volume(float v, float fallback) => float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : fallback;

    static bool Same(float a, float b) => MathF.Abs(a - b) < 0.001f;
}
