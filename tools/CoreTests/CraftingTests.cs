using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>Handcrafting: recipes, queue and authority rules (roadmap stage 18). Owner: crafting agent.</summary>
public static class CraftingTests
{
    const int Me = NetConst.HostNetId, Other = 2;
    const string Wood = "item.wood", Sticks = "item.sticks", Stone = "item.stone", Planks = "item.planks";
    const string Flint = "item.flint", Resin = "item.resin";

    public static void Register(Action<string, Action> add)
    {
        add("craft: recipes.json loads, references known items, at least one recipe needs only one tree", RecipesFile);
        add("craft: recipe loader skips bad entries, keeps old data on broken JSON", RecipeLoaderRobustness);
        add("craft: max units, free after queue, missing text", IngredientMath);
        add("craft: queue – 0.36: ingredients taken when a unit starts, next unit starts at completion", QueueAndCompletion);
        add("craft: refused without ingredients, unknown recipe, count ≤ 0; count clamped; queue limit", Refusals);
        add("craft: missing ingredients at a unit start cancel the job, the queue moves on; held ingredients come back on cancel and are saved (0.36)", MissingAtCompletion);
        add("craft: full inventory drops the result as a pile at the player", FullInventoryPile);
        add("craft: cancel running, waiting and all jobs", Cancel);
        add("craft: two players craft independently; leaving drops the queue", TwoPlayers);
        add("craft: flint tools are faster tools (toolPower > 1 shortens the strike cycle)", FlintToolsFaster);
        add("craft: commands and CraftQueueEvent survive encode/decode; the mirror follows", NetRoundTrip);
    }

    // ---------------------------------------------------------------- fixtures

