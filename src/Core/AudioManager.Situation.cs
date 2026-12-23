using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.Core;

/// <summary>
/// 0.19 situation audio (roadmap stage 49 part 2, concept 15.4). While a game runs (Main.AudioHandles):
/// <list type="bullet">
/// <item>Music state calm / danger (a hostile near the hero) / cave (hero in a cave), chosen by
/// <see cref="AudioRules.SelectMusic"/> and crossfaded over <see cref="MoodFadeSeconds"/>; every change is logged
/// ("[audio] music state calm -> danger"). Calm is the old exploration music.</item>
/// <item>Ambience layers on "Ambience" instead of the plain nature bed: birds by day, crickets at night, wind,
/// cave room, weighted by <see cref="AudioRules.Ambience"/> (biome at the hero, time of day, rain and storm).
/// The rain loop itself stays in DayNightCycle.</item>
/// <item>Building loops (mill, sawmill, steam engine) while they work: one positional emitter per building type at
/// the nearest working one within <see cref="AudioRules.LoopRange"/> of the listener focus, a bit louder for
/// several (<see cref="AudioRules.BundleGainDb"/>); farther ones are not played at all.</item>
/// </list>
/// All loops are sound ids (Sfx) or music files and go through the asset-pack lookup (ModAssets), so packs can
/// replace them. The situation is read at <see cref="SituationRate"/> Hz; volumes glide every frame.
/// </summary>
public partial class AudioManager
{
    const float SituationRate = 4f;
    const float MoodFadeSeconds = 2.5f, LayerFadeSeconds = 3f, LoopFadeSeconds = 0.6f;
    /// <summary>Positional one-shots farther than this (m, horizontal) from the listener are skipped (concept 15.4).</summary>
    public const float SpatialCullDistance = 150f;
    const string DangerFile = "res://assets/audio/music/music_danger.wav";
    const string CaveFile = "res://assets/audio/music/music_cave.wav";

    static readonly string[] LayerIds = { Sfx.AmbBirds, Sfx.AmbCrickets, Sfx.AmbWind, Sfx.AmbCave };
    /// <summary>Loop sound per building type (one emitter each).</summary>
    static readonly (string Def, string Id)[] LoopTypes =
    {
        (FoodRules.Mill, Sfx.LoopMill), (SawmillRules.Sawmill, Sfx.LoopSawmill), (PowerRules.SteamEngine, Sfx.LoopSteam), (PowerRules.PowerPlant, Sfx.LoopSteam),
        (SmeltRules.Smelter, Sfx.LoopSteam), (SmeltRules.Kiln, Sfx.LoopSteam), // 0.39: the same fire
        (CraftRules45.Brickworks, Sfx.LoopSteam), (CraftRules45.Weaving, Sfx.LoopMill), // 0.45
        (IndustryRules46.Mechanics, Sfx.LoopMill), (IndustryRules46.BlastFurnace, Sfx.LoopSteam), (IndustryRules46.Factory, Sfx.LoopSteam), // 0.46
        (GreenhouseRules.Id, Sfx.LoopMill), // 0.49
    };
    static readonly HashSet<string> UiSounds = new() { Sfx.UiClick, Sfx.InventoryOpen, Sfx.InventoryClose, Sfx.Denied, Sfx.EventNotice, Sfx.EventAlert, Sfx.PingMark, Sfx.PingAlert, Sfx.PingHelp, Sfx.RaidHorn, Sfx.WarnTone }; // 0.36: event signals; 0.42: signals

    AudioStreamPlayer _musicDanger, _musicCave;
    bool _moodMusicLoaded;
    readonly float[] _mood = { 1f, 0f, 0f }; // crossfade weights calm, danger, cave
    MusicMood _moodState = MusicMood.Calm;
    double _lastThreatMsec = double.NegativeInfinity;
    double _lastFightMsec = double.NegativeInfinity;
    /// <summary>0.49: a fight that concerns the player goes on now (own village, own units, the boss): danger music for a while.</summary>
    public void NoteFight() => _lastFightMsec = Time.GetTicksMsec();
    float _bed = 1f; // weight of the plain nature bed (menu)
    readonly AudioStreamPlayer[] _layers = new AudioStreamPlayer[4];
    readonly float[] _layerWeight = new float[4], _layerTarget = new float[4];
    readonly AudioStreamPlayer3D[] _loops = new AudioStreamPlayer3D[LoopTypes.Length];
    readonly float[] _loopWeight = new float[LoopTypes.Length], _loopTarget = new float[LoopTypes.Length], _loopGainDb = new float[LoopTypes.Length];
    readonly int[] _loopCount = new int[LoopTypes.Length];
    float _situationAccum = float.MaxValue;
    bool _inGame;

