using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.46 (package A): Mechanikwerkstatt, Hochofen and Fabrik with their goods.</summary>
public static class Industry46Tests
{
    const int Team = VillageRules.DefaultTeam;
    const string Bar = IronRules.Bar, Planks = SawmillRules.Planks, Coal = SmeltRules.Coal, Brick = CraftRules45.Brick;
    const string Gear = IndustryRules46.Gear, Steel = IndustryRules46.Steel, Coil = IndustryRules46.Coil;

    public static void Register(Action<string, Action> add)
    {
        add("0.46: gears, steel, coils and their workshops – data, research, texts, what they are needed for", Data);
        add("0.46: the Mechanikwerkstatt takes two materials and says which one is missing", Gears);
        add("0.46: the Hochofen cooks steel of bars and coal, carriers bring both and take the steel away", Steelworks);
        add("0.46: the Fabrik makes what the player picks; coils only from the Elektrozeit; leftovers go back to the store", Choice);
        add("0.46: a series needs less material per piece than the workshops", Saves);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<string> Notices = new();
        public void Send(int netId, GameEvent e)
        {
            if (e is NoticeEvent n) Notices.Add(n.Text);
        }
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

    static (GameAuthority A, Building B, Sink S) Setup(string id, string age, bool transport = false)
    {
        LoadData();
        var sink = new Sink();
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = sink, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false,
        };
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        a.Village = new VillageStore();
        a.Tech = new TechStore();
        a.Tech.Team(Team).Age = age;
        a.SetJobPriorities(Team, new Dictionary<string, int>
        {
            ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = transport ? JobRules.MaxPriority : 0, ["craft"] = JobRules.MaxPriority,
        });
        return (a, a.Buildings.Add(new Building { Def = id, X = 20, Z = 4, Team = Team, Storage = new List<SlotData>() }), sink);
    }

    static double Run(GameAuthority a, double seconds, Func<bool> until = null)
    {
        double t = 0;
        for (; t < seconds; t += 0.1)
        {
            a.Changes.Now += 0.1;
            a.Tick(0.1);
            if (until != null && until()) return t;
        }
        return t;
    }

    static int In(Building b, string item) => (b.Storage ?? new()).Where(s => s != null && s.Item == item).Sum(s => s.Count);

    static void Data()
    {
        LoadData();
        foreach (var id in new[] { IndustryRules46.Mechanics, IndustryRules46.BlastFurnace, IndustryRules46.Factory })
        {
            var def = BuildingDatabase.Get(id);
            Assert.True(def != null && def.WorkerSlots > 0 && def.JobCategory == "craft", $"{id}: a workshop of Handwerk");
            foreach (var p in SmeltRules.AllOf(id))
            {
                Assert.True(ItemDatabase.Get(p.Output) != null, $"{p.Output} exists");
                foreach (var i in p.Inputs)
                    Assert.True(def.Inputs.Any(c => c.Item == i.Item && c.Amount >= i.Amount), $"{id}: room for a batch of {i.Item}");
                Assert.True(!def.Inputs.Any(c => c.Item == p.Output), $"{p.Output} is no material of {id}");
            }
            Assert.True(def.Requires?.Count > 0 && TechDatabase.Get(def.Requires[0])?.Age == def.Age, $"{id}: its research is in its age");
        }
        foreach (var (item, age) in new[] { (Gear, "age.steam"), (Steel, "age.electric"), (Coil, "age.gnometech") })
        {
            Assert.True(TechDatabase.GetAge(age).Cost.Any(c => c.Item == item), $"{age} costs {item}");
            Assert.True(TechDatabase.All.Count(t => t.Cost.Any(c => c.Item == item)) >= 3, $"{item} is used in several researches");
            Assert.True(CraftSources.Of(item, null).Count > 0, $"{item}: the source is known");
        }
        Assert.True(WorkRecipe.Of(IndustryRules46.Mechanics).Text.StartsWith("1 Eisenbarren + 2 Bretter → 2 Zahnr"), WorkRecipe.Of(IndustryRules46.Mechanics).Text);
        foreach (var text in new[] { SmeltRules.TextNoBars, SmeltRules.TextNoPlanks, SmeltRules.TextNoCoal, SmeltRules.TextNoBricks })
            Assert.True(WaitReasons.Hint(text) is { Length: > 0 }, $"'{text}' is explained");
    }

    static void Gears()
    {
        var (a, b, _) = Setup(IndustryRules46.Mechanics, "age.mechanics");
        int made = 0;
        a.Smelted += (x, item, n) => made += item == Gear ? n : 0;
        a.Village.Add(Team, Bar, 5);
        Assert.Equal(SmeltRules.TextNoPlanks, SmeltRules.Problem(b, i => In(b, i), i => a.Village.Count(Team, i), false), "planks are missing");
        a.Village.Add(Team, Planks, 5);
        Assert.Equal(WaitReasons.Material, SmeltRules.Problem(b, i => In(b, i), i => a.Village.Count(Team, i), false), "the store has all");
        a.InsertInto(b, Bar, 3);
        a.InsertInto(b, Planks, 5);
        Assert.Equal(null, SmeltRules.Problem(b, i => In(b, i), i => a.Village.Count(Team, i), false), "all there");
        a.SpawnWorker(Team, 20, 2);
        Run(a, 90);
        Assert.Equal(4, made, "two batches, then a plank is left");
        Assert.Equal((1, 1), (In(b, Bar), In(b, Planks)), "1 bar + 2 planks per batch");
    }

