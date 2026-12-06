using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ModularSandbox.Game;

// 0.17 NPC factions and settlements (roadmap stage 42, concept 12.2, K11/K19). Godot-free: the numbers
// (data/factions.json), the saved state of every faction (FactionStore, entities/factions.json) and the rules of
// the abstract strategy level S3 (FactionRules.Tick: resources, growth, strength, relations, goal). Where the
// settlements lie comes from FactionWorld.cs (deterministic from the seed); the authority runs the factions in
// GameAuthority.Factions.cs.

/// <summary>One trade a faction offers: the team gives GiveCount of Give from its stockpile and gets GetCount of Get.</summary>
public sealed class FactionOffer
{
    public string Give { get; set; } = "";
    public int GiveCount { get; set; } = 1;
    public string Get { get; set; } = "";
    public int GetCount { get; set; } = 1;
    /// <summary>Relation gained per trade.</summary>
    public double Relation { get; set; } = 2;
    /// <summary>Trades available per level (refilled by the S3 tick): Stock × (level + 1).</summary>
    public int Stock { get; set; } = 3;
    /// <summary>Also offered while the faction is hostile (a tribute that buys peace).</summary>
    public bool Hostile { get; set; }
    /// <summary>Faction resources gained per trade (it grows from trading).</summary>
    public double Value { get; set; } = 8;
}

/// <summary>A kind of faction (data/factions.json "archetypes").</summary>
public sealed class FactionArchetype
{
    public string Id { get; set; } = "";
    /// <summary>German name of the faction ("Bauernbund").</summary>
    public string Name { get; set; } = "";
    /// <summary>German one-liner for the window.</summary>
    public string Description { get; set; } = "";
    /// <summary>German settlement names, one per settlement of this kind (more reuse them with a number).</summary>
    public List<string> Settlements { get; set; } = new();
    /// <summary>Colour on the map and of the banners ("#rrggbb").</summary>
    public string Color { get; set; } = "#c0a060";
    /// <summary>Relation to a team that never met the faction (-100..100); relations drift back towards it.</summary>
    public double BaseRelation { get; set; }
    /// <summary>0..1: how readily a hostile faction raids.</summary>
    public double Aggression { get; set; }
    /// <summary>Resources gained per S3 tick at level 0 (more per level).</summary>
    public double Income { get; set; } = 6;
    public List<FactionOffer> Offers { get; set; } = new();
}

/// <summary>A settlement level ("Weiler", "Dorf", "Marktflecken").</summary>
public sealed class FactionLevel
{
    public string Name { get; set; } = "";
    /// <summary>Houses shown around the hall.</summary>
    public int Houses { get; set; } = 3;
    /// <summary>NPC villagers and guards shown when a player is near.</summary>
    public int Villagers { get; set; } = 3;
    public int Guards { get; set; } = 1;
    /// <summary>Resources needed to grow to the next level (0 = last level).</summary>
    public double Grow { get; set; } = 120;
    /// <summary>Most strength at this level.</summary>
    public double StrengthCap { get; set; } = 30;
}

/// <summary>Raids of hostile factions (data/factions.json "raid").</summary>
public sealed class FactionRaidDef
{
    /// <summary>Chance per S3 tick of a hostile faction with enough strength (times its aggression).</summary>
    public double Chance { get; set; } = 0.25;
    /// <summary>World seconds between two raids of a faction.</summary>
    public double Cooldown { get; set; } = 1800;
    /// <summary>Bandits per raid (from the strength: one per StrengthPerRaider).</summary>
    public int Min { get; set; } = 2;
    public int Max { get; set; } = 4;
    public double StrengthPerRaider { get; set; } = 8;
    /// <summary>Strength needed before a raid starts; a raid costs that much.</summary>
    public double MinStrength { get; set; } = 18;
    /// <summary>The raiders appear this far from the raided town centre (edge of the active area), towards the settlement.</summary>
    public double Distance { get; set; } = 75;
}

