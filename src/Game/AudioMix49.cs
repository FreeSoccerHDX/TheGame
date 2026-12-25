using System.Collections.Generic;

namespace Gnomeworks.Game;

/// <summary>
/// 0.49: the mix. Every one-shot file is as loud as the others (tools/generate_audio.py, finish: -22 dB(A) in its loudest 125 ms);
/// how loud a sound is in the game says only this table: level in dB, most voices at once, group. Loudness of the file plus level
/// lies within <see cref="Tolerance"/> of the group's target; tools/CoreTests measure the files for it. Callers add dB only for a
/// special case (a distant or a weaker one).
/// </summary>
public static class AudioMix
{
    public readonly record struct Entry(float Db, int Max, string Group);

    /// <summary>Clicks and windows, small news, signals (bus "UI"); then "SFX": own small actions, work, quiet things in the
    /// background, blows and shots, somebody falls, big events, loops of buildings, boats and drones; layers of the surroundings.</summary>
    public const string Click = "click", Chime = "chime", Signal = "signal", Own = "own", Work = "work", Quiet = "quiet", Combat = "combat",
        Death = "death", Big = "big", Loop = "loop", Ambience = "ambience";

    public const float Tolerance = 3f;

    /// <summary>Target of a group: loudest 125 ms, dB(A), before the sliders (and before the base level of the ambience).</summary>
    public static readonly IReadOnlyDictionary<string, float> Targets = new Dictionary<string, float>
    {
        [Click] = -34f, [Chime] = -25f, [Signal] = -19f,
        [Own] = -24f, [Work] = -24f, [Quiet] = -33f, [Combat] = -23f, [Death] = -20f, [Big] = -18f, [Loop] = -31f, [Ambience] = -19f,
    };

