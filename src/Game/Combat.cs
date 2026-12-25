using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gnomeworks.Game;

// 0.14 enemies and combat (roadmap stage 33). Godot-free: the authority (GameAuthority.Combat.cs) runs the
// enemies as units of the hostile team (same UnitStore, same 30 Hz / coarse simulation as the workers),
// clients mirror them. Numbers come from data/enemies.json (EnemyDatabase; built-in defaults without it).

/// <summary>World option "Gegner" (world_config.json "enemies").</summary>
public enum EnemyMode
{
    /// <summary>No enemies at all.</summary>
    Off = 0,
    /// <summary>Only wolves, and they flee from heroes and workers (never attack). Also worlds without the setting.</summary>
    Peaceful = 1,
    /// <summary>Wolf packs (more at night), bandit camps that later raid the village.</summary>
    Normal = 2,
    /// <summary>Like Normal with more, tougher enemies and earlier raids.</summary>
    Strong = 3,
}

/// <summary>Numbers of one enemy kind (data/enemies.json "kinds").</summary>
public sealed class EnemyKindDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Name of several ("Wölfe") for notices.</summary>
    public string Plural { get; set; } = "";
    /// <summary>0.49: one of them at the start of a sentence ("Eine Fledermaus"); empty = "Ein " + name.</summary>
    public string One { get; set; } = "";
    /// <summary>0.49: what the heroes in its cave read when this guardian notices them ("Der Höhlentroll erwacht!").</summary>
    public string Awake { get; set; } = "";
    /// <summary>0.49: sounds when it dies and when it is hit (Sfx names; empty = the usual ones).</summary>
    public string DeathSound { get; set; } = "";
    public string HitSound { get; set; } = "";
    public float Health { get; set; } = 30f;
    public float Damage { get; set; } = 4f;
    public float AttackSeconds { get; set; } = 1.4f;
    /// <summary>
    /// 0.32: seconds from the start of an attack (bite, club swing) to its hit; 0 = CombatRules.WindupShare of
    /// AttackSeconds. The authority applies the damage then, the clients' attack animation reaches its hit then.
    /// </summary>
    public float Windup { get; set; }
    /// <summary>Hit reach in metres between the bodies.</summary>
    public float Reach { get; set; } = 0.9f;
    /// <summary>Body radius (picking, reach).</summary>
    public float Radius { get; set; } = 0.35f;
    /// <summary>Running speed as a factor of the worker speed (UnitRules.Speed).</summary>
    public float Speed { get; set; } = 1.1f;
    /// <summary>Wandering speed factor (share of the running speed).</summary>
    public float WanderSpeed { get; set; } = 0.45f;
    /// <summary>Notices heroes and workers within this distance by day / at night.</summary>
    public float AggroDay { get; set; } = 9f;
    public float AggroNight { get; set; } = 15f;
    /// <summary>Gives up a chase this far from its home (or raid point) and walks back.</summary>
    public float Leash { get; set; } = 35f;
    /// <summary>Wanders within this radius around its home.</summary>
    public float WanderRadius { get; set; } = 12f;
    /// <summary>Peaceful mode: flees from heroes and workers within this distance.</summary>
    public float FleeDistance { get; set; } = 8f;
    /// <summary>What it leaves behind (rolled once on death).</summary>
    public List<EnemyLoot> Loot { get; set; } = new();
    /// <summary>0.33: shooting range in metres (0 = melee): bandit archers shoot arrows from afar.</summary>
    public float Range { get; set; }
    /// <summary>0.45: so much of a soldier's armour does not count against its hits (crossbowmen).</summary>
    public float ArmourPierce { get; set; }
    /// <summary>0.46: so much is taken off every hit (Panzerbandit).</summary>
    public float Armour { get; set; }
    /// <summary>0.46: flies over walls and houses; only shooters and towers hit it (FlightRules).</summary>
    public bool Flying { get; set; }
    /// <summary>0.33: a siege engine (the bandits' Rammbock): only attacks buildings, never heroes or units.</summary>
    public bool Siege { get; set; }
    /// <summary>0.33: damage of one blow on a building (0 = its Damage).</summary>
    public float BuildingDamage { get; set; }
}