/// <summary>Content of data/factions.json.</summary>
public sealed class FactionData
{
    /// <summary>Settlements (= factions) per world.</summary>
    public int Count { get; set; } = 3;
    /// <summary>Settlements lie between these distances of the world spawn (m); the first within FirstWithin.</summary>
    public double MinDistance { get; set; } = 300;
    public double MaxDistance { get; set; } = 1500;
    public double FirstWithin { get; set; } = 650;
    /// <summary>Settlements lie at least this far apart, and CaveClear from cave entrances (m).</summary>
    public double MinSpacing { get; set; } = 380;
    public double CaveClear { get; set; } = 120;
    /// <summary>Radius of a settlement (m): no trees or rocks inside, no player buildings.</summary>
    public double Radius { get; set; } = 24;
    /// <summary>World seconds between two S3 ticks (minute range, K19).</summary>
    public double TickSeconds { get; set; } = 60;
    /// <summary>A hero within this distance of the hall visits the settlement and can trade (m).</summary>
    public double VisitReach { get; set; } = 30;
    /// <summary>Relation at or below = hostile, at or above = friendly.</summary>
    public double Hostile { get; set; } = -30;
    public double Friendly { get; set; } = 30;
    /// <summary>Relation drift towards the faction's base per S3 tick.</summary>
    public double Drift { get; set; } = 0.5;
    /// <summary>Relation gained at the first visit of a team.</summary>
    public double FirstVisit { get; set; } = 3;
    /// <summary>Friendly factions give this share more (rounded up).</summary>
    public double FriendlyBonus { get; set; } = 0.25;
    /// <summary>Strength regained per S3 tick (times the level + 1).</summary>
    public double StrengthGrowth { get; set; } = 2;
    public List<FactionLevel> Levels { get; set; } = new();
    public FactionRaidDef Raid { get; set; } = new();
    public List<FactionArchetype> Archetypes { get; set; } = new();
}

/// <summary>data/factions.json; built-in defaults until a file is loaded.</summary>
public static class FactionDatabase
{
    static FactionData _data = Defaults();

    public static FactionData Data => _data;

    /// <summary>Replaces the data with a factions.json document (JSON with comments); missing parts keep the defaults.</summary>
    public static void LoadFromJson(string json)
    {
        var read = JsonSerializer.Deserialize<FactionData>(GameJson.StripBom(json), GameJson.Read) ?? new FactionData();
        var def = Defaults();
        if (read.Levels == null || read.Levels.Count == 0) read.Levels = def.Levels;
        if (read.Archetypes == null || read.Archetypes.Count == 0) read.Archetypes = def.Archetypes;
        read.Raid ??= def.Raid;
        foreach (var a in read.Archetypes)
        {
            a.Offers ??= new List<FactionOffer>();
            a.Settlements ??= new List<string>();
            a.Offers.RemoveAll(o => o == null || string.IsNullOrEmpty(o.Give) || string.IsNullOrEmpty(o.Get) || o.GiveCount <= 0 || o.GetCount <= 0);
        }
        read.Count = Math.Clamp(read.Count, 0, 8);
        read.TickSeconds = Math.Clamp(read.TickSeconds, 5, 3600);
        read.Radius = Math.Clamp(read.Radius, 10, 60);
        read.MaxDistance = Math.Max(read.MinDistance + 100, read.MaxDistance);
        _data = read;
    }

    /// <summary>Back to the built-in defaults (tests).</summary>
    public static void Reset() => _data = Defaults();

    public static FactionArchetype Archetype(string id) => _data.Archetypes.FirstOrDefault(a => a.Id == id) ?? _data.Archetypes.FirstOrDefault();

