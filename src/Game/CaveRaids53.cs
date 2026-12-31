using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.53 soldiers clear caves (Godot-free rules; run by GameAuthority.CaveRaids53.cs). The player picks soldiers and sees the
// chance to win before he sends them. The chance compares the squad (health left and damage, with armour) with the monsters
// that still live in the cave. The risk of each soldier follows from the chance but is always higher than 100 % minus the
// chance: at 70 % about 46 % of them fall. Who comes back is wounded. A squad that wins carries the chest home.

/// <summary>data/caves.json "raid": numbers of a squad in a cave.</summary>
public sealed class CaveRaidDef
{
    /// <summary>How many monsters fight at the same time (factor on the strength of the cave; higher = harder).</summary>
    public double Pack { get; set; } = 1.7;
    /// <summary>Seconds inside: the easiest cave, and more per level above it.</summary>
    public double Seconds { get; set; } = 40;
    public double SecondsPerLevel { get; set; } = 12;
    /// <summary>The chance never leaves these bounds (an empty cave is always won).</summary>
    public double MinChance { get; set; } = 0.02;
    public double MaxChance { get; set; } = 0.97;
    /// <summary>Risk of a soldier to fall = Loss × (1 − chance)^LossPower; times WinLoss after a victory, FailLoss after a defeat.</summary>
    public double Loss { get; set; } = 0.9;
    public double LossPower { get; set; } = 0.56;
    public double WinLoss { get; set; } = 0.87;
    public double FailLoss { get; set; } = 1.3;
    /// <summary>Health share a survivor has left at most (rolled between the two).</summary>
    public double WoundMin { get; set; } = 0.15;
    public double WoundMax { get; set; } = 0.55;

    public void Clean()
    {
        Pack = Math.Clamp(Pack, 0.1, 20);
        Seconds = Math.Clamp(Seconds, 1, 3600);
        SecondsPerLevel = Math.Clamp(SecondsPerLevel, 0, 600);
        MinChance = Math.Clamp(MinChance, 0, 1);
        MaxChance = Math.Clamp(MaxChance, MinChance, 1);
        Loss = Math.Clamp(Loss, 0, 1);
        LossPower = Math.Clamp(LossPower, 0.05, 5);
        WinLoss = Math.Clamp(WinLoss, 0, 5);
        FailLoss = Math.Clamp(FailLoss, 0, 5);
        WoundMin = Math.Clamp(WoundMin, 0.01, 1);
        WoundMax = Math.Clamp(WoundMax, WoundMin, 1);
    }
}

/// <summary>What counts of one soldier: health left, full health, damage per blow, seconds between blows, armour.</summary>
public readonly record struct CaveFighter(double Health, double MaxHealth, double Blow, double Seconds, double Armour);

/// <summary>The monsters of a cave as one number, and what one of their blows does on average.</summary>
public readonly record struct CaveFoes(double Strength, double Blow, int Count);

/// <summary>How it ended: won, who fell, and the share of health the others have left.</summary>
public sealed record CaveRaidResult(bool Won, bool[] Fell, double[] HealthLeft);

public enum CaveRaidPhase : byte
{
    /// <summary>On the way to the mouth.</summary>
    Going = 0,
    /// <summary>In the cave: the soldiers are in no UnitStore meanwhile (like people aboard a ship).</summary>
    Inside = 1,
    /// <summary>On the way home, with the chest if they won.</summary>
    Home = 2,
}

/// <summary>A squad sent into a cave (saved in entities/caves.json).</summary>
public sealed class CaveRaid
{
    public int Id { get; set; }
    public int Team { get; set; }
    public int Cave { get; set; }
    public CaveRaidPhase Phase { get; set; }
    /// <summary>Soldiers on their feet (Going, Home).</summary>
    public List<long> Units { get; set; } = new();
    /// <summary>Soldiers in the cave (Inside).</summary>
    public List<Unit> Crew { get; set; } = new();
    /// <summary>Seconds until the fight is decided (Inside).</summary>
    public double Left { get; set; }
    /// <summary>The chest they bring home (0 = none).</summary>
    public int Chest { get; set; }
    /// <summary>Home: where they walk to.</summary>
    public double GoalX { get; set; }
    public double GoalZ { get; set; }
}

