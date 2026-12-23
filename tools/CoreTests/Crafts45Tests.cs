using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.45 (agent F): Ziegelei, Weberei and the tools (hammers) of workshop workers.</summary>
public static class Crafts45Tests
{
    const int Team = VillageRules.DefaultTeam;
    const string Wood = SmeltRules.Wood, Coal = SmeltRules.Coal, Bar = IronRules.Bar, Stone = CraftRules45.Stone, Brick = CraftRules45.Brick;

    public static void Register(Action<string, Action> add)
    {
        add("0.45: Ziegelei, Weberei, cloth and hammers – data, research, cloth has a use", Data);
        add("0.45: the Ziegelei burns 3 stone to 2 bricks, fuel and wood reserve like the Schmelze, carriers bring them to the store", Bricks);
        add("0.45: the Weberei weaves wool without fuel and says when wool is missing", Cloth);
        add("0.45: a workshop worker fetches a hammer, works 20 % (iron 40 %) faster, it wears and breaks, then the normal speed", HammerWork);
        add("0.45: without hammers in the store nothing changes; carriers with a load do not go", NoHammer);
        add("0.45: hammers speed up the mill and the sawmill too; coarse steps as fine ones", OtherShops);
        add("0.45: the Werkzeugmacher makes hammers on order only after the research, iron ones while there are bars", Ordered);
        add("0.45: a whole village: sawyers get iron hammers from the Werkzeugmacher, carriers do the rest, nothing is made for nothing", Village45);
        add("gear49: the Werkzeugmacher makes axes of iron and steel when they are researched and the metal is there", BetterTools49);
        add("0.45: the hammer slot in the compact tool text (save, network), default workers send nothing", Encoding);
    }

    sealed class Sink : IEventSink
    {
        public void Send(int netId, GameEvent e) { }
        public void Broadcast(GameEvent e) { }
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static void LoadData()
    {
        Program.LoadRealData();
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
    }

    /// <summary>Town centre at (0, 0), the building at (20, 4); only "Handwerk" is staffed, transport on request.</summary>
    static (GameAuthority A, Building B) Setup(string id, bool transport = false, params string[] techs)
    {
        LoadData();
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = new Sink(), GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false,
        };
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        a.Village = new VillageStore();
        a.Tech = new TechStore();
        foreach (var t in techs) a.Tech.Team(Team).Researched.Add(t);
        a.SetJobPriorities(Team, new Dictionary<string, int>
        {
            ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = transport ? JobRules.MaxPriority : 0, ["craft"] = JobRules.MaxPriority,
        });
        return (a, a.Buildings.Add(new Building { Def = id, X = 20, Z = 4, Team = Team, Storage = new List<SlotData>() }));
    }

    static double Run(GameAuthority a, double seconds, Func<bool> until = null, Action each = null, double step = 0.1)
    {
        double t = 0;
        for (; t < seconds; t += step)
        {
            a.Changes.Now += step;
            a.Tick(step);
            each?.Invoke();
            if (until != null && until()) return t;
        }
        return t;
    }

    static Unit Worker(GameAuthority a, Building b, string hammer = null)
    {
        var f = b.GetFootprint();
        var u = a.Units.Get(a.SpawnWorker(Team, f.CenterX, f.Z0 - 2.0));
        u.SetTool(ShopToolRules.Slot, hammer, 0);
        (u.Order, u.Target) = (UnitOrder.Work, b.Id);
        return u;
    }

    static int Stored(Building b, string item) => GameAuthority.StoredCount(b, item);