    static FactionData Defaults() => new()
    {
        Levels = new List<FactionLevel>
        {
            new() { Name = "Weiler", Houses = 3, Villagers = 3, Guards = 1, Grow = 120, StrengthCap = 24 },
            new() { Name = "Dorf", Houses = 5, Villagers = 5, Guards = 2, Grow = 300, StrengthCap = 40 },
            new() { Name = "Marktflecken", Houses = 7, Villagers = 7, Guards = 3, Grow = 0, StrengthCap = 60 },
        },
        Archetypes = new List<FactionArchetype>
        {
            new()
            {
                Id = "farmers", Name = "Bauernbund", Color = "#6fae4a", BaseRelation = 10, Aggression = 0, Income = 8,
                Description = "Friedliche Bauern. Tauschen Brot und Äpfel gegen Holz und Stein.",
                Settlements = new() { "Grünau", "Eichhof", "Mühlbach" },
                Offers = new()
                {
                    new() { Give = "item.wood", GiveCount = 10, Get = "item.bread", GetCount = 4, Relation = 3, Stock = 3 },
                    new() { Give = "item.stone", GiveCount = 10, Get = "item.apple", GetCount = 8, Relation = 2, Stock = 3 },
                    new() { Give = "item.planks", GiveCount = 6, Get = "item.gold_nugget", GetCount = 2, Relation = 2, Stock = 2 },
                },
            },
            new()
            {
                Id = "traders", Name = "Händlergilde", Color = "#d9a531", BaseRelation = 0, Aggression = 0.1, Income = 10,
                Description = "Reisende Händler. Kaufen Waren für Gold und verkaufen Erz und Felle.",
                Settlements = new() { "Goldfurt", "Kaufring", "Salzweg" },
                Offers = new()
                {
                    new() { Give = "item.wood", GiveCount = 15, Get = "item.gold_nugget", GetCount = 2, Relation = 2, Stock = 3 },
                    new() { Give = "item.gold_nugget", GiveCount = 3, Get = "item.iron_ore", GetCount = 5, Relation = 2, Stock = 2 },
                    new() { Give = "item.gold_nugget", GiveCount = 2, Get = "item.hide", GetCount = 3, Relation = 2, Stock = 2 },
                },
            },
            new()
            {
                Id = "raiders", Name = "Grauwolf-Clan", Color = "#b8453a", BaseRelation = -45, Aggression = 0.8, Income = 6,
                Description = "Ein kriegerischer Clan. Überfällt schwache Dörfer – Tribut stimmt ihn milder.",
                Settlements = new() { "Wolfsklamm", "Rabenfels", "Dornwall" },
                Offers = new()
                {
                    new() { Give = "item.gold_nugget", GiveCount = 4, Get = "item.hide", GetCount = 2, Relation = 12, Stock = 2, Hostile = true, Value = 14 },
                    new() { Give = "item.bread", GiveCount = 6, Get = "item.flint", GetCount = 4, Relation = 6, Stock = 2, Hostile = true, Value = 8 },
                },
            },
        },
    };
}

/// <summary>Relation of a faction to a team: hostile, neutral or friendly (concept 14.6).</summary>
public enum FactionStance : byte
{
    Neutral = 0,
    Hostile = 1,
    Friendly = 2,
    /// <summary>0.34: the settlement surrendered to the team after a siege ("unterworfen"): no raids, trade, tribute.</summary>
    Subjugated = 3,
}

/// <summary>What a player does at a settlement (FactionCommand).</summary>
public enum FactionAction : byte
{
    /// <summary>The hero arrived at the settlement (first contact of the team).</summary>
    Visit = 0,
    /// <summary>One trade of an offer (FactionCommand.Offer).</summary>
    Trade = 1,
    /// <summary>0.34: the team declares war on the faction (relation feindlich; its rams may besiege the settlement).</summary>
    War = 2,
}