    /// <summary>Tests: buildings to scan for loops instead of the session's (null = the session's).</summary>
    internal IEnumerable<Building> LoopTestBuildings { get; set; }
    /// <summary>Tests: treat the hero as inside a cave (null = ask the world).</summary>
    internal bool? TestInCave { get; set; }

    /// <summary>The current music state (after the crossfade started).</summary>
    public MusicMood Mood => _moodState;
    internal float MoodWeight(MusicMood m) => _mood[(int)m];
    internal AmbienceMix AmbienceTarget => new(_layerTarget[0], _layerTarget[1], _layerTarget[2], _layerTarget[3]);
    internal AudioStreamPlayer Layer(int i) => _layers[i];
    internal AudioStreamPlayer3D LoopEmitter(int i) => _loops[i];
    internal int LoopCount(int i) => _loopCount[i];
    internal float LoopGainDb(int i) => _loopGainDb[i];
    internal AudioStreamPlayer MoodPlayer(MusicMood m) => m switch { MusicMood.Danger => _musicDanger, MusicMood.Cave => _musicCave, _ => _music };

    /// <summary>Tests: the bus of a playing flat voice of <paramref name="id"/>, or null.</summary>
    internal string FlatBus(string id)
    {
        foreach (var v in _flat)
            if (v.Busy && v.Id == id) return v.Flat.Bus;
        return null;
    }

    /// <summary>Tests: the position of the newest playing spatial voice of <paramref name="id"/>, or null.</summary>
    internal Vector3? SpatialAt(string id)
    {
        Voice best = null;
        foreach (var v in _spatial)
            if (v.Busy && v.Id == id && (best == null || v.Order > best.Order)) best = v;
        return best?.Spatial.GlobalPosition;
    }

    static string BusOf(string id) => UiSounds.Contains(id) ? BusUi : BusSfx;

    void BuildSituation()
    {
        _musicDanger = new AudioStreamPlayer { Name = "MusicDanger", Bus = BusMusic, VolumeDb = -80f };
        _musicCave = new AudioStreamPlayer { Name = "MusicCave", Bus = BusMusic, VolumeDb = -80f };
        AddChild(_musicDanger);
        AddChild(_musicCave);
        for (int i = 0; i < _layers.Length; i++)
        {
            _layers[i] = new AudioStreamPlayer { Name = "Amb_" + LayerIds[i], Bus = BusAmbience, VolumeDb = -80f };
            AddChild(_layers[i]);
        }
        for (int i = 0; i < _loops.Length; i++)
        {
            _loops[i] = new AudioStreamPlayer3D
            {
                Name = $"Loop_{LoopTypes[i].Id}_{i}",
                Bus = BusSfx,
                AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance,
                UnitSize = UnitSize,
                MaxDb = 0f,
                MaxDistance = 500f,
                AttenuationFilterCutoffHz = 6000f,
                AttenuationFilterDb = -12f,
                DopplerTracking = AudioStreamPlayer3D.DopplerTrackingEnum.Disabled,
                VolumeDb = -80f,
            };
            AddChild(_loops[i]);
        }
    }

    /// <summary>Loop streams of the current sound sets (after LoadSounds: another asset pack).</summary>
    void RefreshSituationStreams()
    {
        if (_layers[0] == null) return;
        for (int i = 0; i < _layers.Length; i++) SetLoopStream(_layers[i], LayerIds[i]);
        for (int i = 0; i < _loops.Length; i++) SetLoopStream(_loops[i], LoopTypes[i].Id);
    }

    void SetLoopStream(Node player, string id)
    {
        var s = AsLoop(StreamsOf(id).Length > 0 ? StreamsOf(id)[0] : null);
        bool was = player is AudioStreamPlayer f ? f.Playing : ((AudioStreamPlayer3D)player).Playing;
        if (player is AudioStreamPlayer flat)
        {
            if (flat.Stream == s) return;
            flat.Stream = s;
            if (was && s != null) flat.Play();
        }
        else if (player is AudioStreamPlayer3D spatial)
        {
            if (spatial.Stream == s) return;
            spatial.Stream = s;
            if (was && s != null) spatial.Play();
        }
    }

