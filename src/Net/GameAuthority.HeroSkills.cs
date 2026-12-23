using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.16 hero progression (roadmap stages 38-39). The authority keeps every hero's experience, learned skill nodes
// and worn equipment in Heroes (HeroStore.ProgressOf, by stable player id, saved with the rune slots in
// entities/heroes.json) and validates LearnSkillCommand / ResetSkillsCommand / EquipCommand / UnequipCommand /
// UseAbilityCommand; clients never send values. Experience comes from slain enemies (KillUnit), hammer blows on
// sites, repairs and upgrades (HeroBuild), finished cycles of hero work (TickHeroWork) and finished research
// (TickTech, every hero of the team). Skills and equipment feed the hero's attributes as sources of the modifier
// pipeline (HeroExtraSources, GameAuthority.Runes.cs). "Arbeitstempo" speeds up the hero's building and work,
// "Anführer-Aura" and the Kampfschrei ability speed up the team's workers near the hero (WorkAuraFactor: gathering,
// building, production buildings); Wirbelschlag hits every enemy around the hero. The owner gets HeroProgressEvent.
public sealed partial class GameAuthority
{
    /// <summary>Radius of the "Anführer-Aura" around the hero (m; 0.45: data/skills.json "leader").</summary>
    public static double WorkAuraRadius => LeaderRules.Data.Radius;
    const double WorkAuraInterval = 0.5;

    readonly record struct WorkAura(int Team, double X, double Z, double R2, double Factor);

    readonly Dictionary<(int NetId, string Ability), double> _abilityReady = new();
    readonly Dictionary<int, double> _warCryUntil = new();
    readonly HashSet<int> _progressDirty = new();
    readonly List<WorkAura> _workAuras = new();
    double _workAuraTimer;

    /// <summary>A hero's progress changed (net id); the owner of the world logs and saves.</summary>
    public event Action<int> HeroProgressChanged;
    /// <summary>A hero used an ability (net id, ability, hits).</summary>
    public event Action<int, string, int> AbilityUsed;

    /// <summary>Experience, skills and equipment of a hero (live object of the store).</summary>
    public HeroProgress ProgressOf(int netId) => (Heroes ??= new HeroStore()).ProgressOf(HeroKey(netId));

    /// <summary>Sources of learned skills and worn equipment (HeroExtraSources).</summary>
    IEnumerable<ModifierSource> HeroProgressSources(int netId) => SkillRules.Sources(ProgressOf(netId));

    /// <summary>"Arbeitstempo" of a hero as a factor (1 = base).</summary>
    public double HeroWorkFactor(int netId) => Math.Clamp(HeroFactor(netId, HeroStats.WorkSpeed), 0.1, 10);

    /// <summary>Seconds until an ability of a hero is ready again (0 = ready).</summary>
    public double AbilityCooldown(int netId, string ability) =>
        _abilityReady.TryGetValue((netId, ability), out double t) ? Math.Max(0, t - Changes.Now) : 0;

    /// <summary>True while a hero's Kampfschrei works.</summary>
    public bool WarCryActive(int netId) => _warCryUntil.TryGetValue(netId, out double t) && t > Changes.Now;

    // ---------------------------------------------------------------- experience

    /// <summary>Gives a connected hero experience; a level-up is announced at once, everything else goes out with the next tick.</summary>
    public void GainXp(int netId, int amount)
    {
        if (amount <= 0 || !_players.ContainsKey(netId)) return;
        var g = ProgressOf(netId);
        if (g.Level >= SkillRules.MaxLevel) return;
        int levels = g.AddXp(amount);
        if (levels > 0)
        {
            Sink?.Send(netId, new NoticeEvent(Plural.Text(g.Points, "Stufe {1} erreicht – {0} Skillpunkt frei (Taste {2})", "Stufe {1} erreicht – {0} Skillpunkte frei (Taste {2})", g.Level, "{key:toggle_inventory}"), false));
            SendProgress(netId);
        }
        else _progressDirty.Add(netId);
    }

    /// <summary>Experience for every connected hero of a team (finished research).</summary>
    void GainTeamXp(int team, int amount)
    {
        foreach (int id in _players.Keys.ToList())
            if (TeamOf(id) == team) GainXp(id, amount);
    }

    // ---------------------------------------------------------------- commands