/// <summary>Saved state of one faction and its settlement (entities/factions.json; snapshot and FactionStateEvent).</summary>
public sealed class FactionState
{
    /// <summary>Same as the settlement id of FactionWorld.</summary>
    public int Id { get; set; }
    public string Archetype { get; set; } = "";
    /// <summary>Settlement level (index of FactionData.Levels).</summary>
    public int Level { get; set; }
    /// <summary>Abstract resources (grow the settlement).</summary>
    public double Resources { get; set; }
    /// <summary>Abstract military strength (raids, guards).</summary>
    public double Strength { get; set; }
    /// <summary>Relation to each player team (-100..100); a missing team has the archetype's base relation.</summary>
    public Dictionary<int, double> Relations { get; set; } = new();
    /// <summary>Teams whose hero has visited the settlement.</summary>
    public List<int> Contacted { get; set; } = new();
    /// <summary>Trades left per offer (refilled by the S3 tick).</summary>
    public List<int> Stock { get; set; } = new();
    public int Trades { get; set; }
    public int Raids { get; set; }
    /// <summary>World seconds (WorldChanges.Now) of the last raid.</summary>
    public double LastRaidAt { get; set; } = -1e9;
    /// <summary>Current goal of the strategy level ("grow", "trade", "raid", "defend").</summary>
    public string Goal { get; set; } = "grow";
    /// <summary>The settlement was given up (an old save had player buildings there): not shown, no trade.</summary>
    public bool Abandoned { get; set; }
    /// <summary>S3 ticks run so far.</summary>
    public long Ticks { get; set; }
    /// <summary>0.34: lost health of the settlement's buildings by index of SettlementSite.Buildings (sieges); null/missing = whole.</summary>
    public Dictionary<int, float> Damage { get; set; }
    /// <summary>0.34: teams the settlement surrendered to ("unterworfen") and the world seconds of the surrender; null = none.</summary>
    public Dictionary<int, double> Subjugated { get; set; }
    /// <summary>0.34: world seconds of the last siege blow (the buildings mend only after a quiet while).</summary>
    public double LastHitAt { get; set; } = -1e9;

    public FactionState Clone() => new()
    {
        Id = Id, Archetype = Archetype, Level = Level, Resources = Resources, Strength = Strength,
        Relations = new Dictionary<int, double>(Relations ?? new Dictionary<int, double>()),
        Contacted = new List<int>(Contacted ?? new List<int>()), Stock = new List<int>(Stock ?? new List<int>()),
        Trades = Trades, Raids = Raids, LastRaidAt = LastRaidAt, Goal = Goal, Abandoned = Abandoned, Ticks = Ticks,
        Damage = Damage == null ? null : new Dictionary<int, float>(Damage), // 0.34
        Subjugated = Subjugated == null ? null : new Dictionary<int, double>(Subjugated), LastHitAt = LastHitAt,
    };
}

/// <summary>0.18: one living bandit of a faction raid (entities/factions.json "raiders"): unit id, faction, start of the raid (world seconds) and where it appeared.</summary>
public sealed class FactionRaider
{
    public long Unit { get; set; }
    public int Faction { get; set; }
    public double Start { get; set; }
    public double X { get; set; }
    public double Z { get; set; }

    public FactionRaider Clone() => (FactionRaider)MemberwiseClone();
}

/// <summary>The state of all factions of a world: the authority's (saved in entities/factions.json) or a client's mirror.</summary>
public sealed class FactionStore
{
    public const string FileName = "factions.json";
    const int FileVersion = 1;

    readonly Dictionary<int, FactionState> _factions = new();

    /// <summary>A faction's state changed (mirror and authority).</summary>
    public event Action<FactionState> Changed;
    public string LastError { get; private set; }
    public bool FromFile { get; private set; }

    public IEnumerable<FactionState> All => _factions.Values.OrderBy(f => f.Id);
    public int Count => _factions.Count;

    /// <summary>The state of a faction, or null.</summary>
    public FactionState Get(int id) => _factions.TryGetValue(id, out var f) ? f : null;

    /// <summary>Puts a state in (the object itself; authority side).</summary>
    public void Put(FactionState state)
    {
        if (state == null) return;
        _factions[state.Id] = state;
    }

    public void Upsert(FactionState state)
    {
        if (state == null) return;
        _factions[state.Id] = state.Clone();
        Changed?.Invoke(_factions[state.Id]);
    }

    public void Raise(int id)
    {
        if (_factions.TryGetValue(id, out var f)) Changed?.Invoke(f);
    }

