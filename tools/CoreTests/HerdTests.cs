using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.14 animal husbandry (src/Game/Herds.cs, src/Net/GameAuthority.Herds.cs): pasture and chicken coop.</summary>
public static class HerdTests
{
    const int Team = VillageRules.DefaultTeam;
    const int Me = NetConst.HostNetId;

    public static void Register(Action<string, Action> add)
    {
        add("herds: data – pasture (Dorf, 8×8, walkable) and coop, eggs/meat are Nahrung, wool a resource, icons", Data);
        add("herds: a fed herd grows from 2 to the capacity (one above with 'Überschuss schlachten'), a hungry one does not", Growth);
        add("herds: products only while tended and fed, at the rate per animal; grass regrows and runs out with too many animals", Rates);
        add("herds: the animals wander inside the fence, deterministically, walk and graze, at walking speed", AnimalPoses);
        add("herds: the herder shears wool into the pasture's storage at the expected rate", HerderShears);
        add("herds: the herder slaughters the surplus above the capacity (meat); switched off the herd stops at the capacity", SurplusSlaughter);
        add("herds: the herder feeds grain from the storage when the grass runs low", FeedGrain);
        add("herds: far from every player (coarse simulation) the coop still lays eggs and carriers bring them to the stockpile as Nahrung", CoarseChain);
        add("herds: buying an animal costs Nahrung, not above the capacity, only for the own team", Buy);
        add("herds: the hero works at a coop and collects the eggs (no worker)", HeroCollects);
        add("herds: herd state survives save/load and the network clone; older saves without it load", SaveLoad);
    }

