using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;
using static Gnomeworks.CoreTests.MpWorld49;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.49 test rebuild (package K): who may do what. Every command that acts on things of a clan is sent four times, each time in a
/// fresh world: by a stranger beside the thing (nothing may change), by an ordinary member (it works), by a member while
/// "Mitglieder dürfen alles" is off (only what needs no ClanRight.Manage works) and by the leader (it works again).
/// A new command without a row here fails the first test.
/// </summary>
public static class MpRules49Rights
{
    const string Wood = "item.wood", Stone = "item.stone", Planks = "item.planks", Bread = "item.bread", Axe = "item.stone_axe", Sapling = "item.sapling_broadleaf";

    public static void Register(Action<string, Action> add)
    {
        add("mp49 rights: every command of the protocol has a rule here (clan thing, own hero, or test command)", EveryCommandCovered);
        foreach (var group in Rows().GroupBy(r => r.Group))
            add($"mp49 rights: {group.Key}: strangers change nothing, members may, 'Mitglieder dürfen alles' off keeps managing for the leader", () =>
            {
                var problems = group.SelectMany(Problems).ToList(); // every broken rule in one run
                Assert.True(problems.Count == 0, string.Join(" | ", problems));
            });
        add("mp49 rights: allies and enemies are strangers to the clan's things too", AlliesAndEnemies);
        add("mp49 rights: test commands of the scripted runs do nothing on a real server", DebugCommandsRefused);
        add("mp49 rights: a command from nobody (not joined, already left) does nothing", UnknownSender);
    }

    /// <param name="Right">Use or Manage as the comment of ClanRight and docs/MULTIPLAYER.md say; null = not about ranks.</param>
    sealed record Row(string Group, string Name, ClanRight Right, Func<MpWorld49, int, GameCommand> Setup, Func<MpWorld49, int, string> Effect = null);

    static Row Use(string group, string name, Func<MpWorld49, int, GameCommand> setup, Func<MpWorld49, int, string> effect = null) => new(group, name, ClanRight.Use, setup, effect);
    static Row Manage(string group, string name, Func<MpWorld49, int, GameCommand> setup, Func<MpWorld49, int, string> effect = null) => new(group, name, ClanRight.Manage, setup, effect);

    static List<SlotData> Slots(string item, int count) => new() { new SlotData { Slot = 0, Item = item, Count = count } };

    static Building Chest(MpWorld49 w, string item = Stone, int count = 10)
    {
        var b = w.Place("building.chest", 31, 10, w.Clan);
        b.Storage = Slots(item, count);
        return b;
    }

    static long Worker(MpWorld49 w, double x = 31, double z = 11) => w.A.SpawnWorker(w.Clan, x, z);

