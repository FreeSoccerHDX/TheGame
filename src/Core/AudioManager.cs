using System;
using System.Collections.Generic;
using System.Text;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.Core;

/// <summary>Sound ids (file names without extension in res://assets/audio/sfx/).</summary>
public static class Sfx
{
    public const string ChopWood = "chop_wood";
    public const string MineRock = "mine_rock";
    /// <summary>Creak, fall and thud of a felled tree (about 1.6 s; the thud at about 1.2 s).</summary>
    public const string TreeFall = "tree_fall";
    public const string RockCrumble = "rock_crumble";
    public const string Pickup = "pickup";
    public const string Drop = "drop";
    /// <summary>Short negative blip, e.g. "needs an axe".</summary>
    public const string Denied = "denied";
    public const string UiClick = "ui_click";
    public const string InventoryOpen = "inventory_open";
    public const string InventoryClose = "inventory_close";
    /// <summary>A crafted item is finished (tools/generate_audio_crafting.py).</summary>
    public const string CraftDone = "craft_done";
    /// <summary>Eating (tools/generate_audio_vitals.py).</summary>
    public const string Eat = "eat";
    /// <summary>Drinking from water (tools/generate_audio_vitals.py).</summary>
    public const string Drink = "drink";
    /// <summary>A building was placed (tools/generate_audio_building.py).</summary>
    public const string BuildPlace = "build_place";
    /// <summary>A building was torn down (tools/generate_audio_building.py).</summary>
    public const string BuildRemove = "build_remove";
    /// <summary>A chest opens (stations agent, stage 22).</summary>
    public const string ChestOpen = "chest_open";
    /// <summary>A chest closes (stations agent, stage 22).</summary>
    public const string ChestClose = "chest_close";
    /// <summary>One hit of work on a construction site, 5 variants (0.13, tools/generate_audio_construction.py).</summary>
    public const string BuildHit = "build_hit";
    /// <summary>A construction site is finished (0.13, tools/generate_audio_construction.py).</summary>
    public const string BuildDone = "build_done";
    /// <summary>0.13: muffled pick knocks from inside a mine (tools/generate_audio_mine.py; MineView).</summary>
    public const string MineInside = "mine_inside";
    /// <summary>0.13: a worker goes into or comes out of a mine (tools/generate_audio_mine.py; MineView).</summary>
    public const string MineDoor = "mine_door";
    /// <summary>A sapling is planted (0.13, tools/generate_audio_forestry.py).</summary>
    public const string Plant = "plant";
    /// <summary>A stump crumbles away (0.13, tools/generate_audio_forestry.py; quiet).</summary>
    public const string StumpVanish = "stump_vanish";
    /// <summary>0.13 field care, quiet: watering, weeding, loosening the soil (tools/generate_audio_fieldcare.py; UnitViewSounds).</summary>
    public const string TendWater = "tend_water";
    public const string TendWeed = "tend_weed";
    public const string TendLoosen = "tend_loosen";
    /// <summary>0.14: a sheep on a pasture bleats / a hen in a coop clucks (tools/generate_audio_animals.py; HerdModels, quiet).</summary>
    public const string SheepBleat = "sheep_bleat";
    public const string ChickenCluck = "chicken_cluck";
    /// <summary>0.14 combat (tools/generate_audio_combat.py): a hit on flesh (variants), a weapon swing, the hero hurt.</summary>
    public const string CombatHit = "combat_hit";
    public const string CombatSwing = "combat_swing";
    public const string HeroHurt = "hero_hurt";
    /// <summary>0.14: wolf growl (attacking), howl (at night), yelp (dying); a bandit's death grunt; the town centre alarm bell.</summary>
    public const string WolfGrowl = "wolf_growl";
    public const string WolfHowl = "wolf_howl";
    public const string WolfDeath = "wolf_death";
    public const string BanditDeath = "bandit_death";
    public const string AlarmBell = "alarm_bell";
    /// <summary>0.14 defence (tools/generate_audio_defense.py): a bow shot, an arrow hitting, a blow on a wall, a wall breaking.</summary>
    public const string ArrowShot = "arrow_shot";
    public const string ArrowHit = "arrow_hit";
    /// <summary>0.52 (tools/generate_audio_crossbow52.py): the hero's crossbow shoots, its string is pulled up and clicks into the nut.</summary>
    public const string CrossbowShot = "crossbow_shot", CrossbowSpan = "crossbow_span", CrossbowClick = "crossbow_click";
    public const string WallHit = "wall_hit";
    public const string WallBreak = "wall_break";
    public const string WorkerDeath = "worker_death"; // 0.14 death animations
    public const string PlayerDeath = "player_death";
    /// <summary>0.19 ambience layers (tools/generate_audio_ambience.py; loops on "Ambience", AudioManager.Situation.cs).</summary>
    public const string AmbBirds = "amb_birds";
    public const string AmbCrickets = "amb_crickets";
    public const string AmbWind = "amb_wind";
    public const string AmbCave = "amb_cave";
    /// <summary>0.19 building loops while the building works (positional, one emitter per type near the listener).</summary>
    public const string LoopMill = "loop_mill";
    public const string LoopSawmill = "loop_sawmill";
    public const string LoopSteam = "loop_steam";
    /// <summary>0.36: signal of a new event / a louder one for an important event (tools/generate_audio_events.py; bus "UI").</summary>
    public const string EventNotice = "event_notice";
    public const string EventAlert = "event_alert";
    /// <summary>0.40 portals (tools/generate_audio_portal.py): rising warm-up drone (2.9 s), departure, arrival.</summary>
    public const string PortalWarmup = "portal_warmup";
    public const string PortalDepart = "portal_depart";
    public const string PortalArrive = "portal_arrive";