    public static readonly IReadOnlyDictionary<string, Entry> Table = new Dictionary<string, Entry>
    {
        // ---- bus "UI"
        ["ui_click"] = new(-9f, 2, Click), ["inventory_open"] = new(-11f, 1, Click), ["inventory_close"] = new(-11f, 1, Click), ["denied"] = new(-10f, 1, Click),
        ["craft_done"] = new(-4f, 2, Chime), ["event_notice"] = new(-3f, 1, Chime), ["research_done"] = new(-1f, 1, Chime), ["ping_mark"] = new(-2f, 2, Chime),
        ["event_alert"] = new(2f, 1, Signal), ["ping_alert"] = new(2f, 2, Signal), ["ping_help"] = new(1f, 2, Signal), ["warn_tone"] = new(1f, 1, Signal),
        ["raid_horn"] = new(4f, 1, Signal), ["alarm_bell"] = new(4f, 1, Signal), ["age_fanfare"] = new(5f, 1, Signal),
        // ---- bus "SFX": what the player does himself
        ["pickup"] = new(-2f, 3, Own), ["eat"] = new(-2f, 2, Own), ["drink"] = new(-2f, 2, Own), ["build_place"] = new(0f, 3, Own), ["chest_open"] = new(0f, 2, Own),
        ["chest_close"] = new(-1f, 2, Own), ["gear_break"] = new(0f, 1, Own), ["equip_wood"] = new(-2f, 1, Own), ["equip_metal"] = new(-3f, 1, Own),
        ["equip_cloth"] = new(-3f, 1, Own), ["unequip"] = new(-4f, 1, Own),
        // ---- work
        ["chop_wood"] = new(-2f, 4, Work), ["mine_rock"] = new(-2f, 4, Work), ["build_hit"] = new(-2f, 4, Work),
        // ---- quiet things around
        ["drop"] = new(-7f, 2, Quiet), ["plant"] = new(-9f, 2, Quiet), ["stump_vanish"] = new(-10f, 1, Quiet), ["mine_inside"] = new(-12f, 3, Quiet),
        ["mine_door"] = new(-10f, 2, Quiet), ["tend_water"] = new(-11f, 2, Quiet), ["tend_weed"] = new(-11f, 2, Quiet), ["tend_loosen"] = new(-11f, 2, Quiet),
        ["sheep_bleat"] = new(-11f, 3, Quiet), ["chicken_cluck"] = new(-12f, 3, Quiet),
        ["step_rock"] = new(-10f, 4, Quiet), ["step_grass"] = new(-12f, 4, Quiet), ["step_sand"] = new(-12f, 4, Quiet),
        // ---- blows and shots
        ["combat_hit"] = new(0f, 3, Combat), ["hit_metal"] = new(0f, 4, Combat), ["hit_wood"] = new(0f, 4, Combat), ["hit_bone"] = new(0f, 4, Combat),
        ["hit_stone"] = new(0f, 4, Combat), ["hit_fur"] = new(0f, 4, Combat), ["hit_wing"] = new(0f, 4, Combat), ["hit_chitin"] = new(0f, 4, Combat), ["combat_swing"] = new(-2f, 3, Combat), ["dodge_roll"] = new(-3f, 3, Combat), ["hero_hurt"] = new(2f, 3, Combat),
        ["war_cry"] = new(1f, 2, Combat), ["wolf_growl"] = new(-2f, 3, Combat), ["wolf_howl"] = new(-3f, 2, Combat), ["arrow_shot"] = new(-2f, 3, Combat), ["crossbow_shot"] = new(-1f, 3, Combat), ["crossbow_span"] = new(-2.5f, 2, Combat), ["crossbow_click"] = new(-2f, 2, Combat),
        ["arrow_hit"] = new(-3f, 3, Combat), ["drone_shot"] = new(-2f, 3, Combat), ["wall_hit"] = new(0f, 3, Combat), ["troll_step"] = new(0f, 3, Combat),
        ["troll_slam_windup"] = new(1f, 1, Combat), ["troll_sweep_windup"] = new(1f, 1, Combat),
        // ---- somebody falls
        ["worker_death"] = new(1f, 3, Death), ["player_death"] = new(3f, 2, Death), ["bandit_death"] = new(1f, 3, Death), ["wolf_death"] = new(0f, 3, Death),
        ["ironclad_death"] = new(2f, 2, Death), ["drone_death"] = new(2f, 2, Death), ["ram_death"] = new(2f, 2, Death), ["bat_death"] = new(0f, 3, Death),
        ["spider_death"] = new(0f, 3, Death), ["skeleton_death"] = new(1f, 3, Death), ["troll_death"] = new(4f, 1, Death),
        // ---- big ones
        ["tree_fall"] = new(2f, 2, Big), ["rock_crumble"] = new(2f, 2, Big), ["build_done"] = new(2f, 2, Big), ["build_remove"] = new(2f, 3, Big), ["wall_break"] = new(3f, 3, Big),
        ["cannon_shot"] = new(6f, 3, Big), ["cannon_hit"] = new(3f, 3, Big), ["tesla_zap"] = new(3f, 3, Big), ["troll_slam_hit"] = new(5f, 2, Big), ["troll_sweep_hit"] = new(4f, 2, Big),
        ["portal_warmup"] = new(2f, 2, Big), ["portal_depart"] = new(3f, 2, Big), ["portal_arrive"] = new(3f, 2, Big),
        // ---- loops (one bundled emitter each, AudioManager.Loops49.cs)
        ["loop_mill"] = new(-12f, 1, Loop), ["loop_sawmill"] = new(-14f, 1, Loop), ["loop_steam"] = new(-15f, 1, Loop), ["loop_fire"] = new(-11f, 1, Loop),
        ["loop_hammer"] = new(-13f, 1, Loop), ["loop_drill"] = new(-13f, 1, Loop), ["loop_boat"] = new(-18f, 1, Loop), ["loop_drone"] = new(-12f, 1, Loop),
        // ---- surroundings
        ["amb_birds"] = new(-7f, 1, Ambience), ["amb_crickets"] = new(-5f, 1, Ambience), ["amb_wind"] = new(0f, 1, Ambience), ["amb_cave"] = new(2f, 1, Ambience),
    };

    /// <summary>The entry of a sound; one without (a mod's own) plays at the level of blows.</summary>
    public static Entry Of(string id) => id != null && Table.TryGetValue(id, out var e) ? e : new Entry(-2f, 3, Combat);

    /// <summary>A quiet sound never takes the voice of another one when all are busy.</summary>
    public static bool GivesWay(string id) => Of(id).Group == Quiet;
}
