using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>Hunger and thirst: decay, eating, drinking and authority rules (roadmap stage 19). Owner: vitals agent.</summary>
public static class VitalsTests
{
    const int Me = NetConst.HostNetId, Other = 2;
    const string Apple = "item.apple", Nuts = "item.pine_nuts", Meat = "item.dried_meat", Wood = "item.wood";
    /// <summary>Fake terrain: water (−2 m) east of x = 100, land (+3 m) west of it.</summary>
    const double Shore = 100;

    public static void Register(Action<string, Action> add)
    {
        add("vitals: data – food items, drops, start kit and balancing numbers", Data);
        add("vitals: PlayerVitals clamps, ignores NaN in Set, raises Changed only on change", PlayerVitalsBasics);
        add("vitals: food and water decay over Tick at the balancing rates", Decay);
        add("vitals: thresholds – one warning per crossing, no sprint when low, slower at 0", Thresholds);
        add("vitals: eat – consumes one, caps at Max, refuses when full, non-food refused", Eat);
        add("vitals: drink – water vs land, reach, full, unknown ground", Drink);
        add("vitals: events are throttled (≤ 1/s, ≥ every 4 s while changing), immediate after eating", Throttling);
        add("vitals: two players are independent", TwoPlayers);
        add("vitals: single-player path (LocalActions) and client mirror", LocalAndMirror);
        add("vitals: JSON round trips of eat/drink/vitals and of player files with and without vitals", Json);
        add("vitals: food sorts after tools and before resources", SortOrder);
        add("vitals: health falls at 0 food/water (half rate with one), floor at 1 with one warning", HealthLoss);
        add("vitals: health regenerates when well fed, Set overload keeps health, events carry health", HealthRegen);
    }