    /// <summary>0.40 caves (tools/generate_audio_caves40.py): footsteps on rock, the troll's steps and his special attacks.</summary>
    public const string StepRock = "step_rock";
    public const string TrollStep = "troll_step";
    public const string TrollSlamWindup = "troll_slam_windup";
    public const string TrollSlamHit = "troll_slam_hit";
    public const string TrollSweepWindup = "troll_sweep_windup";
    public const string TrollSweepHit = "troll_sweep_hit";
    /// <summary>0.42 signals (tools/generate_audio_pings.py; bus "UI"; which kind plays which: PingRules.Sound).</summary>
    public const string PingMark = Gnomeworks.Game.PingRules.SoundMark;
    public const string PingAlert = Gnomeworks.Game.PingRules.SoundAlert;
    public const string PingHelp = Gnomeworks.Game.PingRules.SoundHelp;

    /// <summary>0.49 combat (tools/generate_audio_combat49.py): horn of an announced raid and tone of a warning (bus "UI"), the hero's
    /// battle cry, his dodge roll, blows on metal, wood, bone and stone, and how each kind of enemy falls (data/enemies.json).</summary>
    public const string RaidHorn = "raid_horn";
    public const string WarnTone = "warn_tone";
    public const string WarCry = "war_cry";
    public const string DodgeRoll = "dodge_roll";
    public const string HitMetal = "hit_metal";
    public const string HitWood = "hit_wood";
    public const string HitBone = "hit_bone";
    public const string HitStone = "hit_stone";
    /// <summary>0.51: blows on animals: fur (wolf), a leathery wing (bat), a spider's shell.</summary>
    public const string HitFur = "hit_fur";
    public const string HitWing = "hit_wing";
    public const string HitChitin = "hit_chitin";
    public const string IroncladDeath = "ironclad_death";
    public const string DroneDeath = "drone_death";
    public const string RamDeath = "ram_death";
    public const string BatDeath = "bat_death";
    public const string SpiderDeath = "spider_death";
    public const string SkeletonDeath = "skeleton_death";
    public const string TrollDeath = "troll_death";

