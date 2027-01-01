using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Gnomeworks.Game;

// 0.16 caves (roadmap stages 40–41). Godot-free: numbers (data/caves.json), the shared rules, and the saved
// state of every cave (CaveStore, entities/caves.json). The layouts come from CaveGenerator.cs, where the
// caves lie in the world from CaveWorld.cs; the authority runs them in GameAuthority.Caves.cs.

/// <summary>The boss of a cave (data/caves.json "boss"): its enemy kind and the telegraphed ground slam.</summary>
public sealed class CaveBossDef
{
    /// <summary>Enemy kind of data/enemies.json.</summary>
    public string Kind { get; set; } = "cave_troll";
    /// <summary>Seconds between two slams (while a hero is within <see cref="SlamRange"/>).</summary>
    public double SlamEvery { get; set; } = 6.5;
    /// <summary>A slam starts only when a hero is this close (m).</summary>
    public double SlamRange { get; set; } = 7;
    /// <summary>Radius of the hit area around the boss (m).</summary>
    public float SlamRadius { get; set; } = 3.6f;
    /// <summary>Seconds between the warning circle and the hit (time to step out).</summary>
    public float SlamDelay { get; set; } = 1.4f;
    /// <summary>Damage to every hero inside the circle when it lands.</summary>
    public float SlamDamage { get; set; } = 22f;
    // 0.40: the second special attack, a club sweep in front of the boss; takes turns with the slam.
    /// <summary>Range of the club sweep (m; 0 = the boss only slams). Used when a hero is this close.</summary>
    public float SweepRadius { get; set; } = 4.6f;
    /// <summary>Angle of the sweep in front of the boss (degrees).</summary>
    public float SweepArc { get; set; } = 140f;
    /// <summary>Seconds between the warning and the hit.</summary>
    public float SweepDelay { get; set; } = 1.2f;
    /// <summary>Damage to every hero inside the sector.</summary>
    public float SweepDamage { get; set; } = 18f;
    /// <summary>Guards of the boss room (enemy kinds).</summary>
    public List<string> Guards { get; set; } = new() { "skeleton" };
}

/// <summary>An entry of the enemy pool: a kind, its weight and the share of the way into the cave from which it appears.</summary>
public sealed class CaveEnemyDef
{
    public string Kind { get; set; } = "";
    public float Weight { get; set; } = 1f;
    /// <summary>0 = from the first room on, 1 = only in the deepest rooms.</summary>
    public float MinDepth { get; set; }
}

/// <summary>0.45: a step of "countBySize": worlds from this edge length on (m; the root of the area) have this many caves.</summary>
public sealed class CaveCountDef
{
    public double Size { get; set; }
    public int Count { get; set; }
}

/// <summary>0.45: a level of "levels": caves from <see cref="From"/> m to the world spawn on (the first entry = level 1).</summary>
public sealed class CaveLevelDef
{
    public double From { get; set; }
    /// <summary>Factors on the health and damage of every monster and the boss (special attacks too).</summary>
    public float Health { get; set; } = 1f;
    public float Damage { get; set; } = 1f;
    /// <summary>Additional monsters in the ordinary rooms.</summary>
    public int Extra { get; set; }
    /// <summary>Factor on the amounts of the chest's loot (on the chance of entries that are not certain).</summary>
    public float Loot { get; set; } = 1f;
    /// <summary>Chance of each rune in the chest (below 0 = CaveData.RuneChance) and how many times it is rolled.</summary>
    public float RuneChance { get; set; } = -1f;
    public int Runes { get; set; } = 1;
    /// <summary>More loot of this level (not scaled).</summary>
    public List<EnemyLoot> Bonus { get; set; } = new();
}