    static void Data()
    {
        LoadData();
        foreach (var id in new[] { CraftRules45.Brickworks, CraftRules45.Weaving })
        {
            var def = BuildingDatabase.Get(id);
            var p = SmeltRules.Of(id);
            Assert.True(def != null && p != null && def.Category == "Produktion" && def.Age == "age.craft" && def.WorkerSlots > 0, $"{id}: production building of the age Handwerk");
            Assert.True(JobRules.IsInput(def, p.Input) && !JobRules.IsInput(def, p.Output) && VillageRules.CanDeposit(p.Output), $"{id}: material in, product into the store");
            Assert.True(UpgradeRules.CanUpgrade(def) && EntranceRules.HasEntrance(def) && ShopToolRules.UsesTool(id), $"{id}: levels, a door, uses a hammer");
            Assert.Equal(p.OutputCount, TransportRules.OutputStep(id, p.Output), $"{id}: room for a batch");
        }
        foreach (var f in SmeltRules.Fuels) Assert.True(JobRules.IsInput(BuildingDatabase.Get(CraftRules45.Brickworks), f), $"{f} can be brought");
        Assert.True(TechRules.RequiredTechs(CraftRules45.Brickworks).SequenceEqual(new[] { "tech.masonry" }), "the Ziegelei needs Steinmetzkunst");
        Assert.True(SmeltRules.HasReserve(CraftRules45.Brickworks) && SmeltRules.HasFuelOrder(CraftRules45.Brickworks), "fuel order and wood reserve");
        Assert.True(!SmeltRules.HasReserve(CraftRules45.Weaving) && !SmeltRules.KeepsWood(CraftRules45.Weaving) && SmeltRules.Managed(CraftRules45.Weaving), "no wood in the Weberei");
        Assert.True(RecipeDatabase.All.Any(r => r.Inputs.Any(i => i.Item == CraftRules45.Cloth) && r.Outputs.Any(o => o.Item == CraftRules45.ClothVest)), "cloth becomes a vest");
        var stone = ItemDatabase.Get(ShopToolRules.StoneHammer);
        var iron = ItemDatabase.Get(ShopToolRules.IronHammer);
        Assert.True(Math.Abs(ShopToolRules.Speed(stone) - 1.2) < 1e-9 && Math.Abs(ShopToolRules.Speed(iron) - 1.4) < 1e-9 && ShopToolRules.Speed(null) == 1, "speeds");
        Assert.True(iron.Durability > stone.Durability * 2, "iron lasts longer");
        foreach (var (item, tech) in new[] { (ShopToolRules.StoneHammer, ShopToolRules.Tech), (ShopToolRules.IronHammer, ShopToolRules.IronTech) })
        {
            var t = new TechTeamData();
            Assert.True(!ShopToolRules.Known(t, item) && ShopToolRules.MissingTech(t, item) == tech, $"{item}: needs {tech}");
            t.Researched.Add(tech);
            Assert.True(ShopToolRules.Known(t, item) && ShopToolRules.Known(new TechTeamData(), "item.stone_axe"), $"{item}: known after {tech}");
            Assert.True(CraftSources.Of(item, new TechTeamData()).Any(s => s.Workers && s.Lock?.Contains(TechRules.NameOf(tech)) == true), $"{item}: the tooltip names the research");
        }
        Assert.False(ShopToolRules.UsesTool(ToolMakingRules.Toolmaker), "the Werkzeugmacher has his own tools");
    }

    static void Bricks()
    {
        var (a, b) = Setup(CraftRules45.Brickworks, transport: true);
        a.Village.Add(Team, Stone, 24);
        a.Village.Add(Team, Wood, SmeltRules.DefaultReserve + 20);
        for (int i = 0; i < 3; i++) a.SpawnWorker(Team, -3 - i, -3);
        var u = Worker(a, b);
        bool inside = false;
        int made = 0, lowest = int.MaxValue;
        a.Smelted += (x, item, n) => { if (item == Brick) made += n; };
        Run(a, 600, () => made >= 16, () =>
        {
            inside |= u.Activity == UnitActivity.Inside && b.Food?.Working == true && b.BurnItem == Wood;
            lowest = Math.Min(lowest, a.Village.Count(Team, Wood));
        });
        Assert.True(inside && made == 16, $"24 stone → 16 bricks over a wood fire ({made})");
        Assert.True(lowest >= SmeltRules.DefaultReserve, $"the wood reserve stays ({lowest})");
        Run(a, 60, () => u.WaitReason == SmeltRules.TextNoStone);
        Assert.Equal(SmeltRules.TextNoStone, u.WaitReason, "then says what is missing");
        Assert.True(WaitReasons.Hint(u.WaitReason)?.Contains("Stein") == true, "with a hint");
        a.Village.Add(Team, Stone, 60);
        Run(a, 600, () => a.Village.Count(Team, Brick) > 0);
        Assert.True(a.Village.Count(Team, Brick) > 0, "carriers bring bricks to the store when the kiln's output is full");
    }

