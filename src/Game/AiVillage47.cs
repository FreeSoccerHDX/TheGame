using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.47 AI villages ("KI-Dorf", package D; decision of 2026-12-21 in plan43/UMSETZUNG.md): a clan whose rest is over
// (ClanRules.RestOf == Expired) is taken over by the AI and played on as a village of its own. The AI is a follower
// ("Mitläufer"): it does not race ahead of the players, it follows the most advanced player clan; the world option
// "KI-Dörfer" of "Neue Welt" (WorldConfig.AiVillages: Leicht / Mittel / Schwer) sets how well and how fast it follows.
//
// - The state is PlayerTeam.Ai (saved with entities/teams.json, sent to every client with the teams: name, age, strength
//   show in the clan window). Missing in 0.46 worlds = a clan of players.
// - The AI plays with the real rules: GameAuthority.AiVillage47.cs sends ordinary commands (PlaceBuildingCommand,
//   ResearchCommand, TrainUnitCommand, TrainTroopsCommand) through the command pipeline of the authority under an actor
//   of its own (AiVillageRules.ActorKey, a net id below AiVillageRules.NetBase), which stands next to the building it uses.
// - "Mitziehen": while the village is behind its target age (the leading player clan's age, minus one on Leicht) it gets
//   "Nachschub" (catch-up supply) at a rate by difficulty for exactly what its current goal still lacks. Otherwise it lives
//   from its workers like every colony; only food, wood and stone keep a small basic supply (BasicSupply) so it never stands still.
// - Package E (relations: trade, alliances, attacks) builds on AiVillage.Relations, AiVillage.Troops/Strength and the
//   village stockpile (GameAuthority.AiVillageOf, AiStock47).

/// <summary>0.47 state of an AI village (PlayerTeam.Ai; saved and mirrored).</summary>
public sealed class AiVillage
{
    /// <summary>World clock (WorldChanges.Now) of the takeover.</summary>
    public double Since { get; set; }
    /// <summary>0 = Leicht, 1 = Mittel, 2 = Schwer (AiVillageRules.Difficulties; from the world option at the takeover).</summary>
    public int Difficulty { get; set; } = AiVillageRules.DefaultDifficulty;
    /// <summary>Age index of the village (display; TechRules.AgeIndex).</summary>
    public int Age { get; set; }
    /// <summary>Age index the village follows now (the leading player clan, by difficulty).</summary>
    public int TargetAge { get; set; }
    /// <summary>Military strength (AiVillageRules.Strength: soldiers, towers, age).</summary>
    public int Strength { get; set; }
    public int Workers { get; set; }
    public int Troops { get; set; }
    public int Towers { get; set; }
    /// <summary>Finished buildings of the village.</summary>
    public int Buildings { get; set; }
    /// <summary>What the village does now ("Baut Haus", "Forscht: Körbe", "Wartet auf Holz").</summary>
    public string Goal { get; set; } = "";
    /// <summary>Enemies are near the village centre (it trains soldiers first).</summary>
    public bool Alarm { get; set; }
    /// <summary>Package E: relation to other teams (team id → -100 … 100; missing = 0, neutral).</summary>
    public Dictionary<int, int> Relations { get; set; } = new();
    /// <summary>Catch-up supply not yet paid out (item units; authority only, saved so far villages stay exact).</summary>
    public double Credit { get; set; }
    /// <summary>World seconds not yet thought over (far villages think rarely and catch up exactly).</summary>
    public double Pending { get; set; }
    /// <summary>Commands the AI sent and the authority accepted (tests, logs).</summary>
    public int Actions { get; set; }
    /// <summary>Items paid out as catch-up supply (tests, logs).</summary>
    public double Supplied { get; set; }
    /// <summary>Package E: trade offers, attacks, help, counters (AiRelations47.cs; missing in older files = new).</summary>
    public AiDiplomacy47 Dip { get; set; } = new();

    public int RelationTo(int team) => Relations != null && Relations.TryGetValue(team, out int r) ? r : 0;