/// <summary>A treasure chest out of a cave: on the shoulders of a soldier, or on the ground until a hero of the clan opens it.</summary>
public sealed class CaveChest
{
    public int Id { get; set; }
    public int Team { get; set; }
    public int Cave { get; set; }
    public double X { get; set; }
    public double Z { get; set; }
    /// <summary>The soldier who carries it (0 = it stands on the ground).</summary>
    public long Carrier { get; set; }
    public List<ItemStack> Items { get; set; } = new();
}

/// <summary>Squads and chests of a world (part of <see cref="CaveStore"/>, authority side).</summary>
public sealed class CaveRaidStore
{
    public List<CaveRaid> Raids { get; private set; } = new();
    public List<CaveChest> Chests { get; private set; } = new();
    /// <summary>Counts up with every change a client has to hear of.</summary>
    public int Version { get; set; } = 1;

    public int NextId => Math.Max(Raids.Select(r => r.Id).DefaultIfEmpty(0).Max(), Chests.Select(c => c.Id).DefaultIfEmpty(0).Max()) + 1;
    public long MaxUnitId => Raids.SelectMany(r => r.Crew).Select(u => u.Id).DefaultIfEmpty(0).Max();
    public CaveChest Chest(int id) => id == 0 ? null : Chests.Find(c => c.Id == id);
    public CaveRaid Of(long unit) => Raids.Find(r => r.Units.Contains(unit));

    public void Load(List<CaveRaid> raids, List<CaveChest> chests)
    {
        Raids = (raids ?? new()).Where(r => r != null).ToList();
        foreach (var r in Raids)
        {
            r.Units ??= new();
            r.Crew = (r.Crew ?? new()).Where(u => u != null && u.Id > 0).ToList();
        }
        Chests = (chests ?? new()).Where(c => c != null).ToList();
        foreach (var c in Chests) c.Items ??= new();
        Version++;
    }

    /// <summary>A clan took over another one.</summary>
    public void Merge(int from, int to)
    {
        foreach (var r in Raids.Where(r => r.Team == from))
        {
            r.Team = to;
            foreach (var u in r.Crew) u.Team = to;
        }
        foreach (var c in Chests.Where(c => c.Team == from)) c.Team = to;
        Version++;
    }
}

/// <summary>A squad as its clan sees it.</summary>
public sealed record CaveRaidInfo(int Id, int Cave, CaveRaidPhase Phase, int Count, double Left);

/// <summary>A chest as everybody sees it.</summary>
public sealed record CaveChestInfo(int Id, int Team, int Cave, double X, double Z, long Carrier);

/// <summary>What a game knows of squads and chests (WorldSession.CaveRaids).</summary>
public sealed class CaveRaidsKnown
{
    public List<CaveRaidInfo> Raids { get; private set; } = new();
    public List<CaveChestInfo> Chests { get; private set; } = new();
    public event Action Changed;

    public void Take(List<CaveRaidInfo> raids, List<CaveChestInfo> chests)
    {
        (Raids, Chests) = (raids ?? new(), chests ?? new());
        Changed?.Invoke();
    }
}

public static class CaveRaidRules
{
    public const string TextSend = "Trupp schicken";
    public const string TextHeroStays = "Dein Held geht nicht mehr selbst in Höhlen – schick Soldaten hinein";
    public const string TextNoSoldiers = "Kein Soldat ausgewählt";
    public const string TextUnknown = "Diese Höhle kennt dein Clan noch nicht";
    public const string TextBusy = "Dort ist schon ein Trupp unterwegs";
    public const string TextCleared = "Diese Höhle ist geräumt";
    public const string TextSiege = "Belagerungsgeräte passen nicht in eine Höhle";
    public const string TextOpen = "Truhe öffnen";
    public const string TextChest = "Schatztruhe";
    public const string TextNotYourChest = "Diese Truhe gehört einem anderen Clan";
    public const string TextCarried = "Die Truhe wird noch getragen";