    static void Cloth()
    {
        var (a, b) = Setup(CraftRules45.Weaving, transport: true);
        a.Village.Add(Team, CraftRules45.Wool, 9);
        a.SpawnWorker(Team, -3, -3);
        var u = Worker(a, b);
        int made = 0;
        a.Smelted += (x, item, n) => made += n;
        Run(a, 400, () => made >= 4);
        Assert.True(made == 4 && Stored(b, CraftRules45.Cloth) == 4 && b.BurnItem == null, $"8 wool → 4 cloth without a fire ({made})");
        Run(a, 60, () => u.WaitReason == SmeltRules.TextNoWool);
        Assert.Equal(SmeltRules.TextNoWool, u.WaitReason, "one wool is not enough");
    }

    /// <summary>Seconds one worker inside needs per batch of the Weberei (from the first batch to the last of <paramref name="n"/>).</summary>
    static double BatchSeconds(GameAuthority a, Building b, int n, double step = 0.05)
    {
        a.InsertInto(b, CraftRules45.Wool, n * 2 + 4);
        int made = 0;
        double first = 0, t = 0, last = 0;
        void Count(Building x, string item, int c)
        {
            if (++made == 1) first = t;
            last = t;
        }
        a.Smelted += Count;
        while (made <= n && t < 600)
        {
            a.Changes.Now += step;
            a.Tick(step);
            t += step;
        }
        a.Smelted -= Count;
        return (last - first) / n;
    }

    static void HammerWork()
    {
        foreach (var (hammer, seconds) in new[] { ((string)null, 15.0), (ShopToolRules.StoneHammer, 12.5), (ShopToolRules.IronHammer, 15 / 1.4) })
        {
            var (a, b) = Setup(CraftRules45.Weaving);
            Worker(a, b, hammer);
            double s = BatchSeconds(a, b, 5);
            Assert.True(Math.Abs(s - seconds) < 0.2, $"{hammer ?? "no hammer"}: {s:0.00} s per cloth, expected {seconds:0.00}");
        }
        {
            // He comes out, takes the better one of the store, goes back in; wear by time; at its end it breaks.
            var (a, b) = Setup(CraftRules45.Weaving);
            var u = Worker(a, b);
            a.InsertInto(b, CraftRules45.Wool, 40);
            Run(a, 30, () => u.Activity == UnitActivity.Inside);
            a.Village.Add(Team, ShopToolRules.StoneHammer, 1);
            a.Village.Add(Team, ShopToolRules.IronHammer, 1);
            string taken = null;
            a.UnitToolTaken += (x, item) => taken = item;
            bool fetching = false;
            Run(a, 90, () => taken != null && u.Activity == UnitActivity.Inside, () => fetching |= u.Fetching);
            Assert.True(fetching && taken == ShopToolRules.IronHammer && u.Tool3 == taken && a.Village.Count(Team, taken) == 0 && u.Activity == UnitActivity.Inside, $"fetched the iron one and went back in ({taken}, {u.Activity})");
            int wear0 = u.Wear3;
            Run(a, 40);
            Assert.True(u.Wear3 - wear0 is >= 8 and <= 11, $"40 s of work wear it by about 10 ({u.Wear3 - wear0})");
            string broke = null;
            a.UnitToolBroke += (x, item) => broke = item;
            u.SetTool(ShopToolRules.Slot, ShopToolRules.IronHammer, ItemDatabase.Get(ShopToolRules.IronHammer).Durability - 2);
            taken = null;
            Run(a, 120, () => broke != null);
            Assert.Equal(ShopToolRules.IronHammer, broke, "it breaks");
            Run(a, 60, () => taken != null);
            Assert.Equal(ShopToolRules.StoneHammer, taken, "then he takes the stone one");
        }
    }