    /// <summary>0.49 (tools/generate_audio_late49.py): shots of the late weapons and the ball's impact, a new age, a finished research,
    /// steps outside, loops of ovens, smithies, drills, boats and drones.</summary>
    public const string CannonShot = "cannon_shot";
    public const string CannonHit = "cannon_hit";
    public const string DroneShot = "drone_shot";
    public const string TeslaZap = "tesla_zap";
    public const string AgeFanfare = "age_fanfare";
    public const string ResearchDone = "research_done";
    public const string StepGrass = "step_grass";
    public const string StepSand = "step_sand";
    public const string LoopFire = "loop_fire";
    public const string LoopHammer = "loop_hammer";
    public const string LoopDrill = "loop_drill";
    public const string LoopBoat = "loop_boat";
    public const string LoopDrone = "loop_drone";

    internal static readonly string[] All =
    {
        ChopWood, MineRock, TreeFall, RockCrumble, Pickup, Drop, Denied, UiClick, InventoryOpen, InventoryClose,
        CraftDone, Eat, Drink, BuildPlace, BuildRemove, ChestOpen, ChestClose,
        BuildHit, BuildDone, // 0.13 construction
        MineInside, MineDoor, // 0.13 mine
        Plant, StumpVanish, // 0.13 forestry
        TendWater, TendWeed, TendLoosen, // 0.13 field care
        SheepBleat, ChickenCluck, // 0.14 animal husbandry
        CombatHit, CombatSwing, HeroHurt, WolfGrowl, WolfHowl, WolfDeath, BanditDeath, AlarmBell, // 0.14 combat
        ArrowShot, ArrowHit, WallHit, WallBreak, // 0.14 defence
        CrossbowShot, CrossbowSpan, CrossbowClick, // 0.52
        WorkerDeath, PlayerDeath, // 0.14 death animations
        AmbBirds, AmbCrickets, AmbWind, AmbCave, LoopMill, LoopSawmill, LoopSteam, // 0.19 ambience layers, building loops
        EventNotice, EventAlert, // 0.36 event signals
        PortalWarmup, PortalDepart, PortalArrive, // 0.40 portals
        Gnomeworks.Game.GearSounds.Break, Gnomeworks.Game.GearSounds.EquipWood, Gnomeworks.Game.GearSounds.EquipMetal, Gnomeworks.Game.GearSounds.EquipCloth, Gnomeworks.Game.GearSounds.Unequip, // the own hero's gear
        StepRock, TrollStep, TrollSlamWindup, TrollSlamHit, TrollSweepWindup, TrollSweepHit, // 0.40 caves
        PingMark, PingAlert, PingHelp, // 0.42 signals
        RaidHorn, WarnTone, WarCry, DodgeRoll, HitMetal, HitWood, HitBone, HitStone, HitFur, HitWing, HitChitin, // 0.49 combat
        IroncladDeath, DroneDeath, RamDeath, BatDeath, SpiderDeath, SkeletonDeath, TrollDeath,
        CannonShot, CannonHit, DroneShot, TeslaZap, AgeFanfare, ResearchDone, StepGrass, StepSand, LoopFire, LoopHammer, LoopDrill, LoopBoat, LoopDrone, // 0.49
    };

    /// <summary>A sound id from the data when the game knows it, else <paramref name="fallback"/>.</summary>
    public static string Known(string id, string fallback) => !string.IsNullOrEmpty(id) && Array.IndexOf(All, id) >= 0 ? id : fallback;
}

/// <summary>
/// Plays sound effects, background music and the nature bed on the buses "Music", "Ambience" and "SFX" (created at
/// runtime under "Master"). Lives under Main. All buttons in the scene tree click by themselves
/// (a button that already has the meta "_audio_click" when it enters the tree is left alone).
/// <para>Sounds are generated by tools/generate_audio.py. A sound id plays res://assets/audio/sfx/&lt;id&gt;.wav
/// or a random one of &lt;id&gt;_1.wav, &lt;id&gt;_2.wav, … The WAVs are read straight from the files
/// (AudioStreamWav.LoadFromFile, own parser as fallback), so new files need no editor import;
/// imported resources are the last resort (exported builds).</para>
/// <para>Positional sounds are heard by an AudioListener3D that hovers above the camera focus:
/// 6 m above it at the closest zoom (full level), 60 m at the widest (about -20 dB). It follows
/// the active <see cref="CameraRig"/> by itself; <see cref="UpdateListener"/> overrides that.</para>
/// </summary>
public partial class AudioManager : Node
{
    public const string BusMaster = "Master", BusMusic = "Music", BusAmbience = "Ambience", BusSfx = "SFX";
    /// <summary>0.19: interface sounds (button clicks, inventory, "denied") on their own bus (slider "Oberfläche").</summary>
    public const string BusUi = "UI";