    public void ReplaceAll(IEnumerable<FactionState> states)
    {
        _factions.Clear();
        foreach (var s in states ?? Enumerable.Empty<FactionState>())
            if (s != null) _factions[s.Id] = s.Clone();
        foreach (var f in _factions.Values.ToList()) Changed?.Invoke(f);
    }

    public List<FactionState> ToData() => All.Select(f => f.Clone()).ToList();

    List<FactionRaider> _raiders = new();
    readonly object _raidersLock = new();

    /// <summary>0.18: bandits of faction raids alive right now (authority; saved, so they stay raiders after loading).</summary>
    public List<FactionRaider> Raiders
    {
        get { lock (_raidersLock) return _raiders.Select(r => r.Clone()).ToList(); }
    }

    /// <summary>0.18: replaces the list of living raiders (the authority, whenever it changes).</summary>
    public void SetRaiders(IEnumerable<FactionRaider> raiders)
    {
        var list = (raiders ?? Enumerable.Empty<FactionRaider>()).Where(r => r != null).Select(r => r.Clone()).ToList();
        lock (_raidersLock) _raiders = list;
    }

    List<BanditCamp> _camps = new();

    /// <summary>0.34: a bandit camp was added or changed (mirror and authority; null = several or all).</summary>
    public event Action<BanditCamp> CampChanged;
    /// <summary>0.34: the health of a settlement's buildings changed (a siege blow; lighter than <see cref="Changed"/>).</summary>
    public event Action<int> DamageChanged;

    /// <summary>0.34: the bandit camps of the world (the store's own objects; authority side changes them in place).</summary>
    public IReadOnlyList<BanditCamp> Camps => _camps;

    public BanditCamp Camp(int id) => _camps.FirstOrDefault(c => c.Id == id);

    /// <summary>0.34: adds or replaces a camp (a copy) and raises <see cref="CampChanged"/>.</summary>
    public void UpsertCamp(BanditCamp camp)
    {
        if (camp == null) return;
        var copy = camp.Clone();
        int i = _camps.FindIndex(c => c.Id == camp.Id);
        if (i >= 0) _camps[i] = copy;
        else _camps.Add(copy);
        CampChanged?.Invoke(copy);
    }

    /// <summary>0.34: puts the camp object itself in (authority side).</summary>
    public void PutCamp(BanditCamp camp)
    {
        if (camp == null || _camps.Contains(camp)) return;
        _camps.RemoveAll(c => c.Id == camp.Id);
        _camps.Add(camp);
        CampChanged?.Invoke(camp);
    }

    public void ReplaceCamps(IEnumerable<BanditCamp> camps)
    {
        _camps = (camps ?? Enumerable.Empty<BanditCamp>()).Where(c => c != null).Select(c => c.Clone()).ToList();
        CampChanged?.Invoke(null);
    }

    public void RaiseCamp(BanditCamp camp) => CampChanged?.Invoke(camp);
    public void RaiseDamage(int id) => DamageChanged?.Invoke(id);

    public int NextCampId() => _camps.Count == 0 ? 1 : _camps.Max(c => c.Id) + 1;

    sealed class FileDto
    {
        public int Version { get; set; }
        public List<FactionState> Factions { get; set; } = new();
        /// <summary>0.18 (optional; missing in 0.17 files = none).</summary>
        public List<FactionRaider> Raiders { get; set; }
        /// <summary>0.34 bandit camps (optional; missing in older files = none yet, made from the bandits).</summary>
        public List<BanditCamp> Camps { get; set; }
    }