/// <summary>A loot entry: <see cref="Min"/>..<see cref="Max"/> of an item with a chance.</summary>
public sealed class EnemyLoot
{
    public string Item { get; set; } = "";
    public int Min { get; set; } = 1;
    public int Max { get; set; } = 1;
    public float Chance { get; set; } = 1f;
}

/// <summary>Multipliers and caps of one <see cref="EnemyMode"/> (data/enemies.json "modes").</summary>
public sealed class EnemyModeDef
{
    public float Health { get; set; } = 1f;
    public float Damage { get; set; } = 1f;
    /// <summary>Wolves per region by day and at night.</summary>
    public int WolvesPerRegion { get; set; } = 4;
    public int WolvesPerRegionNight { get; set; } = 7;
    /// <summary>Bandit camps in the whole world (0 = none).</summary>
    public int BanditCamps { get; set; } = 1;
    /// <summary>World seconds a bandit camp needs before its first raid and between two of its raids.</summary>
    public double RaidAfterSeconds { get; set; } = 900;
    /// <summary>No raid before the world is this old and the colony has this many inhabitants and buildings (ThreatRules).</summary>
    public double RaidMinSeconds { get; set; } = 1800;
    public int RaidMinWorkers { get; set; } = 10;
    public int RaidMinBuildings { get; set; } = 8;
    /// <summary>Quiet world seconds after a raid on a colony before the next one is announced.</summary>
    public double RaidPauseSeconds { get; set; } = 900;
    /// <summary>Multiplies the threat budget.</summary>
    public double RaidFactor { get; set; } = 1;
    /// <summary>Most hostile units in the world.</summary>
    public int MaxEnemies { get; set; } = 60;
}

/// <summary>Spawning rules (data/enemies.json "spawn").</summary>
public sealed class EnemySpawnRules
{
    /// <summary>Seconds of play between two spawn rounds.</summary>
    public double IntervalSeconds { get; set; } = 20;
    /// <summary>Edge of a square region for the per-region caps (m).</summary>
    public double RegionSize { get; set; } = 256;
    /// <summary>Wolves appear this far from a hero (never closer, never farther).</summary>
    public double MinDistance { get; set; } = 120; // 0.42: out of sight (was 60 / 140)
    public double MaxDistance { get; set; } = 200;
    /// <summary>Nothing appears within this distance of any building.</summary>
    public double SafeRadius { get; set; } = 90;
    /// <summary>In the first GraceSeconds of a world nothing appears within GraceRadius of a town centre.</summary>
    public double GraceSeconds { get; set; } = 600;
    public double GraceRadius { get; set; } = 220;
    /// <summary>A wolf spot needs this many trees within ForestRadius (forest).</summary>
    public int ForestTrees { get; set; } = 5;
    public double ForestRadius { get; set; } = 14;
    /// <summary>Chance per round and hero of a wolf pack by day / at night.</summary>
    public double WolfChanceDay { get; set; } = 0.15;
    public double WolfChanceNight { get; set; } = 0.55;
    public int PackMin { get; set; } = 2;
    public int PackMax { get; set; } = 3;
    /// <summary>Chance per round of a new bandit camp (while below the mode's camp count).</summary>
    public double CampChance { get; set; } = 0.1;
    public int CampMin { get; set; } = 3;
    public int CampMax { get; set; } = 4;
    /// <summary>A camp lies this far from the nearest town centre.</summary>
    public double CampDistanceMin { get; set; } = 170;
    public double CampDistanceMax { get; set; } = 300;
    /// <summary>Wolves farther than this from every hero vanish (packs come and go; bandit camps stay).</summary>
    public double DespawnDistance { get; set; } = 380;
}

/// <summary>Content of data/enemies.json.</summary>
public sealed class EnemyData
{
    public List<EnemyKindDef> Kinds { get; set; } = new();
    public EnemySpawnRules Spawn { get; set; } = new();
    public Dictionary<string, EnemyModeDef> Modes { get; set; } = new();
    /// <summary>Threat budget and course of the raids (src/Game/Threat.cs).</summary>
    public RaidRules Raids { get; set; } = new();
}