    // ---------------------------------------------------------------- fixtures

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    sealed class CaptureSink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public List<T> Of<T>(int netId) where T : GameEvent =>
            Events.Where(x => x.To == 0 || x.To == netId).Select(x => x.Event).OfType<T>().ToList();
        public List<string> Notices(int netId) => Of<NoticeEvent>(netId).Select(n => n.Text).ToList();
        public void Clear() => Events.Clear();
    }

    static (GameAuthority Authority, CaptureSink Sink, Inventory Inv) Setup(double x = 99.0, double z = 0.0)
    {
        var sink = new CaptureSink();
        var authority = new GameAuthority(new WorldChanges(1), new PileStore(), new NoNodes())
        {
            Sink = sink,
            GroundAt = (gx, gz) => gx > Shore ? -2f : 3f,
        };
        var inv = new Inventory(24);
        inv.Add("item.stone_axe", 1);
        inv.Add(Apple, 3);
        inv.Add(Wood, 5);
        authority.AddPlayer(Me, inv, x, z);
        return (authority, sink, inv);
    }

    static int SlotOf(Inventory inv, string item)
    {
        for (int i = 0; i < inv.SlotCount; i++)
            if (inv[i].Item == item) return i;
        return -1;
    }

    // ---------------------------------------------------------------- tests

    static void Data()
    {
        var apple = ItemDatabase.Get(Apple);
        var nuts = ItemDatabase.Get(Nuts);
        var meat = ItemDatabase.Get(Meat);
        foreach (var def in new[] { apple, nuts, meat })
        {
            Assert.True(def != null, "food item exists");
            Assert.Equal(ItemDef.CategoryFood, def.Category, $"{def.Id} category");
            Assert.True(def.IsConsumable, $"{def.Id} is consumable");
            Assert.False(def.IsTool, $"{def.Id} is no tool");
        }
        Assert.Equal(7f, apple.Food, "apple food (0.52.1: 12 before)");
        Assert.Equal(4f, apple.Water, "apple water");
        Assert.Equal(30f, meat.Food, "dried meat food");
        Assert.False(ItemDatabase.Get(Wood).IsConsumable, "wood is not food");
        Assert.True(ItemDatabase.Warnings.All(w => !w.Contains("food") && !w.Contains("apple")), "no warnings for food items");

        var bl = ResourceDatabase.Get(ResourceDatabase.BroadleafTree);
        var co = ResourceDatabase.Get(ResourceDatabase.ConiferTree);
        Assert.True(bl.OnDepleted.Any(d => d.Item == Apple && d.Chance > 0f && d.Chance <= 0.5f), "apples from felled broadleaf trees, modest chance");
        Assert.False(co.OnDepleted.Any(d => d.Item == Nuts), "0.12: conifers drop no pine seeds any more (food chain: grain, fish, game, apples)");
        Assert.Equal(Apple, bl.OnDepleted[^1].Item, "apple drop appended last (older rolls unchanged)");

        var b = Balancing.Current;
        Assert.True(b.StartKit.Any(s => ItemDatabase.Get(s.Item)?.IsConsumable == true), "start kit holds food");
        Assert.Equal(75f, b.FoodEmptyMinutes, "food empty minutes");
        Assert.Equal(80f, b.WaterEmptyMinutes, "water empty minutes (0.13: 80)");
        Assert.Equal(25f, b.VitalsLowThreshold, "low threshold");
        Assert.Equal(0.7f, b.StarvingSpeedFactor, "starving speed factor");
        Assert.Equal(25f, b.DrinkAmount, "drink amount");
        Assert.Near(100.0 / 4500.0, b.FoodPerSecond, 1e-6, "food per second");
        Assert.Near(100.0 / 4800.0, b.WaterPerSecond, 1e-6, "water per second");

        var bad = Balancing.FromJson("{ \"foodEmptyMinutes\": -3, \"waterEmptyMinutes\": 0, \"starvingSpeedFactor\": 4, \"drinkAmount\": 0, \"vitalsLowThreshold\": 500 }");
        Assert.Equal(75f, bad.FoodEmptyMinutes, "negative minutes → default");
        Assert.Equal(0f, bad.WaterEmptyMinutes, "0 minutes = thirst off");
        Assert.Equal(0f, bad.WaterPerSecond, "no thirst → no decay");
        Assert.Equal(0.7f, bad.StarvingSpeedFactor, "speed factor above 1 → default");
        Assert.Equal(25f, bad.DrinkAmount, "drink amount 0 → default");
        Assert.Equal(25f, bad.VitalsLowThreshold, "threshold above Max → default");

        ItemDatabase.LoadFromJson("""{ "items": [ { "id": "x.bad", "category": "food", "food": -5, "water": 900 } ] }""");
        var x = ItemDatabase.Get("x.bad");
        Assert.Equal(0f, x.Food, "negative food → 0");
        Assert.Equal(PlayerVitals.Max, x.Water, "water capped at Max");
        Assert.Equal(2, ItemDatabase.Warnings.Count, "both corrections reported");
    }

    static void PlayerVitalsBasics()
    {
        var v = new PlayerVitals();
        Assert.Equal(PlayerVitals.Max, v.Food, "new = full food");
        Assert.Equal(PlayerVitals.Max, v.Water, "new = full water");
        int changed = 0;
        v.Changed += () => changed++;
        v.Set(150f, -20f);
        Assert.Equal(PlayerVitals.Max, v.Food, "clamped to Max");
        Assert.Equal(0f, v.Water, "clamped to 0");
        Assert.Equal(1, changed, "one Changed");
        v.Set(100f, 0f);
        Assert.Equal(1, changed, "no Changed without a change");
        v.Set(float.NaN, 40f);
        Assert.Equal(PlayerVitals.Max, v.Food, "NaN keeps the old value");
        Assert.Equal(40f, v.Water, "other value set");
        v.Food = float.PositiveInfinity;
        Assert.Equal(PlayerVitals.Max, v.Food, "non-finite property value = full");
        v.Water = 250f;
        Assert.Equal(PlayerVitals.Max, v.Water, "property clamps");
        var c = v.Clone();
        Assert.True(!ReferenceEquals(c, v) && c.Food == v.Food && c.Water == v.Water, "clone copies values");
    }

    static void Decay()
    {
        var (authority, _, _) = Setup();
        var v = authority.VitalsOf(Me);
        authority.Tick(60);
        Assert.Near(100 - 100.0 / 75, v.Food, 1e-3, "food after one minute");
        Assert.Near(100 - 100.0 / 80, v.Water, 1e-3, "water after one minute");
        for (int i = 0; i < 600; i++) authority.Tick(0.1);
        Assert.Near(100 - 2 * 100.0 / 75, v.Food, 2e-3, "small steps add up the same");
        Assert.True(v.Water > v.Food, "water falls a little slower than food (0.13)");
        authority.Tick(75 * 60);
        Assert.Equal(0f, v.Food, "food empty after 75 minutes, never negative");
        Assert.True(v.Water > 0f, "water not yet empty");
        authority.Tick(80 * 60);
        Assert.Equal(0f, v.Water, "water empty after 80 minutes");
        authority.Tick(0);
        authority.Tick(double.NaN);
        authority.Tick(-5);
        Assert.Equal(0f, v.Food, "bad dt ignored");
    }

    static void Thresholds()
    {
        // The timeline below was written for 45 minutes of water (0.13 data: 80); run it with the old rate.
        float waterMinutes = Balancing.Current.WaterEmptyMinutes;
        Balancing.Current.WaterEmptyMinutes = 45f;
        try { ThresholdsAt45(); }
        finally { Balancing.Current.WaterEmptyMinutes = waterMinutes; }
    }

    static void ThresholdsAt45()
    {
        var (authority, sink, inv) = Setup();
        var b = Balancing.Current;
        var v = authority.VitalsOf(Me);
        v.Set(26f, 80f);
        Assert.True(VitalsRules.CanSprint(v, b), "can sprint at 26");
        authority.Tick(60); // food −1.33 → 24.67
        Assert.Equal(VitalsLevel.Low, VitalsRules.Level(v.Food, b), "food low");
        Assert.False(VitalsRules.CanSprint(v, b), "no sprint when low");
        Assert.Equal(1f, VitalsRules.SpeedFactor(v, b), "low is not slower yet");
        Assert.Equal(1, sink.Notices(Me).Count(t => t == VitalsRules.TextHungry), "one hunger warning");
        for (int i = 0; i < 50; i++) authority.Tick(1);
        Assert.Equal(1, sink.Notices(Me).Count(t => t == VitalsRules.TextHungry), "no repeated warning");
        Assert.True(sink.Of<NoticeEvent>(Me).All(n => n.Warning), "warnings are warnings");
        Assert.Equal(0, sink.Notices(Me).Count(t => t == VitalsRules.TextThirsty), "no thirst warning yet");

        authority.Tick(30 * 60);
        Assert.Equal(0f, v.Food, "food at 0");
        Assert.Equal(1, sink.Notices(Me).Count(t => t == VitalsRules.TextStarving), "one starving warning");
        Assert.Equal(b.StarvingSpeedFactor, VitalsRules.SpeedFactor(v, b), "slower at 0");
        Assert.Equal(1, sink.Notices(Me).Count(t => t == VitalsRules.TextThirsty), "water 80 → 0: one thirst warning");

        // Eating re-arms the warnings: falling below again warns again.
        int apple = SlotOf(inv, Apple);
        authority.Handle(Me, new ConsumeSlotCommand(apple));
        authority.Handle(Me, new ConsumeSlotCommand(apple));
        authority.Handle(Me, new ConsumeSlotCommand(apple));
        Assert.Near(21, v.Food, 1e-3, "three apples");
        v.Set(36f, v.Water);
        authority.Tick(0.1); // no longer low
        Assert.Equal(1f, VitalsRules.SpeedFactor(v, b), "normal speed again");
        sink.Clear();
        authority.Tick(9 * 60); // −12 → 24
        Assert.Equal(1, sink.Notices(Me).Count(t => t == VitalsRules.TextHungry), "warned again after the next crossing");
        Assert.Equal(0, sink.Notices(Me).Count(t => t == VitalsRules.TextThirsty), "water stayed low (apples): no repeated thirst warning");
        authority.Tick(60); // water 1.3 → 0
        Assert.Equal(1, sink.Notices(Me).Count(t => t == VitalsRules.TextParched), "one parched warning at 0");
    }

    static void Eat()
    {
        var (authority, sink, inv) = Setup();
        var v = authority.VitalsOf(Me);
        int apple = SlotOf(inv, Apple);

        authority.Handle(Me, new ConsumeSlotCommand(apple));
        Assert.Equal(3, inv.Count(Apple), "refused when full: nothing eaten");
        Assert.Equal(VitalsRules.TextFull, sink.Notices(Me).LastOrDefault(), "„Du bist satt“");

        v.Set(50f, 90f);
        sink.Clear();
        authority.Handle(Me, new ConsumeSlotCommand(apple));
        Assert.Equal(2, inv.Count(Apple), "one apple eaten");
        Assert.Equal(2, inv[apple].Count, "taken from exactly that slot");
        Assert.Near(57, v.Food, 1e-4, "food +7");
        Assert.Near(94, v.Water, 1e-4, "water +4");
        Assert.Equal(1, sink.Of<InventorySyncEvent>(Me).Count, "inventory sync");
        var ev = sink.Of<VitalsEvent>(Me).Single();
        Assert.Near(57, ev.Food, 1e-4, "vitals event at once");

        v.Set(95f, 99.9f);
        authority.Handle(Me, new ConsumeSlotCommand(apple));
        Assert.Equal(PlayerVitals.Max, v.Food, "capped at Max");
        Assert.Equal(PlayerVitals.Max, v.Water, "water capped at Max");
        authority.Handle(Me, new ConsumeSlotCommand(apple));
        Assert.Equal(1, inv.Count(Apple), "full again: refused");

        v.Set(10f, 10f);
        sink.Clear();
        int wood = SlotOf(inv, Wood);
        authority.Handle(Me, new ConsumeSlotCommand(wood));
        Assert.Equal(5, inv.Count(Wood), "wood is not eaten");
        Assert.Equal(VitalsRules.TextNotEdible, sink.Notices(Me).Single(), "non-food refused");
        Assert.Equal(10f, v.Food, "food unchanged");

        sink.Clear();
        authority.Handle(Me, new ConsumeSlotCommand(20)); // empty slot: the client is out of date
        authority.Handle(Me, new ConsumeSlotCommand(-1));
        authority.Handle(Me, new ConsumeSlotCommand(999));
        Assert.Equal(3, sink.Of<InventorySyncEvent>(Me).Count, "empty/invalid slot answers with a sync");
        Assert.Equal(0, sink.Of<VitalsEvent>(Me).Count, "no vitals change");

        authority.Handle(Me, new ConsumeSlotCommand(apple));
        Assert.Equal(0, inv.Count(Apple), "last apple eaten");
        Assert.True(inv[apple].IsEmpty, "slot empty");

        // A drink-only item (water value only) is refused when not thirsty with its own text.
        ItemDatabase.LoadFromJson("""{ "items": [ { "id": "x.water", "category": "food", "water": 20 } ] }""");
        inv.Add("x.water", 1);
        v.Set(10f, 100f);
        sink.Clear();
        authority.Handle(Me, new ConsumeSlotCommand(SlotOf(inv, "x.water")));
        Assert.Equal(VitalsRules.TextNotThirsty, sink.Notices(Me).Single(), "„Du hast keinen Durst“");
        Assert.Equal(1, inv.Count("x.water"), "not drunk");
    }

    static void Drink()
    {
        var (authority, sink, _) = Setup(x: 99.0);
        var b = Balancing.Current;
        var v = authority.VitalsOf(Me);

        authority.Handle(Me, new DrinkCommand(101, 0));
        Assert.Equal(VitalsRules.TextNotThirsty, sink.Notices(Me).Last(), "full: refused");

        v.Set(80f, 40f);
        sink.Clear();
        authority.Handle(Me, new DrinkCommand(101, 0));
        Assert.Near(40 + b.DrinkAmount, v.Water, 1e-4, "one sip");
        Assert.Equal(80f, v.Food, "food unchanged");
        Assert.Equal(1, sink.Of<VitalsEvent>(Me).Count, "vitals event at once");

        sink.Clear();
        authority.Handle(Me, new DrinkCommand(98, 0));
        Assert.Equal(VitalsRules.TextNoWater, sink.Notices(Me).Single(), "land is no water");
        Assert.Near(40 + b.DrinkAmount, v.Water, 1e-4, "nothing drunk on land");

        double edge = 99 + GameAuthority.PlayerRadius + b.DrinkReach + GameAuthority.DrinkSlack;
        sink.Clear();
        authority.Handle(Me, new DrinkCommand(edge + 0.2, 0));
        Assert.Equal(GameAuthority.TextTooFar, sink.Notices(Me).Single(), "too far");
        authority.Handle(Me, new DrinkCommand(edge - 0.2, 0));
        Assert.Near(40 + 2 * b.DrinkAmount, v.Water, 1e-4, "within reach plus slack");

        authority.Handle(Me, new DrinkCommand(double.NaN, 0));
        authority.Handle(Me, new DrinkCommand(101, double.PositiveInfinity));
        Assert.Near(40 + 2 * b.DrinkAmount, v.Water, 1e-4, "non-finite points ignored");

        // Swimming players may drink.
        authority.UpdatePosition(Me, 105, 0, swimming: true);
        authority.Handle(Me, new DrinkCommand(106, 0));
        Assert.Equal(PlayerVitals.Max, v.Water, "drinking while swimming, capped at Max");

        Assert.True(authority.IsDrinkableWater(101, 0), "water east of the shore");
        Assert.False(authority.IsDrinkableWater(99, 0), "land west of it");
        authority.GroundAt = null;
        v.Set(80f, 20f);
        sink.Clear();
        authority.Handle(Me, new DrinkCommand(106, 0));
        Assert.Equal(20f, v.Water, "unknown ground: refused");
        Assert.Equal(VitalsRules.TextNoWater, sink.Notices(Me).Single(), "reason");
    }

    static void Throttling()
    {
        var (authority, sink, inv) = Setup();
        const double dt = 1.0 / 60.0;
        var times = new List<double>();
        double t = 0;
        for (int i = 0; i < 60 * 30; i++)
        {
            int before = sink.Of<VitalsEvent>(Me).Count;
            authority.Tick(dt);
            t += dt;
            if (sink.Of<VitalsEvent>(Me).Count > before) times.Add(t);
        }
        Assert.True(times.Count >= 6 && times.Count <= 30, $"steady decay: {times.Count} events in 30 s");
        Assert.True(times[0] <= GameAuthority.VitalsMaxSilence + 0.05, $"first event within 4 s (at {times[0]:0.00})");
        for (int i = 1; i < times.Count; i++)
        {
            double gap = times[i] - times[i - 1];
            Assert.True(gap >= GameAuthority.VitalsMinInterval - 1e-6, $"at most one per second (gap {gap:0.00})");
            Assert.True(gap <= GameAuthority.VitalsMaxSilence + 0.05, $"at least every 4 s (gap {gap:0.00})");
        }
        var last = sink.Of<VitalsEvent>(Me).Last();
        var v = authority.VitalsOf(Me);
        Assert.True(Math.Abs(last.Water - v.Water) < 0.2f, "the last event is close to the real value");

        // Right after an event, eating still reports at once.
        v.Set(50f, 50f);
        authority.Tick(dt);
        int count = sink.Of<VitalsEvent>(Me).Count;
        authority.Handle(Me, new ConsumeSlotCommand(SlotOf(inv, Apple)));
        Assert.Equal(count + 1, sink.Of<VitalsEvent>(Me).Count, "immediate event after eating");
        authority.Handle(Me, new DrinkCommand(101, 0));
        Assert.Equal(count + 2, sink.Of<VitalsEvent>(Me).Count, "immediate event after drinking");

        // Hunger and thirst off: no events at all.
        var off = Balancing.FromJson("{ \"foodEmptyMinutes\": 0, \"waterEmptyMinutes\": 0 }");
        Balancing.Current = off;
        sink.Clear();
        for (int i = 0; i < 600; i++) authority.Tick(dt);
        Assert.Equal(0, sink.Of<VitalsEvent>(Me).Count, "no decay, no events");
    }

    static void TwoPlayers()
    {
        var (authority, sink, inv) = Setup();
        var inv2 = new Inventory(24);
        inv2.Add(Meat, 2);
        var stored = new PlayerVitals { Food = 40f, Water = 70f };
        authority.AddPlayer(Other, inv2, 200, 0, stored);
        var v1 = authority.VitalsOf(Me);
        var v2 = authority.VitalsOf(Other);
        Assert.True(ReferenceEquals(stored, v2), "the given object is used");
        Assert.Near(40, v2.Food, 1e-4, "loaded values kept on join");

        v1.Set(50f, 50f);
        authority.Handle(Me, new ConsumeSlotCommand(SlotOf(inv, Apple)));
        Assert.Near(40, v2.Food, 1e-4, "the other player did not eat");
        Assert.Equal(0, sink.Of<VitalsEvent>(Other).Count(), "no event for the other player");

        authority.Handle(Other, new ConsumeSlotCommand(SlotOf(inv2, Meat)));
        Assert.Near(70, v2.Food, 1e-4, "player 2 ate dried meat");
        Assert.Near(57, v1.Food, 1e-4, "player 1 unchanged");
        Assert.Equal(1, inv2.Count(Meat), "from player 2's inventory");
        Assert.Equal(2, inv.Count(Apple), "player 1's inventory untouched");

        authority.Handle(Other, new DrinkCommand(101, 0));
        Assert.True(sink.Events.Any(e => e.To == Other && e.Event is NoticeEvent n && n.Text == GameAuthority.TextTooFar), "player 2 is too far from x = 101");

        sink.Clear();
        authority.Tick(5);
        Assert.Equal(1, sink.Events.Count(e => e.To == Me && e.Event is VitalsEvent), "one event for player 1");
        Assert.Equal(1, sink.Events.Count(e => e.To == Other && e.Event is VitalsEvent), "one event for player 2");

        authority.RemovePlayer(Other);
        sink.Clear();
        authority.Tick(5);
        Assert.Equal(0, sink.Events.Count(e => e.To == Other), "removed player gets nothing");
        Assert.True(v2.Food < 70f, "decayed while connected");
        float kept = v2.Food;
        authority.Tick(60);
        Assert.Equal(kept, v2.Food, "no decay after leaving");
    }

    static void LocalAndMirror()
    {
        // Single player: LocalActions → authority → LocalSink; the session's object is the authority's.
        var authority = new GameAuthority(new WorldChanges(1), new PileStore(), new NoNodes()) { GroundAt = (x, z) => x > Shore ? -2f : 3f };
        var local = new LocalActions(authority);
        authority.Sink = new LocalSink(local);
        var inv = new Inventory(24);
        inv.Add(Meat, 1);
        var vitals = new PlayerVitals { Food = 20f, Water = 20f };
        authority.AddPlayer(Me, inv, 99, 0, vitals);
        var received = new List<GameEvent>();
        local.EventReceived += received.Add;
        local.Send(new ConsumeSlotCommand(SlotOf(inv, Meat)));
        Assert.Near(50, vitals.Food, 1e-4, "eaten through LocalActions");
        Assert.True(received.OfType<VitalsEvent>().Any(), "event delivered synchronously");
        local.Send(new DrinkCommand(100.5, 0));
        Assert.Near(45, vitals.Water, 1e-4, "drunk through LocalActions");

        // Client: the mirror takes the server's values (after a JSON round trip).
        var mirror = new ClientMirror(new WorldChanges(1), new PileStore(), new Inventory(24), 7, _ => { });
        int changed = 0;
        mirror.Vitals.Changed += () => changed++;
        var msg = Decode<EventMsg>(new EventMsg(new VitalsEvent(33.25f, 66.5f, 41f)));
        mirror.Deliver(msg.Event);
        Assert.Equal(33.25f, mirror.Vitals.Food, "mirror food");
        Assert.Equal(66.5f, mirror.Vitals.Water, "mirror water");
        Assert.Equal(41f, mirror.Vitals.Health, "mirror health");
        Assert.Equal(1, changed, "mirror raised Changed");
    }

    static void Json()
    {
        var eat = Decode<CommandMsg>(new CommandMsg(new ConsumeSlotCommand(3)));
        Assert.Equal(3, ((ConsumeSlotCommand)eat.Command).Slot, "eat slot");
        Assert.True(NetCodec.ToJson(new CommandMsg(new ConsumeSlotCommand(3))).Contains("\"eat\""), "eat discriminator");
        var drink = Decode<CommandMsg>(new CommandMsg(new DrinkCommand(1234.5678, -98.25)));
        var d = (DrinkCommand)drink.Command;
        Assert.Equal(1234.5678, d.X, "drink x");
        Assert.Equal(-98.25, d.Z, "drink z");
        var vitals = Decode<EventMsg>(new EventMsg(new VitalsEvent(12.5f, 99.75f, 3.5f)));
        var v = (VitalsEvent)vitals.Event;
        Assert.Equal(12.5f, v.Food, "event food");
        Assert.Equal(99.75f, v.Water, "event water");
        Assert.Equal(3.5f, v.Health, "event health");

        // Welcome carries the stored vitals; an old welcome without them means full.
        var inv = new List<SlotData> { new() { Slot = 2, Item = Meat, Count = 2 } };
        var state = new NetPlayerState(1, 2, 0.5f, inv, new PlayerVitals { Food = 41.5f, Water = 12.25f, Health = 64f });
        var welcome = Decode<WelcomeMsg>(new WelcomeMsg(5, "0.6.0", new WorldInfo("W", 1, "1", 1000, 1000, 1), new WorldSnapshot(), state, new List<PlayerInfo>(), 0));
        Assert.Equal(41.5f, welcome.Player.Vitals.Food, "welcome food");
        Assert.Equal(12.25f, welcome.Player.Vitals.Water, "welcome water");
        Assert.Equal(64f, welcome.Player.Vitals.Health, "welcome health");
        Assert.True(NetCodec.TryDecode(Encoding.UTF8.GetBytes("{\"$m\":\"welcome\",\"netId\":2,\"world\":{\"name\":\"W\",\"seed\":1,\"width\":100,\"height\":100},\"player\":{\"x\":1,\"z\":2}}"), out var old, out string err), $"old welcome decodes ({err})");
        var oldVitals = ((WelcomeMsg)old).Player.Vitals?.Clone() ?? new PlayerVitals();
        Assert.Equal(PlayerVitals.Max, oldVitals.Food, "old welcome: full food");

        // Player file (same options as SaveSystem: camelCase): with vitals, without (old saves), out of range.
        var options = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var file = new PlayerFile { PlayerX = 5, PlayerZ = 6, Inventory = inv, Vitals = new PlayerVitals { Food = 63.5f, Water = 7.25f, Health = 33f } };
        string text = JsonSerializer.Serialize(file, options);
        Assert.True(text.Contains("\"vitals\"") && text.Contains("\"food\": 63.5"), "vitals written in camelCase");
        var back = JsonSerializer.Deserialize<PlayerFile>(text, options);
        Assert.Equal(63.5f, back.Vitals.Food, "file food");
        Assert.Equal(7.25f, back.Vitals.Water, "file water");
        Assert.Equal(33f, back.Vitals.Health, "file health");
        var noHealth = JsonSerializer.Deserialize<PlayerFile>("{ \"vitals\": { \"food\": 20, \"water\": 30 } }", options);
        Assert.Equal(PlayerVitals.Max, noHealth.Vitals.Health, "player file without health (saves before health): full health");
        var oldFile = JsonSerializer.Deserialize<PlayerFile>("{ \"playerX\": 1, \"playerZ\": 2, \"inventory\": [] }", options);
        Assert.True(oldFile.Vitals == null, "old player file has no vitals");
        var loaded = oldFile.Vitals?.Clone() ?? new PlayerVitals();
        Assert.Equal(PlayerVitals.Max, loaded.Food, "old file: full food");
        Assert.Equal(PlayerVitals.Max, loaded.Water, "old file: full water");
        Assert.Equal(PlayerVitals.Max, loaded.Health, "old file: full health");
        var edited = JsonSerializer.Deserialize<PlayerFile>("{ \"vitals\": { \"food\": 250, \"water\": -4 } }", options);
        Assert.Equal(PlayerVitals.Max, edited.Vitals.Food, "edited file: clamped to Max");
        Assert.Equal(0f, edited.Vitals.Water, "edited file: clamped to 0");
    }

    static void SortOrder()
    {
        var inv = new Inventory(8);
        inv.Add(Wood, 3);
        inv.Add("item.sapling_conifer", 1);
        inv.Add(Apple, 2);
        inv.Add("item.stone_axe", 1);
        inv.Add(Meat, 1);
        inv.Sort();
        var order = Enumerable.Range(0, 5).Select(i => inv[i].Item).ToList();
        Assert.Equal("item.stone_axe", order[0], "tool first");
        Assert.True(order[1] == Apple && order[2] == Meat, $"food next, by name (got {string.Join(", ", order)})");
        Assert.Equal(Wood, order[3], "then resources");
        Assert.Equal("item.sapling_conifer", order[4], "seeds last");

        Assert.True(inv.TakeOne(1), "take one");
        Assert.Equal(1, inv.Count(Apple), "one apple left");
        Assert.False(inv.TakeOne(7), "empty slot");
        Assert.False(inv.TakeOne(-1), "invalid slot");
    }

    static void HealthLoss()
    {
        var (authority, sink, inv) = Setup();
        var b = Balancing.Current;
        var v = authority.VitalsOf(Me);
        Assert.Equal(10f, b.HealthEmptyMinutes, "health empty minutes");
        Assert.Equal(1f, b.HealthMinimum, "health floor");

        v.Set(0f, 0f, 100f);
        authority.Tick(60);
        Assert.Near(90, v.Health, 1e-3, "both empty: −10 per minute (full → 0 in 10 min)");
        v.Set(0f, 80f, 100f);
        authority.Tick(60);
        Assert.Near(95, v.Health, 0.01, "only food empty: half as fast");
        v.Set(30f, 30f, 70f);
        authority.Tick(60);
        Assert.Near(70, v.Health, 0.01, "neither empty nor well fed: unchanged");

        v.Set(0f, 0f, 30f);
        Assert.True(VitalsRules.CanSprint(new PlayerVitals { Food = 90f, Water = 90f, Health = 30f }, b), "health 30: sprint allowed");
        Assert.False(VitalsRules.CanSprint(new PlayerVitals { Food = 90f, Water = 90f, Health = 20f }, b), "health 20: no sprint");
        sink.Clear();
        for (int i = 0; i < 60 * 10; i++) authority.Tick(1);
        Assert.Equal(b.HealthMinimum, v.Health, "stops at 1 (no death yet)");
        Assert.True(VitalsRules.IsWeakened(v, b), "weakened");
        Assert.Equal(1, sink.Notices(Me).Count(t => t == VitalsRules.TextWeakened), "one „geschwächt“ warning");
        Assert.Equal(b.HealthMinimum, sink.Of<VitalsEvent>(Me).Last().Health, "event carries the health");

        // Recovering above the threshold re-arms the warning.
        v.Set(100f, 100f, 30f);
        authority.Tick(1);
        v.Set(0f, 0f, 1.5f);
        sink.Clear();
        authority.Tick(30);
        Assert.Equal(1, sink.Notices(Me).Count(t => t == VitalsRules.TextWeakened), "warned again after recovering");
        Assert.True(inv.Count(Apple) == 3, "inventory untouched");
    }

    static void HealthRegen()
    {
        var (authority, sink, inv) = Setup();
        var b = Balancing.Current;
        var v = authority.VitalsOf(Me);
        v.Set(90f, 90f, 40f);
        authority.Tick(100);
        Assert.Near(50, v.Health, 0.01, "+1 per 10 s while food and water are above 50");
        v.Set(50f, 90f, 40f);
        authority.Tick(100);
        Assert.Near(40, v.Health, 0.01, "food at 50 (not above): no regeneration");
        v.Set(100f, 100f, 99.5f);
        authority.Tick(100);
        Assert.Equal(PlayerVitals.Max, v.Health, "capped at Max");

        v.Set(20f, 20f, 42f);
        v.Set(25f, 30f);
        Assert.Equal(42f, v.Health, "Set(food, water) keeps health");
        Assert.Equal(42f, v.Clone().Health, "clone copies health");
        v.Set(25f, 30f, float.NaN);
        Assert.Equal(42f, v.Health, "NaN health keeps the old value");
        v.Set(25f, 30f, -5f);
        Assert.Equal(0f, v.Health, "clamped to 0");

        // Eating answers with all three values.
        v.Set(50f, 50f, 77f);
        sink.Clear();
        authority.Handle(Me, new ConsumeSlotCommand(SlotOf(inv, Apple)));
        var e = sink.Of<VitalsEvent>(Me).Single();
        Assert.Near(77, e.Health, 1e-4, "eat event health");
        Assert.True(b.HealthRegenPerSecond > 0f, "regen on");
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>Shape of the vitals part of a player file (PlayerState lives in Godot code, not in the core).</summary>
    sealed class PlayerFile
    {
        public double? PlayerX { get; set; }
        public double? PlayerZ { get; set; }
        public List<SlotData> Inventory { get; set; }
        public PlayerVitals Vitals { get; set; }
    }

    static T Decode<T>(T message) where T : NetMessage
    {
        byte[] bytes = NetCodec.Encode(message);
        Assert.True(NetCodec.TryDecode(bytes, out var decoded, out string error), $"{typeof(T).Name} decodes ({error})");
        Assert.True(decoded is T, $"{typeof(T).Name} keeps its type");
        Assert.Equal(NetCodec.ToJson(message), NetCodec.ToJson(decoded), $"{typeof(T).Name} same JSON after the round trip");
        return (T)decoded;
    }
}