    /// <summary>Loads entities/factions.json (missing file = no factions yet: worlds before 0.17 get them generated).</summary>
    public void Load(string entitiesFolder)
    {
        FromFile = false;
        LastError = null;
        _factions.Clear();
        SetRaiders(null);
        _camps = new List<BanditCamp>(); // 0.34
        if (string.IsNullOrEmpty(entitiesFolder)) return;
        string path = Path.Combine(entitiesFolder, FileName);
        if (!File.Exists(path)) return;
        try
        {
            var file = JsonSerializer.Deserialize<FileDto>(GameJson.StripBom(File.ReadAllText(path)), GameJson.Read)
                       ?? throw new InvalidDataException("empty document");
            if (file.Version > FileVersion) throw new InvalidDataException($"version {file.Version} is newer than {FileVersion}");
            foreach (var s in file.Factions ?? new List<FactionState>())
                if (s != null) _factions[s.Id] = s.Clone();
            SetRaiders(file.Raiders); // 0.18
            _camps = (file.Camps ?? new List<BanditCamp>()).Where(c => c != null).Select(c => c.Clone()).ToList(); // 0.34
            FromFile = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException)
        {
            _factions.Clear();
            LastError = $"{FileName}: unreadable, skipped ({e.Message})";
        }
    }

    /// <summary>0.20 async save: entities/factions.json serialised now (main thread; small), written by the <see cref="SaveWriter"/>.</summary>
    public SaveFile CaptureSave(string entitiesFolder)
    {
        if (string.IsNullOrEmpty(entitiesFolder)) throw new ArgumentException("no entities folder given");
        var file = new FileDto { Version = FileVersion, Factions = ToData(), Raiders = Raiders, Camps = _camps.Count == 0 ? null : _camps.Select(c => c.Clone()).ToList() }; // 0.34: camps
        int count = file.Factions.Count;
        string json = JsonSerializer.Serialize(file, GameJson.WriteIndented);
        return new SaveFile(Path.Combine(entitiesFolder, FileName), GameJson.Utf8(json),
            tmp =>
            {
                var back = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(tmp), GameJson.Read);
                if (back == null || back.Version != FileVersion || (back.Factions?.Count ?? 0) != count)
                    throw new InvalidDataException("validation of the written factions file failed");
            });
    }

    /// <summary>Writes entities/factions.json now (temp file → validate → replace); problems go to LastError.</summary>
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

/// <summary>Rules and texts of the factions shared by the authority, the views and the tests.</summary>
public static class FactionRules
{
    public const string TextVisit = "Siedlung besuchen";
    public const string TextTrade = "Handeln";
    public const string TextNoStock = "Diese Ware ist gerade ausverkauft";
    public const string TextHostile = "Diese Fraktion handelt nicht mit Feinden";
    public const string TextTooFar = "Du bist zu weit von der Siedlung entfernt";
    public const string TextNoRoom = "Kein Platz im Lager";
    public const string TextNoBuild = "Hier liegt eine Siedlung – hier kannst du nicht bauen";

    /// <summary>Hostile, neutral or friendly by the relation value.</summary>
    public static FactionStance StanceOf(double relation, FactionData data = null)
    {
        data ??= FactionDatabase.Data;
        return relation <= data.Hostile ? FactionStance.Hostile : relation >= data.Friendly ? FactionStance.Friendly : FactionStance.Neutral;
    }

    /// <summary>"feindlich", "neutral", "freundlich".</summary>
    public static string StanceText(FactionStance s) => s switch
    {
        FactionStance.Hostile => "feindlich",
        FactionStance.Friendly => "freundlich",
        FactionStance.Subjugated => "unterworfen", // 0.34
        _ => "neutral",
    };

    /// <summary>German text of a goal of the strategy level.</summary>
    public static string GoalText(string goal) => goal switch
    {
        "trade" => "Handel treiben",
        "raid" => "Überfall planen",
        "defend" => "Kräfte sammeln",
        "tribute" => "Tribut zahlen", // 0.34: subjugated
        _ => "Siedlung ausbauen",
    };

    /// <summary>Relation of a faction to a team (the archetype's base when the team is unknown).</summary>
    public static double Relation(FactionState s, int team)
    {
        if (s == null) return 0;
        if (s.Relations != null && s.Relations.TryGetValue(team, out double v)) return v;
        return FactionDatabase.Archetype(s.Archetype)?.BaseRelation ?? 0;
    }