/// <summary>Enemy kinds and rules (data/enemies.json); built-in defaults until a file is loaded.</summary>
public static class EnemyDatabase
{
    static EnemyData _data = Defaults();

    public static EnemyData Data => _data;
    public static EnemySpawnRules Spawn => _data.Spawn;
    public static RaidRules Raids => _data.Raids;
    public static IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();

    /// <summary>The kind with this id, or null.</summary>
    public static EnemyKindDef Get(string id)
    {
        if (id == null) return null;
        var kinds = _data.Kinds; // 0.47: a plain loop (asked for every unit in every step; a lambda here allocated)
        for (int i = 0; i < kinds.Count; i++)
            if (kinds[i].Id == id) return kinds[i];
        return null;
    }

    /// <summary>Numbers of a mode (Off and Peaceful share the peaceful entry where useful).</summary>
    public static EnemyModeDef Mode(EnemyMode mode)
    {
        string key = EnemyModes.Key(mode);
        return _data.Modes.TryGetValue(key, out var m) && m != null ? m : new EnemyModeDef();
    }

    /// <summary>Replaces the data with the content of an enemies.json document (JSON with comments). Missing parts keep the defaults.</summary>
    public static void LoadFromJson(string json)
    {
        var warnings = new List<string>();
        var read = JsonSerializer.Deserialize<EnemyData>(GameJson.StripBom(json), GameJson.Read) ?? new EnemyData();
        var def = Defaults();
        var kinds = new List<EnemyKindDef>();
        foreach (var k in read.Kinds ?? new List<EnemyKindDef>())
        {
            if (k == null || string.IsNullOrWhiteSpace(k.Id))
            {
                warnings.Add("enemy kind without id skipped");
                continue;
            }
            k.Health = Math.Max(1f, k.Health);
            k.AttackSeconds = Math.Max(0.3f, k.AttackSeconds);
            k.Loot ??= new List<EnemyLoot>();
            (k.Plural, k.One, k.DeathSound, k.HitSound) = (k.Plural ?? "", k.One ?? "", k.DeathSound ?? "", k.HitSound ?? "");
            kinds.RemoveAll(o => o.Id == k.Id);
            kinds.Add(k);
        }
        foreach (var d in def.Kinds)
            if (!kinds.Any(k => k.Id == d.Id)) kinds.Add(d);
        var modes = new Dictionary<string, EnemyModeDef>(def.Modes);
        foreach (var (key, m) in read.Modes ?? new Dictionary<string, EnemyModeDef>())
            if (m != null) modes[key] = m;
        _data = new EnemyData { Kinds = kinds, Spawn = read.Spawn ?? def.Spawn, Modes = modes, Raids = read.Raids ?? def.Raids };
        Warnings = warnings;
    }

    /// <summary>Back to the built-in defaults (tests).</summary>
    public static void Reset() => _data = Defaults();

