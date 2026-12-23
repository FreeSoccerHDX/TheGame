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
/// <item>Loops of working buildings, boats and drones: AudioManager.Loops49.cs. The calm pieces: AudioManager.Music49.cs.</item>
/// </list>
/// All loops are sound ids (Sfx) or music files and go through the asset-pack lookup (ModAssets), so packs can
/// replace them. The situation is read at <see cref="SituationRate"/> Hz; volumes glide every frame.
/// </summary>
public partial class AudioManager
{
    const float SituationRate = 4f;
    const float MoodFadeSeconds = 2.5f, LayerFadeSeconds = 3f;
    /// <summary>Positional one-shots farther than this (m, horizontal) from the listener are skipped (concept 15.4).</summary>
    public const float SpatialCullDistance = 150f;
    const string DangerFile = "res://assets/audio/music/music_danger.wav";
    const string CaveFile = "res://assets/audio/music/music_cave.wav";

    static readonly string[] LayerIds = { Sfx.AmbBirds, Sfx.AmbCrickets, Sfx.AmbWind, Sfx.AmbCave };
    /// <summary>Bus "UI": everything of the groups click, chime and signal (0.49: also the alarm bell and finished things).</summary>
    static bool IsUiSound(string id) => AudioMix.Of(id).Group is AudioMix.Click or AudioMix.Chime or AudioMix.Signal;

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
    float _situationAccum = float.MaxValue;
    bool _inGame;

    /// <summary>Tests: treat the hero as inside a cave (null = ask the world).</summary>
    internal bool? TestInCave { get; set; }

    /// <summary>The current music state (after the crossfade started).</summary>
    public MusicMood Mood => _moodState;
    internal float MoodWeight(MusicMood m) => _mood[(int)m];
    internal AmbienceMix AmbienceTarget => new(_layerTarget[0], _layerTarget[1], _layerTarget[2], _layerTarget[3]);
    internal AudioStreamPlayer Layer(int i) => _layers[i];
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

    static string BusOf(string id) => IsUiSound(id) ? BusUi : BusSfx;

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
        BuildLoops();
    }

    /// <summary>Loop streams of the current sound sets (after LoadSounds: another asset pack).</summary>
    void RefreshSituationStreams()
    {
        if (_layers[0] == null) return;
        for (int i = 0; i < _layers.Length; i++) SetLoopStream(_layers[i], LayerIds[i]);
        RefreshLoopStreams();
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
        StopLoops();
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
        var main = GetParent() as Gnomeworks.Main;
        bool paused = main?.WorldStands49 == true;
        if (paused != _paused) (_paused, _situationAccum) = (paused, float.MaxValue); // 0.49: at once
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
        UpdateLoops(_inGame ? main?.AudioHandles().World : null, delta);
        UpdateMusic(delta, _paused);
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
            _scene = MusicScene.Menu;
            Array.Clear(_layerTarget);
            SilenceLoops();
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
        _scene = MusicPlan.Scene(true, clock?.Night ?? 0.0, TechRules.AgeIndex(session.Tech?.Of(VillageRules.LocalTeam)) >= TechDatabase.AgeIndex(MusicPlan.LateAge));
        var mix = dayNight?.Mix ?? clock?.Weather.Mix ?? default;
        string biome = world.Generator?.BiomeName(hx, hz) ?? "Grasland";
        var amb = AudioRules.Ambience(clock?.Night ?? 0.0, mix.Rain, mix.Storm, biome, inCave);
        _layerTarget[0] = amb.Birds;
        _layerTarget[1] = amb.Crickets;
        _layerTarget[2] = amb.Wind;
        _layerTarget[3] = amb.Cave;

        ReadLoops(world, session);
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

    /// <summary>Volumes of the state music and layers; starts and stops their players.</summary>
    void ApplySituationLevels(float fadeDb)
    {
        if (_musicDanger == null) return;
        bool on = _musicWanted || _fade > 0f;
        Drive(_musicDanger, MusicPlan.Db("music_danger") + _duckDb + fadeDb + MoodDb(1), on && _mood[1] > 1e-3f);
        Drive(_musicCave, MusicPlan.Db("music_cave") + _duckDb + fadeDb + MoodDb(2), on && _mood[2] > 1e-3f);
        for (int i = 0; i < _layers.Length; i++)
            Drive(_layers[i], AmbienceDb + AudioMix.Of(LayerIds[i]).Db + fadeDb + WeightDb(_layerWeight[i]), on && _layerWeight[i] > 1e-3f);
    }

    static void Drive(AudioStreamPlayer p, float db, bool play)
    {
        p.VolumeDb = db;
        if (play && p.Stream != null && !p.Playing) p.Play();
        else if (!play && p.Playing) p.Stop();
    }
}