    static List<Row> Rows() => new()
    {
        // ---- storage, machines, stations
        Use("chests and machines", "take out of a chest", (w, _) => new StorageTransferCommand(Chest(w).Id, false, 0, -1, 5)),
        Use("chests and machines", "put into a chest", (w, me) => { w.Give(me, Wood, 5); return new StorageTransferCommand(Chest(w).Id, true, w.Slot(me, Wood), -1, 5); }),
        Use("chests and machines", "empty a chest with one button", (w, _) => new StorageBulkCommand(Chest(w).Id, StorageBulk.TakeAll)),
        Use("chests and machines", "take the output of a furnace", (w, _) =>
        {
            var f = w.Place("building.furnace", 31, 10, w.Clan);
            f.Machine = new MachineState { Output = Slots("item.stone_slab", 4) };
            return new MachineTransferCommand(f.Id, 2, false, 0, -1, 4);
        }),
        Use("chests and machines", "choose the recipe of a furnace", (w, _) =>
        {
            var f = w.Place("building.furnace", 31, 10, w.Clan);
            f.Machine = new MachineState();
            return new MachineRecipeCommand(f.Id, RecipeDatabase.All.First(r => r.Station == "furnace").Id);
        }),
        Use("chests and machines", "order at a workbench", (w, me) => { w.Give(me, Wood, 20); return new StationCraftCommand(w.Place("building.workbench", 31, 10, w.Clan).Id, "recipe.planks_workbench", 1); }),
        Use("chests and machines", "take the output of a workbench", (w, _) =>
        {
            var b = w.Place("building.workbench", 31, 10, w.Clan);
            b.Crafting = new StationState { Output = Slots(Planks, 4) };
            return new StationTakeCommand(b.Id, 0, -1, 4);
        }),
        Use("chests and machines", "cancel an order at a workbench", (w, _) =>
        {
            var b = w.Place("building.workbench", 31, 10, w.Clan);
            w.Give(Anna, Wood, 20);
            w.Do(Anna, new StationCraftCommand(b.Id, "recipe.planks_workbench", 3));
            Assert.True(b.Crafting?.Orders.Count == 1, "an order of Anna runs");
            return new StationCancelCommand(b.Id, 0);
        }),
        Use("chests and machines", "switch a generator off", (w, _) => new SetGeneratorCommand(w.Place("building.burner_generator", 31, 10, w.Clan).Id, false)),

        // ---- the store
        Use("store", "deposit at the town centre", (w, me) =>
        {
            // The thing at stake is the stock of the building's clan: a stranger keeps what he carries.
            Beside(w, w.Centre(w.Clan));
            w.Give(me, Stone, 7);
            return new VillageDepositCommand(w.Centre(w.Clan).Id, Stone);
        }),
        Manage("store", "take out of the store", (w, _) =>
        {
            Beside(w, w.Centre(w.Clan));
            w.Stock(w.Clan, Stone, 50);
            return new VillageWithdrawCommand(w.Centre(w.Clan).Id, Stone, 5);
        }),
        Use("store", "drink from the store's water", (w, me) =>
        {
            Beside(w, w.Centre(w.Clan));
            w.A.VitalsOf(me).Set(50, 20);
            return new TownDrinkCommand(w.Centre(w.Clan).Id);
        }, (w, me) => "drinks " + w.Of<TownDrinkEvent>(me).Count(e => e.Active)),

        // ---- building
        Use("building", "work on a site", (w, _) =>
        {
            var b = w.Place("building.storehouse", 31, 10, w.Clan);
            b.Construction = 0.1f;
            return new HeroBuildCommand(b.Id);
        }, (w, _) => { w.Run(1); return ""; }),
        Manage("building", "tear a building down", (w, _) => new RemoveBuildingCommand(w.Place("building.storehouse", 31, 10, w.Clan).Id)),
        Manage("building", "tear many buildings down at once", (w, _) =>
            new RemoveBuildingsCommand(new List<long> { w.Place("building.palisade", 31, 10, w.Clan).Id, w.Place("building.palisade", 32, 10, w.Clan).Id })),
        Manage("building", "upgrade", (w, _) =>
        {
            w.LearnAll(w.Clan);
            foreach (string i in new[] { Wood, Stone, Planks }) w.Stock(w.Clan, i, 300);
            return new UpgradeBuildingCommand(w.Place("building.mill", 32, 10, w.Clan).Id);
        }),
        Manage("building", "priority and products of a building", (w, _) => new BuildingSettingsCommand(w.Place("building.forester", 32, 10, w.Clan).Id, Priority: BuildingPriorityRules.High)),
        Manage("building", "clear a ruin away", (w, _) =>
        {
            var b = w.Place("building.house", 32, 10, w.Clan);
            w.A.HurtBuilding(b, 1e6f, 0);
            Assert.Equal(1, w.A.Buildings.Ruins.All.Count(r => r.Of.Team == w.Clan), "the house is a ruin");
            return new RuinCommand(w.A.Buildings.Ruins.All.First().Id, false);
        }),
        Use("building", "build a ruin again", (w, _) =>
        {
            foreach (string i in new[] { Wood, Stone, Planks }) w.Stock(w.Clan, i, 300);
            var b = w.Place("building.house", 32, 10, w.Clan);
            w.A.HurtBuilding(b, 1e6f, 0);
            return new RuinCommand(w.A.Buildings.Ruins.All.First().Id, true);
        }),

        // ---- workplaces
        Use("workplaces", "work at a field", (w, _) => new HeroWorkCommand(w.Place("building.field", 32, 10, w.Clan).Id),
            (w, me) => "works " + w.Of<HeroWorkEvent>(me).Count(e => e.NetId == me && e.Working)),
        Use("workplaces", "move a forester's area", (w, _) => new SetWorkAreaCommand(w.Place("building.forester", 32, 10, w.Clan).Id, 40, 10)),
        Use("workplaces", "set the radius of a woodcutter hut", (w, _) => new SetWorkRadiusCommand(w.Place("building.woodcutter_hut", 32, 10, w.Clan).Id, 8)),
        Use("workplaces", "buy an animal", (w, _) => { w.Stock(w.Clan, Bread, 200); return new HerdCommand(w.Place("building.coop", 32, 10, w.Clan).Id, null, true); }),
        Use("workplaces", "crew limit of a watchtower", (w, _) => new SetCrewCommand(w.Place("building.watchtower", 32, 10, w.Clan).Id, 0)),
        Use("workplaces", "train workers", (w, _) =>
        {
            Beside(w, w.Centre(w.Clan));
            w.Place("building.house", 60, 60, w.Clan);
            w.Stock(w.Clan, Bread, 200);
            return new TrainUnitCommand(w.Centre(w.Clan).Id, 1);
        }),

        // ---- research
        Manage("research", "start a research", (w, _) => { Rich(w); Beside(w, w.Centre(w.Clan)); return new ResearchCommand(FirstTech(w), w.Centre(w.Clan).Id); }),
        Manage("research", "stop a research", (w, _) =>
        {
            Rich(w);
            Beside(w, w.Centre(w.Clan));
            string t = FirstTech(w);
            w.Do(Anna, new ResearchCommand(t, w.Centre(w.Clan).Id));
            Assert.True(w.A.Tech.Of(w.Clan).Queue.Any(q => q.Id == t), "Anna's research runs");
            return new CancelResearchCommand(t);
        }),

        // ---- workers
        Use("workers", "send a worker", (w, _) => new UnitOrderCommand(new List<long> { Worker(w) }, UnitOrder.Move, 50, 50)),
        Use("workers", "put bread into a worker's food slot", (w, me) => { long u = Worker(w); w.Give(me, Bread, 3); return new WorkerFoodCommand(u, Bread, 2); }),
        Use("workers", "take a worker's food", (w, _) =>
        {
            var u = w.A.Units.Get(Worker(w));
            (u.FoodItem, u.FoodCount) = (Bread, 2);
            return new WorkerFoodCommand(u.Id, Bread, -2);
        }),
        Use("workers", "give a worker an axe", (w, me) => { long u = Worker(w); w.Give(me, "item.flint_axe", 1); return new WorkerGiveCommand(u, w.Slot(me, "item.flint_axe"), 1); }),
        Use("workers", "hold a worker at orders only", (w, _) => new WorkerMindCommand(new List<long> { Worker(w) }, 0)),
        Use("workers", "make a worker a carrier", (w, _) => new TransportCommand(TransportCommand.Role, 0, new List<long> { Worker(w) }, 1)),
        Use("workers", "take a worker out of a building", (w, _) =>
        {
            var b = w.Place("building.mill", 32, 10, w.Clan);
            var u = w.A.Units.Get(Worker(w));
            u.Home = b.Id;
            u.Activity = UnitActivity.Inside;
            return new KickOutCommand(b.Id, u.Id);
        }),

        // ---- troops
        Use("troops", "send a soldier", (w, _) => new UnitOrderCommand(new List<long> { Soldier(w) }, UnitOrder.Move, 50, 50)),
        Use("troops", "stance of a soldier", (w, _) => new TroopCommand(new List<long> { Soldier(w) }, "stance", Value: 1)),
        Use("troops", "patrol of a soldier", (w, _) => new TroopCommand(new List<long> { Soldier(w) }, "patrol", 60, 60)),
        Use("troops", "a soldier holds his place", (w, _) => new TroopCommand(new List<long> { Soldier(w) }, "hold")),
        Manage("troops", "rally point of a barracks", (w, _) => new TroopCommand(null, "rally", 40, 30, Target: w.Place("building.barracks", 32, 10, w.Clan).Id)),
        Manage("troops", "train soldiers", (w, _) =>
        {
            Rich(w);
            w.LearnAll(w.Clan);
            w.Place("building.house", 60, 60, w.Clan);
            return new TrainTroopsCommand(w.Place("building.barracks", 32, 10, w.Clan).Id, "troop.warrior", 1);
        }),

        // ---- portal, map
        Use("portals and waypoints", "bind a home portal", (w, _) => new PortalCommand("bind", w.Place("building.portal", 32, 10, w.Clan).Id, w.Place("building.portal", 60, 40, w.Clan).Id)),
        Use("portals and waypoints", "name a portal", (w, _) => new PortalCommand("name", w.Place("building.portal", 32, 10, w.Clan).Id, Name: "Nordtor")),
        Use("portals and waypoints", "rename a shared waypoint", (w, _) => new WaypointCommand("edit", ClanWaypoint(w), Name: "Neu")),
        Use("portals and waypoints", "delete a shared waypoint", (w, _) => new WaypointCommand("remove", ClanWaypoint(w))),
    };