    static void NoHammer()
    {
        var (a, b) = Setup(CraftRules45.Weaving);
        var u = Worker(a, b);
        a.InsertInto(b, CraftRules45.Wool, 20);
        bool left = false, was = false;
        int made = 0;
        a.Smelted += (x, item, n) => made += n;
        Run(a, 100, null, () =>
        {
            was |= u.Activity == UnitActivity.Inside;
            left |= was && u.Activity != UnitActivity.Inside;
        });
        Assert.True(was && !left && made >= 6 && !u.Fetching, $"works on inside at the normal speed ({made})");
        var (c, d) = Setup(FoodRules.Field); // no workshop: the field worker leaves hammers alone
        var farmer = Worker(c, d);
        c.Village.Add(Team, ShopToolRules.StoneHammer, 1);
        Run(c, 40);
        Assert.True(farmer.Tool3 == null && c.Village.Count(Team, ShopToolRules.StoneHammer) == 1, "only workshops use hammers");
    }

    static void OtherShops()
    {
        foreach (string id in new[] { SawmillRules.Sawmill, FoodRules.Mill })
            foreach (double step in new[] { 0.1, 1.0 })
            {
                int Made(string hammer)
                {
                    var (a, b) = Setup(id);
                    a.InsertInto(b, id == FoodRules.Mill ? FoodRules.Grain : Wood, 60);
                    var u = Worker(a, b, hammer);
                    string product = id == FoodRules.Mill ? FoodRules.Bread : SawmillRules.Planks;
                    int total = 0;
                    Run(a, 30, () => u.Activity == UnitActivity.Inside);
                    Run(a, 160, null, () => total += a.ExtractFrom(b, i => i == product, 500).Count, step);
                    return total;
                }
                int plain = Made(null), iron = Made(ShopToolRules.IronHammer);
                Assert.True(plain > 0 && iron >= plain * 1.2 && iron <= plain * 1.6, $"{id}, steps of {step} s: {plain} → {iron}");
            }
    }

    static void Ordered()
    {
        foreach (var (iron, techs, bars) in new[]
                 {
                     (false, Array.Empty<string>(), 5),
                     (false, new[] { ShopToolRules.Tech }, 5),
                     (true, new[] { ShopToolRules.Tech, ShopToolRules.IronTech }, 5),
                     (false, new[] { ShopToolRules.Tech, ShopToolRules.IronTech }, 0),
                 })
        {
            var (a, b) = Setup(CraftRules45.Weaving, true, techs);
            var shop = a.Buildings.Add(new Building { Def = ToolMakingRules.Toolmaker, X = 12, Z = -12, Team = Team, Storage = new List<SlotData>() });
            a.Village.Add(Team, Wood, 60);
            a.Village.Add(Team, Stone, 60);
            if (bars > 0) a.Village.Add(Team, Bar, bars);
            a.InsertInto(b, CraftRules45.Wool, 100);
            var u = Worker(a, b);
            Worker(a, shop);
            a.Handle(NetConst.HostNetId, new TransportCommand(TransportCommand.Role, Units: new List<long> { a.SpawnWorker(Team, -3, -6), a.SpawnWorker(Team, -5, -6) }, Value: 1));
            var forged = new HashSet<string>();
            a.ToolForged += (x, item) => forged.Add(item);
            Run(a, techs.Length == 0 ? 120 : 400, () => u.Tool3 != null);
            string want = techs.Length == 0 ? null : iron ? ShopToolRules.IronHammer : ShopToolRules.StoneHammer;
            string text = $"techs {techs.Length}, {bars} bars: hammer {u.Tool3 ?? "-"}, forged {string.Join(",", forged)}, bars in the store {a.Village.Count(Team, Bar)}";
            Assert.Equal(want, u.Tool3, text);
            Assert.True(u.Making == null, "he never makes one himself");
            if (!iron) Assert.Equal(bars, a.Village.Count(Team, Bar), "no iron is carried for nothing: " + text);
        }
    }