    const string SfxFolder = "res://assets/audio/sfx/";
    const string AmbienceFile = "res://assets/audio/music/ambience.wav";
    const int MaxVariants = 9;
    const int FlatVoiceCount = 8, SpatialVoiceCount = 16;
    const float PitchJitter = 0.04f;
    /// <summary>Base level of the nature bed (wind, birds) on "Ambience"; the music's is MusicPlan.Db.</summary>
    const float AmbienceDb = -10f;
    const float FadeInSeconds = 2.5f, FadeOutSeconds = 2f;
    /// <summary>Distance at which a positional sound plays at its full level (inverse distance beyond).</summary>
    const float UnitSize = 6f;
    /// <summary>Listener height above the focus at the widest zoom, relative to <see cref="UnitSize"/>, in dB.</summary>
    const float WideZoomDb = 20f;
    const string ClickMeta = "_audio_click";
    /// <summary>Pause on leaving the tree that lets the mixer release stopped playbacks (see _ExitTree).</summary>
    const int ReleaseMsec = 60;

    sealed class SoundSet
    {
        public AudioStream[] Streams;
        public int Last = -1;
        public float Db;
        public int Max;
    }

    sealed class Voice
    {
        public AudioStreamPlayer Flat;
        public AudioStreamPlayer3D Spatial;
        public string Id;
        public ulong Order;
        public bool Busy => Flat?.Playing ?? Spatial.Playing;
    }

    public static AudioManager Instance { get; private set; }

    readonly Dictionary<string, SoundSet> _sounds = new();
    readonly Random _rng = new();
    Voice[] _flat, _spatial;
    ulong _order, _lastStartMsec;
    AudioListener3D _listener;
    AudioStreamPlayer _music, _ambience;
    bool _musicLoaded, _musicWanted;
    float _fade, _fadeTarget;

    public override void _EnterTree()
    {
        Instance = this;
        ProcessMode = ProcessModeEnum.Always; // fades and UI clicks also while the tree is paused
        EnsureBuses();
        GetTree().NodeAdded += OnNodeAdded;
    }

    public override void _Ready()
    {
        _flat = new Voice[FlatVoiceCount];
        for (int i = 0; i < _flat.Length; i++)
        {
            var p = new AudioStreamPlayer { Name = $"Sfx{i}", Bus = BusSfx };
            AddChild(p);
            _flat[i] = new Voice { Flat = p };
        }
        _spatial = new Voice[SpatialVoiceCount];
        for (int i = 0; i < _spatial.Length; i++)
        {
            var p = new AudioStreamPlayer3D { Name = $"Sfx3D{i}" };
            SetUpSpatial(p);
            AddChild(p);
            _spatial[i] = new Voice { Spatial = p };
        }
        _listener = new AudioListener3D { Name = "Listener" };
        AddChild(_listener);

        _music = new AudioStreamPlayer { Name = "Music", Bus = BusMusic, VolumeDb = -80f };
        _ambience = new AudioStreamPlayer { Name = "Ambience", Bus = BusAmbience, VolumeDb = -80f };
        AddChild(_music);
        AddChild(_ambience);
        // Safety net for streams that do not loop by themselves.
        _ambience.Finished += () => { if (_musicWanted) _ambience.Play(); };

        BuildSituation(); // 0.19
        LoadSounds();
        ModLoader.Changed += LoadSounds; // 0.18: another mod set (world, join, tour) brings other asset-pack sounds
        HookTree(GetTree().Root);
    }