    static EnemyData Defaults() => new()
    {
        Kinds = new List<EnemyKindDef>
        {
            new()
            {
                Id = CombatRules.Wolf, Name = "Wolf", Plural = "Wölfe", One = "Ein Wolf", DeathSound = "wolf_death", Health = 32, Damage = 4, AttackSeconds = 1.3f, Reach = 0.8f, Radius = 0.35f,
                Speed = 1.25f, AggroDay = 9, AggroNight = 16, Leash = 35, WanderRadius = 14,
                Loot = new List<EnemyLoot> { new() { Item = "item.venison", Min = 1, Max = 2 }, new() { Item = "item.hide", Min = 1, Max = 1 } },
            },
            new()
            {
                Id = CombatRules.Bandit, Name = "Bandit", Plural = "Banditen", Health = 50, Damage = 6, AttackSeconds = 1.6f, Reach = 0.9f, Radius = 0.3f,
                Speed = 1.05f, AggroDay = 12, AggroNight = 12, Leash = 40, WanderRadius = 8,
                Loot = new List<EnemyLoot> { new() { Item = "item.flint", Min = 1, Max = 3 }, new() { Item = "item.dried_meat", Min = 1, Max = 2, Chance = 0.6f } },
            },
            // 0.33 (stage 54): the organised troops of bandits and hostile factions (WarbandRules).
            new()
            {
                Id = WarbandRules.BanditWarrior, Name = "Banditenkrieger", Plural = "Banditenkrieger", Health = 75, Damage = 8, AttackSeconds = 1.5f, Reach = 0.9f,
                Radius = 0.32f, Speed = 1.0f, AggroDay = 14, AggroNight = 14, Leash = 45, WanderRadius = 6,
                Loot = new List<EnemyLoot> { new() { Item = "item.flint", Min = 1, Max = 3 }, new() { Item = "item.dried_meat", Min = 1, Max = 2, Chance = 0.6f } },
            },
            new()
            {
                Id = WarbandRules.BanditArcher, Name = "Banditenschütze", Plural = "Banditenschützen", Health = 40, Damage = 6, AttackSeconds = 2.2f, Reach = 0.8f,
                Range = 14, Radius = 0.3f, Speed = 1.0f, AggroDay = 16, AggroNight = 16, Leash = 45, WanderRadius = 6,
                Loot = new List<EnemyLoot> { new() { Item = "item.sticks", Min = 2, Max = 4 }, new() { Item = "item.flint", Min = 1, Max = 2, Chance = 0.5f } },
            },
            new()
            {
                Id = WarbandRules.BanditScout, Name = "Banditenspäher", Plural = "Banditenspäher", Health = 30, Damage = 3, AttackSeconds = 1.8f, Reach = 0.9f,
                Radius = 0.3f, Speed = 1.25f, AggroDay = 8, AggroNight = 8, Leash = 30, WanderRadius = 6,
                Loot = new List<EnemyLoot> { new() { Item = "item.flint", Min = 1, Max = 2 } },
            },
            new()
            {
                Id = WarbandRules.BanditRam, Name = "Rammbock", Plural = "Rammböcke", Health = 260, Damage = 0, BuildingDamage = 50, AttackSeconds = 3f, Reach = 0.4f,
                Radius = 0.8f, Speed = 0.55f, AggroDay = 0, AggroNight = 0, Leash = 60, WanderRadius = 4, Siege = true,
                Loot = new List<EnemyLoot> { new() { Item = "item.wood", Min = 6, Max = 12 } },
            },
        },
        Spawn = new EnemySpawnRules(),
        Modes = new Dictionary<string, EnemyModeDef>
        {
            ["peaceful"] = new() { WolvesPerRegion = 3, WolvesPerRegionNight = 4, BanditCamps = 0, MaxEnemies = 30 },
            ["normal"] = new(),
            ["strong"] = new() { Health = 1.3f, Damage = 1.4f, WolvesPerRegion = 6, WolvesPerRegionNight = 10, BanditCamps = 2, RaidAfterSeconds = 480, MaxEnemies = 90, RaidMinSeconds = 1080, RaidMinWorkers = 7, RaidMinBuildings = 6, RaidPauseSeconds = 540, RaidFactor = 1.6 },
        },
    };
}

/// <summary>Names and parsing of <see cref="EnemyMode"/>.</summary>
public static class EnemyModes
{
    /// <summary>Choices of the "Neue Welt" dialog in order.</summary>
    public static readonly EnemyMode[] All = { EnemyMode.Off, EnemyMode.Peaceful, EnemyMode.Normal, EnemyMode.Strong };

    public static string Key(EnemyMode m) => m switch
    {
        EnemyMode.Off => "off",
        EnemyMode.Peaceful => "peaceful",
        EnemyMode.Strong => "strong",
        _ => "normal",
    };

    /// <summary>German label: "Aus", "Friedlich", "Normal", "Stark".</summary>
    public static string Label(EnemyMode m) => m switch
    {
        EnemyMode.Off => "Aus",
        EnemyMode.Peaceful => "Friedlich",
        EnemyMode.Strong => "Stark",
        _ => "Normal",
    };

    /// <summary>
    /// The mode of a world_config "enemies" value. Missing (worlds before 0.14) = Peaceful: those villages were
    /// built without any defence, so they only get harmless wolves; unknown text = Normal.
    /// </summary>
    public static EnemyMode Parse(string text) => text?.Trim().ToLowerInvariant() switch
    {
        null or "" => EnemyMode.Peaceful,
        "off" or "aus" => EnemyMode.Off,
        "peaceful" or "friedlich" => EnemyMode.Peaceful,
        "strong" or "stark" => EnemyMode.Strong,
        _ => EnemyMode.Normal,
    };
}

