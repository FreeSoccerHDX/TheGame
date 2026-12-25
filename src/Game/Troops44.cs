using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Gnomeworks.Game;

// 0.44 (plan43, package B): the troop kinds come from data/troops.json instead of a table in Military.cs. MilitaryRules
// keeps the rules and the ids (MilitaryRules.Warrior …); every number of a kind is read here. A new kind (0.45: Ritter,
// Armbrust, Katapult) needs only an entry in the file and, for an own look, a model key (TroopDef.Model).

/// <summary>Content of data/troops.json.</summary>
public sealed class TroopData
{
    public List<TroopDef> Troops { get; set; } = new();
}

/// <summary>The troop kinds of data/troops.json (empty until the file is loaded).</summary>
public static class TroopDatabase
{
    /// <summary>Model keys of <see cref="TroopDef.Model"/>.</summary>
    public const string ModelGnome = "gnome", ModelRider = "rider", ModelRam = "ram", ModelCatapult = "catapult", ModelDrone = "drone";

    static List<TroopDef> _kinds = new();
    static Dictionary<string, TroopDef> _byId = new(StringComparer.Ordinal);

    /// <summary>Every troop kind in file order (the order of the troop window).</summary>
    public static IReadOnlyList<TroopDef> All => _kinds;

    public static IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();

    /// <summary>The kind with this id, or null.</summary>
    public static TroopDef Get(string id) => id != null && _byId.TryGetValue(id, out var d) ? d : null;

    /// <summary>Replaces the kinds with the content of a troops.json document (JSON with comments).</summary>
    public static void LoadFromJson(string json)
    {
        var warnings = new List<string>();
        var read = JsonSerializer.Deserialize<TroopData>(GameJson.StripBom(json), GameJson.Read) ?? new TroopData();
        var kinds = new List<TroopDef>();
        foreach (var k in read.Troops ?? new List<TroopDef>())
        {
            if (k == null || string.IsNullOrWhiteSpace(k.Id) || !k.Id.StartsWith("troop.", StringComparison.Ordinal))
            {
                warnings.Add($"troop without an id \"troop.…\" skipped ({k?.Id})");
                continue;
            }
            if (string.IsNullOrWhiteSpace(k.Building)) warnings.Add($"{k.Id}: no building trains it");
            kinds.RemoveAll(o => o.Id == k.Id);
            kinds.Add(Checked(k));
        }
        _kinds = kinds;
        _byId = kinds.ToDictionary(k => k.Id, StringComparer.Ordinal);
        Warnings = warnings;
    }

    /// <summary>Numbers kept in sane bounds; missing lists and texts filled.</summary>
    static TroopDef Checked(TroopDef k) => new()
    {
        Id = k.Id, Name = string.IsNullOrWhiteSpace(k.Name) ? k.Id : k.Name, Plural = string.IsNullOrWhiteSpace(k.Plural) ? k.Name ?? k.Id : k.Plural,
        Building = k.Building ?? "", Health = Math.Max(1f, k.Health), Damage = Math.Max(0f, k.Damage), AttackSeconds = Math.Max(0.3f, k.AttackSeconds),
        Reach = Math.Max(0.1f, k.Reach), Range = Math.Max(0f, k.Range), Armour = Math.Max(0f, k.Armour), Speed = Math.Clamp(k.Speed, 0.1f, 5f),
        Aggro = Math.Max(0f, k.Aggro), BeastBonus = Math.Max(0f, k.BeastBonus), TrainSeconds = Math.Max(0.5f, k.TrainSeconds),
        Cost = (k.Cost ?? new List<BuildCost>()).Where(c => c != null && !string.IsNullOrEmpty(c.Item) && c.Amount > 0).ToList(),
        Upkeep = Math.Max(0, k.Upkeep), Tool = k.Tool ?? "sword", Description = k.Description ?? "", Tech = string.IsNullOrWhiteSpace(k.Tech) ? null : k.Tech,
        Age = string.IsNullOrWhiteSpace(k.Age) ? null : k.Age, Mounted = k.Mounted, MountedBonus = Math.Max(0f, k.MountedBonus),
        ChargeBonus = Math.Max(1f, k.ChargeBonus), Siege = k.Siege, BuildingDamage = Math.Max(0f, k.BuildingDamage),
        ArmourPierce = Math.Max(0f, k.ArmourPierce), Flying = k.Flying, MinRange = Math.Clamp(k.MinRange, 0f, Math.Max(0f, k.Range - 1f)),
        SplashDamage = Math.Max(0f, k.SplashDamage), SplashRadius = Math.Max(0f, k.SplashRadius),
        Model = string.IsNullOrWhiteSpace(k.Model) ? ModelGnome : k.Model, Icon = string.IsNullOrWhiteSpace(k.Icon) ? null : k.Icon,
        HitSound = k.HitSound ?? "", DeathSound = k.DeathSound ?? "",
    };
}