/// <summary>Content of data/caves.json.</summary>
public sealed class CaveData
{
    /// <summary>Cave entrances per world.</summary>
    public int Count { get; set; } = 8;
    /// <summary>0.45: more caves in bigger worlds (sorted by size; a world below the first step has <see cref="Count"/>).</summary>
    public List<CaveCountDef> CountBySize { get; set; } = new();
    /// <summary>0.45: the cave levels, nearest first (never empty after loading).</summary>
    public List<CaveLevelDef> Levels { get; set; } = new();
    /// <summary>0.45: no place for the first cave within <see cref="FirstNear"/>: search up to this distance (m).</summary>
    public double FirstFar { get; set; } = 2600;
    /// <summary>Entrances lie at least this far apart (m).</summary>
    public double MinSpacing { get; set; } = 420;
    /// <summary>The first cave lies within this distance of the world spawn (if the terrain allows).</summary>
    public double FirstNear { get; set; } = 520;
    /// <summary>No entrance closer to the world spawn (m).</summary>
    public double SpawnClear { get; set; } = 90;
    /// <summary>Grid of the room generator: cells across and down, metres per cell, solid rock around it (cells).</summary>
    public int Width { get; set; } = 40;
    public int Depth { get; set; } = 40;
    public int Cell { get; set; } = 2;
    public int Margin { get; set; } = 8;
    /// <summary>Rooms per cave and their side length in cells.</summary>
    public int RoomsMin { get; set; } = 6;
    public int RoomsMax { get; set; } = 9;
    public int RoomMin { get; set; } = 4;
    public int RoomMax { get; set; } = 8;
    /// <summary>Height of the cave floor (m above sea level) and of the rock walls above the floor.</summary>
    public float Floor { get; set; } = 3f;
    public float WallHeight { get; set; } = 8f; // 0.38: 8 (was 5)
    /// <summary>Enemies per ordinary room.</summary>
    public int PerRoomMin { get; set; } = 1;
    public int PerRoomMax { get; set; } = 3;
    public List<CaveEnemyDef> Enemies { get; set; } = new();
    public CaveBossDef Boss { get; set; } = new();
    /// <summary>What the chest in the boss room holds once the boss fell (rolled once).</summary>
    public List<EnemyLoot> Loot { get; set; } = new();
    /// <summary>Chance of a rune in the chest (hook <see cref="CaveRules.RuneLoot"/>; runes come from another part).</summary>
    public float RuneChance { get; set; } = 0.5f;
    /// <summary>World seconds after clearing until monsters move in again (0 = never).</summary>
    public double RespawnSeconds { get; set; } = 14400;
    /// <summary>Reach of the entrance, the exit and the chest (m).</summary>
    public double UseReach { get; set; } = 3.5;
    /// <summary>A cave nobody is in stops (its monsters go to sleep) after this many seconds.</summary>
    public double SleepSeconds { get; set; } = 8;
    /// <summary>German names, one per cave in order (more caves reuse them with a number).</summary>
    public List<string> Names { get; set; } = new();
    /// <summary>0.49: how near someone must come to find a cave (CaveFinds49.cs).</summary>
    public CaveFindDef Find { get; set; } = new();
    /// <summary>0.49: the looks and dwellers of caves by name (CaveThemes49.cs); a cave in none is plain rock.</summary>
    public List<CaveThemeDef> Themes { get; set; } = new();
    /// <summary>0.53: heroes may walk in themselves (false = only soldiers are sent in, CaveRaids53.cs).</summary>
    public bool HeroEnters { get; set; } = true;
    /// <summary>0.53: numbers of a squad of soldiers in a cave.</summary>
    public CaveRaidDef Raid { get; set; } = new();
}

/// <summary>data/caves.json; built-in defaults until a file is loaded.</summary>
public static class CaveDatabase
{
    /// <summary>Most caves a world can have (the instance places in the ocean corners, CaveWorld).</summary>
    public const int MaxCount = 36;

    static CaveData _data = Defaults();

    public static CaveData Data => _data;