    public AiVillage Clone() => new()
    {
        Since = Since, Difficulty = Difficulty, Age = Age, TargetAge = TargetAge, Strength = Strength, Workers = Workers, Troops = Troops,
        Towers = Towers, Buildings = Buildings, Goal = Goal, Alarm = Alarm, Relations = new Dictionary<int, int>(Relations ?? new Dictionary<int, int>()),
        Credit = Credit, Pending = Pending, Actions = Actions, Supplied = Supplied, Dip = (Dip ?? new AiDiplomacy47()).Clone(),
    };
}

/// <summary>How an AI village of one difficulty plays (AiVillageRules.Profile).</summary>
public sealed record AiProfile(
    string Name,
    /// <summary>World seconds between two decisions of a village near a player (far: × FarFactor).</summary>
    double ThinkSeconds,
    /// <summary>Ages the village stays behind the leading player clan.</summary>
    int AgeLag,
    /// <summary>Catch-up supply per world second while behind (item units).</summary>
    double SupplyRate,
    /// <summary>Workers the village wants: Base + PerAge × age.</summary>
    int WorkersBase, int WorkersPerAge,
    /// <summary>Soldiers the village keeps: Base + PerAge × age.</summary>
    int TroopsBase, int TroopsPerAge,
    /// <summary>Towers the village builds: Base + age / 2.</summary>
    int TowersBase);

/// <summary>0.47 rules, numbers and German texts of AI villages.</summary>
public static class AiVillageRules
{
    public const int Easy = 0, Normal = 1, Hard = 2;
    public const int DefaultDifficulty = Normal;
    /// <summary>The options of "Neue Welt" in their order.</summary>
    public static readonly string[] Names = { "Leicht", "Mittel", "Schwer" };

    /// <summary>0.47.1: "aiVillages" in server.json: the world's own option, or one of <see cref="Keys"/> (order of <see cref="Names"/>).</summary>
    public const string KeyWorld = "world";
    public static readonly string[] Keys = { "easy", "normal", "hard" };

    /// <summary>The difficulty of a server.json value ("easy", also "Leicht"), or null ("world", empty, unknown).</summary>
    public static int? FromKey(string key)
    {
        key = key?.Trim();
        for (int i = 0; i < Keys.Length; i++)
            if (string.Equals(key, Keys[i], StringComparison.OrdinalIgnoreCase) || string.Equals(key, Names[i], StringComparison.OrdinalIgnoreCase)) return i;
        return null;
    }

    /// <summary>The value as it is written to server.json.</summary>
    public static string NormalKey(string key) => FromKey(key) is { } d ? Keys[d] : KeyWorld;

    /// <summary>Net ids of the AI actors: NetBase - team (far below every connection and NetConst id).</summary>
    public const int NetBase = -1_000_000;
    /// <summary>Player key of the AI actor of a team ("ai:5"; owner of its buildings, rights of a leader).</summary>
    public static string ActorKey(int team) => $"ai:{team}";
    public static int ActorNet(int team) => NetBase - team;
    /// <summary>The team of an AI actor net id, or null.</summary>
    public static int? TeamOfActorNet(long netId) => netId <= NetBase - 2 && netId > NetBase - 1_000_000 ? (int)(NetBase - netId) : null;
    /// <summary>Is <paramref name="playerId"/> the AI actor of <paramref name="team"/>?</summary>
    public static bool IsActorOf(string playerId, int team) => playerId != null && playerId == ActorKey(team);

    /// <summary>A far village (no player within this distance of its centre) thinks this many times more rarely.</summary>
    public const double FarRadius = 160;
    public const int FarFactor = 4;
    /// <summary>Seconds between two checks for clans whose rest ended.</summary>
    public const double TakeoverInterval = 5;
    /// <summary>Enemies within this distance of the village centre raise the alarm.</summary>
    public const double AlarmRadius = 45;
    /// <summary>
    /// Basic supply ("Grundversorgung", half the supply rate each, also when the village is not behind): below these amounts of
    /// food, wood and stone the stockpile is topped up, so a village without a hero (and without workers at first) never starves
    /// or stands still; everything beyond comes from its workers or the catch-up supply.
    /// </summary>
    public static readonly (string Key, int Floor)[] BasicSupply = { (VillageRules.Food, 40), ("item.wood", 60), ("item.stone", 30) };
    /// <summary>Most catch-up supply kept (item units; it only grows while the village is behind and is paid out whole for a goal).</summary>
    public const double MaxCredit = 3000;

