using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.45 the hero as leader (data/skills.json "leader"): soldiers of his clan near him hit harder and take less, workers near
// him work faster (attribute "hero.workAura"), and three orders with a cooldown: Sammeln (soldiers follow him), Angriff!
// (they attack, stronger and faster for a moment), Halten (they hold their spot and take less damage). Every number comes
// from the file. Auras of several heroes do not add up. Rules of the authority: GameAuthority.HeroLeader45.cs.

/// <summary>One order of the hero to the soldiers near him.</summary>
public sealed class LeaderOrder
{
    public const string Rally = "rally", Charge = "charge", Hold = "hold";

    /// <summary>"rally", "charge" or "hold".</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Icon { get; set; } = "";
    public double Cooldown { get; set; } = 30;
    /// <summary>Seconds the order works.</summary>
    public double Duration { get; set; } = 10;
    /// <summary>Soldiers this close to the hero hear it (m).</summary>
    public double Radius { get; set; } = 20;
    /// <summary>Angriff!: idle soldiers attack the nearest enemy this close to them (m).</summary>
    public double Seek { get; set; }
    /// <summary>Percent more damage, percent more walking speed, percent less damage taken.</summary>
    public double Damage { get; set; }
    public double Speed { get; set; }
    public double Defence { get; set; }
}

/// <summary>Aura and orders of the hero (data/skills.json "leader").</summary>
public sealed class LeaderData
{
    /// <summary>Radius of the aura on soldiers and workers (m).</summary>
    public double Radius { get; set; } = 15;
    /// <summary>Percent more damage of soldiers in the aura.</summary>
    public double TroopDamage { get; set; }
    /// <summary>More armour of soldiers in the aura.</summary>
    public double TroopArmour { get; set; }
    public List<LeaderOrder> Orders { get; set; } = new();
}

public static class LeaderRules
{
    public const string TextNoSoldiers = "Keine Soldaten in deiner Nähe";
    public const string TextCave = "Das geht nicht in einer Höhle";

    public static LeaderData Data => SkillDatabase.Data.Leader;

    public static LeaderOrder Order(string id) => Data.Orders.FirstOrDefault(o => o.Id == id);

    /// <summary>Key of an order in the cooldowns and active times of a hero's progress ("order.rally").</summary>
    public static string ProgressKey(string order) => "order." + order;

    /// <summary>Input action of an order ("hero_rally").</summary>
    public static string ActionOf(string order) => "hero_" + order;

    /// <summary>"+10 % Schaden, +1 Rüstung" of the aura.</summary>
    public static string AuraText()
    {
        var parts = new List<string>();
        if (Data.TroopDamage > 0) parts.Add($"+{AttributeFormat.Number(Data.TroopDamage, 0)} % Schaden");
        if (Data.TroopArmour > 0) parts.Add($"+{AttributeFormat.Number(Data.TroopArmour, 0)} Rüstung");
        return string.Join(", ", parts);
    }

    /// <summary>The rally spot of a follower: a loose block around the hero, nobody on the hero's own spot.</summary>
    public static (double X, double Z) RallyOffset(int slot, int count)
    {
        var (x, z) = UnitRules.FormationOffset(slot, count);
        return (x * 1.3, z * 1.3 + 1.6);
    }

    /// <summary>A follower farther than this from the hero runs after him (m).</summary>
    public static double RallyNear(int count) => 3.5 + Math.Sqrt(Math.Max(1, count)) * 1.1;

    /// <summary>Numbers in sane bounds; unknown and double orders dropped (SkillDatabase.LoadFromJson).</summary>
    public static LeaderData Checked(LeaderData d, List<string> warnings)
    {
        d ??= new LeaderData();
        static double In(double v, double max) => double.IsFinite(v) ? Math.Clamp(v, 0, max) : 0;
        d.Radius = In(d.Radius, 100);
        d.TroopDamage = In(d.TroopDamage, 500);
        d.TroopArmour = In(d.TroopArmour, 100);
        var list = new List<LeaderOrder>();
        foreach (var o in d.Orders ?? new List<LeaderOrder>())
        {
            if (o?.Id is not (LeaderOrder.Rally or LeaderOrder.Charge or LeaderOrder.Hold) || list.Any(k => k.Id == o.Id))
            {
                warnings.Add($"leader: order \"{o?.Id}\" unknown or double (ignored)");
                continue;
            }
            if (string.IsNullOrWhiteSpace(o.Name)) o.Name = o.Id;
            o.Description ??= "";
            o.Icon ??= "";
            (o.Cooldown, o.Duration, o.Radius, o.Seek) = (In(o.Cooldown, 3600), In(o.Duration, 600), In(o.Radius, 100), In(o.Seek, 60));
            (o.Damage, o.Speed, o.Defence) = (In(o.Damage, 500), In(o.Speed, 200), In(o.Defence, 90));
            list.Add(o);
        }
        d.Orders = list;
        return d;
    }
}