    /// <summary>Replaces the data with an caves.json document (JSON with comments); missing parts keep the defaults.</summary>
    public static void LoadFromJson(string json)
    {
        var read = JsonSerializer.Deserialize<CaveData>(GameJson.StripBom(json), GameJson.Read) ?? new CaveData();
        var def = Defaults();
        if (read.Enemies == null || read.Enemies.Count == 0) read.Enemies = def.Enemies;
        if (read.Loot == null || read.Loot.Count == 0) read.Loot = def.Loot;
        if (read.Names == null || read.Names.Count == 0) read.Names = def.Names;
        read.Boss ??= def.Boss;
        read.Boss.Guards ??= new List<string>();
        read.Find ??= new CaveFindDef();
        read.Raid ??= new CaveRaidDef();
        read.Raid.Clean();
        read.Themes = (read.Themes ?? new()).Where(t => t != null && !string.IsNullOrEmpty(t.Id)).ToList();
        foreach (var t in read.Themes) t.Clean();
        read.Count = Math.Clamp(read.Count, 0, MaxCount);
        read.CountBySize = (read.CountBySize ?? new()).Where(s => s != null).OrderBy(s => s.Size).ToList();
        foreach (var s in read.CountBySize) s.Count = Math.Clamp(s.Count, 0, MaxCount);
        read.Levels = (read.Levels ?? new()).Where(l => l != null).OrderBy(l => l.From).ToList();
        if (read.Levels.Count == 0) read.Levels = def.Levels;
        foreach (var l in read.Levels)
        {
            l.Health = Math.Clamp(l.Health, 0.1f, 50f);
            l.Damage = Math.Clamp(l.Damage, 0.1f, 20f);
            l.Extra = Math.Clamp(l.Extra, 0, 40);
            l.Loot = Math.Clamp(l.Loot, 0f, 50f);
            l.Runes = Math.Clamp(l.Runes, 0, 5);
            l.Bonus ??= new();
        }
        read.Width = Math.Clamp(read.Width, 16, 80);
        read.Depth = Math.Clamp(read.Depth, 16, 80);
        read.Cell = Math.Clamp(read.Cell, 1, 4);
        read.Margin = Math.Clamp(read.Margin, 2, 20);
        read.RoomMin = Math.Clamp(read.RoomMin, 3, 12);
        read.RoomMax = Math.Clamp(read.RoomMax, read.RoomMin, 14);
        read.RoomsMin = Math.Clamp(read.RoomsMin, 3, 20);
        read.RoomsMax = Math.Clamp(read.RoomsMax, read.RoomsMin, 24);
        _data = read;
    }

    /// <summary>Back to the built-in defaults (tests).</summary>
    public static void Reset() => _data = Defaults();

    static CaveData Defaults() => new()
    {
        Enemies = new List<CaveEnemyDef>
        {
            new() { Kind = "bat", Weight = 3f },
            new() { Kind = "spider", Weight = 2f, MinDepth = 0.2f },
            new() { Kind = "skeleton", Weight = 2f, MinDepth = 0.45f },
        },
        Levels = new List<CaveLevelDef>
        {
            new(),
            new() { From = 900, Health = 1.35f, Damage = 1.2f, Extra = 2, Loot = 1.5f },
            new() { From = 2000, Health = 1.8f, Damage = 1.4f, Extra = 4, Loot = 2f },
        },
        Loot = new List<EnemyLoot>
        {
            new() { Item = "item.iron_ore", Min = 4, Max = 8 },
            new() { Item = "item.gold_nugget", Min = 2, Max = 5 },
            new() { Item = "item.cave_crystal", Min = 1, Max = 1, Chance = 0.35f },
            new() { Item = "item.stone", Min = 3, Max = 6 },
        },
        Names = new List<string> { "Fledermausgrotte", "Spinnenhöhle", "Knochenkluft", "Tiefe Grotte", "Kristallhöhle", "Trollloch", "Schattenschlund", "Echohöhle" },
    };
}

