using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.16 attribute schema, modifier pipeline (stage 35) and runes (stage 36).</summary>
public static class RuneTests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;
    const string Strength = "item.rune_strength", Haste = "item.rune_haste", Life = "item.rune_life", StoneRune = "item.rune_stone",
        Fury = "item.rune_fury", Berserker = "item.rune_berserker", Wild = "item.rune_wild";

    public static void Register(Action<string, Action> add)
    {
        add("modifiers 0.16: the contract examples of concept 11.3 (170, 144, 154, 110, 240, 60, 100)", ContractExamples);
        add("modifiers 0.16: percent floor, caps, rounding, order of the sources does not matter", FloorCapsOrder);
        add("modifiers 0.16: research is one source per tech and gives the same numbers as before", ResearchSource);
        add("runes 0.16: data – rune items, attributes and stacking rules are consistent", RuneData);
        add("runes 0.16: stacking – diminishing, limited, highest in a shared group", Stacking);
        add("runes 0.16: socketing is checked by the authority; slots, inventory, events and snapshot", Socketing);
        add("runes 0.16: the hero's damage, strikes, swings and damage taken follow the attributes", HeroEffects);
        add("runes 0.16: loot rolls by tier and enemy drops are deterministic; heroes.json round trip", LootAndSave);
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
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
        AttributeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "attributes.json")));
        RuneDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "runes.json")));
    }

    static ModifierSource Src(string id, string op, double value, int priority = 0) => new()
    {
        Id = id, Name = id, Stacking = StackRule.Unlimited,
        Modifiers = new List<AttributeModifier> { new() { Attribute = "x", Op = op, Value = value, Priority = priority } },
    };

    static double Eval(params ModifierSource[] s) => ModifierPipeline.Evaluate(new AttributeDef { Id = "x", Base = 100 }, null, s).Total;

    static void ContractExamples()
    {
        Assert.Near(170, Eval(Src("a", "percent", 20), Src("b", "percent", 50)), 1e-9, "two percent bonuses");
        Assert.Near(144, Eval(Src("a", "flat", 20), Src("b", "percent", 20)), 1e-9, "flat before percent");
        Assert.Near(154, Eval(Src("a", "flat", 20), Src("b", "percent", 20), Src("c", "extra", 10)), 1e-9, "additive extra");
        Assert.Near(110, Eval(Src("a", "percent", 30), Src("b", "percent", -20)), 1e-9, "bonus and malus");
        Assert.Near(240, Eval(Src("a", "percent", 20), Src("b", "multiply", 2)), 1e-9, "special multiplier");
        Assert.Near(60, Eval(Src("a", "override_base", 50), Src("b", "percent", 20)), 1e-9, "override base");
        Assert.Near(100, Eval(Src("a", "percent", 20), Src("b", "multiply", 2), Src("c", "override_final", 100)), 1e-9, "override final");
        var v = ModifierPipeline.Evaluate(new AttributeDef { Id = "x", Name = "X", Base = 100 }, null, new[] { Src("a", "flat", 20), Src("b", "percent", 20) });
        var lines = v.Explain();
        Assert.True(lines[0].Contains("Grundwert") && lines.Any(l => l.Contains("+20 %")) && lines.Last().Contains("144"), "explanation: " + string.Join(" | ", lines));
        Assert.Equal(2, ModifierPipeline.ContractVersion, "Regelvertrag 2.0");
    }

    static void FloorCapsOrder()
    {
        Assert.Near(10, Eval(Src("a", "percent", -200)), 1e-9, "percent sum stops at -90 %");
        var capped = new AttributeDef { Id = "x", Base = 100, Max = 150 };
        Assert.Near(150, ModifierPipeline.Evaluate(capped, null, new[] { Src("a", "percent", 100) }).Total, 1e-9, "cap");
        Assert.Near(160, ModifierPipeline.Evaluate(capped, null, new[] { Src("a", "percent", 100), Src("b", "extra", 30), Src("c", "extra_free", 10) }).Total, 1e-9, "capped extra, free extra after the cap");
        var whole = new AttributeDef { Id = "x", Base = 10, Integer = true };
        Assert.Near(12, ModifierPipeline.Evaluate(whole, null, new[] { Src("a", "percent", 15) }).Total, 1e-9, "integer rounding 11.5 -> 12");
        var list = new[] { Src("b", "multiply", 1.1), Src("a", "multiply", 1.3), Src("c", "percent", 7), Src("d", "flat", 3) };
        double one = Eval(list), two = Eval(list.Reverse().ToArray());
        Assert.True(one == two, $"same result in any order ({one} vs {two})");
        Assert.Near(50, Eval(Src("a", "override_base", 70, 1), Src("b", "override_base", 50, 2)), 1e-9, "higher priority override wins");
    }

    static void ResearchSource()
    {
        LoadAll();
        var team = new TechTeamData { Team = Team };
        var store = new TechStore();
        foreach (var t in TechDatabase.All.Where(t => t.Effects.Any(e => e.Modifier == TechRules.KeyHeroDamage)).Take(2)) store.Team(Team).Researched.Add(t.Id);
        store.Raise(Team);
        Assert.True(store.Of(Team).Researched.Count == 2, "two hero damage techs in the data");
        var def = AttributeDatabase.Get(HeroStats.Damage);
        var sources = ModifierPipeline.TechSources(def, store.Of(Team));
        Assert.Equal(2, sources.Count, "one source per tech");
        Assert.True(sources.All(s => s.Kind == SourceKind.Research && s.Name.StartsWith("Forschung: ")), "named research sources");
        double before = 7 * TechRules.Factor(store.Modifier(Team, TechRules.KeyHeroDamage));
        Assert.Near(before, HeroStats.Evaluate(HeroStats.Damage, store.Of(Team), null, 7).Total, 1e-9, "same as ModifierFactor");
        // Worker attributes read the research the same way (carry: flat).
        store.Team(Team).Researched.AddRange(TechDatabase.All.Where(t => t.Effects.Any(e => e.Modifier == TechRules.KeyCarry)).Select(t => t.Id));
        store.Raise(Team);
        var carry = ModifierPipeline.Evaluate(AttributeDatabase.Get("worker.carry"), null, ModifierPipeline.TechSources(AttributeDatabase.Get("worker.carry"), store.Of(Team)));
        Assert.Near(UnitRules.CarryCapacity + store.Modifier(Team, TechRules.KeyCarry), carry.Total, 1e-9, "worker carry like WorkerCarryCapacity");
        // Without data: built-in hero attributes still read the research.
        AttributeDatabase.Reset();
        Assert.Near(before, HeroStats.Evaluate(HeroStats.Damage, store.Of(Team), null, 7).Total, 1e-9, "built-in schema");
        AttributeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "attributes.json")));
    }

    static void RuneData()
    {
        LoadAll();
        Assert.True(RuneDatabase.Warnings.Count == 0, "runes.json warnings: " + string.Join("; ", RuneDatabase.Warnings));
        Assert.True(AttributeDatabase.Warnings.Count == 0, "attributes.json warnings: " + string.Join("; ", AttributeDatabase.Warnings));
        Assert.True(ItemDatabase.Warnings.Count == 0, "items.json warnings: " + string.Join("; ", ItemDatabase.Warnings));
        Assert.Equal(3, RuneRules.SlotCount, "three rune slots");
        Assert.True(RuneDatabase.All.Count >= 6, "runes in the data");
        foreach (var r in RuneDatabase.All)
        {
            var item = ItemDatabase.Get(r.Item);
            Assert.True(item != null && item.Category == ItemDef.CategoryRune, $"{r.Item}: rune item");
            Assert.True(File.Exists(Path.Combine(Program.DataFolder, "..", "assets", "icons", item.Icon)), $"{r.Item}: icon {item.Icon}");
            Assert.True(r.Modifiers.Count > 0 && r.Modifiers.All(m => AttributeDatabase.Get(m.Attribute) != null && ModifierPipeline.ParseOp(m.Op) != null), $"{r.Item}: modifiers on known attributes");
            Assert.True(RuneDatabase.Data.Rarities.Any(x => x.Id == r.Rarity), $"{r.Item}: rarity {r.Rarity}");
            Assert.True(RuneRules.TooltipText(r.Item).Contains("Stapelung: ") && RuneRules.TooltipText(r.Item).Contains("Wirkung: "), $"{r.Item}: German tooltip");
        }
        Assert.True(!VillageRules.CanDeposit(Strength), "runes stay with the hero (not into the stockpile)");
    }

    static void Stacking()
    {
        LoadAll();
        double Dmg(params string[] runes) => HeroStats.Evaluate(HeroStats.Damage, null, runes, 10).Total;
        Assert.Near(11.5, Dmg(Strength), 1e-9, "one Rune der Stärke +15 %");
        Assert.Near(10 * 1.225, Dmg(Strength, Strength), 1e-9, "second one at 50 % (diminishing)");
        Assert.Near(10 * 1.2625, Dmg(Strength, Strength, Strength), 1e-9, "third one at 25 %");
        var v = HeroStats.Evaluate(HeroStats.Damage, null, new[] { Strength, null, Strength }, 10);
        Assert.True(v.Contributions.Count == 2 && v.Contributions[1].Note.Contains("abnehmend 50"), "note: " + string.Join(" | ", v.Explain()));
        Assert.Near(125, HeroStats.Evaluate(HeroStats.Health, null, new[] { Life, Life }).Total, 1e-9, "Rune des Lebens: only one counts (limited 1)");
        Assert.Near(30, HeroStats.Evaluate(HeroStats.Armor, null, new[] { StoneRune, StoneRune, StoneRune }).Total, 1e-9, "Rune des Steins: two count (limited 2)");
        Assert.Near(125, HeroStats.Evaluate(HeroStats.AttackSpeed, null, new[] { Fury, Berserker }).Total, 1e-9, "Wut + Berserker share 'rage': only the stronger counts");
        Assert.Near(115, HeroStats.Evaluate(HeroStats.AttackSpeed, null, new[] { Fury, Fury }).Total, 1e-9, "two Wut: highest only");
        Assert.Near(10 * 1.25, Dmg(Strength, Berserker), 1e-9, "Stärke and Berserker damage add (different groups)");
        Assert.Near(4.2 * 1.08 , HeroStats.Evaluate(HeroStats.MoveSpeed, null, new[] { Haste }).Total, 1e-9, "Rune der Eile");
        var wild = HeroStats.Evaluate(HeroStats.GatherSpeed, null, new[] { Wild, Wild, Wild });
        Assert.Near(112, wild.Total, 1e-9, "Wildnis: limited 1");
        Assert.True(wild.Explain().Any(l => l.Contains("wirkt nicht")), "explains the rune without effect");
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

    static void Socketing()
    {
        var (a, sink, inv) = Setup();
        inv.Add(Strength, 2);
        inv.Add("item.wood", 5);
        int woodSlot = Enumerable.Range(0, inv.SlotCount).First(i => inv[i].Item == "item.wood");
        int runeSlot = Enumerable.Range(0, inv.SlotCount).First(i => inv[i].Item == Strength);
        a.Handle(Me, new SocketRuneCommand(woodSlot));
        Assert.True(a.RunesOf(Me).Filled == 0 && inv.Count("item.wood") == 5, "wood is no rune");
        Assert.True(sink.Events.OfType<NoticeEvent>().Any(n => n.Text == RuneRules.TextNotARune), "notice for a non-rune");
        a.Handle(Me, new SocketRuneCommand(runeSlot, 7));
        Assert.True(a.RunesOf(Me).Filled == 0 && inv.Count(Strength) == 2, "slot out of range ignored");
        a.Handle(Me, new SocketRuneCommand(runeSlot));
        Assert.Equal(Strength, a.RunesOf(Me)[0], "first free slot");
        Assert.Equal(1, inv.Count(Strength), "one taken from the inventory");
        var ev = sink.Events.OfType<HeroRunesEvent>().Last();
        Assert.True(ev.NetId == Me && ev.Runes[0] == Strength && ev.Totals[HeroStats.Damage] > CombatRules.FistDamage, "event with slots and totals");
        Assert.Equal("player-me", a.Heroes.Players.Single(), "saved by player id");
        // A rune of another kind into an occupied slot swaps the old one back.
        inv.Add(Haste, 1);
        int hasteSlot = Enumerable.Range(0, inv.SlotCount).First(i => inv[i].Item == Haste);
        a.Handle(Me, new SocketRuneCommand(hasteSlot, 0));
        Assert.True(a.RunesOf(Me)[0] == Haste && inv.Count(Strength) == 2 && inv.Count(Haste) == 0, "swap");
        a.Handle(Me, new UnsocketRuneCommand(0));
        Assert.True(a.RunesOf(Me)[0] == null && inv.Count(Haste) == 1, "taken out");
        a.Handle(Me, new UnsocketRuneCommand(0));
        Assert.Equal(1, inv.Count(Haste), "empty slot: nothing happens");
        // All slots full: right click (slot -1) is refused.
        inv.Add(Life, 3);
        for (int i = 0; i < 3; i++) a.Handle(Me, new SocketRuneCommand(Enumerable.Range(0, inv.SlotCount).First(s => inv[s].Item == Life)));
        a.Handle(Me, new SocketRuneCommand(Enumerable.Range(0, inv.SlotCount).First(s => inv[s].Item == Haste)));
        Assert.True(a.RunesOf(Me).Filled == 3 && inv.Count(Haste) == 1 && sink.Events.OfType<NoticeEvent>().Any(n => n.Text == RuneRules.TextNoFreeSlot), "no free slot");
        // Inventory full: unsocketing is refused, the rune stays.
        for (int i = 0; i < inv.SlotCount; i++) if (inv[i].IsEmpty) inv.Add("item.stone", ItemDatabase.StackSizeOf("item.stone"));
        while (inv.SpaceFor(Life) > 0) inv.Add(Life, 1);
        a.Handle(Me, new UnsocketRuneCommand(1));
        Assert.Equal(Life, a.RunesOf(Me)[1], "inventory full: rune stays");
        // Snapshot carries the slots; a mirror applies them and the event.
        var snap = a.Snapshot();
        Assert.True(snap.Heroes.Single(h => h.NetId == Me).Runes.Count(r => r == Life) == 3, "snapshot");
        var mirror = new ClientMirror(new WorldChanges(5), new PileStore(), new Inventory(8), Me, _ => { });
        mirror.ApplySnapshot(snap);
        Assert.Equal(3, mirror.Runes.Filled, "mirror from the snapshot");
        mirror.Deliver(new HeroRunesEvent(Me, new List<string> { Strength, null, null }, new Dictionary<string, double>()));
        Assert.True(mirror.Runes[0] == Strength && mirror.Runes.Filled == 1, "mirror from the event");
        mirror.Deliver(new HeroRunesEvent(Me + 1, new List<string> { Haste }, null));
        Assert.Equal(Strength, mirror.Runes[0], "events of other heroes ignored");
        // Debug grant only with debug commands.
        int before = inv.Count(Strength);
        a.Handle(Me, new DebugRuneCommand(Strength));
        Assert.Equal(before, inv.Count(Strength), "debug grant needs AllowDebugCommands");
    }

    static void HeroEffects()
    {
        var (a, sink, inv) = Setup();
        Assert.Near(10, a.HeroDamage(Me, 10), 1e-5, "no runes: unchanged");
        Assert.Near(8, a.HeroDamageTaken(Me, 8), 1e-5, "no runes: damage taken unchanged");
        Assert.Near(1, a.HeroFactor(Me, HeroStats.GatherSpeed), 1e-9, "no runes: gather factor 1");
        a.RunesOf(Me).Set(new[] { Strength, Life, StoneRune });
        Assert.Near(11.5, a.HeroDamage(Me, 10), 1e-5, "Stärke +15 %");
        Assert.Near(10.0 * 100 / 125 * 100 / 115, a.HeroDamageTaken(Me, 10), 1e-4, "Leben 125 and Rüstung 15");
        a.RunesOf(Me).Set(new[] { Haste, Fury, "item.rune_diligence" });
        Assert.Near(1.08, a.HeroFactor(Me, HeroStats.MoveSpeed), 1e-9, "move factor");
        Assert.Near(1.15, a.HeroFactor(Me, HeroStats.AttackSpeed), 1e-9, "attack factor");
        Assert.Near(1.2, a.HeroFactor(Me, HeroStats.GatherSpeed), 1e-9, "gather factor");
        // Research and a rune together: one pipeline.
        var tech = TechDatabase.All.First(t => t.Effects.Any(e => e.Modifier == TechRules.KeyHeroDamage));
        a.Tech.Team(Team).Researched.Add(tech.Id);
        a.Tech.Raise(Team);
        a.RunesOf(Me).Set(new[] { Strength });
        double pct = tech.Effects.Where(e => e.Modifier == TechRules.KeyHeroDamage).Sum(e => e.Value) + 15;
        Assert.Near(10 * (1 + pct / 100), a.HeroDamage(Me, 10), 1e-4, "research + rune percent add up");
        var v = a.HeroValue(Me, HeroStats.Damage, 10);
        Assert.True(v.Contributions.Any(c => c.Kind == SourceKind.Research) && v.Contributions.Any(c => c.Kind == SourceKind.Rune), "explained with both sources");
        // Providers for later stages (skills, equipment) add sources.
        a.HeroSourceProviders.Add(id => new[] { new ModifierSource { Id = "skill.test", Kind = SourceKind.Skill, Name = "Test",
            Modifiers = new List<AttributeModifier> { new() { Attribute = HeroStats.Armor, Op = "flat", Value = 100 } } } });
        Assert.Near(5, a.HeroDamageTaken(Me, 10), 1e-4, "provider: +100 armour halves the damage");
    }

    static void LootAndSave()
    {
        LoadAll();
        var counts = new Dictionary<string, int>();
        var rng = new Random(42);
        for (int i = 0; i < 4000; i++)
        {
            string r = RuneRules.RollLoot(rng, 1);
            counts[r] = counts.GetValueOrDefault(r) + 1;
        }
        Assert.False(counts.ContainsKey(Wild), "tier 1 never rolls a tier 2 rune");
        int common = counts.Where(kv => RuneDatabase.Get(kv.Key).Rarity == "common").Sum(kv => kv.Value);
        Assert.True(common > 2800 && common < 3600, $"common about 80 % ({common})");
        Assert.Equal(RuneRules.RollLoot(new Random(7), 3), RuneRules.RollLoot(new Random(7), 3), "deterministic");
        bool wildSeen = Enumerable.Range(0, 400).Any(i => RuneRules.RollLoot(new Random(i), 3) == Wild);
        Assert.True(wildSeen, "tier 3 can roll the cave rune");
        Assert.Equal(null, RuneRules.RollDrop("wolf", new Random(1), 0), "chance 0");
        Assert.True(RuneRules.RollDrop("bandit", new Random(1), 1000) != null, "chance 1");
        Assert.Equal(null, RuneRules.RollDrop("sheep", new Random(1)), "no drops for other kinds");
        int drops = Enumerable.Range(0, 2000).Count(i => RuneRules.RollDrop("bandit", new Random(i)) != null);
        Assert.True(drops > 100 && drops < 230, $"bandits drop about 8 % ({drops} of 2000)");

        var store = new HeroStore();
        store.RunesOf("p1").Set(new[] { Strength, null, Life });
        store.RunesOf("p2"); // empty: not saved
        string folder = Program.NewTempFolder("heroes");
        store.Save(folder);
        var back = new HeroStore();
        back.Load(folder);
        Assert.True(back.FromFile && back.LastError == null, "loaded");
        Assert.True(back.RunesOf("p1").Slots.SequenceEqual(new[] { Strength, null, Life }), "round trip");
        Assert.Equal(1, back.Players.Count(), "empty heroes not saved");
        var none = new HeroStore();
        none.Load(Program.NewTempFolder("noheroes"));
        Assert.True(!none.FromFile && none.LastError == null, "old save without heroes.json");
    }
}