/// <summary>A weapon as the hero uses it: inventory slot (-1 = fists), damage, seconds per swing, reach, tool shown in the hand.</summary>
public readonly record struct HeroWeapon(int Slot, string Item, float Damage, float Seconds, float Reach, string Tool, float Pierce = 0f);

/// <summary>Rules of combat shared by the authority, the views and the tests.</summary>
public static class CombatRules
{
    public const string Wolf = "wolf", Bandit = "bandit";
    /// <summary>Team of every enemy (players are team 1 and up).</summary>
    public const int HostileTeam = -1;

    /// <summary>Health of a worker gnome.</summary>
    public const float WorkerHealth = 40f;
    /// <summary>Damage of one blow of a worker (with or without an axe) and seconds per blow.</summary>
    public const float WorkerDamage = 4f, WorkerDamageAxe = 5f, WorkerAttackSeconds = 1.3f, WorkerReach = 0.6f;
    /// <summary>A worker flees to the town centre below this share of its health and goes back to work above <see cref="WorkerHealed"/>.</summary>
    public const float WorkerFleeBelow = 0.35f, WorkerHealed = 0.8f;
    /// <summary>Workers give up an attack when the enemy is this far away.</summary>
    public const double WorkerChaseLimit = 30;
    /// <summary>After an attack order a worker also attacks enemies this close to where its target ended (m).</summary>
    public const double WorkerFollowUp = 9;
    /// <summary>Health regained per <see cref="RegenStep"/> seconds after <see cref="RegenDelay"/> seconds without damage (sheltered: × 3).</summary>
    public const float RegenAmount = 2f;
    public const double RegenStep = 5, RegenDelay = 12;
    /// <summary>Alarm: workers gather within this distance of the town centre.</summary>
    public const double ShelterRadius = 6;

    /// <summary>Fists, and the reach of a hit without a reach of its own (m beyond the figure).</summary>
    public const float FistDamage = 3f, FistSeconds = 0.8f, DefaultReach = 1.2f;
    /// <summary>Tools used as weapons when nothing better is there.</summary>
    public const float AxeDamage = 6f, PickaxeDamage = 5f, ToolSeconds = 1.0f;
    /// <summary>A hit counts only if this share of the swing passed since the last accepted one.</summary>
    public const double MinHitInterval = 0.75;
    /// <summary>The hero respawns with this health after being defeated.</summary>
    public const float RespawnHealth = 50f;
    /// <summary>Hit events go to players within this distance (m).</summary>
    public const double HitEventRadius = 190;

    /// <summary>
    /// 0.32 (playtest: "the troll hurt me when its swing started"): an enemy's attack lands this share of its
    /// AttackSeconds after it starts (data "windup" overrides), at least <see cref="MinWindup"/> s.
    /// </summary>
    public const float WindupShare = 0.42f, MinWindup = 0.3f;
    /// <summary>0.32: the hit lands only if the target is still within the reach plus this slack (m) when the swing comes down.</summary>
    public const double StrikeSlack = 0.6;

    /// <summary>0.32: seconds from the start of an enemy's attack to its hit (always shorter than AttackSeconds).</summary>
    public static float WindupSeconds(EnemyKindDef kind)
    {
        if (kind == null) return MinWindup;
        float cycle = Math.Max(0.3f, kind.AttackSeconds);
        float w = kind.Windup > 0f ? kind.Windup : cycle * WindupShare;
        return Math.Clamp(w, Math.Min(MinWindup, cycle * 0.8f), cycle * 0.8f);
    }

    /// <summary>0.49: only when goods were really left behind; else <see cref="TextDefeatedKept"/>.</summary>
    public const string TextDefeated = "Du wurdest besiegt – deine Sachen liegen am Kampfort";
    public const string TextDefeatedKept = "Du wurdest besiegt";
    public const string TextWorkerKilled = "Ein Arbeiter wurde getötet";
    public const string TextAlarmOn = "Alarm! Alle Arbeiter zum Dorfzentrum";
    public const string TextAlarmOff = "Entwarnung – die Arbeiter gehen wieder an die Arbeit";