/// <summary>Saved state of one cave (entities/caves.json; snapshot and CaveStateEvent).</summary>
public sealed class CaveState
{
    public int Id { get; set; }
    /// <summary>Somebody has been inside.</summary>
    public bool Visited { get; set; }
    /// <summary>The boss fell; the entrance shows "geräumt" until monsters move in again.</summary>
    public bool Cleared { get; set; }
    /// <summary>World seconds (WorldChanges.Now) when the boss fell.</summary>
    public double ClearedAt { get; set; }
    /// <summary>Spawn points (CaveLayout.Spawns index) whose monster was killed (they stay dead).</summary>
    public List<int> Killed { get; set; } = new();
    /// <summary>What lies in the chest (empty = nothing, or taken).</summary>
    public List<ItemStack> Chest { get; set; } = new();
    /// <summary>The chest was opened (emptied) since the last clearing.</summary>
    public bool Looted { get; set; }
    /// <summary>0.49: a rumour of treasure (event "revealCave"): the next chest is better (CaveRules.BossLoot).</summary>
    public bool Rumour { get; set; }

    public CaveState Clone() => new()
    {
        Id = Id, Visited = Visited, Cleared = Cleared, ClearedAt = ClearedAt, Killed = new List<int>(Killed ?? new List<int>()),
        Chest = new List<ItemStack>(Chest ?? new List<ItemStack>()), Looted = Looted, Rumour = Rumour,
    };
}

/// <summary>The state of all caves of a world: the authority's (saved in entities/caves.json) or a client's mirror.</summary>
public sealed class CaveStore
{
    public const string FileName = "caves.json";
    const int FileVersion = 1;

    readonly Dictionary<int, CaveState> _caves = new();

    /// <summary>A cave's state changed (mirror and authority).</summary>
    public event Action<CaveState> Changed;
    public string LastError { get; private set; }
    public bool FromFile { get; private set; }
    /// <summary>0.34: the explored cells per player and cave (cave minimap; authority side, saved here as "maps").</summary>
    public CaveMapStore Maps { get; } = new();
    /// <summary>0.49: the caves each clan has found (authority side, saved here as "finds").</summary>
    public CaveFinds Finds { get; } = new();
    /// <summary>0.53: squads in and on the way to caves, and their chests (authority side, saved here as "raids" and "chests").</summary>
    public CaveRaidStore Raids { get; } = new();

    public IEnumerable<CaveState> All => _caves.Values.OrderBy(c => c.Id);

    /// <summary>The state of a cave (created on first use).</summary>
    public CaveState Of(int id)
    {
        if (!_caves.TryGetValue(id, out var c)) _caves[id] = c = new CaveState { Id = id };
        return c;
    }

    /// <summary>The state of a cave if it was ever touched, or null.</summary>
    public CaveState Get(int id) => _caves.TryGetValue(id, out var c) ? c : null;

    public void Upsert(CaveState state)
    {
        if (state == null) return;
        _caves[state.Id] = state.Clone();
        Changed?.Invoke(_caves[state.Id]);
    }

    public void Raise(int id)
    {
        if (_caves.TryGetValue(id, out var c)) Changed?.Invoke(c);
    }

    public void ReplaceAll(IEnumerable<CaveState> states)
    {
        _caves.Clear();
        foreach (var s in states ?? Enumerable.Empty<CaveState>())
            if (s != null) _caves[s.Id] = s.Clone();
        foreach (var c in _caves.Values) Changed?.Invoke(c);
    }

    public List<CaveState> ToData() => All.Select(c => c.Clone()).ToList();

    sealed class FileDto
    {
        public int Version { get; set; }
        public List<CaveState> Caves { get; set; } = new();
        /// <summary>0.34: explored cells per player and cave (null = none).</summary>
        public List<CaveMapData> Maps { get; set; }
        /// <summary>0.49: found caves per clan (null = a world from before).</summary>
        public List<CaveFindData> Finds { get; set; }
        /// <summary>0.53: squads and chests (null = none).</summary>
        public List<CaveRaid> Raids { get; set; }
        public List<CaveChest> Chests { get; set; }
    }

