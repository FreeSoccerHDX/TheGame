using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.16 hero progression: experience and levels, skill trees (stage 38), equipment and abilities (stage 39).</summary>
public static class HeroSkillTests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;
    const string Cap = "item.hide_cap", Vest = "item.hide_vest", Amulet = "item.wolf_tooth_amulet", Charm = "item.lucky_charm";

    public static void Register(Action<string, Action> add)
    {
        add("heroskills 0.16: data – trees, nodes, abilities, equipment items and recipes are consistent", Data);
        add("heroskills 0.16: level curve, skill points and the learn rules (points, level, requirements)", Levels);
        add("heroskills 0.16: the authority checks learning and resetting; skills feed the attributes", Learning);
        add("heroskills 0.16: equipment is checked by the authority and feeds the attributes as its own source", Equipment);
        add("heroskills 0.16: experience from slain enemies; level-up notice; snapshot and mirror", Experience);
        add("heroskills 0.16: Wirbelschlag hits enemies around the hero; cooldown checked by the server", Whirl);
        add("heroskills 0.16: Anführer-Aura and Kampfschrei speed up workers near the hero only", Auras);
        add("heroskills 0.16: heroes.json keeps experience, skills and equipment; old files load", Save);
        add("heroskills 0.16: Arbeitstempo speeds up the hero's building; blows and a finished site give experience", HeroBuild);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static void LoadAll()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        AttributeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "attributes.json")));
        RuneDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "runes.json")));
        EquipmentDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "equipment.json")));
        SkillDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "skills.json")));
    }

    static (GameAuthority A, Sink S, Inventory Inv) Setup()
    {
        LoadAll();
        var sink = new Sink();
        var inv = new Inventory(8);
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes()) { Sink = sink, GroundAt = (x, z) => 2f };
        a.AddPlayer(Me, inv, 10, 10);
        a.SetPlayerId(Me, "player-me");
        return (a, sink, inv);
    }

    static int Slot(Inventory inv, string item) => Enumerable.Range(0, inv.SlotCount).First(i => inv[i].Item == item);

    static void Data()
    {
        LoadAll();
        Assert.True(SkillDatabase.Warnings.Count == 0, "skills.json warnings: " + string.Join("; ", SkillDatabase.Warnings));
        Assert.True(EquipmentDatabase.Warnings.Count == 0, "equipment.json warnings: " + string.Join("; ", EquipmentDatabase.Warnings));
        Assert.Equal(3, SkillDatabase.Trees.Count, "three skill trees (0.36: Führung moved into village research)");
        Assert.True(SkillDatabase.Trees.Select(t => t.Name).SequenceEqual(new[] { "Kämpfer", "Baumeister", "Sammler" }), "German tree names");
        foreach (var n in SkillDatabase.Nodes)
        {
            Assert.True(n.Cost >= 1 && n.Description.Length > 0, $"{n.Id}: cost and description");
            Assert.True(n.Modifiers.Count > 0 || n.Ability != null || n.Intelligence > 0, $"{n.Id}: does something");
            foreach (var m in n.Modifiers) Assert.True(AttributeDatabase.Get(m.Attribute)?.Target == "hero", $"{n.Id}: hero attribute {m.Attribute}");
            foreach (var r in n.Requires) Assert.True(SkillDatabase.Node(r).Row < n.Row, $"{n.Id}: requirement {r} is above it");
        }
        Assert.Equal(2, SkillDatabase.Abilities.Count, "two abilities");
        foreach (var ab in SkillDatabase.Abilities)
            Assert.True(SkillDatabase.Nodes.Count(n => n.Ability == ab.Id) == 1 && ab.Cooldown > 0 && (ab.Key == 1 || ab.Key == 2), $"{ab.Id}: one node, cooldown, key");
        Assert.Equal(3, EquipmentRules.SlotCount, "slots Kopf, Körper, Amulett");
        foreach (var e in EquipmentDatabase.All)
        {
            var item = ItemDatabase.Get(e.Item);
            Assert.True(item != null && item.Category == ItemDef.CategoryEquipment && item.StackSize == 1, $"{e.Item}: equipment item");
            Assert.True(e.Modifiers.All(m => AttributeDatabase.Get(m.Attribute) != null), $"{e.Item}: known attributes");
            bool made = RecipeDatabase.All.Any(r => r.Outputs.Any(o => o.Item == e.Item));
            bool dropped = EnemyDatabase.Data.Kinds.Any(k => k.Loot.Any(l => l.Item == e.Item));
            Assert.True(made || dropped, $"{e.Item}: crafted or dropped");
        }
        Assert.True(AttributeDatabase.Get(HeroStats.WorkSpeed) != null && AttributeDatabase.Get(HeroStats.WorkAura) != null, "new hero attributes");
        Assert.True(AttributeDatabase.Defaults().Any(d => d.Id == HeroStats.WorkSpeed), "built-in schema has them too");
    }

    static void Levels()
    {
        LoadAll();
        Assert.Equal(0, SkillRules.XpToReach(1), "level 1 at 0");
        Assert.Equal(100, SkillRules.XpToReach(2), "level 2 at 100");
        Assert.Equal(225, SkillRules.XpToReach(3), "level 3 at 100 + 125");
        Assert.Equal(1, SkillRules.LevelOf(99), "99 xp");
        Assert.Equal(2, SkillRules.LevelOf(100), "100 xp");
        Assert.Equal(SkillRules.MaxLevel, SkillRules.LevelOf(int.MaxValue / 2), "capped at the max level");
        Assert.Equal(0, SkillRules.XpForNext(SkillRules.MaxLevel), "no next level at the max");
        Assert.Equal(2, SkillRules.PointsAt(3), "one point per level-up");
        var none = new List<string>();
        Assert.Equal(SkillRules.TextNoPoints, SkillRules.CannotLearn(0, none, "fighter.strength"), "no points at level 1");
        Assert.Equal(null, SkillRules.CannotLearn(100, none, "fighter.strength"), "level 2: one point");
        Assert.True(SkillRules.CannotLearn(5000, none, "fighter.whirl").StartsWith("Benötigt: Kraftvolle"), "requirement named");
        Assert.Equal("Benötigt Stufe 5", SkillRules.CannotLearn(SkillRules.XpToReach(4), new List<string> { "fighter.strength", "fighter.whirl" }, "fighter.frenzy"), "min level");
        Assert.Equal(SkillRules.TextKnown, SkillRules.CannotLearn(5000, new List<string> { "fighter.strength" }, "fighter.strength"), "known");
        Assert.Equal(SkillRules.TextUnknown, SkillRules.CannotLearn(5000, none, "nope"), "unknown");
        Assert.True(SkillRules.EffectLines(SkillDatabase.Node("fighter.whirl")).Any(l => l.Contains("Wirbelschlag (Taste 2)")), "ability line");
        Assert.True(SkillRules.Unlocked(new[] { "builder.warcry" }, AbilityDef.WarCry) && !SkillRules.Unlocked(none, AbilityDef.WarCry), "unlocked by its node");
    }

    static void Learning()
    {
        var (a, sink, inv) = Setup();
        a.Handle(Me, new LearnSkillCommand("fighter.strength"));
        Assert.True(a.ProgressOf(Me).Skills.Count == 0 && sink.Events.OfType<NoticeEvent>().Any(n => n.Text == SkillRules.TextNoPoints), "no points: refused");
        a.Handle(Me, new DebugHeroXpCommand(500));
        Assert.Equal(0, a.ProgressOf(Me).Xp, "debug experience needs AllowDebugCommands");
        a.AllowDebugCommands = true;
        a.Handle(Me, new DebugHeroXpCommand(SkillRules.XpToReach(4)));
        Assert.True(a.ProgressOf(Me).Level == 4 && a.ProgressOf(Me).Points == 3, "level 4, three points");
        a.Handle(Me, new LearnSkillCommand("fighter.whirl"));
        Assert.True(!a.ProgressOf(Me).Has("fighter.whirl"), "requirement missing: refused");
        a.Handle(Me, new LearnSkillCommand("fighter.strength"));
        a.Handle(Me, new LearnSkillCommand("fighter.whirl"));
        Assert.True(a.ProgressOf(Me).Skills.SequenceEqual(new[] { "fighter.strength", "fighter.whirl" }) && a.ProgressOf(Me).Points == 0, "learned, points spent");
        Assert.Near(11, a.HeroDamage(Me, 10), 1e-5, "Kraftvolle Schläge +10 %");
        var v = a.HeroValue(Me, HeroStats.Damage, 10);
        Assert.True(v.Contributions.Any(c => c.Kind == SourceKind.Skill && c.SourceName == "Skill: Kraftvolle Schläge"), "explained as a skill");
        var ev = sink.Events.OfType<HeroProgressEvent>().Last();
        Assert.True(ev.NetId == Me && ev.Progress.Skills.Contains("fighter.whirl") && Math.Abs(ev.Totals[HeroStats.Damage] - CombatRules.FistDamage * 1.1) < 1e-6, "event with skills and totals");
        // The client computes the same totals from the event's data.
        var local = HeroStats.Totals(a.Tech.Of(Team), a.RunesOf(Me).Slots, CombatRules.FistDamage, SkillRules.Sources(ev.Progress.Skills, ev.Progress.Equipment));
        Assert.True(local.All(kv => Math.Abs(kv.Value - ev.Totals[kv.Key]) < 1e-9), "client totals = server totals");
        // Reset costs 40 Nahrung from the stockpile.
        a.Handle(Me, new ResetSkillsCommand());
        Assert.True(a.ProgressOf(Me).Skills.Count == 2 && sink.Events.OfType<NoticeEvent>().Last().Text.StartsWith(SkillRules.TextResetCost), "reset without food: refused");
        a.Village.Add(Team, VillageRules.Food, 50);
        a.Handle(Me, new ResetSkillsCommand());
        Assert.True(a.ProgressOf(Me).Skills.Count == 0 && a.ProgressOf(Me).Points == 3 && a.Village.Count(Team, VillageRules.Food) == 10, "reset: points back, 40 Nahrung paid");
        a.Handle(Me, new DebugHeroXpCommand(-1));
        Assert.True(a.ProgressOf(Me).Xp == 0 && a.ProgressOf(Me).Level == 1, "debug: back to a fresh hero");
    }

    static void Equipment()
    {
        var (a, sink, inv) = Setup();
        inv.Add("item.wood", 3);
        a.Handle(Me, new EquipCommand(Slot(inv, "item.wood")));
        Assert.True(a.ProgressOf(Me).Equipment.All(e => e == null) && sink.Events.OfType<NoticeEvent>().Any(n => n.Text == EquipmentRules.TextNotEquipment), "wood is no equipment");
        inv.Add(Cap, 1);
        inv.Add(Vest, 1);
        inv.Add(Amulet, 1);
        inv.Add(Charm, 1);
        a.Handle(Me, new EquipCommand(Slot(inv, Cap)));
        a.Handle(Me, new EquipCommand(Slot(inv, Vest)));
        a.Handle(Me, new EquipCommand(Slot(inv, Amulet)));
        var g = a.ProgressOf(Me);
        Assert.True(g.Equipment.SequenceEqual(new[] { Cap, Vest, Amulet }) && inv.Count(Cap) == 0 && inv.Count(Vest) == 0, "worn in their slots");
        Assert.Near(18, a.HeroValue(Me, HeroStats.Armor).Total, 1e-9, "armour 6 + 12");
        Assert.Near(110, a.HeroValue(Me, HeroStats.Health).Total, 1e-9, "Fellwams +10 Leben");
        Assert.Near(11.2, a.HeroDamage(Me, 10), 1e-5, "amulet +12 %");
        Assert.True(a.HeroValue(Me, HeroStats.Armor).Contributions.Any(c => c.Kind == SourceKind.Equipment && c.SourceName == "Fellkappe (Kopf)"), "explained as equipment");
        // Swap: the charm replaces the amulet, which goes back into the inventory.
        a.Handle(Me, new EquipCommand(Slot(inv, Charm)));
        Assert.True(g.EquippedIn(2) == Charm && inv.Count(Amulet) == 1 && inv.Count(Charm) == 0, "swap");
        Assert.Near(1.1, a.HeroWorkFactor(Me), 1e-9, "Glücksbringer +10 % Arbeitstempo");
        a.Handle(Me, new UnequipCommand(0));
        Assert.True(g.EquippedIn(0) == null && inv.Count(Cap) == 1, "taken off");
        a.Handle(Me, new UnequipCommand(0));
        Assert.Equal(1, inv.Count(Cap), "empty slot: nothing happens");
        a.Handle(Me, new UnequipCommand(7));
        // Inventory full: taking off is refused.
        for (int i = 0; i < inv.SlotCount; i++) if (inv[i].IsEmpty) inv.Add("item.stone", ItemDatabase.StackSizeOf("item.stone"));
        while (inv.SpaceFor("item.stone") > 0) inv.Add("item.stone", 1);
        a.Handle(Me, new UnequipCommand(1));
        Assert.Equal(Vest, g.EquippedIn(1), "inventory full: stays worn");
        // Defeat keeps the worn items (they are not in the inventory).
        Assert.True(sink.Events.OfType<HeroProgressEvent>().Last().Progress.Equipment[1] == Vest, "event carries the equipment");
    }

    static void Experience()
    {
        var (a, sink, inv) = Setup();
        long wolf = a.SpawnEnemy(CombatRules.Wolf, 12, 10, 12, 10);
        Assert.True(a.DebugKillEnemy(wolf, Me), "wolf slain");
        Assert.Equal(12, a.ProgressOf(Me).Xp, "12 xp for a wolf");
        Assert.False(sink.Events.OfType<NoticeEvent>().Any(n => n.Text == CombatRules.TextWorkerKilled), "a slain enemy is no killed worker (0.16 fix)");
        a.Tick(0.05);
        Assert.True(sink.Events.OfType<HeroProgressEvent>().Any(e => e.Progress.Xp == 12), "progress goes out with the next tick");
        long bandit = a.SpawnEnemy(CombatRules.Bandit, 12, 10, 12, 10);
        a.DebugKillEnemy(bandit, 0);
        Assert.Equal(12, a.ProgressOf(Me).Xp, "no hero: no experience");
        a.GainXp(Me, 100);
        Assert.Equal(2, a.ProgressOf(Me).Level, "level 2");
        Assert.True(sink.Events.OfType<NoticeEvent>().Any(n => n.Text.StartsWith("Stufe 2 erreicht – 1 Skillpunkt frei")), "level-up notice");
        var snap = a.Snapshot();
        Assert.Equal(112, snap.HeroProgress.Single(h => h.NetId == Me).Progress.Xp, "snapshot");
        var mirror = new ClientMirror(new WorldChanges(5), new PileStore(), new Inventory(8), Me, _ => { });
        mirror.ApplySnapshot(snap);
        Assert.Equal(2, mirror.Progress.Level, "mirror from the snapshot");
        mirror.Deliver(new HeroProgressEvent(Me, new HeroProgressData { Xp = 300, Skills = new List<string> { "builder.hands" } }, new Dictionary<string, double>()));
        Assert.True(mirror.Progress.Xp == 300 && mirror.Progress.Has("builder.hands"), "mirror from the event");
        mirror.Deliver(new HeroProgressEvent(Me + 1, new HeroProgressData { Xp = 5 }, null));
        Assert.Equal(300, mirror.Progress.Xp, "events of other heroes ignored");
    }

    static void Whirl()
    {
        var (a, sink, inv) = Setup();
        a.AllowDebugCommands = true;
        long near = a.SpawnEnemy(CombatRules.Wolf, 11.5, 10, 11.5, 10);
        long far = a.SpawnEnemy(CombatRules.Wolf, 20, 10, 20, 10);
        a.Handle(Me, new UseAbilityCommand(AbilityDef.Whirl));
        Assert.True(a.Units.Get(near).Damage == 0 && sink.Events.OfType<NoticeEvent>().Last().Text == SkillRules.TextAbilityLocked, "locked without the skill");
        a.Handle(Me, new DebugHeroXpCommand(SkillRules.XpToReach(4)));
        a.Handle(Me, new LearnSkillCommand("fighter.strength"));
        a.Handle(Me, new LearnSkillCommand("fighter.whirl"));
        a.Handle(Me, new UseAbilityCommand(AbilityDef.Whirl));
        float expected = CombatRules.FistDamage * 1.1f * 1.5f;
        Assert.Near(expected, a.Units.Get(near).Damage, 1e-4, "near wolf takes 150 % of the hero's damage");
        Assert.Near(0, a.Units.Get(far).Damage, 1e-9, "far wolf untouched");
        Assert.True(sink.Events.OfType<HeroAbilityEvent>().Last().Hits == 1, "event with one hit");
        Assert.Near(15, a.AbilityCooldown(Me, AbilityDef.Whirl), 1e-9, "cooldown 15 s");
        var pe = sink.Events.OfType<HeroProgressEvent>().Last();
        Assert.True(pe.Progress.Cooldowns[AbilityDef.Whirl] > 14.9, "cooldown sent to the owner");
        a.Handle(Me, new UseAbilityCommand(AbilityDef.Whirl));
        Assert.Near(expected, a.Units.Get(near).Damage, 1e-4, "on cooldown: no second hit");
        Assert.True(sink.Events.OfType<NoticeEvent>().Last().Text.Contains(SkillRules.TextAbilityCooldown), "cooldown notice");
        a.Changes.Now += 15.1;
        a.Handle(Me, new UseAbilityCommand(AbilityDef.Whirl));
        Assert.Near(expected * 2, a.Units.Get(near).Damage, 1e-4, "ready again");
    }

    static void Auras()
    {
        var (a, sink, inv) = Setup();
        a.AllowDebugCommands = true;
        var worker = new Unit { Id = 77, Team = Team, Kind = UnitRules.Worker, X = 15, Z = 10 };
        var farWorker = new Unit { Id = 78, Team = Team, Kind = UnitRules.Worker, X = 40, Z = 10 };
        a.Tick(0.6);
        Assert.Near(1, a.WorkAuraFactor(worker), 1e-9, "no skills: no aura");
        a.Handle(Me, new DebugHeroXpCommand(SkillRules.XpToReach(6)));
        foreach (var n in new[] { "builder.hands", "builder.foreman", "builder.warcry" }) a.Handle(Me, new LearnSkillCommand(n));
        Assert.True(a.ProgressOf(Me).Skills.Count == 3, "three builder skills");
        Assert.Near(1.25, a.HeroWorkFactor(Me), 1e-9, "Geschickte Hände +25 % Arbeitstempo");
        a.Tick(0.6);
        Assert.Near(1.10, a.WorkAuraFactor(worker), 1e-9, "Vorarbeiter: +10 % within 12 m");
        Assert.Near(1, a.WorkAuraFactor(farWorker), 1e-9, "not at 30 m");
        Assert.Near(1, a.WorkAuraAt(Team + 1, 15, 10), 1e-9, "not for another team");
        a.Units.Add(worker);
        a.Handle(Me, new UseAbilityCommand(AbilityDef.WarCry));
        Assert.True(a.WarCryActive(Me) && sink.Events.OfType<HeroAbilityEvent>().Last().Hits == 1, "Kampfschrei: one worker cheered");
        Assert.Near(1.40, a.WorkAuraFactor(worker), 1e-9, "Kampfschrei: aura + 30 %");
        Assert.True(sink.Events.OfType<HeroProgressEvent>().Last().Progress.Active[AbilityDef.WarCry] > 29, "active time sent");
        a.Units.Remove(worker.Id); // keep the unit out of the simulation below
        a.Changes.Now += 31;
        a.Tick(0.6);
        Assert.True(!a.WarCryActive(Me), "Kampfschrei over after 30 s");
        Assert.Near(1.10, a.WorkAuraFactor(worker), 1e-9, "back to the aura");
    }

    static void HeroBuild()
    {
        LoadAll();
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var sink = new Sink();
        var inv = new Inventory(24);
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = sink, GroundAt = (x, z) => 2f, ConstructionSites = _ => true, AllowDebugCommands = true,
        };
        a.AddPlayer(Me, inv, 10, 10);
        inv.Add("item.wood", 30);
        a.Handle(Me, new PlaceBuildingCommand(VillageRules.Storehouse, 12, 12, 0));
        var site = a.Buildings.All.Single(b => b.Def == VillageRules.Storehouse);
        a.UpdatePosition(Me, 11, 13, false);
        a.Handle(Me, new DebugHeroXpCommand(SkillRules.XpToReach(2)));
        a.Handle(Me, new LearnSkillCommand("builder.hands"));
        int xp = a.ProgressOf(Me).Xp;
        a.Handle(Me, new HeroBuildCommand(site.Id));
        Assert.Near(VillageRules.HeroWorkPerCycle * 1.25, site.Construction.Value, 1e-5, "Geschickte Hände: +25 % per blow");
        Assert.Equal(xp + 1, a.ProgressOf(Me).Xp, "one experience per blow");
        for (int i = 0; i < 40 && site.Construction != null; i++)
        {
            a.Changes.Now += 1.0;
            a.Handle(Me, new HeroBuildCommand(site.Id));
        }
        Assert.True(site.Construction == null, "finished by the hero");
        int blows = a.ProgressOf(Me).Xp - xp - 15;
        Assert.True(blows > 1 && blows < 20, $"blows plus 15 for the finished site ({a.ProgressOf(Me).Xp - xp})");
    }

    static void Save()
    {
        LoadAll();
        var store = new HeroStore();
        var g = store.ProgressOf("p1");
        g.AddXp(250);
        g.Learn("gatherer.axe");
        g.SetEquipment(0, Cap);
        store.ProgressOf("p2"); // empty: not saved
        store.RunesOf("p3").Set(new[] { "item.rune_strength" });
        string folder = Program.NewTempFolder("heroprogress");
        store.Save(folder);
        var back = new HeroStore();
        back.Load(folder);
        var b = back.ProgressOf("p1");
        Assert.True(back.LastError == null && b.Xp == 250 && b.Has("gatherer.axe") && b.EquippedIn(0) == Cap, "round trip");
        Assert.Equal(2, back.ToData().Count, "p1 and p3 saved, empty p2 not");
        Assert.True(back.ProgressOf("p3").IsEmpty && back.RunesOf("p3")[0] == "item.rune_strength", "rune-only hero");
        // A 0.16 file of stage 36 (runes only) loads with empty progress.
        string old = Program.NewTempFolder("heroesold");
        File.WriteAllText(Path.Combine(old, HeroStore.FileName), "[{\"playerId\":\"p9\",\"runes\":[\"item.rune_haste\",null,null]}]");
        var o = new HeroStore();
        o.Load(old);
        Assert.True(o.LastError == null && o.ProgressOf("p9").IsEmpty && o.RunesOf("p9")[0] == "item.rune_haste", "old file");
    }
}