    static long ClanWaypoint(MpWorld49 w)
    {
        w.Do(Anna, new WaypointCommand("add", X: 40, Z: 40, Name: "Alt", Share: (int)WaypointShare.Clan));
        return w.A.Waypoints.All.Single(p => p.Name == "Alt").Id;
    }

    static long Soldier(MpWorld49 w) => w.A.SpawnSoldier(w.Clan, "troop.warrior", 31, 11).Id;

    static void Rich(MpWorld49 w)
    {
        foreach (string i in new[] { Wood, Stone, Planks, Bread }) w.Stock(w.Clan, i, 500);
    }

    /// <summary>The first research of the town centre that needs nothing before it.</summary>
    static string FirstTech(MpWorld49 w) =>
        TechDatabase.All.First(t => (t.Building ?? VillageRules.TownCenter) == VillageRules.TownCenter && (t.Age ?? TechDatabase.Ages[0].Id) == TechDatabase.Ages[0].Id && !(t.Requires?.Count > 0)).Id;

    static void Beside(MpWorld49 w, Building b)
    {
        var f = b.GetFootprint();
        foreach (int n in new[] { Anna, Ben, Carl }) w.Go(n, f.CenterX, f.CenterZ + 5);
    }

    static string Bag(MpWorld49 w, int net) => Text(w.A.InventoryOf(net).ToData());

