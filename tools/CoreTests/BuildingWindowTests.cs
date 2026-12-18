using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.31 (agent U): building windows after the playtest: the storage of production buildings shown once
/// (BuildingStock), the sawmill as a recipe, watchtower levels and the crew limit ("Hinauswerfen"), soldiers
/// apart from workers in the population, the stockpile categories and the tooltip word wrap.
/// </summary>
public static class BuildingWindowTests
{
    const int Me = NetConst.HostNetId;
    const int Other = 2;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("buildingwindow: the mill's storage is one entry per item with count / most (no doubled slots)", StockEntries);
        add("buildingwindow: the sawmill is a recipe building (1 wood -> 4 planks, batch bar); carriers fill it from the stockpile", SawmillRecipe);
        add("buildingwindow: watchtowers upgrade (archer place, range, damage, health); the crew limit sends archers away; 0.33 Hinauswerfen swaps", TowerCrew);
        add("buildingwindow: soldiers are counted apart from workers (store, event, snapshot)", Soldiers);
        add("buildingwindow: stockpile categories (Nahrung, Baustoffe, ...) and the tooltip word wrap", CategoriesAndWrap);
    }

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
        public readonly List<(int To, GameEvent E)> Sent = new();
        public void Send(int netId, GameEvent e) { Events.Add(e); Sent.Add((netId, e)); }
        public void Broadcast(GameEvent e) { Events.Add(e); Sent.Add((0, e)); }
    }

    static void LoadData()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
    }

    static (GameAuthority A, Sink S) Setup()
    {
        LoadData();
        var s = new Sink();
        var a = new GameAuthority(new WorldChanges(7) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = s, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false,
        };
        a.Village = new VillageStore();
        a.AddPlayer(Me, new Inventory(24), 2, -3);
        a.AddPlayer(Other, new Inventory(24), 2, -3);
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        a.AllowDebugCommands = true;
        return (a, s);
    }

    static void Run(GameAuthority a, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            a.Changes.Now += 0.05;
            a.Tick(0.05);
            if (until != null && until()) return;
        }
    }

    // ---------------------------------------------------------------- tests

    static void StockEntries()
    {
        LoadData();
        var mill = BuildingDatabase.Get(FoodRules.Mill);
        Assert.True(BuildingStock.ShowsAsFlow(mill) && BuildingStock.ShowsAsFlow(BuildingDatabase.Get(SawmillRules.Sawmill)), "mill and sawmill show their storage as flow");
        Assert.False(BuildingStock.ShowsAsFlow(BuildingDatabase.Get("building.chest")), "a chest keeps its slots");
        Assert.False(BuildingStock.ShowsAsFlow(BuildingDatabase.Get("building.burner_generator")), "a machine keeps its slots");
        // The playtest mill: 8 grain in one slot, bread 30 + 3 + 30 in three.
        var b = new Building
        {
            Def = mill.Id,
            Storage = new List<SlotData>
            {
                new() { Slot = 0, Item = FoodRules.Grain, Count = 8 }, new() { Slot = 1, Item = FoodRules.Bread, Count = 30 },
                new() { Slot = 2, Item = FoodRules.Bread, Count = 3 }, new() { Slot = 3, Item = FoodRules.Bread, Count = 30 },
            },
        };
        var entries = BuildingStock.Of(b, mill);
        Assert.Equal(2, entries.Count, "one entry per item (grain, bread)");
        Assert.True(entries[0].Item == FoodRules.Grain && entries[0].Input && entries[0].Count == 8, "grain is the input");
        int breadStack = ItemDatabase.StackSizeOf(FoodRules.Bread), grainStack = ItemDatabase.StackSizeOf(FoodRules.Grain);
        Assert.True(entries[1].Item == FoodRules.Bread && !entries[1].Input && entries[1].Count == 63 && entries[1].Stacks == 3, "bread 63 in 3 stacks");
        Assert.Equal(63, entries[1].Capacity, "bread capacity: above the output cap there is no more room");
        Assert.Equal(grainStack, entries[0].Capacity, "grain capacity: its one stack");
        Assert.Equal($"63 / {entries[1].Capacity}", BuildingStock.CountText(entries[1]), "count text");
        Assert.True(BuildingStock.Tooltip(entries[1], true).Contains('\n') && BuildingStock.Tooltip(entries[1], true).Contains("3 Stapel"), "multi-line tooltip");
        Assert.Equal(1, BuildingStock.TakeSlot(b, FoodRules.Bread), "a click takes the fullest bread stack (first of the 30s)");
        // Empty mill: both entries shown (faint), all four slots free.
        var empty = BuildingStock.Of(new Building { Def = mill.Id, Storage = new List<SlotData>() }, mill);
        Assert.True(empty.Count == 2 && empty.All(e => e.Count == 0), "empty mill shows grain -> bread");
        Assert.Equal(4 * grainStack, empty[0].Capacity, "four free slots of grain");
        Assert.Equal(-1, BuildingStock.TakeSlot(new Building { Def = mill.Id }, FoodRules.Bread), "nothing to take");
        // The authority's Room agrees (StockAdd fills exactly the capacity shown).
        var (a, _) = Setup();
        var m = a.Buildings.Add(new Building { Def = mill.Id, X = 10, Z = 0, Team = Team });
        UpgradeRules.GrowStorage(m, mill);
        int put = a.InsertInto(m, FoodRules.Grain, 10_000);
        Assert.Equal(BuildingStock.Of(new Building { Def = mill.Id, Storage = new List<SlotData>() }, mill)[0].Capacity, put, "capacity = what the authority stores");
        Assert.Equal(TransportRules.OutputCap(m, mill), BuildingStock.Of(new Building { Def = mill.Id, Storage = new List<SlotData>() }, mill)[1].Capacity, "a product shows its output cap");
    }

    static void SawmillRecipe()
    {
        var (a, _) = Setup();
        var recipe = WorkRecipe.Of(SawmillRules.Sawmill);
        Assert.True(recipe != null && recipe.Input == SawmillRules.Wood && recipe.Output == SawmillRules.Planks, "sawmill recipe");
        Assert.True(recipe.InputCount == SawmillRules.WoodPerUnit && recipe.OutputCount == SawmillRules.PlanksPerUnit && recipe.Seconds == SawmillRules.SawSeconds, "recipe numbers");
        Assert.Near(0.5, recipe.Share(SawmillRules.SawSeconds / 2), 1e-9, "batch bar share");
        Assert.True(BuildingStock.Inputs(BuildingDatabase.Get(SawmillRules.Sawmill)).SequenceEqual(new[] { SawmillRules.Wood }), "input: wood");
        // Carriers fetch wood from the stockpile into an empty sawmill, the sawyer makes planks.
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["transport"] = JobRules.VeryHigh, ["wood"] = JobRules.VeryHigh, ["craft"] = JobRules.VeryHigh });
        a.Village.Add(Team, SawmillRules.Wood, 60);
        var saw = a.Buildings.Add(new Building { Def = SawmillRules.Sawmill, X = 8, Z = 0, Team = Team });
        UpgradeRules.GrowStorage(saw, BuildingDatabase.Get(SawmillRules.Sawmill));
        for (int i = 0; i < 3; i++) a.SpawnWorker(Team, 6 + i, -4);
        bool carrying = false;
        Run(a, 60, () =>
        {
            carrying |= a.Units.All.Any(u => u.Order == UnitOrder.Carry && u.Target == saw.Id && u.Source == 0 && u.Want == SawmillRules.Wood);
            return GameAuthority.StoredCount(saw, SawmillRules.Planks) > 0;
        });
        Assert.True(carrying, "a carrier went for wood (Carry, Target = sawmill, Want = wood): the window shows it");
        Assert.True(GameAuthority.StoredCount(saw, SawmillRules.Planks) > 0 || a.Village.Count(Team, SawmillRules.Planks) > 0, "planks made from stockpile wood");
    }

    static void TowerCrew()
    {
        var (a, s) = Setup();
        var def = BuildingDatabase.Get(DefenseRules.Watchtower);
        Assert.True(UpgradeRules.CanUpgrade(def), "watchtower can be upgraded");
        var t1 = new Building { Def = def.Id };
        var t2 = new Building { Def = def.Id, Tier = 1 };
        Assert.Equal(1, UpgradeRules.WorkerSlots(t1, def), "level 1: one archer");
        Assert.Equal(2, UpgradeRules.WorkerSlots(t2, def), "level 2: two archers");
        Assert.Near(def.Defense.Range + TowerRules.RangePerLevel, TowerRules.Range(t2, def.Defense), 1e-6, "level 2 range");
        Assert.Near(def.Defense.Damage * (1 + TowerRules.DamagePerLevel), TowerRules.Damage(t2, def.Defense), 1e-4, "level 2 damage");
        Assert.Near(DefenseRules.MaxHealth(def) * (1 + TowerRules.HealthPerLevel), DefenseRules.MaxHealth(t2), 1e-3, "level 2 health");
        Assert.Equal(DefenseRules.MaxHealth(def), DefenseRules.MaxHealth(t1), "level 1 health unchanged");
        Assert.True(UpgradeRules.EffectText(t1, def).Contains("Schützen 1 → 2") && UpgradeRules.EffectText(t1, def).Contains("Reichweite 20 → 24"), "upgrade text: " + UpgradeRules.EffectText(t1, def));
        Assert.Equal((int?)null, TowerRules.Normalize(5, t2, def), "crew at every place = null (nothing saved)");
        Assert.Equal((int?)1, TowerRules.Normalize(1, t2, def), "crew 1 of 2");
        Assert.Equal((int?)0, TowerRules.Normalize(-3, t2, def), "clamped to 0");

        // Two archers in a level-2 tower; 0.33 "Hinauswerfen" of one is a swap: the limit stays, an idle archer (0.34: only
        // Bogenschützen garrison towers) takes the place at once, the kicked one may not climb this tower again during the cooldown.
        var tower = a.Buildings.Add(new Building { Def = def.Id, X = 10, Z = 10, Team = Team, Tier = 1 });
        var ids = Enumerable.Range(0, 4).Select(i => a.SpawnSoldier(Team, MilitaryRules.Archer, 8 + i, 6).Id).ToList();
        a.Handle(Me, new TroopCommand(null, "garrison", Target: tower.Id)); // "Bogenschützen holen"
        Run(a, 40, () => a.GarrisonOf(tower.Id) == 2);
        Assert.Equal(2, a.GarrisonOf(tower.Id), "two archers up");
        long kicked = ids.First(id => a.Units.Get(id).Order == UnitOrder.Work && a.Units.Get(id).Target == tower.Id);
        long swappedIn = -1;
        a.CrewSwapped += (b, k, sub) => { if (b.Id == tower.Id && k == kicked) swappedIn = sub; };
        a.Handle(Other, new SetCrewCommand(tower.Id, 2, kicked)); // a co-op player of the same team may
        Assert.Equal((int?)null, tower.Crew, "the limit stays (every place)");
        Assert.True(a.Units.Get(kicked).Order != UnitOrder.Work || a.Units.Get(kicked).Target != tower.Id, "the kicked archer left");
        Assert.True(swappedIn > 0 && swappedIn != kicked, "an idle archer took the place at once: " + swappedIn);
        Assert.True(a.Units.Get(swappedIn).Order == UnitOrder.Work && a.Units.Get(swappedIn).Target == tower.Id, "the substitute works at the tower");
        Assert.Equal(2, a.Units.All.Count(u => u.Order == UnitOrder.Work && u.Target == tower.Id), "two places taken again");
        Assert.True(a.KickCooldownLeft(kicked, tower.Id) > TowerRules.KickCooldownSeconds - 1, "cooldown runs");
        // Both go away (crew 0, then every place): the kicked one is still on his cooldown and stays away.
        a.Handle(Me, new SetCrewCommand(tower.Id, 0));
        a.Handle(Me, new SetCrewCommand(tower.Id, 2));
        Run(a, 20);
        Assert.True(a.Units.Get(kicked).Order != UnitOrder.Work || a.Units.Get(kicked).Target != tower.Id, "he did not come back during the cooldown");
        a.JobTime += TowerRules.KickCooldownSeconds + 1;
        Assert.Equal(0.0, a.KickCooldownLeft(kicked, tower.Id), "cooldown over");
        // "−": the limit is the separate control (one place less, one archer leaves, nobody replaces him).
        Run(a, 40, () => a.GarrisonOf(tower.Id) == 2);
        a.Handle(Me, new SetCrewCommand(tower.Id, 1));
        Assert.Equal((int?)1, tower.Crew, "crew limit 1");
        Assert.True(s.Events.OfType<BuildingUpsertEvent>().Any(e => e.Building.Id == tower.Id && e.Building.Crew == 1), "the limit goes out with the building");
        Run(a, 20);
        Assert.Equal(1, a.Units.All.Count(u => u.Order == UnitOrder.Work && u.Target == tower.Id), "one place stays free");
        // "+": every place again (stored as null).
        a.Handle(Me, new SetCrewCommand(tower.Id, 2));
        Assert.Equal((int?)null, tower.Crew, "every place again");
        Run(a, 40, () => a.GarrisonOf(tower.Id) == 2);
        Assert.Equal(2, a.GarrisonOf(tower.Id), "two archers again");
        // Crew 0 sends everybody down.
        a.Handle(Me, new SetCrewCommand(tower.Id, 0));
        Assert.Equal(0, a.Units.All.Count(u => u.Order == UnitOrder.Work && u.Target == tower.Id), "crew 0: everybody left");
        // Saved and loaded; old buildings without the field load with every place.
        string json = JsonSerializer.Serialize(tower.Clone());
        Assert.True(json.Contains("\"Crew\":0"), "crew saved");
        var back = JsonSerializer.Deserialize<Building>(json);
        Assert.Equal((int?)0, back.Crew, "crew loaded");
        Assert.Equal((int?)null, JsonSerializer.Deserialize<Building>("{\"Id\":5,\"Def\":\"building.watchtower\"}").Crew, "old save: no limit");
        Assert.False(JsonSerializer.Serialize(new Building { Def = def.Id }).Contains("Crew"), "nothing written without a limit");
        // Codec of the command.
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new CommandMsg(new SetCrewCommand(7, 1, 9))), out var cm, out string err), err);
        Assert.True(cm is CommandMsg { Command: SetCrewCommand { BuildingId: 7, Crew: 1, Release: 9 } }, "command codec");
    }

    static void Soldiers()
    {
        var (a, s) = Setup();
        a.SpawnWorker(Team, 3, -4);
        a.SpawnWorker(Team, 4, -4);
        var kind = MilitaryRules.Kinds.First().Id;
        a.SpawnSoldier(Team, kind, 5, -4);
        Run(a, 2);
        Assert.Equal(3, a.WorkerCount(Team), "workers count soldiers too (population)");
        Assert.Equal(1, a.SoldierCount(Team), "one soldier");
        Assert.Equal(1, a.Village.Soldiers(Team), "store knows the soldiers");
        var ev = s.Events.OfType<VillageEvent>().LastOrDefault(e => e.Team == Team && e.Items == null);
        Assert.True(ev != null && ev.Workers == 3 && ev.Soldiers == 1, "population event with soldiers");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new EventMsg(ev)), out var em, out string err), err);
        var decoded = (em as EventMsg)?.Event as VillageEvent;
        Assert.True(decoded != null && decoded.Soldiers == 1 && decoded.Workers == 3, "event codec keeps the soldiers");
        NetCodec.TryDecode(NetCodec.Encode(new EventMsg(new VillageEvent(Team, null, 3, 10))), out var om, out _);
        var old = (om as EventMsg)?.Event as VillageEvent;
        Assert.Equal(0, old?.Soldiers ?? -1, "older hosts: 0 soldiers");
        // Mirror and snapshot.
        var mirror = new VillageStore();
        mirror.SetPopulation(Team, decoded.Workers, decoded.Capacity, raise: false);
        mirror.SetSoldiers(Team, decoded.Soldiers, raise: false);
        Assert.Equal(1, mirror.Soldiers(Team), "mirror soldiers");
        var data = a.Village.ToData().First(t => t.Team == Team);
        Assert.Equal(1, data.Soldiers, "snapshot carries the soldiers");
        Assert.Equal("2 · Soldaten 1 / 5", PopulationText(3, 1, 5), "top bar text");
        Assert.Equal("3 / 5", PopulationText(3, 0, 5), "without soldiers as before");
    }

    /// <summary>Same as ResourceBar.PopulationText (UI, not in CoreTests).</summary>
    static string PopulationText(int workers, int soldiers, int cap) =>
        soldiers > 0 ? $"{Math.Max(0, workers - soldiers)} · Soldaten {soldiers} / {cap}" : $"{workers} / {cap}";

    static void CategoriesAndWrap()
    {
        LoadData();
        Assert.Equal(StockCategories.Food, StockCategories.Of(VillageRules.Food), "Nahrung sum row");
        Assert.Equal(StockCategories.Food, StockCategories.Of(FoodRules.Bread), "bread is Nahrung");
        Assert.Equal(StockCategories.Building, StockCategories.Of("item.wood"), "wood is a Baustoff");
        Assert.Equal(StockCategories.Building, StockCategories.Of("item.planks"), "planks");
        Assert.Equal(StockCategories.Building, StockCategories.Of("item.stone"), "stone");
        Assert.Equal(StockCategories.Raw, StockCategories.Of(FoodRules.Grain), "grain is a Rohstoff (no food value)");
        Assert.Equal(StockCategories.Water, StockCategories.Of(VillageRules.Water), "water");
        Assert.Equal(StockCategories.Gear, StockCategories.Of("item.stone_axe"), "tools");
        var groups = StockCategories.Group(new[] { "item.wood", FoodRules.Bread, VillageRules.Food, "item.stone_axe", VillageRules.Water, FoodRules.Grain });
        Assert.True(groups.Select(g => g.Category).SequenceEqual(new[] { StockCategories.Food, StockCategories.Water, StockCategories.Building, StockCategories.Raw, StockCategories.Gear }), "category order");
        Assert.True(groups[0].Keys.SequenceEqual(new[] { FoodRules.Bread, VillageRules.Food }), "keys keep their order");

        // Word wrap: 1 char = 8 px, 360 px = 45 chars.
        Func<string, float> m = t => t.Length * 8f;
        string longText = string.Join(" ", Enumerable.Repeat("Holzfäller", 20));
        var lines = TextWrap.Lines(TextWrap.Wrap(longText, m, 360));
        Assert.True(lines.Count > 3 && lines.All(l => l.Length * 8 <= 360), "wrapped to 360 px");
        Assert.Equal(longText, string.Join(" ", lines), "no word lost");
        Assert.Equal("kurz\nzweite Zeile", TextWrap.Wrap("kurz\nzweite Zeile", m, 360), "short lines and breaks stay");
        string word = new string('x', 60);
        Assert.Equal("a\n" + word + "\nb", TextWrap.Wrap("a " + word + " b", m, 360), "a too long word gets its own line");
        Assert.Equal("", TextWrap.Wrap(null, m, 360), "null");
    }
}
