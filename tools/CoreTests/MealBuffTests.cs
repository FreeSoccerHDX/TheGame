using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.40: the healing of a meal (MealBuff.cs), and hero abilities that can say no (caves, no enemy, swimming).</summary>
public static class MealBuffTests
{
    const int Me = NetConst.HostNetId;
    const string Apple = "item.apple", Meat = "item.dried_meat";

    public static void Register(Action<string, Action> add)
    {
        add("meal 0.40: eating heals a little faster for 20-30 s; better meals more; refresh instead of stacking; ends on time", Meal);
        add("meal 0.40: nothing while starving or defeated; saved with the player, old files have none; event, mirror, texts", MealState);
        add("heroskills 0.40: Wirbelschlag without an enemy costs nothing, swimming is explained, Kampfschrei strengthens the hero himself", Abilities);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
        public string Notice => Events.OfType<NoticeEvent>().LastOrDefault()?.Text ?? "";
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static (GameAuthority A, Sink S, Inventory Inv) Setup()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        AttributeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "attributes.json")));
        SkillDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "skills.json")));
        var sink = new Sink();
        var inv = new Inventory(8);
        inv.Add(Apple, 5);
        inv.Add(Meat, 5);
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes()) { Sink = sink, GroundAt = (x, z) => 2f, AllowDebugCommands = true };
        a.AddPlayer(Me, inv, 10, 10);
        a.SetPlayerId(Me, "player-me");
        return (a, sink, inv);
    }

    static void Eat(GameAuthority a, Inventory inv, string item) =>
        a.Handle(Me, new ConsumeSlotCommand(Enumerable.Range(0, inv.SlotCount).First(i => inv[i].Item == item)));

    static void Run(GameAuthority a, double seconds)
    {
        for (int i = 0; i < (int)Math.Round(seconds * 20); i++) a.Tick(0.05);
    }

    /// <summary>A wolf finishes the weakened hero.</summary>
    static void Defeat(GameAuthority a)
    {
        a.EnemyMode = EnemyMode.Normal;
        a.SpawnEnemy(CombatRules.Wolf, 11, 10, 11, 10);
        for (int i = 0; i < 400 && !a.HeroIsDown(Me); i++)
        {
            a.VitalsOf(Me).Set(50, 50, 1);
            a.Tick(0.05);
        }
        Assert.True(a.HeroIsDown(Me), "defeated");
    }

    static void Meal()
    {
        foreach (var d in ItemDatabase.All.Where(d => d.Food > 0))
        {
            var (s, r) = MealRules.Of(d);
            Assert.True(s is >= 20 and <= 30 && r is >= 0.2f and <= 0.6f, $"{d.Id}: {s} s, {r}/s");
        }
        var apple = MealRules.Of(ItemDatabase.Get(Apple));
        var meat = MealRules.Of(ItemDatabase.Get(Meat));
        Assert.True(meat.Seconds > apple.Seconds && meat.Regen > apple.Regen, "a better meal is stronger and longer");
        Assert.Equal((0f, 0f), MealRules.Of(new ItemDef { Water = 20 }), "a drink is no meal");

        var (a, sink, inv) = Setup();
        var v = a.VitalsOf(Me);
        v.Set(30, 60, 40); // below the threshold of the normal regeneration
        Run(a, 10);
        Assert.Near(40, v.Health, 0.01, "no healing without a meal");
        Eat(a, inv, Apple);
        Assert.Near(apple.Seconds, v.MealSeconds, 1e-4, "the buff runs");
        Run(a, 5);
        Assert.Near(40 + 5 * apple.Regen, v.Health, 0.02, "healing by the meal alone");
        Eat(a, inv, Apple);
        Assert.Near(apple.Seconds, v.MealSeconds, 1e-4, "the same again: time refreshed, not added");
        Assert.Near(apple.Regen, v.MealRegen, 1e-6, "not stronger");
        Eat(a, inv, Meat);
        Assert.Near(meat.Regen, v.MealRegen, 1e-6, "the better meal takes over");
        Run(a, 2);
        float left = v.MealSeconds;
        Eat(a, inv, Apple);
        Assert.Near(left, v.MealSeconds, 1e-4, "a snack does not replace the better meal");
        v.Set(70, 70, 40);
        sink.Events.Clear();
        Run(a, left + 5);
        Assert.Near(40 + left * meat.Regen + (left + 5) * Balancing.Current.HealthRegenPerSecond, v.Health, 0.05, "on top of the normal regeneration, then over");
        Assert.True(v.MealSeconds == 0 && v.MealRegen == 0, "over");
        Assert.True(sink.Events.OfType<VitalsEvent>().Any(e => e.MealSeconds > 0) && sink.Events.OfType<VitalsEvent>().Last().MealSeconds == 0, "the owner hears about it and about its end");
    }

    static void MealState()
    {
        var b = Balancing.Current;
        var v = new PlayerVitals { Food = 0, Water = 60, Health = 40 };
        v.SetMeal(25, 0.3f);
        v.UpdateHealth(1, b);
        Assert.True(v.Health < 40 && v.MealSeconds == 24, "starving: no healing, the time runs");
        v.Set(50, 60, 0);
        v.UpdateHealth(1, b);
        Assert.Equal(0f, v.Health, "a meal wakes nobody up");
        v.Set(40, 40, 50);
        Assert.Near(0.3, DisplayTexts.HealthPerSecond(v, b), 1e-5, "shown rate = applied rate");

        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var back = JsonSerializer.Deserialize<PlayerVitals>(JsonSerializer.Serialize(v, options), options);
        Assert.True(back.MealSeconds == v.MealSeconds && back.MealRegen == v.MealRegen, "saved and loaded");
        Assert.True(v.Clone().MealSeconds == v.MealSeconds && v.Clone().MealRegen == v.MealRegen, "copied (save capture, welcome)");
        Assert.True(!JsonSerializer.Serialize(new PlayerVitals(), options).Contains("meal"), "nothing written without a meal");
        var old = JsonSerializer.Deserialize<PlayerVitals>("{\"food\":20,\"water\":30,\"health\":40}", options);
        Assert.True(old.MealSeconds == 0 && old.MealRegen == 0, "older files: no buff");
        var wild = JsonSerializer.Deserialize<PlayerVitals>("{\"food\":20,\"mealSeconds\":1e9,\"mealRegen\":1e9}", options);
        Assert.True(wild.MealSeconds == MealRules.MaxSeconds && wild.MealRegen == MealRules.MaxRegen, "damaged files are limited");

        var mirror = new ClientMirror(new WorldChanges(1), new PileStore(), new Inventory(8), 2, _ => { }) { Vitals = new PlayerVitals() };
        mirror.Deliver(new VitalsEvent(50, 60, 70, 21.5f, 0.32f));
        Assert.True(mirror.Vitals.MealSeconds == 21.5f && mirror.Vitals.MealRegen == 0.32f, "client mirror");
        mirror.Deliver(new VitalsEvent(50, 60, 70));
        Assert.True(mirror.Vitals.MealSeconds == 0, "client mirror: over");

        var row = TableRules.FoodRows(new ItemDef { Food = 12, Water = 4 }).Last();
        Assert.True(row.Label == "Heilung" && row.Value == "+0,32 Leben/s, 23 s lang" && row.Tone == RowTone.Good, $"tooltip row: {row}");
        Assert.True(TableRules.FoodRows(new ItemDef { Water = 4 }).All(r => r.Label != "Heilung"), "a drink heals nothing");

        var (a, _, inv) = Setup();
        a.VitalsOf(Me).Set(50, 50, 1);
        Eat(a, inv, Apple);
        Assert.True(a.VitalsOf(Me).MealSeconds > 0, "eaten");
        Defeat(a);
        Assert.True(a.HeroIsDown(Me) && a.VitalsOf(Me).MealSeconds == 0, "a defeat ends it");
    }

    static void Abilities()
    {
        var (a, sink, _) = Setup();
        a.Handle(Me, new DebugHeroXpCommand(SkillRules.XpToReach(8)));
        foreach (var n in new[] { "fighter.strength", "fighter.whirl", "builder.hands", "builder.foreman", "builder.warcry" }) a.Handle(Me, new LearnSkillCommand(n));
        a.Handle(Me, new UseAbilityCommand(AbilityDef.Whirl));
        Assert.True(sink.Notice.Contains(SkillRules.TextAbilityNoEnemy), "no enemy: told");
        Assert.Equal(0.0, a.AbilityCooldown(Me, AbilityDef.Whirl), "no enemy: no cooldown");
        Assert.True(!sink.Events.OfType<HeroAbilityEvent>().Any(), "and not used");
        long wolf = a.SpawnEnemy(CombatRules.Wolf, 11.5, 10, 11.5, 10);
        a.UpdatePosition(Me, 10, 10, true);
        a.Handle(Me, new UseAbilityCommand(AbilityDef.Whirl));
        Assert.True(sink.Notice.Contains(SkillRules.TextAbilitySwimming) && a.Units.Get(wolf).Damage == 0, "swimming: told");
        a.UpdatePosition(Me, 10, 10, false);
        float plain = a.HeroDamage(Me, 10);
        a.Handle(Me, new UseAbilityCommand(AbilityDef.WarCry));
        Assert.True(sink.Notice.Contains("25 % mehr Schaden"), "Kampfschrei without workers: " + sink.Notice);
        Assert.Near(plain * 1.25, a.HeroDamage(Me, 10), 1e-3, "25 % more damage");
        a.Handle(Me, new UseAbilityCommand(AbilityDef.Whirl));
        Assert.Near(plain / 10 * CombatRules.FistDamage * 1.25 * 1.5, a.Units.Get(wolf).Damage, 1e-3, "the whirl profits too");
        a.Changes.Now += 30.5;
        Assert.Near(plain, a.HeroDamage(Me, 10), 1e-3, "over after 30 s");
        Defeat(a);
        a.Handle(Me, new UseAbilityCommand(AbilityDef.Whirl));
        Assert.True(sink.Notice.Contains(SkillRules.TextAbilityDown), "defeated: told");
    }
}