    enum Who { Stranger, Member, MemberWhenOff, LeaderWhenOff }

    /// <summary>Sends the row's command as one player in a fresh world; true = it did something.</summary>
    static bool Works(Row row, Who who, out string what, DiplomacyStance stance = DiplomacyStance.Neutral)
    {
        var w = Clans();
        if (who is Who.MemberWhenOff or Who.LeaderWhenOff) w.Do(Anna, new DiplomacyCommand("setting", Name: "all-off"));
        if (stance != DiplomacyStance.Neutral)
        {
            w.Do(Carl, new DiplomacyCommand(stance == DiplomacyStance.War ? "war" : "alliance", w.Clan));
            if (stance == DiplomacyStance.Alliance) w.Do(Anna, new DiplomacyCommand("accept", w.Foreign));
            Assert.Equal(stance, w.A.StanceOf(w.Clan, w.Foreign), "stance");
        }
        int me = who switch { Who.Stranger => Carl, Who.LeaderWhenOff => Anna, _ => Ben };
        var command = row.Setup(w, me);
        // A row whose effect needs time is compared with the same time without the command.
        string State() => w.Belongings(w.Clan) + "\nbag " + Bag(w, me);
        string effect0 = row.Effect?.Invoke(w, me) ?? "";
        string before = State();
        w.Do(me, command);
        string effect1 = row.Effect?.Invoke(w, me) ?? "";
        string after = State();
        what = before != after ? Difference(before, after) : effect0 != effect1 ? effect0 + " / " + effect1 : "nothing (notice: " + (w.Notice(me) ?? "-") + ")";
        return before != after || effect0 != effect1;
    }

    static IEnumerable<string> Problems(Row row)
    {
        foreach (var (who, may) in new[] { (Who.Stranger, false), (Who.Member, true), (Who.MemberWhenOff, row.Right == ClanRight.Use), (Who.LeaderWhenOff, true) })
        {
            bool did;
            string what;
            try
            {
                did = Works(row, who, out what);
            }
            catch (AssertException e)
            {
                (did, what) = (!may, "setup: " + e.Message);
            }
            if (did != may) yield return $"{row.Name}: {who} {(may ? "may, but it did nothing" : "must not, but it worked")} ({what})";
        }
    }

