using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.34 weapons and hero gear (agent D): the hero's weapon slot and three tool slots (old saves move axe and pickaxe in),
/// equip and unequip by command, the bow with arrows, the Waffenwerkbank, the Waffenschmiede forging for the stockpile,
/// troop training paying a weapon (refund on cancel), saves (sync = capture) and codecs.
/// </summary>
public static class WeaponTests
{
    const int Me = NetConst.HostNetId, Other = 7;
    const int Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood", Stone = "item.stone", Food = VillageRules.Food;
    const string Axe = "item.stone_axe", Pick = "item.stone_pickaxe", Club = "item.wood_club";

    public static void Register(Action<string, Action> add)
    {
        add("weapons 0.34: data – sword, bow, arrows, iron bar, Waffenwerkbank (research, tab Lager), Waffenschmiede, troop weapon costs", Data);
        add("weapons 0.34: gear slots – auto-equip (old saves), equip swaps, unequip holds the slot, save form, LoadGear(null) keeps", GearSlots);
        add("weapons 0.34: authority – old hero's tools move into the slots, equip/unequip commands, gear in every sync, debug only when allowed", GearCommands);
        add("weapons 0.34: tools in slots gather and take no bag room; a tool hits weaker; the bow shoots arrows (one per shot), none = tool", BowAndTools);
        add("weapons 0.34: the Waffenwerkbank crafts swords, spears, bows and arrows", Bench);
        add("weapons 0.34: the Waffenschmiede – choice rules, a smith forges into the building, fire off when idle", Smithy);
        add("weapons 0.34: training pays a weapon from the stockpile, refused without, refunded on cancel", Training);
        add("weapons 0.34: saves (sync = capture), welcome, inventory sync and command codecs carry the gear; old ones decode", Saves);
    }

    // ---------------------------------------------------------------- fixtures

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public List<T> Of<T>(int netId) where T : GameEvent => Events.Where(x => x.To == 0 || x.To == netId).Select(x => x.Event).OfType<T>().ToList();
        public string LastNotice(int netId) => Of<NoticeEvent>(netId).LastOrDefault()?.Text;
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    sealed class World
    {
        public GameAuthority A;
        public Sink S;
        public Inventory Inv;
        public CraftQueue Queue;
        public Building Barracks, Range;
    }

    static void LoadData()
    {
        Program.LoadRealData();
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
    }