    // ---------------------------------------------------------------- fixtures

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }

        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Array.Empty<(ResourceId, NodeFacts)>();
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    sealed class World
    {
        public WorldChanges Changes;
        public GameAuthority A;
        public Sink Sink;
        public readonly List<(string Item, int Count)> Produced = new();
    }

    static World Setup(bool far = false, int food = JobRules.MaxPriority, int transport = 0)
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var w = new World { Changes = new WorldChanges(7) { Now = 1000 }, Sink = new Sink() };
        w.A = new GameAuthority(w.Changes, new PileStore(), new NoNodes()) { Sink = w.Sink, GroundAt = (x, z) => 2f, AllowDebugCommands = true };
        w.A.AddPlayer(Me, new Inventory(24), far ? 5000 : 0, far ? 5000 : 0);
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = food, ["build"] = 0, ["transport"] = transport });
        w.A.FoodProduced += (b, item, n) => w.Produced.Add((item, n));
        return w;
    }

    static void Run(World w, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.1)
        {
            w.Changes.Now += 0.1;
            w.A.JobTime += 0.1;
            w.A.Tick(0.1);
            if (until != null && until()) return;
        }
    }

    static (Building B, long Worker) Employ(World w, string def, int x = 0, int z = 0)
    {
        var b = w.A.Buildings.Add(new Building { Def = def, X = x, Z = z, Team = Team });
        var f = b.GetFootprint();
        long id = w.A.SpawnWorker(Team, f.CenterX, f.Z0 - 1.0);
        return (b, id);
    }

    static int Stored(Building b, string item) => GameAuthority.StoredCount(b, item);

    // ---------------------------------------------------------------- tests

    static void Data()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        Assert.Equal(0, BuildingDatabase.Warnings.Count, "warnings: " + string.Join("; ", BuildingDatabase.Warnings));
        foreach (var id in new[] { HerdRules.Pasture, HerdRules.Coop })
        {
            var def = BuildingDatabase.Get(id);
            Assert.True(def != null && def.Category == FoodRules.Category, $"{id} in the Nahrung tab");
            Assert.True(def.WorkerSlots == 1 && def.StorageSlots >= 3 && JobRules.CategoryOf(def) == JobCategory.Food, $"{id}: herder (food), storage");
            Assert.True(def.Inputs?.Any(i => i.Item == FoodRules.Grain) == true, $"{id}: grain as optional feed");
            Assert.True(File.Exists(Path.Combine(Program.DataFolder, "..", "assets", "icons", def.Icon)), $"{id} icon");
            Assert.True(HeroWorkRules.CanWork(def), $"{id}: the hero can work there");
        }
        var pasture = BuildingDatabase.Get(HerdRules.Pasture);
        Assert.True(pasture.SizeX == 8 && pasture.SizeZ == 8 && pasture.StepHeight > 0 && pasture.Age == "age.village", "pasture 8×8, walkable, age Dorf");
        Assert.True(BuildingDatabase.Get(HerdRules.Coop).Age == null, "coop in the first age");
        Assert.True(VillageRules.IsFood(HerdRules.Egg) && VillageRules.IsFood(HerdRules.Meat) && StockCategories.Of(HerdRules.Egg) == StockCategories.Food, "eggs and meat are Nahrung");
        Assert.True(VillageRules.KeyOf(HerdRules.Wool).Key == HerdRules.Wool && VillageRules.CanDeposit(HerdRules.Wool), "wool is a resource");
        foreach (var item in new[] { HerdRules.Egg, HerdRules.Meat, HerdRules.Wool })
            Assert.True(File.Exists(Path.Combine(Program.DataFolder, "..", "assets", "icons", ItemDatabase.Get(item).Icon)), $"{item} icon");
        foreach (var sfx in new[] { "sheep_bleat_1", "chicken_cluck_1" })
            Assert.True(File.Exists(Path.Combine(Program.DataFolder, "..", "assets", "audio", "sfx", sfx + ".wav")), sfx);
        Assert.Equal("Schafe scheren", UnitRules.JobText(new Unit { Order = UnitOrder.Work, Want = HerdRules.Shear }), "job text");
        Assert.Equal("basket", UnitRules.ToolFor(new Unit { Order = UnitOrder.Work, Want = HerdRules.Eggs }), "basket for the eggs");
    }

    static void Growth()
    {
        foreach (var k in new[] { HerdRules.Sheep, HerdRules.Chickens })
        {
            var h = HerdRules.Initial(k);
            double t = 0;
            while (h.Count < HerdRules.Limit(h, k) && t < 100000)
            {
                h.Grass = k.GrassMax; // fed all the time
                HerdRules.Step(h, k, 1, false);
                t++;
            }
            Assert.Equal(k.Capacity + 1, h.Count, $"{k.Animals}: grows to one above the capacity with slaughter on");
            Assert.Near((k.Capacity + 1 - k.Start) * k.BirthSeconds, t, 2, $"{k.Animals}: one animal per {k.BirthSeconds} s");
            HerdRules.Step(h, k, 1000, false);
            Assert.Equal(k.Capacity + 1, h.Count, "no further growth");
            var off = HerdRules.Initial(k);
            off.Slaughter = false;
            for (int i = 0; i < 5000; i++)
            {
                off.Grass = k.GrassMax;
                HerdRules.Step(off, k, 1, false);
            }
            Assert.Equal(k.Capacity, off.Count, $"{k.Animals}: switched off it stops at the capacity");
            // One step of any length gives the same births (coarse ticks, time jumps).
            var big = HerdRules.Initial(k);
            big.Grass = k.GrassMax;
            var c = HerdRules.Step(big, k, k.BirthSeconds * 2 + 1, false);
            Assert.True(big.Count == k.Start + 2 && c.HasFlag(HerdRules.Changes.Count), $"{k.Animals}: big step → +2 ({big.Count})");
        }
        var hungry = HerdRules.Initial(HerdRules.Sheep);
        hungry.Grass = 0;
        hungry.Count = 8;
        HerdRules.Step(hungry, HerdRules.Sheep, 1, true); // regrowth 0.08, eaten 0.1: still nothing left
        Assert.False(HerdRules.Fed(hungry), "8 sheep eat more than the meadow regrows");
        HerdRules.Step(hungry, HerdRules.Sheep, 600, true);
        Assert.True(hungry.Count == 8 && hungry.Product == 0, "a hungry herd neither grows nor gives wool");
        var single = new HerdState { Count = 1, Grass = 60 };
        HerdRules.Step(single, HerdRules.Sheep, 1000, false);
        Assert.Equal(1, single.Count, "one animal alone has no young");
    }

    static void Rates()
    {
        var k = HerdRules.Chickens;
        var h = new HerdState { Count = 6, Grass = k.GrassMax, Slaughter = false }; // full: no young in between
        HerdRules.Step(h, k, 60, false);
        Assert.Equal(0.0, h.Product, "untended: no eggs collected up");
        h.Grass = k.GrassMax;
        HerdRules.Step(h, k, 20, true);
        Assert.Near(6 * 20 / k.ProductSeconds, h.Product, 1e-9, "6 hens × 20 s / 40 s");
        HerdRules.Step(h, k, 10000, true);
        Assert.True(h.Product <= k.Capacity, "product backlog is capped");
        // Grass: 6 sheep live off the pasture (regrowth 0.08 ≥ 6 × 0.0125), 8 eat it down slowly.
        var s = HerdRules.Sheep;
        var six = new HerdState { Count = 6, Grass = s.GrassMax, Slaughter = false };
        var eight = new HerdState { Count = 8, Grass = s.GrassMax, Slaughter = false };
        for (int i = 0; i < 3600; i++)
        {
            six.Count = 6; // (no young in this check)
            HerdRules.Step(six, s, 1, true);
            HerdRules.Step(eight, s, 1, true);
        }
        Assert.True(HerdRules.Fed(six) && six.Grass > s.GrassMax * 0.9, $"6 sheep: grass stays ({six.Grass:0.0})");
        Assert.False(HerdRules.Fed(eight), $"8 sheep: the grass is eaten within an hour ({eight.Grass:0.00})");
        Assert.Equal("Schafe 8 / 8 · Weide 0 % · hungrig", HerdRules.StatusText(new Building { Def = HerdRules.Pasture, Food = new FoodState { Herd = eight } }), "status");
    }

    static void AnimalPoses()
    {
        foreach (var k in new[] { HerdRules.Sheep, HerdRules.Chickens })
        {
            int walking = 0, samples = 0;
            double maxSpeed = 0;
            for (int i = 0; i < 6; i++)
            {
                var prev = HerdRules.AnimalPose(k, 42, i, 500);
                for (double t = 500.1; t < 620; t += 0.1)
                {
                    var p = HerdRules.AnimalPose(k, 42, i, t);
                    Assert.True(p.X >= k.PenX0 - 1e-9 && p.X <= k.PenX1 + 1e-9 && p.Z >= k.PenZ0 - 1e-9 && p.Z <= k.PenZ1 + 1e-9, $"{k.Animal} {i} inside the pen at {t}");
                    maxSpeed = Math.Max(maxSpeed, Math.Sqrt((p.X - prev.X) * (p.X - prev.X) + (p.Z - prev.Z) * (p.Z - prev.Z)) / 0.1);
                    if (p.Moving) walking++;
                    samples++;
                    prev = p;
                }
            }
            double share = walking / (double)samples;
            Assert.True(share > 0.15 && share < 0.6, $"{k.Animals} walk part of the time ({share:P0})");
            Assert.True(maxSpeed > 0.2 && maxSpeed < 2.2, $"{k.Animals} walk at a walking pace ({maxSpeed:0.00} m/s)");
            Assert.Equal(HerdRules.AnimalPose(k, 42, 3, 777.7), HerdRules.AnimalPose(k, 42, 3, 777.7), "deterministic");
            Assert.True(HerdRules.AnimalPose(k, 42, 3, 777.7) != HerdRules.AnimalPose(k, 43, 3, 777.7), "another herd walks elsewhere");
        }
        var f = Footprint.Of(8, 8, 10, 20, 1);
        Assert.Equal((14.0 - 3, 24.0 + 1), HerdRules.ToWorld(f, 1, 1, 3), "model → world for a quarter turn (like BuildingView)");
    }

    static void HerderShears()
    {
        var w = Setup();
        var (b, worker) = Employ(w, HerdRules.Pasture);
        Run(w, 3, () => w.A.HerdOf(b) != null);
        Assert.Equal(HerdRules.Sheep.Start, w.A.HerdOf(b).Count, "comes with two sheep");
        w.A.Handle(Me, new DebugHerdCommand(b.Id, 0, 8));
        Assert.Equal(8, w.A.HerdOf(b).Count, "debug: eight sheep");
        Run(w, 20, () => w.A.WorkersAt(b.Id) > 0);
        Assert.True(w.A.WorkersAt(b.Id) == 1, "the job board employs a herder");
        var u = w.A.Units.Get(worker);
        var tasks = new HashSet<string>();
        double inside = 0;
        var f = b.GetFootprint();
        int wool0 = Stored(b, HerdRules.Wool);
        Run(w, 180, () =>
        {
            if (HerdRules.IsTask(u.Want)) tasks.Add(u.Want);
            inside = Math.Max(inside, f.Contains(u.X, u.Z) ? 1 : 0);
            return false;
        });
        int wool = Stored(b, HerdRules.Wool) - wool0;
        double expected = 8 * 180 / HerdRules.Sheep.ProductSeconds; // 16
        Assert.True(wool >= expected - 5 && wool <= expected + 1, $"wool {wool} in 180 s (about {expected:0})");
        Assert.True(tasks.Contains(HerdRules.Shear) && tasks.Contains(HerdRules.Watch), "tasks: " + string.Join(", ", tasks));
        Assert.True(inside > 0, "the herder walks inside the pasture");
    }

    static void SurplusSlaughter()
    {
        var w = Setup();
        var (b, _) = Employ(w, HerdRules.Pasture);
        Run(w, 2, () => w.A.HerdOf(b) != null);
        var k = HerdRules.Sheep;
        w.A.DebugHerd(b.Id, 0, k.Capacity + 1);
        int meat0 = Stored(b, HerdRules.Meat);
        Run(w, 60, () => w.A.HerdOf(b).Count == k.Capacity && Stored(b, HerdRules.Meat) > meat0);
        Assert.Equal(k.Capacity, w.A.HerdOf(b).Count, "surplus slaughtered");
        Assert.Equal(k.MeatPerAnimal, Stored(b, HerdRules.Meat) - meat0, "meat of one sheep");
        Assert.Equal(1, w.A.HerdOf(b).Slaughtered, "counted");
        // Switched off (command of the owner): the herd stays at the capacity, nobody is slaughtered.
        w.A.Handle(Me, new HerdCommand(b.Id, Slaughter: false));
        Assert.False(w.A.HerdOf(b).Slaughter, "switch off");
        w.A.DebugHerd(b.Id, k.BirthSeconds * 3);
        Assert.Equal(k.Capacity, w.A.HerdOf(b).Count, "no growth above the capacity");
        Run(w, 30);
        Assert.Equal(k.Capacity, w.A.HerdOf(b).Count, "nobody slaughtered");
        Assert.Equal(k.MeatPerAnimal, Stored(b, HerdRules.Meat) - meat0, "no new meat");
        Assert.True(w.Sink.Events.OfType<BuildingUpsertEvent>().Any(e => e.Building.Id == b.Id && e.Building.Food?.Herd?.Slaughter == false), "the switch is synced");
    }

    static void FeedGrain()
    {
        var w = Setup();
        var (b, _) = Employ(w, HerdRules.Coop);
        Run(w, 2, () => w.A.HerdOf(b) != null);
        var h = w.A.HerdOf(b);
        h.Grass = 0;
        w.A.InsertInto(b, FoodRules.Grain, 3);
        Run(w, 40, () => Stored(b, FoodRules.Grain) < 3);
        Assert.True(Stored(b, FoodRules.Grain) < 3, "grain fed");
        Assert.True(h.Grass > 0 && HerdRules.Fed(h), $"grass after feeding {h.Grass:0.0}");
    }

    static void CoarseChain()
    {
        var w = Setup(far: true, transport: JobRules.MaxPriority);
        w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -14, Z = 0, Team = Team });
        var (coop, _) = Employ(w, HerdRules.Coop);
        w.A.SpawnWorker(Team, -4, 4);
        Run(w, 2, () => w.A.HerdOf(coop) != null);
        w.A.DebugHerd(coop.Id, 0, HerdRules.Chickens.Capacity);
        int food0 = w.A.VillageCount(Team, VillageRules.Food);
        bool coarse = false;
        Run(w, 400, () =>
        {
            coarse |= w.A.UnitStats.CoarseUnits > 0;
            return w.A.VillageCount(Team, VillageRules.Food) >= food0 + JobRules.OutputCarryMin * ItemDatabase.Get(HerdRules.Egg).Food;
        });
        int eggs = w.Produced.Where(p => p.Item == HerdRules.Egg).Sum(p => p.Count);
        Assert.True(coarse, "the workers ran the coarse simulation");
        Assert.True(eggs >= JobRules.OutputCarryMin, $"eggs laid and collected: {eggs}");
        Assert.True(w.A.VillageCount(Team, VillageRules.Food) > food0, "Nahrung rose in the stockpile");
    }

    static void Buy()
    {
        var w = Setup(food: 0);
        var b = w.A.Buildings.Add(new Building { Def = HerdRules.Pasture, X = 0, Z = 0, Team = Team });
        var k = HerdRules.Sheep;
        w.A.Handle(Me, new HerdCommand(b.Id, Buy: true));
        Assert.Equal(k.Start, w.A.HerdOf(b).Count, "no Nahrung: nothing bought");
        w.A.Village.Add(Team, VillageRules.Food, k.BuyCost * 2);
        w.A.Handle(Me, new HerdCommand(b.Id, Buy: true));
        Assert.Equal(k.Start + 1, w.A.HerdOf(b).Count, "bought one");
        Assert.Equal(k.BuyCost, w.A.VillageCount(Team, VillageRules.Food), "paid");
        w.A.DebugHerd(b.Id, 0, k.Capacity);
        w.A.Handle(Me, new HerdCommand(b.Id, Buy: true));
        Assert.Equal(k.Capacity, w.A.HerdOf(b).Count, "not above the capacity");
        Assert.Equal(k.BuyCost, w.A.VillageCount(Team, VillageRules.Food), "nothing paid when full");
        var foreign = w.A.Buildings.Add(new Building { Def = HerdRules.Coop, X = 20, Z = 0, Team = Team + 1 });
        w.A.Handle(Me, new HerdCommand(foreign.Id, Buy: true, Slaughter: false));
        Assert.True(w.A.HerdOf(foreign).Count == HerdRules.Chickens.Start && w.A.HerdOf(foreign).Slaughter, "another team's coop is not changed");
        Assert.True(w.A.HerdOf(new Building { Def = HerdRules.Pasture, Construction = 1f }) == null, "no herd on a construction site");
    }

    static void HeroCollects()
    {
        var w = Setup(food: 0);
        var b = w.A.Buildings.Add(new Building { Def = HerdRules.Coop, X = 2, Z = 2, Team = Team });
        var f = b.GetFootprint();
        w.A.UpdatePosition(Me, f.CenterX, f.Z0 - 1.0, false);
        w.A.DebugHerd(b.Id, 0, 6);
        w.A.Handle(Me, new HeroWorkCommand(b.Id));
        Assert.Equal(b.Id, w.A.HeroWorkOf(Me), "the hero works at the coop");
        Run(w, 60);
        int eggs = Stored(b, HerdRules.Egg);
        double expected = 6 * 60 / HerdRules.Chickens.ProductSeconds; // 9
        Assert.True(eggs >= expected - 5 && eggs <= expected + 1, $"eggs collected by the hero: {eggs} (about {expected:0})");
        Assert.True(w.A.HeroWorkDone > 0, "hero work counted");
        Assert.Equal("Hühner versorgen", HeroWorkRules.ActivityText(HerdRules.Coop), "activity text");
    }

    static void SaveLoad()
    {
        var store = new BuildingStore();
        var b = store.Add(new Building
        {
            Def = HerdRules.Pasture, X = 1, Z = 2,
            Food = new FoodState { Herd = new HerdState { Count = 7, Grass = 33.5, Growth = 12.25, Product = 1.5, Slaughter = false, Born = 5, Slaughtered = 2 } },
        });
        string folder = Program.NewTempFolder("herd_save");
        store.Save(folder);
        Assert.True(store.LastError == null, $"save: {store.LastError}");
        var back = new BuildingStore();
        back.Load(folder);
        var h = back.Get(b.Id).Food.Herd;
        Assert.True(h.Count == 7 && h.Grass == 33.5 && h.Growth == 12.25 && h.Product == 1.5 && !h.Slaughter && h.Born == 5 && h.Slaughtered == 2, "herd state");
        var clone = b.Clone();
        clone.Food.Herd.Count = 1;
        Assert.Equal(7, b.Food.Herd.Count, "clone is deep");
        // A 0.13 save: food state without a herd.
        string old = Program.NewTempFolder("herd_old");
        var oldStore = new BuildingStore();
        oldStore.Add(new Building { Def = FoodRules.Field, X = 1, Z = 2, Food = new FoodState { Sown = 5 } });
        oldStore.Save(old);
        var file = Directory.GetFiles(old, BuildingStore.FileName, SearchOption.AllDirectories).Single();
        string json = File.ReadAllText(file);
        File.WriteAllText(file, json.Replace("\"herd\":null,", "").Replace(",\"herd\":null", "").Replace("\"Herd\":null,", "").Replace(",\"Herd\":null", ""));
        var loaded = new BuildingStore();
        loaded.Load(old);
        Assert.True(loaded.All.Single().Food.Herd == null && loaded.All.Single().Food.Sown == 5, "old save loads");
        // Over the network.
        var msg = new EventMsg(new BuildingUpsertEvent(b.Clone(), 0));
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(msg), out var decoded, out string error), "decode: " + error);
        var nb = ((BuildingUpsertEvent)((EventMsg)decoded).Event).Building;
        Assert.True(nb.Food.Herd.Count == 7 && !nb.Food.Herd.Slaughter, "herd over the network");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new CommandMsg(new HerdCommand(9, true, true))), out var cmd, out _)
                    && ((CommandMsg)cmd).Command is HerdCommand { BuildingId: 9, Slaughter: true, Buy: true }, "command over the network");
    }
}