    /// <summary>True for enemies (hostile team or an enemy kind).</summary>
    public static bool IsHostile(Unit u) => u != null && (u.Team == HostileTeam || u.Kind == Wolf || IsBanditKind(u.Kind));

    /// <summary>0.33: the bandit and every kind of its organised troops ("bandit_warrior", "bandit_archer", "bandit_ram"): they raid villages.</summary>
    public static bool IsBanditKind(string kind) => kind != null && (kind == Bandit || kind.StartsWith("bandit_", StringComparison.Ordinal));

    /// <summary>Full health of a unit (worker, or the enemy kind times the mode's multiplier at spawn; stored per unit as damage taken).</summary>
    public static float MaxHealth(Unit u)
    {
        if (u == null) return 1f;
        if (MilitaryRules.IsSoldier(u)) return MilitaryRules.MaxHealth(u); // 0.30 military
        if (!IsHostile(u)) return WorkerHealth;
        float baseHp = EnemyDatabase.Get(u.Kind)?.Health ?? 30f;
        return Math.Max(1f, baseHp * (u.HealthScale > 0 ? u.HealthScale : 1f));
    }

    /// <summary>Health left (0..MaxHealth).</summary>
    public static float Health(Unit u) => Math.Max(0f, MaxHealth(u) - (u?.Damage ?? 0f));

    /// <summary>Share of health left (0..1).</summary>
    public static float Fraction(Unit u) => Math.Clamp(Health(u) / MaxHealth(u), 0f, 1f);

    /// <summary>Body radius of a unit (workers: UnitRules.Radius).</summary>
    public static float RadiusOf(Unit u) => IsHostile(u) ? EnemyDatabase.Get(u.Kind)?.Radius ?? 0.35f
        : MilitaryRules.Get(u?.Kind) is { } t && (t.Siege || t.Mounted) ? (t.Siege ? 0.8f : 0.45f) : UnitRules.Radius; // 0.33: the Rammbock and the Reiter are bigger

    /// <summary>
    /// The hero's weapon (0.34: from the gear slots, GearRules): the weapon slot (a bow or crossbow only while arrows are in the bag),
    /// else the axe, pickaxe or other tool slot at GearRules.ToolAsWeaponFactor (the strongest), else fists.
    /// HeroWeapon.Slot is the gear slot (-1 = fists).
    /// </summary>
    public static HeroWeapon HeroWeapon(Inventory inv)
    {
        var best = new HeroWeapon(-1, null, FistDamage, FistSeconds, DefaultReach, null);
        if (inv == null) return best;
        var w = inv.Gear(GearRules.Weapon);
        if (!w.IsEmpty && ItemDatabase.Get(w.Item) is { } wd && WeaponOf(wd, GearRules.Weapon) is { } weapon
            && (!GearRules.IsRanged(wd) || inv.Count(GearRules.Arrows) > 0))
            return weapon;
        for (int slot = GearRules.Axe; slot < GearRules.SlotCount; slot++)
        {
            var s = inv.Gear(slot);
            if (s.IsEmpty || ItemDatabase.Get(s.Item) is not { } def || WeaponOf(def, slot) is not { } tw) continue;
            var weak = tw with { Damage = tw.Damage * GearRules.ToolAsWeaponFactor };
            if (weak.Damage > best.Damage || best.Item == null) best = weak;
        }
        return best;
    }

    /// <summary>The weapon numbers of an item, or null if it is no weapon or tool.</summary>
    public static HeroWeapon? WeaponOf(ItemDef def, int slot = -1)
    {
        if (def == null) return null;
        float reach = def.Reach > 0 ? def.Reach : DefaultReach;
        if (def.Damage > 0)
            return new HeroWeapon(slot, def.Id, def.Damage, def.AttackSeconds > 0 ? def.AttackSeconds : ToolSeconds, reach, ToolShown(def), def.ArmourPierce);
        if (string.Equals(def.ToolClass, "axe", StringComparison.OrdinalIgnoreCase))
            return new HeroWeapon(slot, def.Id, AxeDamage * Math.Max(1f, def.ToolPower * 0.8f + 0.2f), ToolSeconds, reach, "axe");
        if (string.Equals(def.ToolClass, "pickaxe", StringComparison.OrdinalIgnoreCase))
            return new HeroWeapon(slot, def.Id, PickaxeDamage, ToolSeconds, reach, "pickaxe");
        return null;
    }