    /// <summary>Distance to the mouth (m) at which a soldier waits for the others, and to the goal at which the chest is put down.</summary>
    public const double ArriveRadius = 8, PutDownRadius = 5;
    /// <summary>Seconds the first ones wait at the mouth for the rest.</summary>
    public const double WaitSeconds = 90;
    /// <summary>New tries of a soldier who found no way.</summary>
    public const int Tries = 4;

    /// <summary>Tests of the caves' inside let the hero in (null = data/caves.json "heroEnters").</summary>
    public static bool? HeroEntersForTest { get; set; }
    /// <summary>May a hero walk into a cave himself?</summary>
    public static bool HeroEnters => HeroEntersForTest ?? CaveDatabase.Data.HeroEnters;

    /// <summary>May this soldier go into a cave at all (no siege engine)?</summary>
    public static bool Fits(Unit u) => MilitaryRules.IsSoldier(u) && MilitaryRules.Get(u.Kind) is { Siege: false, Damage: > 0 };

    /// <summary>Free to go: not in a tower or a house.</summary>
    public static bool Free(Unit u) => Fits(u) && u.Order != UnitOrder.Work && u.Activity != UnitActivity.Inside;

    /// <summary>The strength of the monsters that still live there (level, guardian and world option included).</summary>
    public static CaveFoes Foes(CaveSite site, CaveState state, EnemyMode mode)
    {
        if (site == null || mode == EnemyMode.Off) return default;
        var data = CaveDatabase.Data;
        var level = CaveRules.LevelDef(data, site.Level);
        var m = EnemyDatabase.Mode(mode);
        double strength = 0, blows = 0, weight = 0;
        int count = 0;
        foreach (var sp in site.Monsters)
        {
            if (state?.Killed?.Contains(sp.Index) == true || EnemyDatabase.Get(sp.Kind) is not { } def) continue;
            double health = def.Health * level.Health * m.Health, blow = def.Damage * level.Damage * m.Damage;
            double perSecond = blow / Math.Max(0.1, def.AttackSeconds);
            if (sp.Boss && data.Boss is { SlamEvery: > 0 } boss) perSecond += boss.SlamDamage * level.Damage * m.Damage / boss.SlamEvery;
            strength += health * perSecond;
            blows += blow * health;
            weight += health;
            count++;
        }
        return new CaveFoes(strength * data.Raid.Pack, weight > 0 ? blows / weight : 0, count);
    }

    /// <summary>Health of a soldier as the monsters feel it: armour makes it longer.</summary>
    static double Toughness(CaveFighter f, double foeBlow) =>
        foeBlow <= 0 ? f.Health : f.Health * foeBlow / Math.Max(0.1, MilitaryRules.DamageTaken((float)foeBlow, (float)f.Armour));

    /// <summary>Strength of a squad: all health times all damage, so twice as many soldiers are four times as strong.</summary>
    public static double Strength(IReadOnlyList<CaveFighter> squad, double foeBlow) =>
        squad.Sum(f => Toughness(f, foeBlow)) * squad.Sum(f => f.Blow / Math.Max(0.1, f.Seconds));

    /// <summary>Chance to win, 0..1.</summary>
    public static double Chance(IReadOnlyList<CaveFighter> squad, CaveFoes foes)
    {
        if (squad == null || squad.Count == 0) return 0;
        if (foes.Strength <= 0) return 1;
        var r = CaveDatabase.Data.Raid;
        double s = Strength(squad, foes.Blow);
        return Math.Clamp(s / (s + foes.Strength), r.MinChance, r.MaxChance);
    }