    /// <summary>Loads entities/caves.json (missing file = untouched caves).</summary>
    public void Load(string entitiesFolder)
    {
        FromFile = false;
        LastError = null;
        _caves.Clear();
        Maps.Clear();
        Finds.Clear();
        Raids.Load(null, null);
        if (string.IsNullOrEmpty(entitiesFolder)) return;
        string path = Path.Combine(entitiesFolder, FileName);
        if (!File.Exists(path)) return;
        FromFile = true;
        try
        {
            var file = JsonSerializer.Deserialize<FileDto>(GameJson.StripBom(File.ReadAllText(path)), GameJson.Read)
                       ?? throw new InvalidDataException("empty document");
            if (file.Version > FileVersion) throw new InvalidDataException($"version {file.Version} is newer than {FileVersion}");
            ReplaceAll(file.Caves);
            Maps.LoadData(file.Maps); // 0.34
            Finds.LoadData(file.Finds); // 0.49
            Raids.Load(file.Raids, file.Chests); // 0.53
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException)
        {
            _caves.Clear();
            Maps.Clear();
            Finds.Clear();
            Raids.Load(null, null);
            SaveFile.MarkUnreadable(path);
            LastError = $"{FileName}: unreadable, skipped ({e.Message})";
        }
    }

    /// <summary>0.20 async save: entities/caves.json serialised now (main thread; small), written by the <see cref="SaveWriter"/>.</summary>
    public SaveFile CaptureSave(string entitiesFolder)
    {
        if (string.IsNullOrEmpty(entitiesFolder)) throw new ArgumentException("no entities folder given");
        var maps = Maps.ToData();
        var file = new FileDto { Version = FileVersion, Caves = ToData(), Maps = maps.Count > 0 ? maps : null, Finds = Finds.Ready ? Finds.ToData() : null,
            Raids = Raids.Raids.Count > 0 ? Raids.Raids : null, Chests = Raids.Chests.Count > 0 ? Raids.Chests : null };
        int count = file.Caves.Count;
        string json = JsonSerializer.Serialize(file, GameJson.WriteIndented);
        return new SaveFile(Path.Combine(entitiesFolder, FileName), GameJson.Utf8(json),
            tmp =>
            {
                var back = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(tmp), GameJson.Read);
                if (back == null || back.Version != FileVersion || (back.Caves?.Count ?? 0) != count)
                    throw new InvalidDataException("validation of the written caves file failed");
            });
    }

    /// <summary>Writes entities/caves.json now (temp file → validate → replace); problems go to LastError.</summary>
    public void Save(string entitiesFolder)
    {
        LastError = null;
        try
        {
            var f = CaptureSave(entitiesFolder);
            f.WriteNow();
            f.Written?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException or ArgumentException)
        {
            LastError = $"{FileName}: not saved ({e.Message})";
        }
    }
}

/// <summary>What a player does at a cave (CaveCommand).</summary>
public enum CaveAction : byte
{
    /// <summary>At the entrance outside: into the cave.</summary>
    Enter = 0,
    /// <summary>At the exit inside: back out to the entrance.</summary>
    Leave = 1,
    /// <summary>At the chest in the boss room: take its content.</summary>
    OpenChest = 2,
    /// <summary>0.53, only in the views: at a chest soldiers brought out (the number is the chest's, CaveRaidCommand "open").</summary>
    OpenHaul = 3,
}