    static void AlliesAndEnemies()
    {
        var problems = new List<string>();
        foreach (var row in Rows())
            foreach (var stance in new[] { DiplomacyStance.Alliance, DiplomacyStance.War })
                if (Works(row, Who.Stranger, out string did, stance)) problems.Add($"{row.Name} with {stance}: still not his ({did})");
        Assert.True(problems.Count == 0, string.Join(" | ", problems));
    }

    // ---------------------------------------------------------------- the whole protocol

    static IEnumerable<Type> CommandTypes() =>
        typeof(GameCommand).Assembly.GetTypes().Where(t => !t.IsAbstract && typeof(GameCommand).IsAssignableFrom(t));

    /// <summary>Commands without a thing of a clan as target, and why; the tests that hold their rules.</summary>
    static readonly Dictionary<Type, string> NoClanThing = new()
    {
        // own hero, own inventory
        [typeof(CameraFocusCommand)] = "own camera (camera 0.37)",
        [typeof(MoveSlotCommand)] = "own inventory", [typeof(SplitSlotCommand)] = "own inventory", [typeof(SortInventoryCommand)] = "own inventory",
        [typeof(DropSlotCommand)] = "own inventory", [typeof(CraftCommand)] = "own hands", [typeof(CancelCraftCommand)] = "own hands",
        [typeof(ConsumeSlotCommand)] = "own inventory", [typeof(DrinkCommand)] = "own hero", [typeof(PlantSaplingCommand)] = "own inventory",
        [typeof(SocketRuneCommand)] = "own hero", [typeof(UnsocketRuneCommand)] = "own hero", [typeof(LearnSkillCommand)] = "own hero", [typeof(ResetSkillsCommand)] = "own hero (HeroSkillTests)",
        [typeof(EquipCommand)] = "own hero", [typeof(UnequipCommand)] = "own hero", [typeof(UnequipGearCommand)] = "own hero",
        [typeof(UseAbilityCommand)] = "own hero", [typeof(HeroDodgeCommand)] = "own hero (combat49)", [typeof(HeroOrderCommand)] = "own clan's soldiers near (leader45)",
        [typeof(ChatCommand)] = "chat (admin, chatcmd, net 0.49)", [typeof(ChatClickCommand)] = "chat link (chatcmd)", [typeof(CaveCommand)] = "own hero",
        // free nature: everybody may
        [typeof(StrikeNodeCommand)] = "nature", [typeof(TakePileCommand)] = "goods on the ground belong to nobody", [typeof(PullSaplingCommand)] = "forestry 0.34",
        // always acts for the sender's own clan, there is no target of another one
        [typeof(PlaceBuildingCommand)] = "new building of the own clan (mp49 land)", [typeof(PlaceWallCommand)] = "mp49 land", [typeof(PlaceRampCommand)] = "own clan",
        [typeof(LevelGroundCommand)] = "own clan", [typeof(CollectiveUpgradeCommand)] = "own clan's buildings (collective40)", [typeof(JobPriorityCommand)] = "own clan (mp49 clan-wide)",
        [typeof(SetWorkerRulesCommand)] = "own clan (mp49 clan-wide)", [typeof(NightRestCommand)] = "own clan (mp49 clan-wide)", [typeof(AlarmCommand)] = "own clan (mp49 clan-wide)", [typeof(MarkNodesCommand)] = "own clan's marks (mp49 clan-wide)",
        [typeof(PingCommand)] = "own clan (pings 0.42)", [typeof(StockHistoryCommand)] = "own clan's numbers", [typeof(FactionCommand)] = "NPC settlement, own clan's stock (factions)",
        // rules of their own between clans
        [typeof(DiplomacyCommand)] = "clans, diplomacy", [typeof(TradeCommand)] = "diplomacy: trade", [typeof(EventChoiceCommand)] = "events 0.33",
        [typeof(HitEnemyCommand)] = "mp49 pvp", [typeof(HitBuildingCommand)] = "mp49 pvp", [typeof(BoatCommand)] = "ships: strangers (ShipTests)", [typeof(ShipTradeCommand)] = "shiptrade52: refused",
        [typeof(CaveRaidCommand)] = "own soldiers, chest of the own clan (caveraid53: refusals)",
    };