    static void Steelworks()
    {
        var (a, b, _) = Setup(IndustryRules46.BlastFurnace, "age.steam", transport: true);
        a.Village.Add(Team, Bar, 12);
        a.Village.Add(Team, Coal, 8);
        int made = 0;
        a.Smelted += (x, item, n) => made += item == Steel ? n : 0;
        for (int i = 0; i < 4; i++) a.SpawnWorker(Team, 10 + i, 2);
        Run(a, 900, () => made >= 8);
        Assert.Equal((8, 8), (made, a.Village.Count(Team, Steel) + In(b, Steel)), "12 bars + 8 coal = 8 steel");
        Assert.Equal(0, a.Village.Count(Team, Bar) + In(b, Bar) + a.Village.Count(Team, Coal) + In(b, Coal), "nothing left");
    }

    static void Choice()
    {
        var (a, b, sink) = Setup(IndustryRules46.Factory, "age.steam", transport: true);
        Assert.Equal(Gear, FactoryRules.Current(b).Output, "gears first");
        a.InsertInto(b, Planks, 6);
        a.InsertInto(b, Gear, 2);
        a.AddPlayer(NetConst.HostNetId, new Inventory(24), 0, 0);
        a.Handle(NetConst.HostNetId, new BuildingSettingsCommand(b.Id, Product: Coil));
        Assert.Equal(Gear, FactoryRules.Current(b).Output, "no coils in the Dampfzeit");
        Assert.True(sink.Notices.Any(n => n.Contains("Elektrozeit")), "the reason is said: " + string.Join("; ", sink.Notices));
        a.Handle(NetConst.HostNetId, new BuildingSettingsCommand(b.Id, Product: "item.wood"));
        Assert.Equal(null, b.Product, "no such series");
        a.Tech.Team(Team).Age = "age.electric";
        a.Handle(NetConst.HostNetId, new BuildingSettingsCommand(b.Id, Product: Coil));
        Assert.Equal(Coil, b.Clone().Product, "coils from the Elektrozeit, kept by copies");
        Assert.True(SmeltRules.Unwanted(b, Planks) && SmeltRules.Unwanted(b, Gear) && !SmeltRules.Unwanted(b, Brick) && !SmeltRules.Unwanted(b, Coil), "planks and finished gears go to the store at once, coils like every product");
        Assert.True(string.Join(",", BuildingStock.Inputs(BuildingDatabase.Get(b.Def), b)) == $"{Bar},{Brick},{OreMapRules.Gold}", "the window shows the material of the chosen series");
        a.Village.Add(Team, Bar, 8);
        a.Village.Add(Team, Brick, 4);
        a.Village.Add(Team, OreMapRules.Gold, 2); // 0.51
        for (int i = 0; i < 8; i++) a.SpawnWorker(Team, 10 + i, 2);
        Run(a, 120, () => a.Village.Count(Team, Coil) + In(b, Coil) > 0);
        Assert.True(In(b, Bar) >= 4 && In(b, Brick) >= 2 && In(b, OreMapRules.Gold) >= 1 && a.Units.All.Any(u => u.Target == b.Id && u.Order == UnitOrder.Work), "the material is there and workers too");
        Assert.Equal(0, a.Village.Count(Team, Coil) + In(b, Coil), "nothing is made without power");
        var f = b.GetFootprint();
        var plant = a.Buildings.Add(new Building { Def = PowerRules.PowerPlant, X = (int)f.X0, Z = (int)f.Z1 + 4, Team = Team, Storage = new List<SlotData>() });
        a.Buildings.Add(new Building { Def = PowerRules.Pole, X = (int)f.X0 + 2, Z = (int)f.Z1 + 1, Team = Team });
        a.InsertInto(plant, Coal, 30);
        Run(a, 900, () => a.Village.Count(Team, Coil) + In(b, Coil) >= 6 && a.Village.Count(Team, Planks) >= 6 && a.Village.Count(Team, Gear) >= 2);
        Assert.Equal((6, 6, 2), (a.Village.Count(Team, Coil) + In(b, Coil), a.Village.Count(Team, Planks), a.Village.Count(Team, Gear)), "six coils; planks and gears are back in the store");
        Assert.True(b.Power > 0.99f && PowerNeedRules.Powered(b), "powered by the Kraftwerk");
    }

    static void Saves()
    {
        double PerPiece(SmeltProcess p) => p.Inputs.Sum(i => (double)i.Amount) / p.OutputCount;
        foreach (var own in new[] { IndustryRules46.Mechanics, IndustryRules46.BlastFurnace }.Select(SmeltRules.Of))
        {
            var series = FactoryRules.Series.First(p => p.Output == own.Output);
            Assert.True(PerPiece(series) < PerPiece(own) && series.Seconds / series.OutputCount < own.Seconds / own.OutputCount, $"{own.Output}: cheaper and faster in the Fabrik");
        }
    }
}