    /// <summary>Fall-off shared by all positional sounds.</summary>
    static void SetUpSpatial(AudioStreamPlayer3D p)
    {
        p.Bus = BusSfx;
        p.AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance;
        p.UnitSize = UnitSize;
        p.MaxDb = 6f; // 0.49: the mix raises big events above 0 dB (the files are quieter); the bus has a limiter
        p.MaxDistance = 500f;
        p.AttenuationFilterCutoffHz = 6000f;
        p.AttenuationFilterDb = -12f;
        p.DopplerTracking = AudioStreamPlayer3D.DopplerTrackingEnum.Disabled;
    }

    public override void _ExitTree()
    {
        ModLoader.Changed -= LoadSounds;
        GetTree().NodeAdded -= OnNodeAdded;
        if (Instance == this) Instance = null;
        if (_music == null) return;
        // The players are already paused here (children leave the tree first). Their playbacks stay
        // registered in the AudioServer until the mixer has run once more after a stop; when the game
        // quits right away they would be reported as leaked. So stop them and give the mixer a moment.
        bool live = _musicWanted || _fade > 0f || Time.GetTicksMsec() - _lastStartMsec < 2500;
        _music.Stop();
        _ambience.Stop();
        foreach (var v in _flat) v.Flat.Stop();
        foreach (var v in _spatial) v.Spatial.Stop();
        StopSituation(); // 0.19
        if (live) OS.DelayMsec(ReleaseMsec);
    }

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("audio"); // 0.15 profiler
        UpdateFade((float)delta);
        FollowCamera();
        UpdateSituation((float)delta); // 0.19 music state, ambience layers, building loops (AudioManager.Situation.cs)
    }

    // ---------------------------------------------------------------- sound effects

    /// <summary>Non-positional sound (UI, the player's own actions).</summary>
    public static void Play(string id, float volumeDb = 0f) => Instance?.Start(id, volumeDb, null);

    /// <summary>Positional sound at a render (local) position of the current 3D world.</summary>
    public static void PlayAt(string id, Vector3 position, float volumeDb = 0f) => Instance?.Start(id, volumeDb, position);

    /// <summary>0.40 (tests): a known sound was asked for (id, positional).</summary>
    public static event Action<string, bool> Started;

    void Start(string id, float volumeDb, Vector3? position)
    {
        if (id == null || !_sounds.TryGetValue(id, out var set) || set.Streams.Length == 0) return;
        Started?.Invoke(id, position != null); // 0.40
        var stream = Pick(set);
        float pitch = 1f + ((float)_rng.NextDouble() * 2f - 1f) * PitchJitter;
        _lastStartMsec = Time.GetTicksMsec();
        if (position is { } at)
        {
            if (Culled(at)) return; // 0.19: concept 15.4, far sounds are not played at all
            var v = TakeVoice(_spatial, id, set.Max);
            if (v == null) return;
            var p = v.Spatial;
            p.Stream = stream;
            p.Position = at; // the pool lives under a plain Node: local = global
            p.VolumeDb = set.Db + volumeDb;
            p.PitchScale = pitch;
            p.Play();
            v.Id = id;
            v.Order = ++_order;
        }
        else
        {
            var v = TakeVoice(_flat, id, set.Max);
            if (v == null) return;
            if (id == Sfx.AgeFanfare) _fanfareLeft = FanfareSeconds; // 0.49: the music steps back
            var p = v.Flat;
            p.Bus = BusOf(id); // 0.19: interface sounds on "UI"
            p.Stream = stream;
            p.VolumeDb = set.Db + volumeDb;
            p.PitchScale = pitch;
            p.Play();
            v.Id = id;
            v.Order = ++_order;
        }
    }

    /// <summary>A random variant, never the same one twice in a row.</summary>
    AudioStream Pick(SoundSet set)
    {
        int n = set.Streams.Length;
        if (n == 1) return set.Streams[0];
        int i;
        if (set.Last < 0) i = _rng.Next(n);
        else
        {
            i = _rng.Next(n - 1);
            if (i >= set.Last) i++;
        }
        set.Last = i;
        return set.Streams[i];
    }

    /// <summary>A free voice; else the oldest instance of the same sound once it has its maximum; else the oldest voice
    /// (null for a quiet sound, which takes nobody's voice).</summary>
    static Voice TakeVoice(Voice[] voices, string id, int max)
    {
        Voice free = null, oldest = null, oldestSame = null;
        int same = 0;
        foreach (var v in voices)
        {
            if (!v.Busy)
            {
                free ??= v;
                continue;
            }
            if (oldest == null || v.Order < oldest.Order) oldest = v;
            if (v.Id != id) continue;
            same++;
            if (oldestSame == null || v.Order < oldestSame.Order) oldestSame = v;
        }
        if (same >= max) return oldestSame;
        return free ?? (AudioMix.GivesWay(id) ? null : oldest);
    }

    // ---------------------------------------------------------------- listener

    void FollowCamera()
    {
        var cam = GetViewport().GetCamera3D();
        if (cam == null) return;
        // 0.40: in first person the ears are at the eyes. Before, the listener stayed as high as the last zoom outside,
        // so everything in a cave (the troll!) could be up to 20 dB too quiet.
        if (cam.GetParent() is CameraRig { FirstPerson: false } rig) PlaceListener(rig.ToGlobal(rig.Focus), rig.Yaw, rig.Distance);
        else
        {
            _listener.GlobalTransform = cam.GlobalTransform;
            if (!_listener.IsCurrent()) _listener.MakeCurrent();
        }
    }

    void PlaceListener(Vector3 focus, float yaw, float cameraDistance)
    {
        _listener.GlobalTransform = new Transform3D(new Basis(Vector3.Up, yaw), focus + Vector3.Up * ListenerHeight(cameraDistance));
        if (!_listener.IsCurrent()) _listener.MakeCurrent();
    }

    /// <summary>Listener height above the focus: UnitSize (0 dB) at the closest zoom, 10 × UnitSize (-20 dB) at the widest.</summary>
    internal static float ListenerHeight(float cameraDistance)
    {
        float u = Mathf.Clamp((cameraDistance - CameraRig.MinDistance) / (CameraRig.MaxDistance - CameraRig.MinDistance), 0f, 1f);
        return UnitSize * Mathf.DbToLinear(WideZoomDb * Mathf.Pow(u, 1.3f));
    }

    // ---------------------------------------------------------------- music

    /// <summary>Starts (or keeps playing) the background music.</summary>
    public void StartMusic()
    {
        if (!_musicLoaded)
        {
            _musicLoaded = true;
            using var options = WavOptions();
            _ambience.Stream = LoadLoop(AmbienceFile, options);
        }
        _musicWanted = true;
        _fadeTarget = 1f;
        if (_piece == null) StartPiece(MusicPlan.Explore); // the title music; then one piece after the other (AudioManager.Music49.cs)
        if (_ambience.Stream != null && !_ambience.Playing) _ambience.Play();
        ApplyFade();
    }

    void UpdateFade(float delta)
    {
        if (_music == null || _fade == _fadeTarget) return;
        float rate = _fadeTarget > _fade ? 1f / FadeInSeconds : 1f / FadeOutSeconds;
        _fade = Mathf.MoveToward(_fade, _fadeTarget, delta * rate);
        ApplyFade();
        if (_fade <= 0f && !_musicWanted)
        {
            _music.Stop();
            _ambience.Stop();
            StopSituation(); // 0.19
        }
    }

    void ApplyFade()
    {
        float gain = _fade * _fade; // gentle start of the fade-in
        float db = gain > 1e-4f ? Mathf.LinearToDb(gain) : -80f;
        _music.VolumeDb = PieceDb() + _duckDb + db + MoodDb(0); // 0.19: crossfade of the music states
        _ambience.VolumeDb = AmbienceDb + db + BedDb();
        ApplySituationLevels(db);
    }

    // ---------------------------------------------------------------- buses

    /// <summary>Slider 0..1 of a bus ("Master", "Music", "Ambience", "SFX", "UI"); 0 mutes it. 0.49: with a curve (AudioRules.SliderGain).</summary>
    public static void SetBusVolume(string bus, float slider)
    {
        EnsureBuses();
        int i = AudioServer.GetBusIndex(bus);
        if (i < 0)
        {
            GD.PushWarning($"[audio] unknown bus '{bus}'");
            return;
        }
        float linear = AudioRules.SliderGain(slider);
        // Tests and scripts are never heard; with the Dummy driver (tools/test_window.cfg) they still mix, for the audio steps.
        bool mute = linear < 1e-6f || bus == BusMaster && WindowKeeper.Scripted && AudioServer.GetDriverName() != "Dummy";
        AudioServer.SetBusMute(i, mute);
        AudioServer.SetBusVolumeDb(i, mute ? -80f : Mathf.LinearToDb(linear));
    }

    public static float GetBusVolume(string bus)
    {
        EnsureBuses();
        int i = AudioServer.GetBusIndex(bus);
        if (i < 0) return 1f;
        if (AudioServer.IsBusMute(i)) return 0f;
        return AudioRules.SliderOf(Mathf.DbToLinear(AudioServer.GetBusVolumeDb(i)));
    }

    static void EnsureBuses()
    {
        EnsureBus(BusMusic, false);
        EnsureBus(BusAmbience, false);
        EnsureBus(BusSfx, true);
        EnsureBus(BusUi, false); // 0.19
        if (AudioServer.GetBusEffectCount(0) == 0) AudioServer.AddBusEffect(0, new AudioEffectHardLimiter { CeilingDb = -0.3f }); // 0.49: all buses together
    }

    static void EnsureBus(string name, bool limiter)
    {
        if (AudioServer.GetBusIndex(name) >= 0) return;
        AudioServer.AddBus();
        int i = AudioServer.BusCount - 1;
        AudioServer.SetBusName(i, name);
        AudioServer.SetBusSend(i, BusMaster);
        // Many hits at once must not clip.
        if (limiter) AudioServer.AddBusEffect(i, new AudioEffectHardLimiter { CeilingDb = -0.3f });
    }

    // ---------------------------------------------------------------- buttons

    void OnNodeAdded(Node node)
    {
        if (node is BaseButton b) HookButton(b);
    }

    void HookTree(Node node)
    {
        if (node is BaseButton b) HookButton(b);
        foreach (var child in node.GetChildren()) HookTree(child);
    }

    static void HookButton(BaseButton b)
    {
        if (b.HasMeta(ClickMeta)) return;
        b.SetMeta(ClickMeta, true);
        b.Pressed += OnButtonPressed;
    }

    static void OnButtonPressed() => Play(Sfx.UiClick);

    // ---------------------------------------------------------------- loading

    /// <summary>0.18 tests: the loaded streams of a sound id (empty when unknown).</summary>
    public AudioStream[] StreamsOf(string id) => _sounds.TryGetValue(id ?? "", out var set) ? set.Streams : Array.Empty<AudioStream>();

    void LoadSounds()
    {
        using var options = WavOptions();
        foreach (string id in Sfx.All)
        {
            var list = new List<AudioStream>();
            if (ModAssets.Sounds(id) is { } packSounds) list.AddRange(packSounds); // stage 45: a pack's set replaces the game's
            else
            {
            var single = LoadWav(SfxFolder + id + ".wav", options);
            if (single != null) list.Add(single);
            for (int v = 1; v <= MaxVariants; v++)
            {
                string path = $"{SfxFolder}{id}_{v}.wav";
                if (!FileAccess.FileExists(path) && !ResourceLoader.Exists(path)) break;
                var s = LoadWav(path, options);
                if (s != null) list.Add(s);
            }
            }
            if (list.Count == 0) GD.PushWarning($"[audio] no sound files for '{id}' in {SfxFolder}");
            var mix = AudioMix.Of(id);
            _sounds[id] = new SoundSet { Streams = list.ToArray(), Db = mix.Db, Max = mix.Max };
        }
        RefreshSituationStreams(); // 0.19: loops pick up another asset pack's sounds
    }

    /// <summary>Import options for AudioStreamWav.LoadFromFile: plain 16-bit PCM, untouched, loop points from the file.</summary>
    static Godot.Collections.Dictionary WavOptions() => new()
    {
        ["force/8_bit"] = false,
        ["force/mono"] = false,
        ["force/max_rate"] = false,
        ["force/max_rate_hz"] = 44100,
        ["edit/trim"] = false,
        ["edit/normalize"] = false,
        ["edit/loop_mode"] = 0, // detect from the 'smpl' chunk
        ["edit/loop_begin"] = 0,
        ["edit/loop_end"] = -1,
        ["compress/mode"] = 0,
    };

    static AudioStream LoadWav(string path, Godot.Collections.Dictionary options)
    {
        if (FileAccess.FileExists(path))
        {
            // res:// paths work both from the project folder and from a .pck.
            var wav = AudioStreamWav.LoadFromFile(path, options);
            if (wav != null && wav.GetLength() > 0) return wav;
            wav = ParseWav(FileAccess.GetFileAsBytes(path));
            if (wav != null) return wav;
        }
        if (ResourceLoader.Exists(path)) return ResourceLoader.Load<AudioStream>(path);
        return null;
    }

    static AudioStream LoadLoop(string path, Godot.Collections.Dictionary options)
    {
        var s = ModAssets.GameSound(path) ?? LoadWav(path, options); // stage 45: asset packs first
        if (s is AudioStreamOggVorbis ogg) ogg.Loop = true;
        if (s == null) GD.PushWarning($"[audio] cannot load {path}");
        if (s is AudioStreamWav wav && wav.LoopMode == AudioStreamWav.LoopModeEnum.Disabled)
        {
            wav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
            wav.LoopBegin = 0;
            wav.LoopEnd = (int)Math.Round(wav.GetLength() * wav.MixRate);
        }
        return s;
    }

    /// <summary>Minimal RIFF/WAVE reader for 16-bit PCM (mono or stereo) with an optional 'smpl' forward loop.</summary>
    internal static AudioStreamWav ParseWav(byte[] b)
    {
        if (b == null || b.Length < 12 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF" || Encoding.ASCII.GetString(b, 8, 4) != "WAVE")
            return null;
        int pos = 12, format = 0, channels = 0, rate = 0, bits = 0, loopBegin = -1, loopEnd = -1;
        byte[] data = null;
        while (pos + 8 <= b.Length)
        {
            string id = Encoding.ASCII.GetString(b, pos, 4);
            int size = BitConverter.ToInt32(b, pos + 4);
            int body = pos + 8;
            if (size < 0 || body + size > b.Length) size = b.Length - body;
            if (id == "fmt " && size >= 16)
            {
                format = BitConverter.ToUInt16(b, body);
                channels = BitConverter.ToUInt16(b, body + 2);
                rate = BitConverter.ToInt32(b, body + 4);
                bits = BitConverter.ToUInt16(b, body + 14);
            }
            else if (id == "data" && data == null)
            {
                data = new byte[size - size % 4];
                Buffer.BlockCopy(b, body, data, 0, data.Length);
            }
            else if (id == "smpl" && size >= 60 && BitConverter.ToInt32(b, body + 28) > 0 && BitConverter.ToInt32(b, body + 40) == 0)
            {
                loopBegin = BitConverter.ToInt32(b, body + 44);
                loopEnd = BitConverter.ToInt32(b, body + 48);
            }
            pos = body + size + (size & 1);
        }
        if (format != 1 || bits != 16 || channels < 1 || channels > 2 || rate <= 0 || data == null) return null;
        var wav = new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = rate,
            Stereo = channels == 2,
            Data = data,
        };
        if (loopBegin >= 0 && loopEnd > loopBegin)
        {
            wav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
            wav.LoopBegin = loopBegin;
            wav.LoopEnd = loopEnd;
        }
        return wav;
    }

    // ---------------------------------------------------------------- test access

    internal AudioListener3D Listener => _listener;

    internal int Playing(string id, bool spatial)
    {
        int count = 0;
        foreach (var v in spatial ? _spatial : _flat)
            if (v.Busy && (id == null || v.Id == id)) count++;
        return count;
    }
}