    /// <summary>Stance of a faction to a team: "unterworfen" after a surrender (0.34), else by the relation.</summary>
    public static FactionStance Stance(FactionState s, int team, FactionData data = null) =>
        s?.Subjugated != null && s.Subjugated.ContainsKey(team) ? FactionStance.Subjugated : StanceOf(Relation(s, team), data);

    /// <summary>Changes the relation to a team (clamped to -100..100).</summary>
    public static void ChangeRelation(FactionState s, int team, double delta)
    {
        if (s == null) return;
        s.Relations ??= new Dictionary<int, double>();
        s.Relations[team] = Math.Clamp(Relation(s, team) + delta, -100, 100);
    }

    /// <summary>German name of a level.</summary>
    public static string LevelName(int level, FactionData data = null)
    {
        data ??= FactionDatabase.Data;
        return data.Levels.Count == 0 ? "" : data.Levels[Math.Clamp(level, 0, data.Levels.Count - 1)].Name;
    }

    public static FactionLevel LevelOf(FactionState s, FactionData data = null)
    {
        data ??= FactionDatabase.Data;
        return data.Levels.Count == 0 ? new FactionLevel() : data.Levels[Math.Clamp(s?.Level ?? 0, 0, data.Levels.Count - 1)];
    }

    /// <summary>Most trades of an offer at the faction's level.</summary>
    public static int MaxStock(FactionOffer o, int level) => Math.Max(1, o?.Stock ?? 1) * (Math.Max(0, level) + 1);

    /// <summary>What a team gets for an offer: the friendly bonus on top (rounded up).</summary>
    public static int GetCount(FactionOffer o, FactionStance stance, FactionData data = null)
    {
        data ??= FactionDatabase.Data;
        if (o == null) return 0;
        return stance is FactionStance.Friendly or FactionStance.Subjugated ? (int)Math.Ceiling(o.GetCount * (1 + Math.Max(0, data.FriendlyBonus))) : o.GetCount;
    }

    /// <summary>A new faction for a settlement: archetype, a level from the seed, full stock, base strength.</summary>
    public static FactionState Create(int id, string archetype, int seed, FactionData data = null)
    {
        data ??= FactionDatabase.Data;
        var a = FactionDatabase.Archetype(archetype);
        var rng = new Random(unchecked(seed * 7919 + id * 104729 + 3));
        int level = data.Levels.Count > 1 && rng.NextDouble() < 0.4 ? 1 : 0;
        var s = new FactionState
        {
            Id = id, Archetype = a?.Id ?? archetype ?? "", Level = level,
            Resources = rng.NextDouble() * 40, Strength = LevelOf(new FactionState { Level = level }, data).StrengthCap * 0.5,
            Goal = "grow",
        };
        FillStock(s, data);
        return s;
    }

    /// <summary>Tops the stock of every offer up to its maximum (and fits the list to the offers).</summary>
    public static void FillStock(FactionState s, FactionData data = null, int add = int.MaxValue)
    {
        var a = FactionDatabase.Archetype(s?.Archetype);
        if (s == null || a == null) return;
        s.Stock ??= new List<int>();
        while (s.Stock.Count < a.Offers.Count) s.Stock.Add(0);
        if (s.Stock.Count > a.Offers.Count) s.Stock.RemoveRange(a.Offers.Count, s.Stock.Count - a.Offers.Count);
        for (int i = 0; i < a.Offers.Count; i++)
        {
            int max = MaxStock(a.Offers[i], s.Level);
            s.Stock[i] = (int)Math.Min(max, Math.Max(0, (long)s.Stock[i] + Math.Max(0, add)));
        }
    }