    static void LoadRecipes() =>
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    /// <summary>Records every event; To = 0 for broadcasts.</summary>
    sealed class CaptureSink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public List<T> Of<T>(int netId) where T : GameEvent =>
            Events.Where(x => x.To == 0 || x.To == netId).Select(x => x.Event).OfType<T>().ToList();
        public void Clear() => Events.Clear();
    }

    sealed class World
    {
        public WorldChanges Changes;
        public PileStore Piles;
        public GameAuthority Authority;
        public CaptureSink Sink;
        public Inventory Inv;
        public CraftQueue Queue;
    }

    /// <summary>0.34: a tool counts in the bag and in the hero's gear slots (crafted tools go into empty gear slots).</summary>
    static int Owned(Inventory inv, string item)
    {
        int n = inv.Count(item);
        for (int i = 0; i < GearRules.SlotCount; i++) n += inv.Gear(i).Item == item ? 1 : 0;
        return n;
    }

    static World Setup()
    {
        LoadRecipes();
        var w = new World
        {
            Changes = new WorldChanges(4242) { Now = 500 },
            Piles = new PileStore(),
            Sink = new CaptureSink(),
            Inv = new Inventory(24),
            Queue = new CraftQueue(),
        };
        w.Authority = new GameAuthority(w.Changes, w.Piles, new NoNodes()) { Sink = w.Sink };
        w.Inv.Add("item.stone_axe", 1);
        w.Inv.Add("item.stone_pickaxe", 1);
        w.Authority.AddPlayer(Me, w.Inv, 10, 20, null, w.Queue);
        return w;
    }

    /// <summary>Advances the game clock in small steps and ticks the authority like the game loop does.</summary>
    static void Run(World w, double seconds, double step = 0.1)
    {
        for (double t = 0; t < seconds - 1e-9; t += step)
        {
            w.Changes.Now += step;
            w.Authority.Tick(step);
        }
    }

    static RecipeDef R(string id)
    {
        var r = RecipeDatabase.Get(id);
        Assert.True(r != null, $"{id} exists");
        return r;
    }

    // ---------------------------------------------------------------- data

    static void RecipesFile()
    {
        LoadRecipes();
        Assert.Equal(0, RecipeDatabase.Warnings.Count, "recipe warnings: " + string.Join("; ", RecipeDatabase.Warnings));
        var hand = RecipeDatabase.All.Where(r => !r.NeedsStation).ToList();
        Assert.True(hand.Count is >= 5 and <= 8, $"5–8 hand recipes (got {hand.Count})");
        var problems = RecipeDatabase.CheckReferences();
        Assert.Equal(0, problems.Count, "unknown items: " + string.Join("; ", problems));
        Assert.True(RecipeDatabase.HandcraftMultiplier > 1f, "handcrafting is slower than a machine");

        var ids = new HashSet<string>();
        foreach (var r in hand)
        {
            Assert.True(r.Id.StartsWith("recipe."), $"{r.Id}: id starts with recipe.");
            Assert.True(ids.Add(r.Id), $"{r.Id}: unique");
            Assert.True(r.Handcraft, $"{r.Id}: handcraftable");
            Assert.True(r.Inputs.Count > 0 && r.Outputs.Count > 0, $"{r.Id}: inputs and outputs");
            Assert.True(r.HandcraftSeconds >= 2 && r.HandcraftSeconds <= 8, $"{r.Id}: 2–8 s by hand (got {r.HandcraftSeconds})");
            Assert.True(r.DisplayName.Length > 1 && !r.DisplayName.StartsWith("item."), $"{r.Id}: German display name");
        }

        // What one felled broadleaf tree gives at least: 1 wood and 2 sticks.
        var tree = new Inventory(24);
        tree.Add(Wood, 1);
        tree.Add(Sticks, 2);
        Assert.True(RecipeDatabase.All.Any(r => RecipeRules.MaxUnits(r, tree) >= 1), "a recipe is craftable from one tree");

        Assert.Equal(Planks, R("recipe.planks").MainOutput, "planks output");
        Assert.Equal("Bretter", R("recipe.planks").DisplayName, "planks name from the item");
        Assert.Equal("item.stone_axe", R("recipe.stone_axe").MainOutput, "lost axes can be rebuilt");
        Assert.Equal("item.stone_pickaxe", R("recipe.stone_pickaxe").MainOutput, "lost pickaxes can be rebuilt");
        Assert.True(ItemDatabase.Get(R("recipe.flint_axe").MainOutput).ToolPower > 1f, "flint axe is better");
        Assert.True(ItemDatabase.Get(R("recipe.flint_pickaxe").MainOutput).ToolPower > 1f, "flint pickaxe is better");
        Assert.True(RecipeDatabase.Get("recipe.nope") == null && RecipeDatabase.Get(null) == null, "unknown → null");
    }

    static void RecipeLoaderRobustness()
    {
        RecipeDatabase.LoadFromJson(@"// comment
{ ""handcraftMultiplier"": 3, ""recipes"": [
  { ""id"": ""recipe.a"", ""inputs"": [ { ""item"": ""item.wood"", ""count"": 2 }, { ""item"": """", ""count"": 1 } ],
    ""outputs"": [ { ""item"": ""item.planks"", ""count"": 1 } ], ""duration"": 1.5, },
  { ""id"": """", ""outputs"": [ { ""item"": ""item.planks"" } ] },
  { ""id"": ""recipe.b"", ""inputs"": [], ""outputs"": [] },
  { ""id"": ""recipe.c"", ""name"": ""Test"", ""outputs"": [ { ""item"": ""mod.thing"", ""count"": 0 }, { ""item"": ""mod.thing"", ""count"": 2 } ], ""duration"": -1 },
  { ""id"": ""recipe.a"", ""inputs"": [ { ""item"": ""item.wood"", ""count"": 1 } ], ""outputs"": [ { ""item"": ""item.planks"", ""count"": 2 } ], ""duration"": 0.1 },
]}");
        Assert.Equal(2, RecipeDatabase.All.Count, "two valid recipes (a, c)");
        Assert.Equal(3f, RecipeDatabase.HandcraftMultiplier, "multiplier read");
        var a = R("recipe.a");
        Assert.Equal(1, a.Inputs.Count, "the later recipe.a wins");
        Assert.Equal(RecipeDatabase.MinDuration, a.HandcraftSeconds, "very short durations are raised to the minimum");
        var c = R("recipe.c");
        Assert.Equal(2f, c.Duration, "bad duration → 2");
        Assert.Equal(6.0, c.HandcraftSeconds, "2 × 3");
        Assert.Equal("Test", c.DisplayName, "explicit name");
        Assert.Equal(1, RecipeDatabase.CheckReferences().Count, "mod.thing is unknown");
        Assert.True(RecipeDatabase.Warnings.Count >= 5, $"warnings for empty item, missing id, no outputs, count 0, duration, duplicate (got {RecipeDatabase.Warnings.Count})");

        Assert.Throws<JsonException>(() => RecipeDatabase.LoadFromJson("{ broken"), "broken JSON throws");
        Assert.Equal(2, RecipeDatabase.All.Count, "old recipes kept");

        RecipeDatabase.LoadFromJson(@"[ { ""id"": ""recipe.x"", ""outputs"": [ { ""item"": ""item.wood"", ""count"": 1 } ] } ]");
        Assert.Equal(1, RecipeDatabase.All.Count, "a bare array works");
        Assert.Equal(RecipeDatabase.DefaultHandcraftMultiplier, RecipeDatabase.HandcraftMultiplier, "default multiplier");
        Assert.Equal(0, R("recipe.x").Inputs.Count, "missing inputs = none");
    }

    static void IngredientMath()
    {
        LoadRecipes();
        var axe = R("recipe.stone_axe");
        var inv = new Inventory(24);
        inv.Add(Sticks, 5);
        inv.Add(Stone, 7);
        Assert.Equal(2, RecipeRules.MaxUnits(axe, inv), "min(5/2, 7/3) = 2");
        Assert.True(RecipeRules.HasIngredients(axe, inv), "one unit possible");
        inv.Add(Wood, 500);
        Assert.Equal(RecipeRules.MaxUnitsPerJob, RecipeRules.MaxUnits(R("recipe.planks"), inv), "capped at the job limit");

        // Queued jobs reserve what they will need (as far as it lasts), in queue order.
        var jobs = new List<CraftJob> { new("recipe.stone_axe", 1, 0, 5), new("recipe.stone_pickaxe", 5, 0, 5) };
        var free = RecipeRules.FreeAfterQueue(inv, jobs);
        Assert.Equal(1, free[Sticks], "5 − 2 (axe) − 2 (one pickaxe; the other 4 cannot be made)");
        Assert.Equal(1, free[Stone], "7 − 3 − 3");
        Assert.Equal(0, RecipeRules.MaxUnits(axe, free), "nothing left for another axe");
        Assert.Equal("1 Äste, 2 Stein", RecipeRules.MissingText(axe, free), "missing text");

        Assert.True(RecipeRules.TakeIngredients(axe, inv), "take one unit");
        Assert.Equal(3, inv.Count(Sticks), "sticks taken");
        Assert.Equal(4, inv.Count(Stone), "stone taken");
        var empty = new Inventory(24);
        empty.Add(Sticks, 2);
        Assert.False(RecipeRules.TakeIngredients(axe, empty), "missing stone");
        Assert.Equal(2, empty.Count(Sticks), "nothing taken when something is missing");

        var job = new CraftJob("recipe.planks", 3, 100, 4);
        Assert.Near(0.5, job.Progress(102), 1e-9, "half way");
        Assert.Near(10, job.TotalSecondsLeft(102), 1e-9, "2 s + 2 × 4 s");
        Assert.Near(1, job.Progress(200), 1e-9, "clamped");
    }

    static void QueueAndCompletion()
    {
        var w = Setup();
        w.Inv.Add(Wood, 4);
        var planks = R("recipe.planks");
        int changed = 0;
        w.Queue.Changed += () => changed++;

        w.Authority.Handle(Me, new CraftCommand("recipe.planks", 2));
        Assert.Equal(1, w.Queue.Count, "one job");
        var job = w.Queue.Current;
        Assert.Equal(2, job.Count, "two units");
        Assert.Equal(500.0, job.StartedAt, "starts now");
        Assert.Near(planks.HandcraftSeconds, job.Duration, 1e-6, "handcraft duration");
        Assert.True(changed > 0, "Changed raised");
        Assert.Equal(3, w.Inv.Count(Wood), "0.36: the running unit took its wood at the start");
        var q = w.Sink.Of<CraftQueueEvent>(Me);
        Assert.Equal(1, q.Count, "queue event sent");
        Assert.Equal(1, q[0].Jobs.Count, "with the job");
        Assert.Equal(1, w.Sink.Of<InventorySyncEvent>(Me).Count, "0.36: inventory synced at the start");
        w.Sink.Clear();

        // A second command for a waiting recipe; same recipe merges into the last job.
        w.Inv.Add(Sticks, 2);
        w.Inv.Add(Stone, 3);
        w.Authority.Handle(Me, new CraftCommand("recipe.stone_axe", 1));
        w.Authority.Handle(Me, new CraftCommand("recipe.planks", 1));
        Assert.Equal(3, w.Queue.Count, "planks, axe, planks");
        Assert.Equal(0.0, w.Queue.Jobs[1].StartedAt, "waiting jobs have StartedAt 0");
        w.Authority.Handle(Me, new CraftCommand("recipe.planks", 1));
        Assert.Equal(3, w.Queue.Count, "merged into the last planks job");
        Assert.Equal(2, w.Queue.Jobs[2].Count, "two units now");
        w.Sink.Clear();

        Run(w, planks.HandcraftSeconds - 0.25);
        Assert.Equal(3, w.Inv.Count(Wood), "not finished before the duration");
        Run(w, 0.5);
        Assert.Equal(2, w.Inv.Count(Wood), "0.36: the next unit took its wood when it started");
        Assert.Equal(2, w.Inv.Count(Planks), "two planks made");
        Assert.Equal(1, w.Queue.Current.Count, "one unit left");
        Assert.True(w.Queue.Current.StartedAt > 500 + planks.HandcraftSeconds - 0.2, "next unit started at completion");
        Assert.True(w.Sink.Of<InventorySyncEvent>(Me).Count >= 1, "inventory synced");
        var gain = w.Sink.Of<ItemsGainedEvent>(Me).Single();
        Assert.Equal(Planks, gain.Item, "gain item");
        Assert.Equal(2, gain.Count, "gain count");
        Assert.True(gain.From == null, "gain without a node");
        Assert.True(w.Sink.Of<CraftQueueEvent>(Me).Count >= 1, "queue event after the unit");
        var order = w.Sink.Events.Select(e => e.Event.GetType()).ToList();
        Assert.True(order.IndexOf(typeof(ItemsGainedEvent)) < order.LastIndexOf(typeof(CraftQueueEvent)), "gain before the queue update");

        Run(w, planks.HandcraftSeconds + 0.2);
        Assert.Equal(4, w.Inv.Count(Planks), "second unit");
        Assert.Equal("recipe.stone_axe", w.Queue.Current.RecipeId, "axe runs next");
        Run(w, R("recipe.stone_axe").HandcraftSeconds + 0.2);
        Assert.Equal(2, Owned(w.Inv, "item.stone_axe"), "second stone axe made");
        Assert.Equal(0, w.Inv.Count(Sticks) + w.Inv.Count(Stone), "axe ingredients used up");
        Run(w, planks.HandcraftSeconds * 2 + 0.4);
        Assert.Equal(0, w.Queue.Count, "queue done");
        Assert.Equal(0, w.Inv.Count(Wood), "all wood used");
        Assert.Equal(8, w.Inv.Count(Planks), "4 units × 2 planks");
        Assert.Equal(0, w.Sink.Of<CraftQueueEvent>(Me).Last().Jobs.Count, "last queue event: empty");
    }

    static void Refusals()
    {
        var w = Setup();
        w.Authority.Handle(Me, new CraftCommand("recipe.stone_axe", 1));
        Assert.Equal(0, w.Queue.Count, "no ingredients → not queued");
        var notice = w.Sink.Of<NoticeEvent>(Me).Single();
        Assert.True(notice.Warning && notice.Text.StartsWith(GameAuthority.TextCraftMissing), $"warning notice ({notice.Text})");
        Assert.True(notice.Text.Contains("„Steinaxt“") && notice.Text.Contains("2 Äste") && notice.Text.Contains("3 Stein"), $"names recipe and missing items ({notice.Text})");
        w.Sink.Clear();

        w.Inv.Add(Wood, 200);
        w.Authority.Handle(Me, new CraftCommand("recipe.unknown", 1));
        w.Authority.Handle(Me, new CraftCommand(null, 1));
        w.Authority.Handle(Me, new CraftCommand("recipe.planks", 0));
        w.Authority.Handle(Me, new CraftCommand("recipe.planks", -5));
        Assert.Equal(0, w.Queue.Count, "ignored");
        Assert.Equal(0, w.Sink.Events.Count, "silently");

        w.Authority.Handle(Me, new CraftCommand("recipe.planks", 5000));
        Assert.Equal(RecipeRules.MaxUnitsPerJob, w.Queue.Current.Count, "count clamped");
        w.Authority.Handle(Me, new CraftCommand("recipe.planks", 5));
        Assert.Equal(2, w.Queue.Count, "a full job is not merged: the second command is a new job (101 wood still free)");

        // Queue limit: alternate recipes so nothing merges.
        w = Setup();
        w.Inv.Add(Wood, 50);
        for (int i = 0; i < RecipeRules.MaxJobs; i++)
            w.Authority.Handle(Me, new CraftCommand(i % 2 == 0 ? "recipe.planks" : "recipe.sticks", 1));
        Assert.Equal(RecipeRules.MaxJobs, w.Queue.Count, "queue filled");
        w.Sink.Clear();
        w.Authority.Handle(Me, new CraftCommand("recipe.planks", 1));
        Assert.Equal(RecipeRules.MaxJobs, w.Queue.Count, "limit kept");
        Assert.True(w.Sink.Of<NoticeEvent>(Me).Single().Text.StartsWith(GameAuthority.TextCraftQueueFull), "queue full notice");
        w.Authority.Handle(Me, new CraftCommand("recipe.sticks", 1));
        Assert.Equal(2, w.Queue.Jobs[^1].Count, "merging into the last job still works when full");

        // Reserved ingredients count: 1 wood, already queued for planks → a second wood recipe is refused.
        w = Setup();
        w.Inv.Add(Wood, 1);
        w.Authority.Handle(Me, new CraftCommand("recipe.planks", 1));
        w.Sink.Clear();
        w.Authority.Handle(Me, new CraftCommand("recipe.sticks", 1));
        Assert.Equal(1, w.Queue.Count, "wood reserved by the planks");
        Assert.True(w.Sink.Of<NoticeEvent>(Me).Single().Text.Contains("„Äste schnitzen“"), "missing notice for the second recipe");
    }

    static void MissingAtCompletion()
    {
        var w = Setup();
        w.Inv.Add(Wood, 1);
        w.Inv.Add(Sticks, 2);
        w.Inv.Add(Stone, 3);
        w.Authority.Handle(Me, new CraftCommand("recipe.stone_axe", 2)); // enough for one
        w.Authority.Handle(Me, new CraftCommand("recipe.planks", 1));
        w.Sink.Clear();
        Run(w, R("recipe.stone_axe").HandcraftSeconds + 0.2);
        Assert.Equal(2, Owned(w.Inv, "item.stone_axe"), "first axe made");
        // 0.36: the second axe can not start (its ingredients are taken at the start): cancelled, the queue moves on.
        Assert.Equal("recipe.planks", w.Queue.Current?.RecipeId, "the queue moved on to the planks");
        Assert.Equal(0, w.Inv.Count(Wood), "0.36: the planks took their wood when they started");
        var notice = w.Sink.Of<NoticeEvent>(Me).Single();
        Assert.True(notice.Warning && notice.Text.Contains("abgebrochen") && notice.Text.Contains("„Steinaxt“"), $"cancel notice ({notice.Text})");
        Assert.Equal(1, w.Sink.Of<ItemsGainedEvent>(Me).Count, "only the first axe gained");
        Run(w, R("recipe.planks").HandcraftSeconds + 0.2);
        Assert.Equal(0, w.Queue.Count, "planks done");
        Assert.Equal(2, w.Inv.Count(Planks), "planks made from the held wood");

        // 0.36: a running unit's ingredients can not be thrown away; cancelling gives them back.
        w.Inv.Add(Wood, 1);
        w.Authority.Handle(Me, new CraftCommand("recipe.planks", 1));
        Assert.Equal(0, w.Inv.Count(Wood), "taken when the unit starts");
        Assert.Equal(1, w.Inv.CraftHeld.Count, "held");
        Assert.True(w.Inv.ToSaveData().Any(d => d.Item == Wood && d.Count == 1), "a save keeps the held wood");
        w.Authority.Handle(Me, new CancelCraftCommand(0));
        Assert.Equal(1, w.Inv.Count(Wood), "cancel gives it back");
        Assert.Equal(0, w.Inv.CraftHeld.Count, "nothing held any more");
    }

    static void FullInventoryPile()
    {
        var w = Setup();
        w.Inv.Add(Wood, 1);
        foreach (var id in new[] { Stone, Wood }) w.Inv.Add(id, w.Inv.SpaceFor(id));
        Assert.True(w.Inv.IsFull, "full");
        int wood = w.Inv.Count(Wood);
        w.Authority.Handle(Me, new CraftCommand("recipe.planks", 1));
        Run(w, R("recipe.planks").HandcraftSeconds + 0.2);
        Assert.Equal(wood - 1, w.Inv.Count(Wood), "wood taken");
        Assert.Equal(1, w.Piles.All.Count, "a pile");
        var pile = w.Piles.All.Single();
        Assert.Near(10, pile.X, 0.01, "pile at the player x");
        Assert.Near(20, pile.Z, 0.01, "pile at the player z");
        int inInv = w.Inv.Count(Planks);
        int onPile = pile.Items.Where(s => s.Item == Planks).Sum(s => s.Count);
        Assert.Equal(2, inInv + onPile, "both planks exist");
        Assert.True(onPile >= 1, "at least one on the pile");
        Assert.Equal(1, w.Sink.Of<PileUpsertEvent>(Me).Count, "pile broadcast");
        Assert.True(w.Sink.Events.Any(e => e.To == 0 && e.Event is PileUpsertEvent), "to everybody");
        Assert.Equal(GameAuthority.TextInventoryFullDropped, w.Sink.Of<NoticeEvent>(Me).Single().Text, "notice");
        var gains = w.Sink.Of<ItemsGainedEvent>(Me);
        Assert.Equal(inInv, gains.Sum(g => g.Count), "gain reports only what went into the inventory");
    }

    static void Cancel()
    {
        var w = Setup();
        w.Inv.Add(Wood, 10);
        w.Inv.Add(Sticks, 4);
        w.Inv.Add(Stone, 6);
        w.Authority.Handle(Me, new CraftCommand("recipe.planks", 3));
        w.Authority.Handle(Me, new CraftCommand("recipe.stone_axe", 1));
        w.Authority.Handle(Me, new CraftCommand("recipe.stone_pickaxe", 1));
        Run(w, 1.0);
        w.Sink.Clear();

        // Waiting job in the middle.
        w.Authority.Handle(Me, new CancelCraftCommand(1));
        Assert.Equal("recipe.planks recipe.stone_pickaxe", string.Join(" ", w.Queue.Jobs.Select(j => j.RecipeId)), "axe removed");
        Assert.Equal(500.0, w.Queue.Current.StartedAt, "running unit keeps its start");
        Assert.Equal(2, w.Sink.Of<CraftQueueEvent>(Me).Single().Jobs.Count, "queue event");

        // Running job: the next one starts now.
        double now = w.Changes.Now;
        w.Authority.Handle(Me, new CancelCraftCommand(0));
        Assert.Equal("recipe.stone_pickaxe", w.Queue.Current.RecipeId, "pickaxe runs");
        Assert.Equal(now, w.Queue.Current.StartedAt, "restarted at the cancel time");
        Assert.Equal(10, w.Inv.Count(Wood), "nothing was taken by the cancelled job");

        // Out of range: ignored.
        w.Sink.Clear();
        w.Authority.Handle(Me, new CancelCraftCommand(5));
        w.Authority.Handle(Me, new CancelCraftCommand(-7));
        Assert.Equal(1, w.Queue.Count, "unchanged");
        Assert.Equal(0, w.Sink.Events.Count, "no events");

        // All.
        w.Authority.Handle(Me, new CraftCommand("recipe.planks", 2));
        w.Authority.Handle(Me, new CancelCraftCommand(-1));
        Assert.Equal(0, w.Queue.Count, "all cancelled");
        Assert.Equal(0, w.Sink.Of<CraftQueueEvent>(Me).Last().Jobs.Count, "empty queue sent");
        Run(w, 10);
        Assert.Equal(0, w.Inv.Count(Planks), "no planks after cancelling");
        Assert.Equal(1, Owned(w.Inv, "item.stone_pickaxe"), "no new pickaxe after cancelling");
    }

    static void TwoPlayers()
    {
        var w = Setup();
        var inv2 = new Inventory(24);
        w.Authority.AddPlayer(Other, inv2, 50, 50);
        var q2 = w.Authority.CraftingOf(Other);
        Assert.True(q2 != null && q2.Count == 0, "second player has an empty queue");
        w.Inv.Add(Wood, 2);
        inv2.Add(Sticks, 2);
        inv2.Add(Stone, 3);

        w.Authority.Handle(Me, new CraftCommand("recipe.planks", 2));
        w.Changes.Now += 1;
        w.Authority.Handle(Other, new CraftCommand("recipe.stone_axe", 1));
        w.Authority.Handle(Other, new CraftCommand("recipe.planks", 1)); // player 2 has no wood
        Assert.Equal(1, q2.Count, "player 2: only the axe");
        Assert.Equal(1, w.Queue.Count, "player 1: planks");
        Assert.True(w.Sink.Events.Where(e => e.Event is CraftQueueEvent).All(e => e.To == Me || e.To == Other), "queue events go to the owner only");

        Run(w, R("recipe.stone_axe").HandcraftSeconds + 0.3);
        Assert.Equal(1, Owned(inv2, "item.stone_axe"), "player 2 got the axe");
        Assert.Equal(0, inv2.Count(Planks), "player 2 got no planks");
        Assert.True(w.Inv.Count(Planks) >= 2, "player 1 got planks");
        Assert.Equal(1, Owned(w.Inv, "item.stone_axe"), "player 1 still has one axe");
        Assert.True(w.Sink.Events.Where(e => e.Event is ItemsGainedEvent g && g.Item == "item.stone_axe").All(e => e.To == Other), "axe gain to player 2 only");

        // Player 2 queues again and leaves: the queue is dropped, nothing taken.
        inv2.Add(Wood, 1);
        w.Authority.Handle(Other, new CraftCommand("recipe.planks", 1));
        Assert.Equal(1, q2.Count, "queued");
        w.Authority.RemovePlayer(Other);
        Assert.Equal(0, q2.Count, "dropped when leaving");
        Assert.Equal(1, inv2.Count(Wood), "nothing taken");
        Run(w, 10);
        Assert.Equal(0, inv2.Count(Planks), "no crafting after leaving");
        Assert.True(w.Authority.CraftingOf(Other) == null, "player gone");
    }

    static void FlintToolsFaster()
    {
        LoadRecipes();
        var tree = ResourceDatabase.Get(ResourceDatabase.BroadleafTree);
        var rock = ResourceDatabase.Get(ResourceDatabase.Rock);
        Assert.True(GameAuthority.StrikeCycle(tree, ItemDatabase.Get("item.flint_axe")) < GameAuthority.StrikeCycle(tree, ItemDatabase.Get("item.stone_axe")), "flint axe fells faster");
        Assert.True(GameAuthority.StrikeCycle(rock, ItemDatabase.Get("item.flint_pickaxe")) < GameAuthority.StrikeCycle(rock, ItemDatabase.Get("item.stone_pickaxe")), "flint pickaxe mines faster");
        var inv = new Inventory(24);
        inv.Add("item.stone_axe", 1);
        inv.Add("item.flint_axe", 1);
        Assert.Equal("item.flint_axe", inv.BestTool("axe").Id, "the better axe is used");
    }

    static T RoundTrip<T>(T message) where T : NetMessage
    {
        byte[] bytes = NetCodec.Encode(message);
        Assert.True(NetCodec.TryDecode(bytes, out var decoded, out string error), $"{typeof(T).Name} decodes ({error})");
        Assert.True(decoded is T, $"{typeof(T).Name} keeps its type");
        Assert.Equal(NetCodec.ToJson(message), NetCodec.ToJson(decoded), $"{typeof(T).Name} same JSON");
        return (T)decoded;
    }

    static void NetRoundTrip()
    {
        var craft = RoundTrip(new CommandMsg(new CraftCommand("recipe.stone_axe", 3))).Command as CraftCommand;
        Assert.True(craft != null && craft.RecipeId == "recipe.stone_axe" && craft.Count == 3, "CraftCommand");
        var cancel = RoundTrip(new CommandMsg(new CancelCraftCommand(-1))).Command as CancelCraftCommand;
        Assert.True(cancel != null && cancel.Index == -1, "CancelCraftCommand");
        Assert.True(NetCodec.ToJson(new CommandMsg(new CraftCommand("r", 1))).Contains("\"craft\""), "type tag craft");

        var jobs = new List<CraftJob> { new("recipe.planks", 2, 1234.5, 3), new("recipe.stone_axe", 1, 0, 5) };
        var ev = RoundTrip(new EventMsg(new CraftQueueEvent(jobs))).Event as CraftQueueEvent;
        Assert.True(ev != null && ev.Jobs.Count == 2, "CraftQueueEvent");
        Assert.Equal(jobs[0], ev.Jobs[0], "running job equal");
        Assert.Equal(jobs[1], ev.Jobs[1], "waiting job equal");
        var empty = RoundTrip(new EventMsg(new CraftQueueEvent(new List<CraftJob>()))).Event as CraftQueueEvent;
        Assert.Equal(0, empty.Jobs.Count, "empty queue");

        // A client mirror fed with the authority's events (through the codec) shows the same queue and inventory.
        var w = Setup();
        var inv2 = new Inventory(24);
        inv2.Add(Wood, 2);
        w.Authority.AddPlayer(Other, inv2, 0, 0);
        var mirrorInv = new Inventory(24);
        mirrorInv.LoadData(inv2.ToData());
        var sent = new List<GameCommand>();
        var mirror = new ClientMirror(new WorldChanges(4242), new PileStore(), mirrorInv, Other, sent.Add);
        int queueChanged = 0;
        mirror.Crafting.Changed += () => queueChanged++;
        void Pump()
        {
            foreach (var c in sent) w.Authority.Handle(Other, RoundTrip(new CommandMsg(c)).Command);
            sent.Clear();
            foreach (var (to, e) in w.Sink.Events)
                if (to == 0 || to == Other) mirror.Deliver(RoundTrip(new EventMsg(e)).Event);
            w.Sink.Clear();
        }
        mirror.Send(new CraftCommand("recipe.planks", 2));
        Pump();
        Assert.Equal(1, mirror.Crafting.Count, "mirror queue");
        Assert.Equal(w.Authority.CraftingOf(Other).Current, mirror.Crafting.Current, "same job");
        Assert.True(queueChanged > 0, "mirror raised Changed");
        Run(w, R("recipe.planks").HandcraftSeconds * 2 + 0.4);
        Pump();
        Assert.Equal(0, mirror.Crafting.Count, "mirror queue done");
        Assert.Equal(4, mirrorInv.Count(Planks), "mirror inventory has the planks");
        Assert.Equal(0, mirrorInv.Count(Wood), "and no wood");
    }
}