    static void EveryCommandCovered()
    {
        var tested = new HashSet<Type>();
        foreach (var row in Rows()) tested.Add(row.Setup(Clans(), Ben).GetType());
        var missing = CommandTypes().Where(t => !tested.Contains(t) && !NoClanThing.ContainsKey(t) && !t.Name.StartsWith("Debug", StringComparison.Ordinal)).Select(t => t.Name).ToList();
        Assert.True(missing.Count == 0, "commands without a rights test: " + string.Join(", ", missing));
        var twice = tested.Where(NoClanThing.ContainsKey).Select(t => t.Name).ToList();
        Assert.True(twice.Count == 0, "listed as harmless but tested: " + string.Join(", ", twice));
    }

    static void DebugCommandsRefused()
    {
        var types = CommandTypes().Where(t => t.Name.StartsWith("Debug", StringComparison.Ordinal)).ToList();
        Assert.True(types.Count >= 25, $"the test commands are found by name ({types.Count})");
        var problems = new List<string>();
        foreach (var t in types)
        {
            var w = Clans();
            Assert.False(w.A.AllowDebugCommands, "a server allows no test commands unless told");
            var mill = w.Place("building.mill", 32, 10, w.Clan);
            long u = Worker(w);
            // The leader of the clan sends it: even for his own things it is no command of the game. Arguments that would do something.
            var ctor = t.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
            var args = ctor.GetParameters().Select(p => Argument(p, mill.Id, u)).ToArray();
            var command = (GameCommand)ctor.Invoke(args);
            string State() => w.Belongings(w.Clan) + "\n" + w.Belongings(w.Foreign) + "\nbag " + Bag(w, Anna) + "\nvitals " + w.A.VitalsOf(Anna).Food + "/" + w.A.VitalsOf(Anna).Water
                              + "\nunits " + w.A.Units.Count + "\npiles " + w.A.Piles.All.Count() + "\nclock " + Text(w.A.Clock.ToSync()) + "\nhero " + Text(w.A.ProgressOf(Anna)?.ToData()) + string.Join(",", w.A.RunesOf(Anna).Slots);
            string before = State();
            w.Do(Anna, command);
            string after = State();
            if (before != after) problems.Add($"{t.Name}: {Difference(before, after)}");
        }
        Assert.True(problems.Count == 0, "test commands that did something: " + string.Join(" | ", problems));
    }

    static object Argument(System.Reflection.ParameterInfo p, long building, long unit)
    {
        var t = Nullable.GetUnderlyingType(p.ParameterType) ?? p.ParameterType;
        string n = p.Name.ToLowerInvariant();
        if (t == typeof(long)) return n.Contains("unit") ? unit : building;
        if (t == typeof(int)) return 1;
        if (t == typeof(double)) return n is "x" or "z" ? 35.0 : 5.0;
        if (t == typeof(float)) return 50f;
        if (t == typeof(bool)) return true;
        if (t == typeof(string))
            return n switch
            {
                "item" or "giveitem" => n == "giveitem" ? Sapling : Stone,
                "kind" => "enemy.wolf",
                "id" => TechDatabase.All.First().Id,
                "op" => "spawn",
                _ => null,
            };
        return t.IsValueType ? Activator.CreateInstance(t) : null;
    }

    static void UnknownSender()
    {
        var w = Clans();
        var chest = Chest(w);
        string before = w.Belongings(w.Clan);
        w.A.Handle(77, new StorageTransferCommand(chest.Id, false, 0, -1, 5));
        w.A.Handle(NetConst.HostNetId, new RemoveBuildingCommand(chest.Id));
        var client = w.Clients[Ben];
        w.Leave(Ben);
        client.Send(new RemoveBuildingCommand(chest.Id));
        Assert.Equal(before, w.Belongings(w.Clan), "nothing changed");
        w.Join(Ben, "ben", 30, 10);
        w.Do(Ben, new RemoveBuildingCommand(chest.Id));
        Assert.True(before != w.Belongings(w.Clan), "back again he is a member as before");
    }
}