    /// <summary>0.49: axes too are made of the best metal the clan knows and has; the worker who misses one gets it.</summary>
    static void BetterTools49()
    {
        foreach (var (want, bar, steel, techs) in new[]
                 {
                     ("item.stone_axe", 6, 6, Array.Empty<string>()),
                     ("item.iron_axe", 6, 6, new[] { ShopToolRules.IronTech }),
                     ("item.steel_axe", 6, 6, new[] { ShopToolRules.IronTech, "tech.steel_tools" }),
                     ("item.iron_axe", 6, 0, new[] { ShopToolRules.IronTech, "tech.steel_tools" }),
                     ("item.stone_axe", 0, 0, new[] { ShopToolRules.IronTech, "tech.steel_tools" }),
                 })
        {
            var (a, b) = Setup(CraftRules45.Weaving, true, techs);
            var shop = a.Buildings.Add(new Building { Def = ToolMakingRules.Toolmaker, X = 12, Z = -12, Team = Team, Storage = new List<SlotData>() });
            a.Village.Add(Team, Wood, 60);
            a.Village.Add(Team, Stone, 60);
            if (bar > 0) a.Village.Add(Team, Bar, bar);
            if (steel > 0) a.Village.Add(Team, "item.steel", steel);
            Worker(a, shop);
            a.Handle(NetConst.HostNetId, new TransportCommand(TransportCommand.Role, Units: new List<long> { a.SpawnWorker(Team, -3, -6), a.SpawnWorker(Team, -5, -6) }, Value: 1));
            var forged = new List<string>();
            a.ToolForged += (x, item) => forged.Add(item);
            Run(a, 300, () => forged.Any(i => i.EndsWith("_axe")));
            string text = $"techs {techs.Length}, {bar} iron, {steel} steel: forged {string.Join(",", forged)}";
            Assert.Equal(want, forged.FirstOrDefault(i => i.EndsWith("_axe")), text);
        }
    }

    /// <summary>Only "Handwerk" and "Transport" staffed, the workers choose themselves (like the tour step "shoptools45").</summary>
    static void Village45()
    {
        var (a, b) = Setup(SawmillRules.Sawmill, true, ShopToolRules.Tech, ShopToolRules.IronTech);
        var shop = a.Buildings.Add(new Building { Def = ToolMakingRules.Toolmaker, X = 12, Z = -12, Team = Team, Storage = new List<SlotData>() });
        a.Buildings.Add(new Building { Def = VillageRules.Storehouse, X = 30, Z = -2, Team = Team });
        a.Village.Add(Team, Wood, 180);
        a.Village.Add(Team, Stone, 120);
        a.Village.Add(Team, Bar, 14); // 0.49: axes, pickaxes and rakes are made of iron too
        for (int i = 0; i < 9; i++) a.SpawnWorker(Team, 14 + i, -2);
        var forged = new List<string>();
        var taken = new List<string>();
        a.ToolForged += (x, item) => forged.Add(item);
        a.UnitToolTaken += (x, item) => taken.Add(item);
        Run(a, 300);
        string text = $"forged {string.Join(",", forged)}, taken {string.Join(",", taken)}, stock {a.Village.Count(Team, ShopToolRules.IronHammer)}";
        Assert.True(taken.Count(t => t == ShopToolRules.IronHammer) == 2 && a.Units.All.Count(u => u.Tool3 != null) == 2, "both sawyers have one: " + text);
        Assert.True(forged.Count(ShopToolRules.IsShopTool) <= 2 + ToolMakingRules.Reserve && !forged.Contains(ShopToolRules.StoneHammer), "not more than the reserve, iron while there are bars: " + text);
   }

    static void Encoding()
    {
        LoadData();
        var u = new Unit { Kind = UnitRules.Worker };
        Assert.Equal(null, u.ToolsData, "the start kit is not sent");
        u.SetTool(ShopToolRules.Slot, ShopToolRules.IronHammer, 17);
        var back = JsonSerializer.Deserialize<Unit>(JsonSerializer.Serialize(u));
        Assert.True(back.Tool3 == ShopToolRules.IronHammer && back.Wear3 == 17 && back.Tool0 == UnitRules.DefaultAxe && back.Tool2 == UnitRules.DefaultRake, "round trip");
        var copy = new Unit();
        copy.CopyFrom(u);
        Assert.True(copy.Tool3 == u.Tool3 && copy.Wear3 == 17, "mirrors copy it");
        u.SetTool(ShopToolRules.Slot, null, 0);
        u.SetTool(0, null, 0);
        back.ToolsData = u.ToolsData;
        Assert.True(back.Tool3 == null && back.Tool0 == null && back.Tool1 == UnitRules.DefaultPickaxe, "an empty slot clears the mirror's hammer");
        back.SetTool(ShopToolRules.Slot, ShopToolRules.StoneHammer, 3);
        back.ToolsData = null;
        Assert.True(back.Tool3 == null, "the start kit has no hammer");
    }
}