    bool HandleHeroSkills(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case LearnSkillCommand c:
                LearnSkill(netId, c.Node);
                return true;
            case ResetSkillsCommand:
                ResetSkills(netId);
                return true;
            case EquipCommand c:
                Equip(netId, p, c.InventorySlot);
                return true;
            case UnequipCommand c:
                Unequip(netId, p, c.Slot);
                return true;
            case UseAbilityCommand c:
                UseAbility(netId, p, c.Ability);
                return true;
            case HeroOrderCommand c: // 0.45 (GameAuthority.HeroLeader45.cs)
                HeroOrder(netId, p, c.Order);
                return true;
            case DebugHeroXpCommand c:
                if (AllowDebugCommands) DebugHeroXp(netId, c.Amount);
                return true;
            default:
                return false;
        }
    }

    void LearnSkill(int netId, string node)
    {
        var g = ProgressOf(netId);
        string why = SkillRules.CannotLearn(g.Xp, g.Skills.ToList(), node);
        if (why != null)
        {
            Sink?.Send(netId, new NoticeEvent(why, true));
            SendProgress(netId);
            return;
        }
        g.Learn(node);
        SendProgress(netId);
        SendRunes(netId); // the totals of the rune window follow
        Sink?.Send(netId, new NoticeEvent($"{SkillRules.TextLearned}: {SkillDatabase.Node(node)?.Name}", false));
    }

    void ResetSkills(int netId)
    {
        var g = ProgressOf(netId);
        if (g.Skills.Count == 0)
        {
            Sink?.Send(netId, new NoticeEvent(SkillRules.TextResetNothing, true));
            return;
        }
        if (!VillageTrySpend(TeamOf(netId), SkillDatabase.Data.ResetCost))
        {
            Sink?.Send(netId, new NoticeEvent($"{SkillRules.TextResetCost}: {SkillRules.ResetCostText()}", true));
            return;
        }
        g.ResetSkills();
        _warCryUntil.Remove(netId);
        SendProgress(netId);
        SendRunes(netId);
        Sink?.Send(netId, new NoticeEvent(SkillRules.TextReset, false));
    }

    void Equip(int netId, Player p, int invSlot)
    {
        var stack = p.Inventory[invSlot];
        int slot = stack.IsEmpty ? -1 : EquipmentRules.SlotOf(stack.Item);
        if (slot < 0)
        {
            Sink?.Send(netId, new NoticeEvent(EquipmentRules.TextNotEquipment, true));
            SendProgress(netId);
            return;
        }
        var g = ProgressOf(netId);
        string old = g.EquippedIn(slot);
        if (old == stack.Item) return;
        if (old != null && stack.Count > 1 && p.Inventory.SpaceFor(old) < 1)
        {
            Sink?.Send(netId, new NoticeEvent(TextInventoryFull, true));
            return;
        }
        string item = stack.Item;
        p.Inventory.TakeOne(invSlot);
        if (old != null) p.Inventory.Add(old, 1);
        g.SetEquipment(slot, item);
        SyncInventory(netId, p);
        SendProgress(netId);
        SendRunes(netId);
        Sink?.Send(netId, new NoticeEvent($"{EquipmentRules.TextEquipped}: {ItemDatabase.NameOf(item)}", false));
        Sink?.Send(netId, new HeroGearEvent(GearChange.On, item));
    }

    void Unequip(int netId, Player p, int slot)
    {
        var g = ProgressOf(netId);
        string item = g.EquippedIn(slot);
        if (item == null) return;
        if (p.Inventory.SpaceFor(item) < 1)
        {
            Sink?.Send(netId, new NoticeEvent(EquipmentRules.TextInventoryFull, true));
            return;
        }
        p.Inventory.Add(item, 1);
        g.SetEquipment(slot, null);
        SyncInventory(netId, p);
        SendProgress(netId);
        SendRunes(netId);
        Sink?.Send(netId, new NoticeEvent($"{EquipmentRules.TextRemoved}: {ItemDatabase.NameOf(item)}", false));
        Sink?.Send(netId, new HeroGearEvent(GearChange.Off, item));
    }

    void UseAbility(int netId, Player p, string id)
    {
        var a = SkillDatabase.Ability(id);
        var g = ProgressOf(netId);
        if (a == null || !SkillRules.Unlocked(g.Skills, a.Id))
        {
            Sink?.Send(netId, new NoticeEvent(SkillRules.TextAbilityLocked, true));
            return;
        }
        if (p.Vitals.Health <= 0 || HeroIsDown(netId) || p.Swimming) // 0.40: say why (silent before)
        {
            Sink?.Send(netId, new NoticeEvent($"{a.Name}: {(p.Swimming && p.Vitals.Health > 0 ? SkillRules.TextAbilitySwimming : SkillRules.TextAbilityDown)}", true));
            return;
        }
        double now = Changes.Now, left = AbilityCooldown(netId, a.Id);
        if (left > 1e-6)
        {
            Sink?.Send(netId, new NoticeEvent($"{a.Name}: {SkillRules.TextAbilityCooldown} ({Math.Ceiling(left):0} s)", true));
            SendProgress(netId);
            return;
        }
        int hits = 0;
        if (a.Id == AbilityDef.Whirl)
        {
            var weapon = CombatRules.HeroWeapon(p.Inventory);
            float damage = (float)(HeroDamage(netId, weapon.Damage) * Math.Max(0, a.Value));
            var targets = Units.All.Where(u => CombatRules.IsHostile(u) && !FlightRules.Flies(u) && Distance(p, u.X, u.Z) <= a.Radius + CombatRules.RadiusOf(u)).ToList();
            if (targets.Count == 0) // 0.40: nobody there: nothing is used up (before: the cooldown ran for nothing)
            {
                Sink?.Send(netId, new NoticeEvent($"{a.Name}: {SkillRules.TextAbilityNoEnemy}", true));
                return;
            }
            foreach (var u in targets)
            {
                Provoke(u, 0, netId, p.X, p.Z);
                HurtUnit(u, damage, 0, netId);
                hits++;
            }
        }
        else if (a.Id == AbilityDef.WarCry)
        {
            _warCryUntil[netId] = now + a.Duration;
            int team = TeamOf(netId);
            double r2 = a.Radius * a.Radius;
            foreach (var u in Units.All)
                if (u.Team == team && u.Kind == UnitRules.Worker && (u.X - p.X) * (u.X - p.X) + (u.Z - p.Z) * (u.Z - p.Z) <= r2) hits++;
            RebuildWorkAuras();
        }
        _abilityReady[(netId, a.Id)] = now + a.Cooldown;
        string text = a.Id == AbilityDef.Whirl ? $"{a.Name}: {hits} Gegner getroffen"
            : hits == 0 && a.HeroDamage > 0 ? $"{a.Name}: {AttributeFormat.Number(a.Duration, 0)} s lang {AttributeFormat.Number(a.HeroDamage, 0)} % mehr Schaden" // 0.40: no workers here (caves)
            : hits == 0 ? $"{a.Name}: {AttributeFormat.Number(a.Duration, 0)} s lang arbeiten Arbeiter in deiner Nähe schneller (gerade ist keiner da)"
            : $"{a.Name}: {hits} Arbeiter in der Nähe arbeiten {AttributeFormat.Number(a.Duration, 0)} s lang schneller";
        Sink?.Send(netId, new NoticeEvent(text, false));
        Sink?.Broadcast(new HeroAbilityEvent(netId, a.Id, p.X, p.Z, hits));
        AbilityUsed?.Invoke(netId, a.Id, hits);
        SendProgress(netId);
    }

    /// <summary>0.40: damage of the hero while his Kampfschrei works (data/skills.json "heroDamage").</summary>
    double CryDamageFactor(int netId) => WarCryActive(netId) ? 1 + Math.Max(0, SkillDatabase.Ability(AbilityDef.WarCry)?.HeroDamage ?? 0) / 100 : 1;

    void DebugHeroXp(int netId, int amount)
    {
        if (amount >= 0)
        {
            GainXp(netId, amount);
            SendProgress(netId);
            return;
        }
        // Negative: back to a fresh hero (tests): no experience, no skills, cooldowns cleared; equipment stays.
        var g = ProgressOf(netId);
        g.Set(new HeroProgressData { Equipment = g.Equipment.ToList() });
        foreach (var key in _abilityReady.Keys.Where(k => k.NetId == netId).ToList()) _abilityReady.Remove(key);
        _warCryUntil.Remove(netId);
        RebuildWorkAuras();
        SendProgress(netId);
        SendRunes(netId);
    }

    /// <summary>Sends the hero's progress (with cooldowns and totals) to its owner and raises <see cref="HeroProgressChanged"/>.</summary>
    public void SendProgress(int netId)
    {
        _progressDirty.Remove(netId);
        if (!_players.ContainsKey(netId)) return;
        Sink?.Send(netId, new HeroProgressEvent(netId, ProgressData(netId), HeroTotals(netId)));
        HeroProgressChanged?.Invoke(netId);
    }

    HeroProgressData ProgressData(int netId)
    {
        var cooldowns = new Dictionary<string, double>();
        var active = new Dictionary<string, double>();
        foreach (var a in SkillDatabase.Abilities)
        {
            double left = AbilityCooldown(netId, a.Id);
            if (left > 1e-6) cooldowns[a.Id] = Math.Round(left, 2);
        }
        if (_warCryUntil.TryGetValue(netId, out double until) && until > Changes.Now) active[AbilityDef.WarCry] = Math.Round(until - Changes.Now, 2);
        AddLeaderProgress(netId, cooldowns, active); // 0.45
        return ProgressOf(netId).ToData(cooldowns, active);
    }

    void AddHeroProgress(WorldSnapshot snapshot) =>
        snapshot.HeroProgress = _players.Keys.OrderBy(id => id).Select(id => new HeroProgressEntry(id, ProgressData(id))).ToList();

    // ---------------------------------------------------------------- tick and worker aura

    /// <summary>Every tick: pending progress goes out; the work auras follow the heroes twice a second.</summary>
    void TickHeroSkills(double dt)
    {
        if (_progressDirty.Count > 0)
            foreach (int id in _progressDirty.ToList()) SendProgress(id);
        _workAuraTimer += dt;
        if (_workAuraTimer < WorkAuraInterval) return;
        _workAuraTimer = 0;
        RebuildWorkAuras();
        TickLeaders(); // 0.45
    }

    void RebuildWorkAuras()
    {
        _workAuras.Clear();
        double now = Changes.Now;
        var cry = SkillDatabase.Ability(AbilityDef.WarCry);
        foreach (var (netId, p) in _players)
        {
            if (!HeroLeads(netId, p)) continue; // 0.45: not while down or in a cave
            bool crying = cry != null && _warCryUntil.TryGetValue(netId, out double until) && until > now;
            double aura = Math.Max(0, HeroValue(netId, HeroStats.WorkAura).Total);
            int team = TeamOf(netId);
            if (aura > 1e-9) _workAuras.Add(new WorkAura(team, p.X, p.Z, WorkAuraRadius * WorkAuraRadius, 1 + aura / 100.0));
            if (crying) _workAuras.Add(new WorkAura(team, p.X, p.Z, cry.Radius * cry.Radius, 1 + (aura + cry.Value) / 100.0));
        }
        foreach (int id in _warCryUntil.Where(kv => kv.Value <= now).Select(kv => kv.Key).ToList())
        {
            _warCryUntil.Remove(id);
            _progressDirty.Add(id);
        }
    }

    /// <summary>Work speed factor of the strongest hero aura (Anführer-Aura, Kampfschrei) over a point of a team (1 = none).</summary>
    public double WorkAuraAt(int team, double x, double z)
    {
        if (_workAuras.Count == 0) return 1.0;
        double best = 1.0;
        foreach (var a in _workAuras)
        {
            if (a.Team != team || a.Factor <= best) continue;
            double dx = x - a.X, dz = z - a.Z;
            if (dx * dx + dz * dz <= a.R2) best = a.Factor;
        }
        return best;
    }

    /// <summary>Work speed factor of a worker from hero auras (gathering, building; 1 = none). Cheap without auras.</summary>
    public double WorkAuraFactor(Unit u) => _workAuras.Count == 0 || u == null || u.Kind != UnitRules.Worker ? 1.0 : WorkAuraAt(u.Team, u.X, u.Z);

    /// <summary>Work speed factor of a production building from hero auras over its centre (1 = none).</summary>
    double WorkAuraOf(Building b)
    {
        if (_workAuras.Count == 0 || b == null) return 1.0;
        var f = b.GetFootprint();
        return WorkAuraAt(VillageRules.TeamOf(b), f.CenterX, f.CenterZ);
    }
}