/// <summary>Rules and texts of caves shared by the authority, the views and the tests.</summary>
public static class CaveRules
{
    public const string TextEnter = "Höhle betreten";
    public const string TextLeave = "Höhle verlassen";
    public const string TextChest = "Truhe öffnen";
    public const string TextCleared = "geräumt";
    public const string TextNoWorkers = "Arbeiter betreten keine Höhlen";
    public const string TextBossDown = "Der Höhlenwächter ist besiegt – die Truhe ist offen!";
    public const string TextChestEmpty = "Die Truhe ist leer";
    public const string TextChestLocked = "Die Truhe ist verschlossen, solange der Wächter lebt";
    /// <summary>0.31: a building on the pad or path of a cave mouth.</summary>
    public const string TextMouthBlocked = "Hier liegt der Zugang zu einer Höhle – der Weg muss frei bleiben";
    /// <summary>0.49: the treasure of the caves (hero gear, runes, portals).</summary>
    public const string Crystal = "item.cave_crystal";
    /// <summary>0.49: a cave with a rumour of treasure (map, mouth).</summary>
    public const string TextTreasure = "Schatz";
    /// <summary>0.31: the map does not work underground.</summary>
    public const string TextNoMap = "Unter Tage gibt es keine Karte";

    /// <summary>
    /// TODO(0.16 merge, lead): connect runes here – <c>CaveRules.RuneLoot = (seed) => RuneRules.RollLoot(...)</c>.
    /// Called once when a boss falls, with probability CaveData.RuneChance; returns the rune stacks for the chest
    /// (null/empty = none). Null until the rune part is merged: the "rune" entry of <see cref="BossLoot"/> is skipped.
    /// </summary>
    public static Func<int, List<ItemStack>> RuneLoot { get; set; } = seed =>
    {
        var id = RuneRules.RollLoot(new Random(seed), 2); // 0.16: bosses drop tier-2 runes (Rune der Wildnis possible)
        return string.IsNullOrEmpty(id) ? null : new List<ItemStack> { new ItemStack(id, 1) };
    };

    /// <summary>German name of a cave by id.</summary>
    public static string NameOf(int id)
    {
        var names = CaveDatabase.Data.Names;
        if (names == null || names.Count == 0) return $"Höhle {id + 1}";
        return id < names.Count ? names[id] : $"{names[id % names.Count]} {id / names.Count + 1}";
    }

    /// <summary>
    /// 0.45: caves of a world of this size (m): the biggest step of CaveData.CountBySize it reaches, else CaveData.Count.
    /// </summary>
    public static int CountFor(CaveData data, double width, double depth)
    {
        double size = Math.Sqrt(Math.Max(0, width) * Math.Max(0, depth));
        return data.CountBySize?.LastOrDefault(s => size >= s.Size)?.Count ?? data.Count;
    }

    /// <summary>0.45: the level (1 = easiest) of a cave this far (m) from the world spawn.</summary>
    public static int LevelAt(CaveData data, double distance) =>
        Math.Max(1, (data ?? CaveDatabase.Data).Levels?.FindLastIndex(l => distance >= l.From) + 1 ?? 1);

    static readonly CaveLevelDef Plain = new();

    /// <summary>0.45: the numbers of a level (above the last = the last).</summary>
    public static CaveLevelDef LevelDef(CaveData data, int level)
    {
        var levels = (data ?? CaveDatabase.Data).Levels;
        return levels == null || levels.Count == 0 ? Plain : levels[Math.Clamp(level, 1, levels.Count) - 1];
    }

    /// <summary>0.45: "Stufe 3".</summary>
    public static string LevelText(int level) => $"Stufe {level}";

    /// <summary>0.45: what a hero reads when he walks in: name, level and how it compares to the easiest caves.</summary>
    public static string EnterText(CaveSite site)
    {
        if (site == null) return "Du betrittst eine Höhle";
        var l = LevelDef(null, site.Level);
        string hint = site.Level <= 1 ? "leichte Gegner"
            : $"Gegner +{Math.Round((l.Health - 1) * 100):0} % Leben, +{Math.Round((l.Damage - 1) * 100):0} % Schaden, bessere Beute";
        return $"Du betrittst: {site.Name} · {LevelText(site.Level)} – {hint}";
    }