    /// <summary>Tool image in the hand for a weapon item ("club", "spear"; the toolClass of the item).</summary>
    static string ToolShown(ItemDef def) => string.IsNullOrEmpty(def.ToolClass) ? "club" : def.ToolClass;

    /// <summary>Damage of a worker's blow (an axe in its slot hits harder).</summary>
    public static float WorkerBlow(Unit u) => u != null && !string.IsNullOrEmpty(u.Tool0) ? WorkerDamageAxe : WorkerDamage;

    // ---------------------------------------------------------------- spawning (pure rules, tested in CoreTests)

    /// <summary>Region of a position for the per-region caps.</summary>
    public static (long X, long Z) RegionOf(double x, double z, double size)
    {
        size = Math.Max(1, size);
        return ((long)Math.Floor(x / size), (long)Math.Floor(z / size));
    }

    /// <summary>
    /// May an enemy appear at (x, z)? Not within SafeRadius of a building, not within GraceRadius of a town
    /// centre while the world is younger than GraceSeconds, not under water. <paramref name="buildings"/>:
    /// positions of buildings with a flag "town centre".
    /// </summary>
    public static bool SpawnAllowed(double x, double z, double worldSeconds, IEnumerable<(double X, double Z, bool TownCentre)> buildings,
        float ground, float waterLevel, EnemySpawnRules rules)
    {
        rules ??= EnemyDatabase.Spawn;
        if (!double.IsFinite(x) || !double.IsFinite(z) || ground < waterLevel + 0.3f) return false;
        bool young = worldSeconds < rules.GraceSeconds;
        foreach (var (bx, bz, tc) in buildings ?? Enumerable.Empty<(double, double, bool)>())
        {
            double d = Math.Sqrt((bx - x) * (bx - x) + (bz - z) * (bz - z));
            if (d < rules.SafeRadius) return false;
            if (tc && young && d < rules.GraceRadius) return false;
        }
        return true;
    }

    /// <summary>Wolves allowed in a region right now (by day / at night, per mode); 0 when the mode has none.</summary>
    public static int WolfCap(EnemyMode mode, bool night)
    {
        if (mode == EnemyMode.Off) return 0;
        var m = EnemyDatabase.Mode(mode);
        return night ? m.WolvesPerRegionNight : m.WolvesPerRegion;
    }

    /// <summary>Bandit camps allowed in the world (none when peaceful or off).</summary>
    public static int CampCap(EnemyMode mode) => mode is EnemyMode.Normal or EnemyMode.Strong ? EnemyDatabase.Mode(mode).BanditCamps : 0;

    /// <summary>Enemies attack in this mode (Peaceful: they flee).</summary>
    public static bool Aggressive(EnemyMode mode) => mode is EnemyMode.Normal or EnemyMode.Strong;

    /// <summary>Is a target within the leash of the enemy's home (or raid point)?</summary>
    public static bool WithinLeash(double homeX, double homeZ, double x, double z, double leash) =>
        (x - homeX) * (x - homeX) + (z - homeZ) * (z - homeZ) <= leash * leash;

    /// <summary>A loot roll of a kind (deterministic for a seed).</summary>
    public static List<ItemStack> RollLoot(EnemyKindDef kind, int seed)
    {
        var list = new List<ItemStack>();
        if (kind?.Loot == null) return list;
        var rng = new Random(seed);
        foreach (var l in kind.Loot)
        {
            if (l == null || string.IsNullOrEmpty(l.Item) || ItemDatabase.Get(l.Item) == null) continue;
            if (rng.NextDouble() > l.Chance) continue;
            int n = l.Min >= l.Max ? l.Min : rng.Next(l.Min, l.Max + 1);
            if (n > 0) list.Add(new ItemStack(l.Item, n));
        }
        return list;
    }
}