    /// <summary>Risk of every soldier to fall, 0..1: from the chance and the outcome; tough and healthy ones have less, weak ones more.</summary>
    public static double[] Risks(IReadOnlyList<CaveFighter> squad, CaveFoes foes, double chance, bool won)
    {
        var r = CaveDatabase.Data.Raid;
        if (foes.Strength <= 0 || squad.Count == 0) return new double[squad.Count];
        double risk = r.Loss * Math.Pow(1 - chance, r.LossPower) * (won ? r.WinLoss : r.FailLoss);
        var tough = squad.Select(f => Math.Max(1, Toughness(f, foes.Blow))).ToArray();
        double mean = tough.Average();
        return tough.Select(t => Math.Clamp(risk * Math.Clamp(Math.Sqrt(mean / t), 0.5, 2), 0, 0.95)).ToArray();
    }

    /// <summary>How many come back on average after a victory and after a defeat.</summary>
    public static (double Won, double Lost) Returning(IReadOnlyList<CaveFighter> squad, CaveFoes foes, double chance) =>
        (Math.Max(squad.Count > 0 ? 1 : 0, Risks(squad, foes, chance, true).Sum(x => 1 - x)), Risks(squad, foes, chance, false).Sum(x => 1 - x));

    /// <summary>Decides the fight. After a victory at least one is left (he carries the chest).</summary>
    public static CaveRaidResult Roll(Random rng, IReadOnlyList<CaveFighter> squad, CaveFoes foes)
    {
        var r = CaveDatabase.Data.Raid;
        double chance = Chance(squad, foes);
        bool won = rng.NextDouble() < chance;
        var risks = Risks(squad, foes, chance, won);
        var fell = risks.Select(x => rng.NextDouble() < x).ToArray();
        if (won && fell.Length > 0 && fell.All(f => f)) fell[Array.IndexOf(risks, risks.Min())] = false;
        var left = squad.Select(f =>
        {
            double now = f.MaxHealth > 0 ? Math.Clamp(f.Health / f.MaxHealth, 0.01, 1) : 1;
            double wound = r.WoundMin + rng.NextDouble() * (r.WoundMax - r.WoundMin);
            return foes.Strength <= 0 ? now : Math.Min(now, wound);
        }).ToArray();
        return new CaveRaidResult(won, fell, left);
    }

    public static double SecondsInside(int level) => CaveDatabase.Data.Raid.Seconds + CaveDatabase.Data.Raid.SecondsPerLevel * Math.Max(0, level - 1);

    static string Soldiers(int n) => n == 1 ? "1 Soldat" : $"{n} Soldaten";

    public static string EnterText(string cave, int n, double chance) => $"{cave}: {Soldiers(n)} im Kampf, Siegchance {Percent(chance)}";
    public static string Percent(double chance) => $"{Math.Round(chance * 100):0}\u00a0%";

    public static string ResultText(string cave, bool won, int back, int fell)
    {
        string lost = fell == 0 ? "ohne Verluste" : $"{Soldiers(fell)} gefallen";
        if (won) return $"{cave} geräumt, {lost}. Dein Trupp bringt die Schatztruhe heim.";
        return back == 0 ? $"{cave}: Dein Trupp ist nicht zurückgekehrt" : $"{cave}: Dein Trupp wurde zurückgeschlagen, {lost}. Verwundet zurück: {back}";
    }

    public static string DeliveredText(string cave) => $"{cave}: Die Schatztruhe steht am Dorfzentrum. Dein Held kann sie öffnen.";
    public static string DroppedText(string cave) => $"{cave}: Die Schatztruhe steht am Boden. Dein Held kann sie dort öffnen.";

    /// <summary>What a squad does ("unterwegs, 8 Soldaten") for the prompt and the window.</summary>
    public static string PhaseText(CaveRaidInfo r) => r.Phase switch
    {
        CaveRaidPhase.Inside => $"Kampf in der Höhle, {Soldiers(r.Count)}",
        CaveRaidPhase.Home => $"auf dem Heimweg, {Soldiers(r.Count)}",
        _ => $"unterwegs zur Höhle, {Soldiers(r.Count)}",
    };
}