    /// <summary>A stream set to loop (a pack's ogg or a wav without loop points loops as a whole).</summary>
    static AudioStream AsLoop(AudioStream s)
    {
        if (s is AudioStreamOggVorbis ogg) ogg.Loop = true;
        else if (s is AudioStreamWav wav && wav.LoopMode == AudioStreamWav.LoopModeEnum.Disabled)
        {
            wav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
            wav.LoopBegin = 0;
            wav.LoopEnd = (int)Math.Round(wav.GetLength() * wav.MixRate);
        }
        return s;
    }

    void StopSituation()
    {
        _musicDanger?.Stop();
        _musicCave?.Stop();
        foreach (var l in _layers) l?.Stop();
        foreach (var l in _loops) l?.Stop();
    }

    bool Culled(Vector3 at)
    {
        if (_listener == null || !_listener.IsInsideTree()) return false;
        var l = _listener.GlobalPosition;
        float dx = at.X - l.X, dz = at.Z - l.Z;
        return dx * dx + dz * dz > SpatialCullDistance * SpatialCullDistance;
    }

    // ---------------------------------------------------------------- per frame

    void UpdateSituation(float delta)
    {
        if (_layers[0] == null) return;
        _situationAccum += delta;
        if (_situationAccum >= 1f / SituationRate)
        {
            _situationAccum = 0f;
            ReadSituation();
        }
        // Glide the weights (music crossfade, layers, loops).
        float moodStep = delta / MoodFadeSeconds;
        for (int i = 0; i < _mood.Length; i++) _mood[i] = Mathf.MoveToward(_mood[i], i == (int)_moodState ? 1f : 0f, moodStep);
        _bed = Mathf.MoveToward(_bed, _inGame ? 0f : 1f, delta / LayerFadeSeconds);
        for (int i = 0; i < _layers.Length; i++) _layerWeight[i] = Mathf.MoveToward(_layerWeight[i], _inGame ? _layerTarget[i] : 0f, delta / LayerFadeSeconds);
        for (int i = 0; i < _loops.Length; i++) _loopWeight[i] = Mathf.MoveToward(_loopWeight[i], _loopTarget[i], delta / LoopFadeSeconds);
        ApplyFade();
    }

    /// <summary>Music state, ambience targets and loop emitters from the running game (4 Hz).</summary>
    void ReadSituation()
    {
        var (world, session, dayNight) = GetParent() is Gnomeworks.Main main ? main.AudioHandles() : (null, null, null);
        _inGame = world?.Player != null && session != null;
        if (!_inGame)
        {
            SetMood(MusicMood.Calm, "menu");
            Array.Clear(_layerTarget);
            Array.Clear(_loopTarget);
            return;
        }
        var p = world.Player;
        double hx = p.WorldX, hz = p.WorldZ;
        bool inCave = TestInCave ?? world.Generator?.InCave(hx, hz) == true;

        // ---- music state
        double nearest = double.PositiveInfinity;
        foreach (var u in session.Units.All)
        {
            if (!CombatRules.IsHostile(u) || !AudioRules.Threatens(u.Kind, u.Activity == UnitActivity.Work)) continue; // 0.49: a wolf only when it attacks
            double dx = u.X - hx, dz = u.Z - hz, d = dx * dx + dz * dz;
            if (d < nearest) nearest = d;
        }
        nearest = Math.Sqrt(nearest);
        double now = Time.GetTicksMsec();
        if (nearest <= AudioRules.DangerLeave) _lastThreatMsec = now;
        var mood = AudioRules.SelectMusic(_moodState, inCave, nearest, (now - _lastThreatMsec) / 1000.0, (now - _lastFightMsec) / 1000.0);
        SetMood(mood, now - _lastFightMsec < AudioRules.FightHold * 1000 ? "fight" : double.IsInfinity(nearest) ? "no hostiles" : FormattableString.Invariant($"nearest hostile {nearest:0} m"));

        // ---- ambience layers
        var clock = session.Clock;
        var mix = dayNight?.Mix ?? clock?.Weather.Mix ?? default;
        string biome = world.Generator?.BiomeName(hx, hz) ?? "Grasland";
        var amb = AudioRules.Ambience(clock?.Night ?? 0.0, mix.Rain, mix.Storm, biome, inCave);
        _layerTarget[0] = amb.Birds;
        _layerTarget[1] = amb.Crickets;
        _layerTarget[2] = amb.Wind;
        _layerTarget[3] = amb.Cave;

        // ---- building loops near the listener focus
        double fx = world.FocusWorldX, fz = world.FocusWorldZ;
        Span<double> best = stackalloc double[LoopTypes.Length];
        Span<double> bx = stackalloc double[LoopTypes.Length];
        Span<double> bz = stackalloc double[LoopTypes.Length];
        best.Fill(AudioRules.LoopRange * AudioRules.LoopRange);
        Array.Clear(_loopCount);
        foreach (var b in LoopTestBuildings ?? session.Buildings.All)
        {
            int type = LoopType(b);
            if (type < 0) continue;
            var f = b.GetFootprint();
            double dx = f.CenterX - fx, dz = f.CenterZ - fz, d = dx * dx + dz * dz;
            if (d > AudioRules.LoopRange * AudioRules.LoopRange) continue;
            _loopCount[type]++;
            if (d <= best[type])
            {
                best[type] = d;
                bx[type] = f.CenterX;
                bz[type] = f.CenterZ;
            }
        }
        for (int i = 0; i < _loops.Length; i++)
        {
            _loopTarget[i] = _loopCount[i] > 0 ? 1f : 0f;
            _loopGainDb[i] = AudioRules.BundleGainDb(_loopCount[i]);
            if (_loopCount[i] == 0) continue;
            float ground = world.Generator != null ? Mathf.Max(world.Generator.Height(bx[i], bz[i]), -0.5f) : 0f;
            _loops[i].Position = new Vector3((float)(bx[i] - world.OriginX), ground + 1.5f, (float)(bz[i] - world.OriginZ));
        }
    }