    static readonly AiProfile[] Profiles =
    {
        new("Leicht", 40, 1, 0.25, 4, 2, 1, 1, 1),
        new("Mittel", 20, 0, 0.6, 6, 3, 3, 2, 2),
        new("Schwer", 10, 0, 1.5, 8, 4, 5, 3, 3),
    };

    public static int Clamp(int difficulty) => Math.Clamp(difficulty, Easy, Hard);
    public static AiProfile Profile(int difficulty) => Profiles[Clamp(difficulty)];
    public static string Name(int difficulty) => Names[Clamp(difficulty)];

    /// <summary>The age index the village follows: the leading player clan's age minus the lag, never below its own.</summary>
    public static int TargetAge(int leaderAge, int ownAge, int difficulty) =>
        Math.Max(ownAge, Math.Max(0, leaderAge - Profile(difficulty).AgeLag));

    public static int WantedWorkers(int age, int difficulty) => Profile(difficulty).WorkersBase + Profile(difficulty).WorkersPerAge * Math.Max(0, age);
    public static int WantedTroops(int age, int difficulty) => Profile(difficulty).TroopsBase + Profile(difficulty).TroopsPerAge * Math.Max(0, age);
    public static int WantedTowers(int age, int difficulty) => Profile(difficulty).TowersBase + Math.Max(0, age) / 2;

    /// <summary>Military strength shown to the players: soldiers 10, towers 15, workers 1, +10 % per age.</summary>
    public static int Strength(int troops, int towers, int workers, int age) =>
        (int)Math.Round((troops * 10 + towers * 15 + workers) * (1 + 0.1 * Math.Max(0, age)));

    /// <summary>Economy the village keeps (in this order; unknown or locked types are skipped): type, count.</summary>
    public static readonly (string Def, int Count, int FromAge)[] Economy =
    {
        (VillageRules.Storehouse, 1, 0),
        (ForestryRules.WoodcutterHut, 1, 0),
        (FoodRules.Gatherer, 1, 0),
        (VillageRules.Well, 1, 0),
        (FoodRules.Field, 2, 0),
        (FoodRules.Forester, 1, 0),
        (ForestryRules.WoodcutterHut, 2, 1),
        ("building.sawmill", 1, 1),
        (VillageRules.Storehouse, 2, 2),
        (FoodRules.Field, 4, 2),
    };

    /// <summary>House types, best first.</summary>
    public static readonly string[] Houses = { HousingRules.ApartmentBlock, HousingRules.Tenement, HousingRules.StoneHouse, HousingRules.Longhouse, VillageRules.House };
    /// <summary>Tower types, best first.</summary>
    public static readonly string[] TowerTypes = { DefenseRules.StoneTower, DefenseRules.Watchtower };

    // ---------------------------------------------------------------- texts

    public const string TextTakeover = "{0} ist verlassen – die KI führt den Clan als Dorf weiter";
    public static string Label(AiVillage v) => v == null ? "" : $"KI-Dorf ({Name(v.Difficulty)})";

    /// <summary>"KI-Dorf (Mittel) · Zeitalter Dorf · Stärke 42" for the clan window.</summary>
    public static string Summary(AiVillage v)
    {
        if (v == null) return "";
        string age = v.Age >= 0 && v.Age < TechDatabase.Ages.Count ? TechDatabase.Ages[v.Age].Name : "?";
        return $"{Label(v)} · Zeitalter {age} · Stärke {v.Strength}";
    }

    /// <summary>"12 Arbeiter, 4 Soldaten, 2 Türme – Baut Haus".</summary>
    public static string Details(AiVillage v) =>
        v == null ? "" : $"{Plural.Workers(v.Workers)}, {Plural.Soldiers(v.Troops)}, {Plural.Text(v.Towers, "{0} Turm", "{0} Türme")}{(string.IsNullOrEmpty(v.Goal) ? "" : " – " + v.Goal)}{(v.Alarm ? " – Alarm!" : "")}";
}