    /// <summary>Town centre at (0, 0), Kaserne at (8, 0), Schießstand at (0, 8); the hero at the Kaserne with an empty bag.</summary>
    static World Setup(Inventory inv = null)
    {
        LoadData();
        var w = new World { S = new Sink(), Inv = inv ?? new Inventory(24), Queue = new CraftQueue() };
        w.A = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = w.S, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false,
        };
        w.A.AddPlayer(Me, w.Inv, 9.5, -1, null, w.Queue);
        w.A.SetPlayerId(Me, "p1");
        w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        w.Barracks = w.A.Buildings.Add(new Building { Def = MilitaryRules.Barracks, X = 8, Z = 0, Team = Team });
        w.Range = w.A.Buildings.Add(new Building { Def = MilitaryRules.ArcheryRange, X = 0, Z = 8, Team = Team });
        foreach (var tech in new[] { MilitaryRules.TechSpearman, MilitaryRules.TechArcher }) w.A.Tech.Team(Team).Researched.Add(tech);
        w.A.Village.Add(Team, Food, 400);
        w.A.Village.Add(Team, Wood, 200);
        w.A.Village.Add(Team, Stone, 150);
        return w;
    }

    static void Run(World w, double seconds, Func<bool> until = null, double step = 0.1)
    {
        for (double t = 0; t < seconds; t += step)
        {
            w.A.Changes.Now += step;
            w.A.Tick(step);
            if (until != null && until()) return;
        }
    }

    static int Slot(Inventory inv, string item) => Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == item, -1);

    // ---------------------------------------------------------------- tests

    static void Data()
    {
        LoadData();
        var sword = ItemDatabase.Get(GearRules.Sword);
        var bow = ItemDatabase.Get(GearRules.Bow);
        var arrows = ItemDatabase.Get(GearRules.Arrows);
        var bar = ItemDatabase.Get(GearRules.IronBar);
        Assert.True(sword?.Name == "Schwert" && bow?.Name == "Bogen" && arrows?.Name == "Pfeile" && bar?.Name == "Eisenbarren", "shared item names");
        Assert.True(ItemDatabase.Get(GearRules.Spear)?.Damage > 0, "the spear is a weapon");
        Assert.True(sword.Damage > ItemDatabase.Get(GearRules.Spear).Damage && sword.Wears, "the sword hits hardest and wears");
        Assert.True(GearRules.IsRanged(bow) && bow.Reach >= 10 && !GearRules.IsRanged(sword), "the bow shoots far");
        Assert.True(arrows.StackSize >= 20 && GearRules.SlotFor(arrows) < 0, "arrows stack and are no gear");
        Assert.Equal(GearRules.Weapon, GearRules.SlotFor(sword), "sword: weapon slot");
        Assert.Equal(GearRules.Weapon, GearRules.SlotFor(Club), "club: weapon slot");
        Assert.Equal(GearRules.Axe, GearRules.SlotFor(Axe), "axe slot");
        Assert.Equal(GearRules.Pickaxe, GearRules.SlotFor(Pick), "pickaxe slot");
        Assert.Equal(-1, GearRules.SlotFor(Wood), "wood: no gear");
        Assert.True(Enumerable.Range(0, GearRules.SlotCount).Select(GearRules.SlotName).SequenceEqual(new[] { "Waffe", "Axt", "Spitzhacke", "Werkzeug" }), "German slot names");

        var bench = BuildingDatabase.Get(WeaponRules.Bench);
        Assert.True(bench != null && bench.Name == "Waffenwerkbank" && bench.Category == "Lager" && bench.Station == WeaponRules.BenchStation, "bench: tab Lager (Spieler), station");
        Assert.True(bench.Requires?.Contains(WeaponRules.Tech) == true, "bench needs research");
        var tech = TechDatabase.Get(WeaponRules.Tech);
        Assert.True(tech != null && tech.Name == "Waffenhandwerk" && tech.Building == WarAcademyRules.WarAcademy && tech.Unlocks.Contains(WeaponRules.Bench), "research in the Kriegsakademie (0.37) unlocks the bench");
        foreach (var item in new[] { GearRules.Sword, GearRules.Spear, GearRules.Bow, GearRules.Arrows })
            Assert.True(RecipeDatabase.All.Any(r => r.Station == WeaponRules.BenchStation && r.MainOutput == item), $"bench recipe for {item}");
        Assert.True(RecipeDatabase.All.Where(r => r.Station == WeaponRules.BenchStation && r.MainOutput == GearRules.Sword).All(r => r.Inputs.Any(c => c.Item == GearRules.IronBar)), "a sword needs iron");

        var smith = BuildingDatabase.Get(WeaponRules.Smith);
        Assert.True(smith != null && smith.Name == "Waffenschmiede" && smith.WorkerSlots == 1 && smith.StorageSlots > 0, "smithy: one smith, a store");
        foreach (var p in WeaponRules.Products)
            foreach (var c in p.Inputs)
                Assert.True(smith.Inputs.Any(i => i.Item == c.Item), $"smithy brings {c.Item} for {p.Item}");
        Assert.True(WeaponRules.RecipeLines().First().StartsWith("Schwert:"), "recipe lines for the window");

        Assert.Equal(1, MilitaryRules.Get(MilitaryRules.Warrior).Cost.Count(c => c.Item == GearRules.Sword), "Krieger: a sword");
        Assert.Equal(1, MilitaryRules.Get(MilitaryRules.Spearman).Cost.Count(c => c.Item == GearRules.Spear), "Speerträger: a spear");
        Assert.Equal(1, MilitaryRules.Get(MilitaryRules.Archer).Cost.Count(c => c.Item == GearRules.Bow), "Bogenschützen: a bow");
        Assert.True(VillageRules.CanDeposit(GearRules.Sword) && VillageRules.CanDeposit(GearRules.Bow) && VillageRules.CanDeposit(GearRules.Spear), "the stockpile takes weapons");
        Assert.Equal(1, JobRules.OutputCarryMinOf(GearRules.Sword), "weapons are carried one by one");
    }

    static void GearSlots()
    {
        LoadData();
        var inv = new Inventory(6);
        Assert.False(inv.GearKnown, "a new inventory: gear unknown (migration)");
        inv.Add(Axe, 2);
        inv.Add(Pick, 1);
        inv.Add(Club, 1);
        inv.Add("item.flint_axe", 1);
        Assert.Equal(3, inv.AutoEquip(), "three slots filled");
        Assert.True(inv.GearKnown, "known afterwards");
        Assert.True(inv.Gear(GearRules.Axe).Item == "item.flint_axe" && inv.Gear(GearRules.Pickaxe).Item == Pick && inv.Gear(GearRules.Weapon).Item == Club, "the best of each kind");
        Assert.True(inv.Gear(GearRules.Tool).IsEmpty, "nothing for the tool slot");
        Assert.True(inv.Count(Axe) == 2 && inv.Count(Pick) == 0 && inv.Count("item.flint_axe") == 0, "the bag holds only the spares");
        Assert.Equal(0, inv.AutoEquip(), "a second auto-equip moves nothing");
        // Equip swaps: the stone axe goes into the slot, the flint axe back into the bag.
        Assert.True(inv.EquipFromSlot(Slot(inv, Axe), out int g, out string old) && g == GearRules.Axe && old == "item.flint_axe", "equip swaps");
        Assert.True(inv.Gear(GearRules.Axe).Item == Axe && inv.Count(Axe) == 1 && inv.Count("item.flint_axe") == 1, "swap counts");
        Assert.False(inv.EquipFromSlot(Slot(inv, Axe) < 0 ? 0 : 5, out _, out _), "an empty slot is no gear");
        inv.Add(Wood, 3);
        Assert.False(inv.EquipFromSlot(Slot(inv, Wood), out g, out _) || g >= 0, "wood is no gear");
        // Wear stays with the item through the slots.
        Assert.True(inv.WearGear(GearRules.Axe, 7, out string broken) && broken == null && inv.Gear(GearRules.Axe).Wear == 7, "gear wears");
        Assert.True(inv.UnequipGear(GearRules.Axe), "unequip");
        Assert.True(inv.Gear(GearRules.Axe).IsEmpty && inv.GearHeld(GearRules.Axe), "the slot is empty and held");
        Assert.True(Enumerable.Range(0, inv.SlotCount).Any(i => inv[i].Item == Axe && inv[i].Wear == 7), "the used axe is in the bag with its wear");
        Assert.Equal(0, inv.AutoEquip(), "a held slot is not refilled");
        Assert.True(inv.EquipFromSlot(Slot(inv, "item.flint_axe"), out g, out _) && !inv.GearHeld(GearRules.Axe), "equipping ends the hold");
        // Breaking empties the slot.
        inv.SetGear(GearRules.Pickaxe, new ItemStack(Pick, 1) { Wear = ToolWear.Max(Pick) - 1 });
        Assert.True(inv.WearGear(GearRules.Pickaxe, 1, out broken) && broken == Pick && inv.Gear(GearRules.Pickaxe).IsEmpty, "the pickaxe breaks");
        // A full bag refuses the unequip.
        var full = new Inventory(1);
        full.Add(Wood, 1);
        full.SetGear(GearRules.Weapon, new ItemStack(Club, 1));
        Assert.False(full.UnequipGear(GearRules.Weapon) || full.Gear(GearRules.Weapon).IsEmpty, "bag full: the club stays");
        // Save form.
        var data = inv.GearToData();
        var back = new Inventory(6);
        back.LoadGear(JsonSerializer.Deserialize<List<SlotData>>(JsonSerializer.Serialize(data, GameJson.Write), GameJson.Read));
        Assert.True(back.GearKnown && Enumerable.Range(0, GearRules.SlotCount).All(i => back.Gear(i) == inv.Gear(i)), "JSON round trip");
        back.LoadGear(null);
        Assert.True(back.Gear(GearRules.Weapon).Item == Club, "LoadGear(null) keeps the gear (old events)");
        back.LoadGear(new List<SlotData> { new() { Slot = 9, Item = Axe, Count = 1 }, new() { Slot = 1, Item = null, Count = 1 } });
        Assert.True(Enumerable.Range(0, GearRules.SlotCount).All(i => back.Gear(i).IsEmpty), "bad entries are dropped");
        Assert.Equal("0=item.wood_club 1=item.flint_axe 2=- 3=-", GearRules.LogText(inv), "log text");
    }

    static void GearCommands()
    {
        // A hero from an old save: axe and pickaxe in the bag, gear unknown → into the slots when he joins.
        var old = new Inventory(24);
        old.LoadData(new[] { new SlotData { Slot = 0, Item = Axe, Count = 1, Wear = 12 }, new SlotData { Slot = 1, Item = Pick, Count = 1 }, new SlotData { Slot = 2, Item = Wood, Count = 5 } });
        var w = Setup(old);
        Assert.True(w.Inv.Gear(GearRules.Axe) is { Item: Axe, Wear: 12 } && w.Inv.Gear(GearRules.Pickaxe).Item == Pick, "old save: tools moved into the slots with their wear");
        Assert.True(w.Inv.Count(Axe) == 0 && w.Inv.Count(Pick) == 0 && w.Inv.Count(Wood) == 5, "the bag keeps the rest");
        // A new hero who already has gear data keeps an empty slot empty until he gets something.
        var known = new Inventory(24);
        known.LoadGear(new List<SlotData>());
        known.Add(Axe, 1);
        var w2 = Setup(known);
        Assert.Equal(1, known.Count(Axe), "known gear: AddPlayer does not move anything");

        // Equip a sword from the bag.
        w.Inv.Add(GearRules.Sword, 1);
        int changes = 0;
        w.A.GearChanged += (n, s, i) => changes++;
        w.S.Events.Clear();
        w.A.Handle(Me, new EquipCommand(Slot(w.Inv, GearRules.Sword)));
        Assert.Equal(GearRules.Sword, w.Inv.Gear(GearRules.Weapon).Item, "the sword is in the weapon slot");
        Assert.Equal(0, w.Inv.Count(GearRules.Sword), "not in the bag");
        var sync = w.S.Of<InventorySyncEvent>(Me).Last();
        Assert.True(sync.Gear != null && sync.Gear.Any(s => s.Slot == GearRules.Weapon && s.Item == GearRules.Sword), "the sync carries the gear");
        Assert.True(w.S.LastNotice(Me).StartsWith(GearRules.TextEquipped) && w.S.LastNotice(Me).Contains("Schwert"), "notice");
        Assert.Equal(GearRules.Sword, CombatRules.HeroWeapon(w.Inv).Item, "the hero fights with the sword");
        Assert.True(changes >= 1, "event");
        // Equip a club: the sword goes back into the bag.
        w.Inv.Add(Club, 1);
        w.A.Handle(Me, new EquipCommand(Slot(w.Inv, Club)));
        Assert.True(w.Inv.Gear(GearRules.Weapon).Item == Club && w.Inv.Count(GearRules.Sword) == 1, "swap");
        Assert.True(w.S.LastNotice(Me).Contains("liegt im Inventar"), "swap notice");
        // Unequip: the slot stays empty although a sword is in the bag.
        w.A.Handle(Me, new UnequipGearCommand(GearRules.Weapon));
        Assert.True(w.Inv.Gear(GearRules.Weapon).IsEmpty && w.Inv.Count(Club) == 1, "unequipped");
        Assert.True(w.Inv.Gear(GearRules.Weapon).IsEmpty, "held: the sync did not refill it");
        w.A.Handle(Me, new UnequipGearCommand(GearRules.Weapon));
        Assert.Equal(GearRules.TextEmptySlot, w.S.LastNotice(Me), "empty slot notice");
        w.A.Handle(Me, new UnequipGearCommand(17));
        Assert.Equal(GearRules.TextEmptySlot, w.S.LastNotice(Me), "out of range: empty");
        // Debug gear needs the debug switch and a fitting item.
        w.A.AllowDebugCommands = false;
        w.A.Handle(Me, new DebugGearCommand(GearRules.Weapon, GearRules.Bow));
        Assert.True(w.Inv.Gear(GearRules.Weapon).IsEmpty, "debug refused without the switch");
        w.A.AllowDebugCommands = true;
        w.A.Handle(Me, new DebugGearCommand(GearRules.Axe, GearRules.Bow));
        Assert.True(w.Inv.Gear(GearRules.Axe).Item == Axe, "a bow does not fit the axe slot");
        w.A.Handle(Me, new DebugGearCommand(GearRules.Weapon, GearRules.Bow, 5));
        Assert.True(w.Inv.Gear(GearRules.Weapon) is { Item: GearRules.Bow, Wear: 5 }, "debug gear");
        // A crafted or picked-up tool fills an empty, not held slot on the next sync.
        w.Inv.SetGear(GearRules.Tool, ItemStack.Empty);
        w.Inv.Add("item.wood_hammer", 1);
        w.A.Handle(Me, new UnequipGearCommand(GearRules.Tool)); // any command that syncs; this one only notices
        w.A.Handle(Me, new EquipCommand(Slot(w.Inv, GearRules.Sword)));
        Assert.True(w.Inv.Gear(GearRules.Weapon).Item == GearRules.Sword, "equip again");
        Assert.True(ItemDatabase.Get("item.wood_hammer") == null || w.Inv.Gear(GearRules.Tool).Item == "item.wood_hammer", "the hammer went into the tool slot");
    }

    static void BowAndTools()
    {
        var w = Setup();
        // Tools in slots need no bag room: a full bag still gathers with the axe in its slot.
        w.Inv.SetGear(GearRules.Axe, new ItemStack(Axe, 1));
        w.Inv.SetGear(GearRules.Pickaxe, new ItemStack(Pick, 1));
        Assert.True(w.Inv.GearTool("axe")?.Id == Axe && w.Inv.GearTool("pickaxe")?.Id == Pick && w.Inv.GearTool("rake") == null, "gear tools");
        Assert.Equal(-1, Slot(w.Inv, Axe), "not in the bag");
        // Without a weapon the axe hits at 70 %.
        var tool = CombatRules.HeroWeapon(w.Inv);
        Assert.True(tool.Slot == GearRules.Axe && Math.Abs(tool.Damage - CombatRules.AxeDamage * GearRules.ToolAsWeaponFactor) < 1e-4, "the axe hits weaker");
        // Bow without arrows: still the axe.
        w.Inv.SetGear(GearRules.Weapon, new ItemStack(GearRules.Bow, 1));
        Assert.Equal(GearRules.Axe, CombatRules.HeroWeapon(w.Inv).Slot, "a bow without arrows does not count");
        w.Inv.Add(GearRules.Arrows, 2);
        var bow = CombatRules.HeroWeapon(w.Inv);
        Assert.True(bow.Slot == GearRules.Weapon && bow.Item == GearRules.Bow && bow.Reach >= 10, "with arrows the bow shoots");
        // Shoot a wolf 8 m away: one arrow per shot, the arrow flies to everybody near.
        long id = w.A.SpawnEnemy(CombatRules.Wolf, 17.5, -1, 17.5, -1);
        var wolf = w.A.Units.Get(id);
        int shots = 0, left = -1;
        w.A.HeroShot += (n, t, l) => { shots++; left = l; };
        w.S.Events.Clear();
        w.A.Handle(Me, new HitEnemyCommand(id));
        Assert.True(wolf.Damage == 0 && w.A.ProjectilesInFlight == 1, "0.36: no damage before the arrow arrives");
        for (int i = 0; i < 16; i++) w.A.Tick(0.05);
        Assert.True(wolf.Damage > 0 && shots == 1 && left == 1 && w.Inv.Count(GearRules.Arrows) == 1, $"hit from afar, one arrow used (damage {wolf.Damage}, arrows {w.Inv.Count(GearRules.Arrows)})");
        var arrow = w.S.Of<TroopArrowEvent>(Me).SingleOrDefault();
        Assert.True(arrow != null && arrow.Unit == 0 && arrow.Target == id && Math.Abs(arrow.FromX - 9.5) < 0.01, "arrow event from the hero");
        Assert.Equal(1, w.Inv.Gear(GearRules.Weapon).Wear, "the bow wears");
        w.A.Changes.Now += 2;
        wolf.X = 17.5;
        wolf.Z = -1;
        w.A.Handle(Me, new HitEnemyCommand(id));
        Assert.True(shots == 2 && left == 0 && w.Inv.Count(GearRules.Arrows) == 0, "second shot, no arrows left");
        Assert.Equal(GearRules.TextNoArrows, w.S.Of<NoticeEvent>(Me).Select(n => n.Text).FirstOrDefault(t => t.StartsWith(GearRules.TextNoArrows))?[..GearRules.TextNoArrows.Length], "out of arrows notice"); // 0.40: the notice adds where arrows are made
        // No arrows: the bow does not count, 8 m is out of the axe's reach.
        float dmg = wolf.Damage;
        w.A.Changes.Now += 2;
        wolf.X = 17.5;
        wolf.Z = -1;
        w.A.Handle(Me, new HitEnemyCommand(id));
        Assert.True(Math.Abs(wolf.Damage - dmg) < 1e-4 && shots == 2, "no arrows: no shot from afar");
        Assert.Equal(GearRules.Axe, CombatRules.HeroWeapon(w.Inv).Slot, "the axe again");
    }

    static void Bench()
    {
        var w = Setup();
        var bench = w.A.Buildings.Add(new Building { Def = WeaponRules.Bench, X = 11, Z = -2, Owner = "p1", Team = Team });
        Assert.True(StationRules.Distance(bench, 9.5, -1) < GameAuthority.StationRange, "bench in reach");
        Assert.Equal("Waffenwerkbank", StationRules.Name(WeaponRules.BenchStation), "station name");
        var sword = RecipeDatabase.All.First(r => r.Station == WeaponRules.BenchStation && r.MainOutput == GearRules.Sword);
        var arrows = RecipeDatabase.All.First(r => r.Station == WeaponRules.BenchStation && r.MainOutput == GearRules.Arrows);
        // Without iron: refused, nothing taken.
        w.Inv.Add(Wood, 10);
        w.A.Handle(Me, new StationCraftCommand(bench.Id, sword.Id, 1));
        Assert.True(bench.Crafting == null || bench.Crafting.Orders.Count == 0, "no iron: no order");
        Assert.Equal(10, w.Inv.Count(Wood), "nothing taken");
        // The hand queue refuses bench recipes.
        w.A.Handle(Me, new CraftCommand(sword.Id, 1));
        Assert.Equal(0, w.Queue.Count, "not by hand");
        foreach (var c in sword.Inputs) w.Inv.Add(c.Item, c.Count);
        foreach (var c in arrows.Inputs) w.Inv.Add(c.Item, c.Count);
        w.A.Handle(Me, new StationCraftCommand(bench.Id, sword.Id, 1));
        w.A.Handle(Me, new StationCraftCommand(bench.Id, arrows.Id, 1));
        Assert.Equal(2, bench.Crafting?.Orders.Count ?? 0, "two orders");
        Run(w, sword.CraftSeconds + arrows.CraftSeconds + 1);
        Assert.Equal(1, StationCraftRules.OutputCount(bench.Crafting, GearRules.Sword), "a sword made");
        Assert.True(StationCraftRules.OutputCount(bench.Crafting, GearRules.Arrows) >= 5, "arrows made");
        int slot = bench.Crafting.Output.First(d => d.Item == GearRules.Sword).Slot;
        w.A.Handle(Me, new StationTakeCommand(bench.Id, slot, -1, 0));
        Assert.True(w.Inv.Gear(GearRules.Weapon).Item == GearRules.Sword, "the taken sword goes into the empty weapon slot");
    }

    static void Smithy()
    {
        LoadData();
        // Choice: the weapon the village has fewest of whose material is there; nothing at the cap.
        var stored = new Dictionary<string, int> { [Wood] = 10, [Stone] = 4, [GearRules.IronBar] = 4 };
        var stock = new Dictionary<string, int> { [GearRules.Sword] = 3, [GearRules.Spear] = 1, [GearRules.Bow] = 2 };
        int Pick(Dictionary<string, int> a, Dictionary<string, int> b) => WeaponRules.Choose(i => a.GetValueOrDefault(i), i => b.GetValueOrDefault(i));
        Assert.Equal(GearRules.Spear, WeaponRules.Products[Pick(stored, stock)].Item, "fewest spears");
        stored[Stone] = 0;
        Assert.Equal(GearRules.Bow, WeaponRules.Products[Pick(stored, stock)].Item, "no stone: bows");
        stored[GearRules.IronBar] = 0;
        stock[GearRules.Bow] = WeaponRules.StockCap;
        Assert.Equal(-1, Pick(stored, stock), "no iron, bows at the cap: nothing");
        stored[GearRules.Bow] = 0;

        var w = Setup();
        w.A.Village = new VillageStore();
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = JobRules.MaxPriority, ["transport"] = 0 });
        var smith = w.A.Buildings.Add(new Building { Def = WeaponRules.Smith, X = 20, Z = 20, Team = Team, Storage = new List<SlotData>() });
        var f = smith.GetFootprint();
        w.A.SpawnWorker(Team, f.CenterX, f.Z0 - 1.0);
        w.A.InsertInto(smith, Wood, 6);
        w.A.InsertInto(smith, Stone, 2);
        var forged = new List<string>();
        w.A.WeaponForged += (b, item) => forged.Add(item);
        Run(w, 60, () => smith.Food?.Working == true);
        Assert.True(smith.Food?.Working == true && WeaponRules.Current(smith)?.Item == GearRules.Spear, $"the smith forges a spear (stage {smith.Food?.Stage})");
        Assert.Equal("Schmiedet: Speer", WeaponRules.StatusText(smith), "status");
        Run(w, 80, () => forged.Count >= 2);
        Assert.True(forged.Count >= 2 && forged.Contains(GearRules.Spear) && forged.Contains(GearRules.Bow), $"a spear and a bow ({string.Join(",", forged)})");
        int weapons = smith.Storage.Where(s => GearRules.IsVillageWeapon(s.Item)).Sum(s => s.Count) + w.A.Village.Count(Team, GearRules.Spear) + w.A.Village.Count(Team, GearRules.Bow);
        Assert.True(weapons >= 2, "the weapons are in the building or the stockpile");
        Assert.True(smith.Storage.Where(s => s.Item == Wood).Sum(s => s.Count) <= 6 - 2 - 3, "material used");
        // Out of material: the fire goes out.
        Run(w, 30, () => smith.Food?.Working == false);
        Assert.False(smith.Food.Working, "idle: fire out");
    }

    static void Training()
    {
        var w = Setup();
        var a = w.A;
        a.Handle(Me, new TrainTroopsCommand(w.Barracks.Id, MilitaryRules.Warrior, 1));
        Assert.True(w.Barracks.Troops == null || w.Barracks.Troops.Queue.Count == 0, "no sword: refused");
        Assert.True(w.S.LastNotice(Me)?.StartsWith("Es fehlt: ") == true && w.S.LastNotice(Me).Contains("Schwert"), $"notice names the sword ({w.S.LastNotice(Me)})");
        a.Village.Add(Team, GearRules.Sword, 2);
        a.Village.Add(Team, GearRules.Spear, 1);
        a.Handle(Me, new TrainTroopsCommand(w.Barracks.Id, MilitaryRules.Warrior, 2));
        Assert.Equal(2, w.Barracks.Troops?.Queue.Count ?? 0, "two warriors queued");
        Assert.Equal(0, a.Village.Count(Team, GearRules.Sword), "two swords paid");
        a.Handle(Me, new TrainTroopsCommand(w.Barracks.Id, MilitaryRules.Warrior, -1));
        Assert.Equal(1, a.Village.Count(Team, GearRules.Sword), "cancel refunds the sword");
        a.Handle(Me, new TrainTroopsCommand(w.Barracks.Id, MilitaryRules.Spearman, 1));
        Assert.Equal(0, a.Village.Count(Team, GearRules.Spear), "the spearman paid a spear");
        Assert.True(MilitaryRules.TrainProblem(MilitaryRules.Get(MilitaryRules.Archer), 0, 0, 0, 50, i => i == GearRules.Bow ? 0 : 999)?.Contains("Bogen") == true, "rule: archers need a bow");
        // Every house full (the town centre houses 5): refused for housing; the debug op "room" (tours) adds houses.
        a.Village.Add(Team, GearRules.Sword, 1);
        for (int i = 0; i < 6; i++) a.SpawnWorker(Team, 2 + i, 6);
        a.Handle(Me, new TrainTroopsCommand(w.Barracks.Id, MilitaryRules.Warrior, 1));
        Assert.Equal(MilitaryRules.TextNoRoom, w.S.LastNotice(Me), "no room");
        a.AllowDebugCommands = true;
        a.Handle(Me, new DebugTroopsCommand("room", null, 40, 40, 2));
        int queued = w.Barracks.Troops.Queue.Count;
        a.Handle(Me, new TrainTroopsCommand(w.Barracks.Id, MilitaryRules.Warrior, 1));
        Assert.Equal(queued + 1, w.Barracks.Troops.Queue.Count, "debug room: trains again");
    }

    static void Saves()
    {
        LoadData();
        // Buildings: a Waffenschmiede at work with weapons in its store; sync and capture write the same bytes.
        string sa = Program.NewTempFolder("weapons_sync"), sb = Program.NewTempFolder("weapons_capture");
        var buildings = new BuildingStore();
        var b = buildings.Add(new Building
        {
            Def = WeaponRules.Smith, X = 4, Z = 5, Team = Team,
            Storage = new List<SlotData> { new() { Slot = 0, Item = GearRules.Sword, Count = 1 }, new() { Slot = 1, Item = GearRules.IronBar, Count = 3 } },
            Food = new FoodState { Working = true, Stage = 3, Progress = 7.5 },
        });
        buildings.Save(sa);
        var batch = new SaveBatch(sb);
        batch.Add(buildings.CaptureSave(sb));
        var r = SaveWriter.Run(batch);
        Assert.True(r.Ok, "capture: " + r.Error);
        Assert.True(File.ReadAllBytes(Path.Combine(sa, BuildingStore.FileName)).SequenceEqual(File.ReadAllBytes(Path.Combine(sb, BuildingStore.FileName))), "same bytes");
        var back = new BuildingStore();
        back.Load(sb);
        var bb = back.Get(b.Id);
        Assert.True(bb.Food is { Working: true, Stage: 3 } && WeaponRules.Current(bb)?.Item == GearRules.Bow && bb.Storage.Any(s => s.Item == GearRules.Sword), "smithy back");

        // The player file (camelCase like SaveSystem): gear written, old files without it load as unknown.
        var options = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var inv = new Inventory(8);
        inv.SetGear(GearRules.Weapon, new ItemStack(GearRules.Bow, 1) { Wear = 9 });
        inv.SetGear(GearRules.Axe, new ItemStack(Axe, 1));
        string text = JsonSerializer.Serialize(new PlayerFile { Inventory = inv.ToData(), Gear = inv.GearToData() }, options);
        Assert.True(text.Contains("\"gear\"") && text.Contains("item.bow"), "gear written");
        var file = JsonSerializer.Deserialize<PlayerFile>(text, options);
        var inv2 = new Inventory(8);
        inv2.LoadGear(file.Gear);
        Assert.True(inv2.Gear(GearRules.Weapon) is { Item: GearRules.Bow, Wear: 9 } && inv2.Gear(GearRules.Axe).Item == Axe, "gear back");
        var oldFile = JsonSerializer.Deserialize<PlayerFile>("{\"inventory\":[{\"slot\":0,\"item\":\"item.stone_axe\",\"count\":1}]}", options);
        var inv3 = new Inventory(8);
        inv3.LoadData(oldFile.Inventory);
        inv3.LoadGear(oldFile.Gear);
        Assert.False(inv3.GearKnown, "old file: gear unknown");
        Assert.Equal(1, inv3.AutoEquip(), "migrates the axe");

        // Net: welcome, inventory sync and the commands.
        var state = new NetPlayerState(1, 2, 0.5f, inv.ToData(), null, inv.GearToData());
        var welcome = Decode(new WelcomeMsg(5, "0.34.0", new WorldInfo("W", 1, "1", 1000, 1000, 1), new WorldSnapshot(), state, new List<PlayerInfo>(), 0));
        Assert.True(welcome.Player.Gear?.Count == 2 && welcome.Player.Gear.Any(s => s.Item == GearRules.Bow && s.Wear == 9), "welcome gear");
        Assert.True(NetCodec.TryDecode(Encoding.UTF8.GetBytes("{\"$m\":\"welcome\",\"netId\":2,\"world\":{\"name\":\"W\",\"seed\":1,\"width\":100,\"height\":100},\"player\":{\"x\":1,\"z\":2}}"), out var old, out string err) && ((WelcomeMsg)old).Player.Gear == null, $"old welcome: no gear ({err})");
        var sync = (InventorySyncEvent)Decode(new EventMsg(new InventorySyncEvent(inv.ToData(), inv.GearToData()))).Event;
        Assert.True(sync.Gear?.Count == 2, "sync gear");
        var plain = (InventorySyncEvent)Decode(new EventMsg(new InventorySyncEvent(inv.ToData()))).Event;
        Assert.True(plain.Gear == null, "sync without gear");
        Assert.Equal(GearRules.Axe, ((UnequipGearCommand)Decode(new CommandMsg(new UnequipGearCommand(GearRules.Axe))).Command).Slot, "unequip command");
        var dg = (DebugGearCommand)Decode(new CommandMsg(new DebugGearCommand(0, GearRules.Sword, 4))).Command;
        Assert.True(dg.Slot == 0 && dg.Item == GearRules.Sword && dg.Wear == 4, "debug gear command");
    }

    /// <summary>Shape of a player file (PlayerState lives in Godot code; same property names).</summary>
    sealed class PlayerFile
    {
        public List<SlotData> Inventory { get; set; }
        public List<SlotData> Gear { get; set; }
    }

    static T Decode<T>(T message) where T : NetMessage
    {
        byte[] bytes = NetCodec.Encode(message);
        Assert.True(NetCodec.TryDecode(bytes, out var decoded, out string error), $"{typeof(T).Name} decodes ({error})");
        Assert.Equal(NetCodec.ToJson(message), NetCodec.ToJson(decoded), $"{typeof(T).Name} same JSON after the round trip");
        return (T)decoded;
    }
}