    /// <summary>Index into <see cref="LoopTypes"/> of a working building with a loop, else −1.</summary>
    static int LoopType(Building b)
    {
        if (b == null || b.Construction != null) return -1;
        for (int i = 0; i < LoopTypes.Length; i++)
        {
            if (b.Def != LoopTypes[i].Def) continue;
            bool working = PowerRules.IsBoiler(b.Def) ? b.Power > 0.5f : b.Food?.Working == true;
            return working ? i : -1;
        }
        return -1;
    }

    void SetMood(MusicMood mood, string why)
    {
        if (mood == _moodState) return;
        GD.Print($"[audio] music state {AudioRules.Name(_moodState)} -> {AudioRules.Name(mood)} ({why})");
        _moodState = mood;
        if (mood != MusicMood.Calm) EnsureMoodMusic();
    }

    void EnsureMoodMusic()
    {
        if (_moodMusicLoaded) return;
        _moodMusicLoaded = true;
        using var options = WavOptions();
        _musicDanger.Stream = LoadLoop(DangerFile, options);
        _musicCave.Stream = LoadLoop(CaveFile, options);
    }

    // ---------------------------------------------------------------- levels

    static float WeightDb(float w) => w > 1e-3f ? Mathf.LinearToDb(w * w) : -80f;

    /// <summary>Crossfade level (dB) of a music state's player.</summary>
    float MoodDb(int mood) => WeightDb(_mood[mood]);

    /// <summary>Level (dB) of the plain nature bed: full in the menu, faded out in a game (the layers take over).</summary>
    float BedDb() => WeightDb(_bed);

    /// <summary>Volumes of the state music, layers and loops; starts and stops their players.</summary>
    void ApplySituationLevels(float fadeDb)
    {
        if (_musicDanger == null) return;
        bool on = _musicWanted || _fade > 0f;
        Drive(_musicDanger, MusicDb + fadeDb + MoodDb(1), on && _mood[1] > 1e-3f);
        Drive(_musicCave, MusicDb + fadeDb + MoodDb(2), on && _mood[2] > 1e-3f);
        for (int i = 0; i < _layers.Length; i++)
            Drive(_layers[i], AmbienceDb + fadeDb + WeightDb(_layerWeight[i]), on && _layerWeight[i] > 1e-3f);
        for (int i = 0; i < _loops.Length; i++)
        {
            var l = _loops[i];
            float db = (Mix.TryGetValue(LoopTypes[i].Id, out var m) ? m.Db : -6f) + _loopGainDb[i] + WeightDb(_loopWeight[i]);
            l.VolumeDb = db;
            bool play = _loopWeight[i] > 1e-3f && l.Stream != null;
            if (play && !l.Playing) l.Play();
            else if (!play && l.Playing) l.Stop();
        }
    }

    static void Drive(AudioStreamPlayer p, float db, bool play)
    {
        p.VolumeDb = db;
        if (play && p.Stream != null && !p.Playing) p.Play();
        else if (!play && p.Playing) p.Stop();
    }
}