    /// <summary>
    /// The chest content when the boss of a cave falls (deterministic for the seed): every loot entry of
    /// data/caves.json, then the "rune" entry: with CaveData.RuneChance the hook <see cref="RuneLoot"/>
    /// (TODO(0.16 merge): RuneRules.RollLoot) adds a rune. 0.45: more and better with the cave's level (CaveLevelDef).
    /// </summary>
    public static List<ItemStack> BossLoot(CaveData data, int seed, int level = 1, bool rumour = false, CaveThemeDef theme = null)
    {
        data ??= CaveDatabase.Data;
        if (rumour) level++; // 0.49: the treasure the rumour told of
        var lv = LevelDef(data, level);
        var list = new List<ItemStack>();
        var rng = new Random(seed);
        void Roll(EnemyLoot l, float factor)
        {
            if (l == null || string.IsNullOrEmpty(l.Item) || ItemDatabase.Get(l.Item) == null) return;
            bool certain = l.Chance >= 1f;
            if (rng.NextDouble() > (certain ? 1 : l.Chance * factor)) return;
            int n = l.Min >= l.Max ? l.Min : rng.Next(l.Min, l.Max + 1);
            if (certain) n = (int)Math.Round(n * factor);
            if (n <= 0) return;
            int at = list.FindIndex(s => s.Item == l.Item);
            if (at >= 0) list[at] = new ItemStack(l.Item, list[at].Count + n);
            else list.Add(new ItemStack(l.Item, n));
        }
        foreach (var l in data.Loot ?? new List<EnemyLoot>()) Roll(l, lv.Loot);
        foreach (var l in lv.Bonus ?? new List<EnemyLoot>()) Roll(l, 1f);
        foreach (var l in theme?.Bonus ?? new List<EnemyLoot>()) Roll(l, lv.Loot); // 0.49
        // "rune": TODO(0.16 merge) – RuneLoot is set to RuneRules.RollLoot by the lead after the rune merge.
        float runeChance = lv.RuneChance < 0 ? data.RuneChance : lv.RuneChance;
        for (int i = 0; i < lv.Runes; i++)
            if (rng.NextDouble() < runeChance && RuneLoot?.Invoke(unchecked(seed + i * 7919)) is { } runes)
                foreach (var r in runes)
                    if (!r.IsEmpty) list.Add(r);
        if (rumour && ItemDatabase.Get(Crystal) != null)
        {
            int at = list.FindIndex(s => s.Item == Crystal);
            if (at >= 0) list[at] = new ItemStack(Crystal, list[at].Count + 1);
            else list.Add(new ItemStack(Crystal, 1));
        }
        return list;
    }

    /// <summary>Monsters move in again RespawnSeconds after the boss fell (0 = never).</summary>
    public static bool RespawnDue(CaveState s, double now, CaveData data)
    {
        data ??= CaveDatabase.Data;
        return s != null && s.Cleared && data.RespawnSeconds > 0 && now - s.ClearedAt >= data.RespawnSeconds;
    }

    /// <summary>A cave after RespawnSeconds: monsters back, chest empty, boss alive.</summary>
    public static void Repopulate(CaveState s)
    {
        if (s == null) return;
        s.Cleared = false;
        s.ClearedAt = 0;
        s.Killed.Clear();
        s.Chest.Clear();
        s.Looted = false;
    }

    /// <summary>"Tiefe Grotte · Stufe 3", "Fledermausgrotte · Stufe 1 (geräumt)": mouth, map, prompts (0.45: with the level).</summary>
    public static string Label(CaveSite site, CaveState s) =>
        site == null ? "" : $"{site.Name} · {LevelText(site.Level)}{(s?.Cleared == true ? $" ({TextCleared})" : s?.Rumour == true ? $" ({TextTreasure})" : "")}";
}