    /// <summary>
    /// One step of the abstract strategy level S3 (K19): income and growth (level up when the resources reach the
    /// level's Grow), strength back towards the level's cap, relations drift towards the base, one trade more per
    /// offer, and the goal. Returns true when the settlement grew a level.
    /// </summary>
    public static bool Tick(FactionState s, IEnumerable<int> teams, FactionData data = null)
    {
        data ??= FactionDatabase.Data;
        var a = FactionDatabase.Archetype(s?.Archetype);
        if (s == null || a == null || s.Abandoned) return false;
        s.Ticks++;
        s.Resources += a.Income * (1 + 0.5 * s.Level);
        var lvl = LevelOf(s, data);
        bool grew = false;
        if (lvl.Grow > 0 && s.Level < data.Levels.Count - 1 && s.Resources >= lvl.Grow)
        {
            s.Resources -= lvl.Grow;
            s.Level++;
            grew = true;
            lvl = LevelOf(s, data);
        }
        s.Resources = Math.Min(s.Resources, Math.Max(lvl.Grow, 400));
        s.Strength = Math.Min(lvl.StrengthCap, s.Strength + data.StrengthGrowth * (s.Level + 1));
        foreach (int team in (teams ?? Enumerable.Empty<int>()).Concat(s.Relations?.Keys.ToList() ?? new List<int>()).Distinct().ToList())
        {
            double v = Relation(s, team), d = a.BaseRelation - v;
            if (Math.Abs(d) < 1e-9) continue;
            s.Relations ??= new Dictionary<int, double>();
            s.Relations[team] = v + Math.Clamp(d, -data.Drift, data.Drift);
        }
        FillStock(s, data, 1);
        bool anyHostile = (teams ?? Enumerable.Empty<int>()).Any(t => Stance(s, t, data) == FactionStance.Hostile);
        s.Goal = anyHostile && a.Aggression > 0
            ? (s.Strength >= data.Raid.MinStrength ? "raid" : "defend")
            : s.Subjugated is { Count: > 0 } ? "tribute" // 0.34
            : lvl.Grow > 0 && s.Level < data.Levels.Count - 1 ? (s.Resources >= lvl.Grow * 0.5 && a.Offers.Count > 0 ? "trade" : "grow") : "trade";
        return grew;
    }

    /// <summary>Raiders of a raid now (Min..Max from the strength).</summary>
    public static int RaidSize(FactionState s, FactionData data = null)
    {
        data ??= FactionDatabase.Data;
        var r = data.Raid;
        return Math.Clamp((int)Math.Floor((s?.Strength ?? 0) / Math.Max(1, r.StrengthPerRaider)), Math.Max(1, r.Min), Math.Max(r.Min, r.Max));
    }

    /// <summary>
    /// A hostile faction with enough strength and no raid within the cooldown raids with Chance × Aggression
    /// (<paramref name="roll"/> in 0..1).
    /// </summary>
    public static bool WantsRaid(FactionState s, int team, double now, double roll, FactionData data = null)
    {
        data ??= FactionDatabase.Data;
        var a = FactionDatabase.Archetype(s?.Archetype);
        if (s == null || a == null || s.Abandoned || a.Aggression <= 0) return false;
        if (Stance(s, team, data) != FactionStance.Hostile) return false;
        if (s.Strength < data.Raid.MinStrength) return false;
        if (now - s.LastRaidAt < data.Raid.Cooldown) return false;
        return roll < data.Raid.Chance * a.Aggression;
    }

    /// <summary>
    /// Why a team cannot make a trade now (German text), or null when it can: offer exists, stock, stance (hostile
    /// factions only take tributes).
    /// </summary>
    public static string TradeRefusal(FactionState s, int offer, int team, FactionData data = null)
    {
        data ??= FactionDatabase.Data;
        var a = FactionDatabase.Archetype(s?.Archetype);
        if (s == null || a == null || s.Abandoned || offer < 0 || offer >= a.Offers.Count) return "Unbekanntes Angebot";
        var o = a.Offers[offer];
        if (Stance(s, team, data) == FactionStance.Hostile && !o.Hostile) return TextHostile;
        if (s.Stock == null || offer >= s.Stock.Count || s.Stock[offer] <= 0) return TextNoStock;
        return null;
    }

    /// <summary>"10 Holz" with the item's German name.</summary>
    public static string Amount(string item, int count) => $"{count} {ItemDatabase.Get(item)?.Name ?? item}";
}
