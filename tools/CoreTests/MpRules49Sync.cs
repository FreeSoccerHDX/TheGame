using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Gnomeworks.Game;
using Gnomeworks.Net;
using static Gnomeworks.CoreTests.MpWorld49;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.49 test rebuild (package K): one player acts by commands; the clan mate and the foreign player beside him (events, live) and a
/// player who joins afterwards (snapshot) must all know exactly what the authority knows. Everything passes the message codec.
/// The amounts expected come from the data files.
/// </summary>
public static class MpRules49Sync
{
    const string Wood = "item.wood", Stone = "item.stone", Planks = "item.planks", Bread = "item.bread", Grain = "item.grain";

    public static void Register(Action<string, Action> add)
    {
        add("mp49 sync: chest, workbench and site: paid as the data says, seen live and by a late joiner", Buildings);
        add("mp49 sync: tear-down gives back what the data says, everybody loses the building", TearDown);
        add("mp49 sync: a tree felled by a hero and a pile dropped and taken: the same for all", TreeAndPile);
        add("mp49 sync: a member's workers fell a tree and bring the wood into the clan's store", Workers);
        add("mp49 sync: research and age: cost, wrong building refused, new age for the clan only", Research);
        add("mp49 sync: priorities, alarm, marks and worker settings hold for the whole clan and for no other", ClanWide);
        add("mp49 sync: settings of generator, forester, coop, tower, engine and town centre reach everybody", Settings);
        add("mp49 sync: runes, skills and equipment: the server's totals, private to their hero", HeroPrivate);
        add("mp49 sync: a wolf: health, death and loot for all; the hero's fall and return", Combat);
        add("mp49 sync: PvP: blows on units and buildings only with PvP on and at war", Pvp);
        add("mp49 sync: a question: the first answer of the clan counts, later and foreign ones are refused", Events);
        add("mp49 sync: soldiers trained by one member obey the other, their orders show for all", Troops);
        add("mp49 sync: a trade moves the goods between the backpacks, also on the clients", Trade);
        add("mp49 sync: new buildings and wall lines belong to the clan of who places them", Ownership);
        add("mp49 sync: a clan's private things stay private: marks, clan waypoints, backpack, notices", Private);
        add("mp49 sync: damaged, destroyed and rebuilt: hit points and ruin for all", Damage);
    }

    // ---------------------------------------------------------------- comparing client and server

    /// <summary>Numbers with a fraction run on between two updates (progress, burn time); what they stand for is compared, not their value.</summary>
    static string Coarse(object o) => Regex.Replace(Text(o), @"-?\d+\.\d+(E[-+]?\d+)?|-?\d+E[-+]?\d+|(?<=""(Growth|Grass|Product|Progress)"":)-?\d+(?=[,}])", "~");

    static List<string> State(BuildingStore buildings, UnitStore units, VillageStore village, TechStore tech, TeamStore teams, TerrainEditStore terrain, WorldEventStore events, PileStore piles)
    {
        var l = new List<string>();
        l.AddRange(buildings.All.OrderBy(b => b.Id).Select(b => "building " + Coarse(b)));
        l.AddRange(buildings.Ruins.All.OrderBy(r => r.Id).Select(r => $"ruin {r.Id} {r.Of.Def} {r.Of.X},{r.Of.Z}"));
        l.AddRange(units.All.OrderBy(u => u.Id).Select(u => $"unit {u.Id} team {u.Team} {u.Kind} order {u.Order} target {u.Target} carry {u.Carry}x{u.CarryCount} tools {u.ToolsData} food {u.FoodItem}x{u.FoodCount} mind {u.Mind} porter {u.Porter} stance {u.Stance} hold {u.Holding}"));
        foreach (var v in village.ToData().OrderBy(v => v.Team))
        {
            l.Add($"village {v.Team} " + string.Join(" ", v.Items.Where(i => i.Value != 0).OrderBy(i => i.Key, StringComparer.Ordinal).Select(i => i.Key + "=" + i.Value)));
            l.Add($"people {v.Team} {village.Population(v.Team)} soldiers {village.Soldiers(v.Team)}");
            l.Add($"evening rest {v.Team} {village.RulesOf(v.Team)?.NightRest}");
            l.Add($"jobs {v.Team} " + string.Join(" ", JobRules.Keys.Select(k => k + "=" + JobRules.Priority(village.JobsOf(v.Team), JobRules.Parse(k).Value))));
        }
        l.AddRange(tech.ToData().Where(t => t.Researched.Count > 0 || t.Queue.Count > 0 || t.Age != null).OrderBy(t => t.Team).Select(t => "tech " + Coarse(t)));
        l.AddRange(teams.Teams.OrderBy(t => t.Id).Select(t => "clan " + Text(t)));
        l.AddRange(terrain.All.OrderBy(t => t.Id).Select(t => "terrain " + Coarse(t)));
        l.AddRange(events.Data.Log.OrderBy(e => e.Id).Select(e => "event " + Coarse(e)));
        l.AddRange(piles.All.OrderBy(p => p.Id).Select(p => $"pile {p.Id} " + string.Join(" ", p.Items.Select(i => i.Item + "x" + i.Count))));
        return l;
    }

    static string Server(MpWorld49 w) => string.Join("\n", State(w.A.Buildings, w.A.Units, w.A.Village, w.A.Tech, w.A.Teams, w.A.Terrain, w.A.WorldEvents, w.A.Piles));
    static string Client(ClientMirror c) => string.Join("\n", State(c.Buildings, c.Units, c.Village, c.Tech, c.Teams, c.Terrain, c.WorldEvents, c.Piles));

    /// <summary>Every client and somebody who joins now know what the authority knows (the area around them is the same).</summary>
    static void AllKnow(MpWorld49 w, string what)
    {
        w.Run(1.2); // bundled updates go out at least once a second
        string server = Server(w);
        foreach (var (id, c) in w.Clients)
            Assert.True(server == Client(c), $"{what}: player {id} knows something else than the server: {Difference(server, Client(c))}");
        foreach (var (id, c) in w.Clients)
            foreach (var u in w.A.Units.All)
                Assert.Near(0, Math.Sqrt(Math.Pow(u.X - c.Units.Get(u.Id).X, 2) + Math.Pow(u.Z - c.Units.Get(u.Id).Z, 2)), 1.0, $"{what}: unit {u.Id} stands where player {id} sees it");
        w.A.TryGetPosition(Anna, out double x, out double z);
        var late = w.Join(Dora, "dora", x, z);
        server = Server(w);
        Assert.True(server == Client(late), $"{what}: who joins later knows something else: {Difference(server, Client(late))}");
        w.Leave(Dora);
    }

    static int CostOf(string def, string item) => BuildingDatabase.Get(def).Cost.Where(c => c.Item == item).Sum(c => c.Amount);

    static void Fill(MpWorld49 w, params string[] items)
    {
        foreach (string i in items) w.Stock(w.Clan, i, 400);
    }

    static Building Last(MpWorld49 w, string def) => w.A.Buildings.All.Where(b => b.Def == def).OrderBy(b => b.Id).LastOrDefault();

    // ---------------------------------------------------------------- tests

    static void Buildings()
    {
        var w = Clans();
        Fill(w, Wood, Stone, Planks);
        w.Do(Anna, new PlaceBuildingCommand("building.storehouse", 34, 10, 0));
        var site = Last(w, "building.storehouse");
        Assert.True(site is { Construction: not null } && site.Team == w.Clan, $"a site of the clan stands ({w.Notice(Anna)})");
        foreach (string i in new[] { Wood, Stone, Planks })
            Assert.Equal(400 - CostOf("building.storehouse", i), w.A.VillageCount(w.Clan, i), i + " paid from the clan's store");
        AllKnow(w, "site placed");
        w.Go(Ben, 33.5, 10.5); // the hammer reaches only a few metres
        w.Do(Ben, new HeroBuildCommand(site.Id));
        // BuildSeconds is the time of one hero without bonus; the hero works a second per command.
        for (int i = 0; i < 4 * BuildingDatabase.Get(site.Def).BuildSeconds && site.Construction != null; i++)
        {
            w.Do(Ben, new HeroBuildCommand(site.Id));
            w.Run(1);
        }
        Assert.True(site.Construction == null, "the clan mate finished it");
        AllKnow(w, "site finished");

        // Refused: too far, on another building, not enough.
        int n = w.A.Buildings.All.Count, wood = w.A.VillageCount(w.Clan, Wood);
        w.Do(Anna, new PlaceBuildingCommand("building.storehouse", 34, 11, 0));
        w.Do(Anna, new PlaceBuildingCommand("building.storehouse", 900, 900, 0));
        w.Stock(w.Clan, Wood, CostOf("building.storehouse", Wood) - 1);
        w.Do(Anna, new PlaceBuildingCommand("building.storehouse", 24, 10, 0));
        Assert.Equal(n, w.A.Buildings.All.Count, "blocked, too far and too dear: nothing placed");
        w.Stock(w.Clan, Wood, wood);

        // Chest and workbench: Ben orders, Anna takes a part of it.
        var chest = w.Place("building.chest", 29, 12, w.Clan);
        w.Give(Ben, Stone, 9);
        w.Do(Ben, new StorageTransferCommand(chest.Id, true, w.Slot(Ben, Stone), -1, 9));
        w.Do(Anna, new StorageTransferCommand(chest.Id, false, 0, -1, 4));
        Assert.True(w.A.InventoryOf(Anna).Count(Stone) == 4 && chest.Storage.Sum(s => s.Count) == 5, "9 in, 4 out");
        Assert.True(w.Clients[Anna].Inventory.Count(Stone) == 4 && w.Clients[Ben].Inventory.Count(Stone) == 0, "both backpacks on their clients");
        var bench = w.Place("building.workbench", 30, 14, w.Clan);
        var recipe = RecipeDatabase.Get("recipe.planks_workbench");
        w.Give(Ben, Wood, recipe.Inputs.Single(i => i.Item == Wood).Count);
        w.Do(Ben, new StationCraftCommand(bench.Id, recipe.Id, 1));
        Assert.Equal(0, w.A.InventoryOf(Ben).Count(Wood), "the wood went into the workbench");
        Assert.True(w.RunUntil(() => bench.Crafting?.Output.Count > 0, recipe.Duration * 2 + 5), "the planks are done");
        AllKnow(w, "chest and workbench");
        w.Do(Anna, new StationTakeCommand(bench.Id, 0, -1, 1));
        Assert.True(w.A.InventoryOf(Anna).Count(Planks) == 1 && bench.Crafting.Output.Sum(o => o.Count) == recipe.Outputs[0].Count - 1, "Anna takes one");
        AllKnow(w, "planks taken");
    }

    static void TearDown()
    {
        var w = Clans();
        Fill(w, Wood, Stone, Planks);
        int Total() => w.A.VillageCount(w.Clan, Wood) + new[] { Anna, Ben, Carl }.Sum(n => w.A.InventoryOf(n).Count(Wood)) + w.A.Piles.All.Sum(p => p.Items.Where(i => i.Item == Wood).Sum(i => i.Count));
        w.Do(Anna, new PlaceBuildingCommand("building.storehouse", 34, 10, 0));
        var b = Last(w, "building.storehouse");
        Assert.True(b != null && Total() == 400 - CostOf(b.Def, Wood), "placed and paid: " + w.Notice(Anna));
        w.Do(Ben, new RemoveBuildingCommand(b.Id));
        Assert.True(w.A.Buildings.Get(b.Id) == null, "the clan mate takes the site back");
        Assert.Equal(400, Total(), "a site gives its whole price back");
        AllKnow(w, "site taken back");

        // A finished one takes time (0.34): everybody sees it going on, it can be stopped, at the end the clan has its wood again.
        b = w.Place("building.storehouse", 34, 10, w.Clan);
        w.Do(Ben, new RemoveBuildingCommand(b.Id));
        Assert.True(b.Demolish != null && Total() == 400, "tear-down begun, nothing given back yet");
        AllKnow(w, "tear-down runs");
        w.Go(Ben, 33.5, 10.5);
        w.Do(Anna, new RemoveBuildingCommand(b.Id, Cancel: true));
        Assert.True(b.Demolish == null, "Anna stops it");
        AllKnow(w, "tear-down stopped");
        w.Do(Ben, new RemoveBuildingCommand(b.Id));
        for (int i = 0; i < 4 * BuildingDatabase.Get(b.Def).BuildSeconds && w.A.Buildings.Get(b.Id) != null; i++)
        {
            w.Do(Ben, new HeroBuildCommand(b.Id));
            w.Run(1);
        }
        Assert.True(w.A.Buildings.Get(b.Id) == null, "torn down");
        Assert.Equal(400 + CostOf(b.Def, Wood), Total(), "the whole wood came back");
        AllKnow(w, "torn down");
    }

    static ResourceId Tree(MpWorld49 w, double x, double z)
    {
        var id = new ResourceId(ResourceKind.Tree, (long)Math.Floor(x / ResourceId.TreeGrid), (long)Math.Floor(z / ResourceId.TreeGrid));
        w.Nodes.Map[id] = new NodeFacts(ResourceDatabase.Get(ResourceDatabase.BroadleafTree), x, z, 2f, 5, 0f, 0.3f);
        return id;
    }

    static void TreeAndPile()
    {
        var w = Clans();
        var tree = Tree(w, 31, 11);
        w.Give(Carl, "item.stone_axe", 1);
        w.A.InventoryOf(Carl).AutoEquip();
        for (int i = 0; i < 5; i++)
        {
            Assert.False(w.A.Changes.IsDepleted(tree), "five strikes for five units");
            w.Do(Carl, new StrikeNodeCommand(tree));
            w.Run(5);
        }
        Assert.True(w.A.Changes.IsDepleted(tree), "felled");
        foreach (var (id, c) in w.Clients) Assert.True(c.Changes.IsDepleted(tree), $"player {id} sees it gone");
        Assert.True(w.Of<NodeChangedEvent>(Anna).Last(e => e.Node == tree) is { Fx: NodeFx.Felled, ByNetId: Carl }, "it falls for Anna, felled by Carl");
        w.Give(Anna, Stone, 6);
        w.Do(Anna, new DropSlotCommand(w.Slot(Anna, Stone), 30, 11));
        var pile = w.A.Piles.All.Single(p => p.Items.Any(i => i.Item == Stone));
        AllKnow(w, "pile dropped");
        w.Do(Carl, new TakePileCommand(pile.Id));
        Assert.True(w.A.InventoryOf(Carl).Count(Stone) == 6 && w.A.Piles.Get(pile.Id) == null, "goods on the ground belong to who takes them");
        AllKnow(w, "pile taken");
    }

    static void Workers()
    {
        var w = Clans();
        w.Place("building.storehouse", 24, 10, w.Clan);
        var tree = Tree(w, 38, 14);
        long id = w.A.SpawnWorker(w.Clan, 32, 12);
        AllKnow(w, "a new worker");
        w.Do(Ben, new WorkerMindCommand(new List<long> { id }, 0)); // only this order, no job board
        int wood = w.A.VillageCount(w.Clan, Wood);
        w.Do(Ben, new UnitOrderCommand(new List<long> { id }, UnitOrder.Gather, 38, 14, tree));
        Assert.True(w.RunUntil(() => w.A.Units.Get(id).CarryCount > 0, 60), "he chops");
        AllKnow(w, "worker with a load");
        Assert.True(w.RunUntil(() => w.A.Changes.IsDepleted(tree) && w.A.Units.Get(id).CarryCount == 0 && w.A.VillageCount(w.Clan, Wood) >= wood + 5, 240),
            $"tree felled, its 5 wood in the store ({w.A.VillageCount(w.Clan, Wood) - wood}, carries {w.A.Units.Get(id).CarryCount})");
        foreach (var (net, c) in w.Clients) Assert.True(c.Changes.IsDepleted(tree), $"player {net} sees the tree gone");
        AllKnow(w, "wood delivered");
        // A stranger's order changes nothing for the others.
        w.Do(Carl, new UnitOrderCommand(new List<long> { id }, UnitOrder.Move, 90, 90));
        Assert.True(w.Told(Carl, GameAuthority.TextNotYourUnit), "refused with the reason");
    }

    static void Research()
    {
        var w = Clans();
        var tc = w.Centre(w.Clan);
        foreach (int n in new[] { Anna, Ben, Carl }) w.Go(n, tc.X, tc.Z - 3);
        foreach (string i in new[] { Wood, Stone, Planks, Bread }) w.Stock(w.Clan, i, 900);
        var tech = TechDatabase.Get("tech.baskets");
        int Pays(string item) => tech.Cost.Where(c => c.Item == item).Sum(c => c.Amount);
        int wood = w.A.VillageCount(w.Clan, Wood);
        w.Do(Ben, new ResearchCommand(tech.Id, tc.Id));
        Assert.True(w.A.Tech.Of(w.Clan).Queue.Any(q => q.Id == tech.Id), "the member starts it: " + w.Notice(Ben));
        Assert.Equal(wood - Pays(Wood), w.A.VillageCount(w.Clan, Wood), "the wood of techs.json is paid");
        AllKnow(w, "research runs");
        Assert.True(w.RunUntil(() => w.A.Tech.Of(w.Clan).Has(tech.Id), tech.Seconds * 1.5 + 5), "done after its time");
        Assert.True(w.Clients[Carl].Tech.Of(w.Foreign)?.Has(tech.Id) != true, "the other clan did not learn it");
        AllKnow(w, "research done");

        // A technology of the school is refused in the town centre.
        w.A.Tech.Team(w.Clan).Age = "age.village";
        var school = TechDatabase.All.First(t => t.Building == "building.school" && TechDatabase.AgeIndex(t.Age) <= TechDatabase.AgeIndex("age.village") && t.Requires.Count == 0);
        w.Do(Ben, new ResearchCommand(school.Id, tc.Id));
        Assert.True(w.A.Tech.Of(w.Clan).Queue.Count == 0 && w.Of<NoticeEvent>(Ben).Last().Warning, $"{school.Id} is refused here: {w.Notice(Ben)}");
    }

    static void ClanWide()
    {
        var w = Clans();
        string job = JobRules.Keys.First();
        var category = JobRules.Parse(job).Value;
        int foreign = JobRules.Priority(w.A.Village.JobsOf(w.Foreign), category);
        w.Do(Ben, new JobPriorityCommand(job, 0));
        Assert.Equal(0, JobRules.Priority(w.Clients[Anna].Village.JobsOf(w.Clan), category), "Anna's window shows Ben's choice");
        Assert.Equal(foreign, JobRules.Priority(w.Clients[Carl].Village.JobsOf(w.Foreign), category), "Carl's clan keeps its own");
        AllKnow(w, "job priority");

        // 0.51: the evening rest of the clan, switched by a member; the other clan keeps the world's setting.
        w.Do(Ben, new NightRestCommand(true));
        Assert.True(w.A.NightRestOf(w.Clan) && !w.A.NightRestOf(w.Foreign), "the evening rest holds for Ben's clan only");
        Assert.True(w.Clients[Anna].Village.RulesOf(w.Clan)?.NightRest == true && w.Clients[Carl].Village.RulesOf(w.Clan)?.NightRest == true, "every client knows it");
        Assert.True(w.Told(Anna, NightRestRules.TextOn) && !w.Told(Carl, NightRestRules.TextOn), "only the clan is told");
        AllKnow(w, "evening rest");

        long a = w.A.SpawnWorker(w.Clan, 32, 12), c = w.A.SpawnWorker(w.Foreign, 34, 12);
        w.Do(Ben, new AlarmCommand(true));
        Assert.True(w.A.AlarmActive(w.Clan) && !w.A.AlarmActive(w.Foreign) && w.A.Units.Get(a).Order == UnitOrder.Flee && w.A.Units.Get(c).Order != UnitOrder.Flee, "the alarm calls the own workers only");
        AllKnow(w, "alarm");
        w.Do(Anna, new AlarmCommand(false));
        w.Run(1);
        Assert.True(!w.A.AlarmActive(w.Clan), "Anna ends Ben's alarm");

        var tree = Tree(w, 45, 30);
        w.Do(Ben, new MarkNodesCommand(MarkNodesCommand.Mark, new List<ResourceId> { tree }));
        Assert.True(w.A.ClearMarks.Of(w.Clan).Contains(tree) && !w.A.ClearMarks.Of(w.Foreign).Contains(tree), "marked for the clan");
        w.Do(Carl, new MarkNodesCommand(MarkNodesCommand.Unmark, new List<ResourceId> { tree }));
        w.Do(Carl, new MarkNodesCommand(MarkNodesCommand.Clear));
        Assert.True(w.A.ClearMarks.Of(w.Clan).Contains(tree), "a stranger cannot take the mark away");
        w.Do(Anna, new MarkNodesCommand(MarkNodesCommand.Unmark, new List<ResourceId> { tree }));
        Assert.False(w.A.ClearMarks.Of(w.Clan).Contains(tree), "the clan mate can");

        // Rules need level 4; refused for everybody below it.
        w.Do(Ben, new SetWorkerRulesCommand(new List<WorkerRule> { new() }));
        Assert.True((w.A.WorkerRulesOf(w.Clan)?.Rules.Count ?? 0) == 0 && w.Told(Ben, IntelligenceRules.TextNeedsRules), "rules below level 4 are refused");
    }

    static void Settings()
    {
        var w = Clans();
        w.LearnAll(w.Clan);
        Fill(w, Wood, Stone, Planks, Bread);
        var generator = w.Place("building.burner_generator", 26, 6, w.Clan);
        w.Do(Ben, new SetGeneratorCommand(generator.Id, false));
        Assert.True(generator.Off && w.Clients[Anna].Buildings.Get(generator.Id).Off, "generator off");
        var forester = w.Place("building.forester", 40, 20, w.Clan);
        w.Do(Ben, new SetWorkAreaCommand(forester.Id, 44, 24));
        w.Do(Ben, new BuildingSettingsCommand(forester.Id, Priority: BuildingPriorityRules.High));
        Assert.True(forester.Priority == BuildingPriorityRules.High && forester.Food?.AreaSet == true, "priority and area of the forester");
        var coop = w.Place("building.coop", 40, 34, w.Clan);
        int food = w.A.Village.FoodPoints(w.Clan);
        w.Run(0.1);
        int hens = coop.Food?.Herd?.Count ?? HerdRules.KindOf(coop.Def).Start;
        w.Do(Ben, new HerdCommand(coop.Id, false, true));
        Assert.Equal(hens + 1, coop.Food.Herd.Count, "one hen more");
        Assert.True(w.A.Village.FoodPoints(w.Clan) < food && !coop.Food.Herd.Slaughter, "paid with food, slaughtering off");
        var tower = w.Place("building.watchtower", 20, 20, w.Clan);
        w.Do(Ben, new SetCrewCommand(tower.Id, 0));
        Assert.Equal(0, tower.Crew ?? -1, "crew limit");
        var engine = w.Place("building.steam_engine", 20, 34, w.Clan);
        w.Do(Ben, new BuildingSettingsCommand(engine.Id, WoodReserve: 60));
        Assert.Equal(60, engine.WoodReserve ?? -1, "wood reserve");
        w.Do(Ben, new PlaceBuildingCommand("building.portal", 30, 20, 0));
        AllKnow(w, "settings");
    }

    static void HeroPrivate()
    {
        var w = Clans();
        w.Give(Anna, "item.hide_cap", 1);
        string rune = RuneDatabase.All.First().Item;
        w.Give(Anna, rune, 1);
        w.A.GainXp(Anna, SkillRules.XpToReach(2));
        w.Got.Clear();
        w.Do(Anna, new EquipCommand(w.Slot(Anna, "item.hide_cap")));
        w.Do(Anna, new SocketRuneCommand(w.Slot(Anna, rune)));
        string skill = SkillDatabase.Nodes.First(n => SkillRules.CannotLearn(w.A.ProgressOf(Anna).Xp, w.A.ProgressOf(Anna).Skills, n.Id) == null).Id;
        w.Do(Anna, new LearnSkillCommand(skill));
        var c = w.Clients[Anna];
        Assert.True(w.A.ProgressOf(Anna).Has(skill) && c.Progress.Has(skill), "learned on server and client");
        Assert.True(w.A.RunesOf(Anna).Filled == 1 && c.Runes.Slots.SequenceEqual(w.A.RunesOf(Anna).Slots), "rune in its slot on both");
        Assert.True(w.A.InventoryOf(Anna).Count(rune) == 0 && c.Inventory.Count(rune) == 0 && c.Inventory.Count("item.hide_cap") == 0, "both left the backpack");
        Assert.True(c.HeroTotals != null && c.HeroTotals.Count > 0, "the server's totals arrived");
        w.Do(Anna, new LearnSkillCommand(skill));
        Assert.Equal(1, w.A.ProgressOf(Anna).ToData().Skills.Count(s => s == skill), "not learned twice");
        foreach (int other in new[] { Ben, Carl })
        {
            Assert.True(w.Clients[other].Runes.Filled == 0 && !w.Clients[other].Progress.Has(skill), $"player {other} keeps his own hero");
            Assert.True(w.A.RunesOf(other).Filled == 0 && !w.A.ProgressOf(other).Has(skill), $"the server too ({other})");
        }
        // Without a point nothing is learned; the same hero is there after leaving and joining again.
        Assert.Equal(0, w.A.ProgressOf(Ben).Points, "a new hero has no point");
        w.Do(Ben, new LearnSkillCommand(skill));
        Assert.False(w.A.ProgressOf(Ben).Has(skill), "Ben has no point");
        w.Leave(Anna);
        c = w.Join(Anna, "anna", 30, 10);
        Assert.True(c.Progress.Has(skill) && c.Runes.Filled == 1, "back again: skill and rune come with the snapshot");
    }

    static void Combat()
    {
        var w = Clans();
        w.A.EnemyMode = EnemyMode.Normal;
        long id = w.A.SpawnEnemy(CombatRules.Wolf, 31.2, 10, 31.2, 10);
        Assert.True(id > 0 && w.Clients.Values.All(c => c.Units.Get(id) != null), "everybody near sees the wolf");
        w.Do(Anna, new HitEnemyCommand(id));
        float damage = w.A.Units.Get(id).Damage;
        Assert.Near(CombatRules.FistDamage, damage, 1e-3, "one blow with the fists");
        w.Run(0.2);
        foreach (var (net, c) in w.Clients) Assert.Near(damage, c.Units.Get(id).Damage, 1e-3, $"player {net} sees the blow");
        Assert.True(w.Of<CombatHitEvent>(Carl).Any(e => e.Target == id && e.ByNet == Anna), "and who struck");
        Assert.True(w.RunUntil(() =>
        {
            foreach (int n in new[] { Anna, Ben }) w.Do(n, new HitEnemyCommand(id));
            return w.A.Units.Get(id) == null;
        }, 60), "two heroes beat it");
        w.Run(1.2);
        Assert.True(w.Clients.Values.All(c => c.Units.Get(id) == null), "gone for all");

        // The fall of a hero: everybody is told, his commands do nothing, then he stands again with a place told by the server.
        w.Give(Anna, Stone, 5);
        w.A.VitalsOf(Anna).Set(100, 100, 1);
        long wolf = w.A.SpawnEnemy(CombatRules.Wolf, 30.8, 10, 30.8, 10);
        Assert.True(w.RunUntil(() => w.A.HeroIsDown(Anna) || w.A.HeroIsDown(Ben) || w.A.HeroIsDown(Carl), 60), "somebody falls");
        int down = new[] { Anna, Ben, Carl }.First(w.A.HeroIsDown);
        foreach (int n in w.Clients.Keys) Assert.True(w.Of<HeroDownEvent>(n).Any(e => e.NetId == down && e.Down), $"player {n} is told of the fall");
        int buildings = w.A.Buildings.All.Count;
        Fill(w, Wood, Stone, Planks);
        w.Do(down, new PlaceBuildingCommand("building.storehouse", 24, 10, 0));
        Assert.True(w.A.Buildings.All.Count == buildings && w.Told(down, SiteRules.TextHeroDown), "a fallen hero builds nothing and is told why");
        w.A.ClearEnemies();
        Assert.True(w.RunUntil(() => !w.A.HeroIsDown(down), 60), "he stands again");
        Assert.True(w.Of<HeroRespawnEvent>(down).Count == 1 && w.Of<HeroRespawnEvent>(Anna == down ? Ben : Anna).Count == 0, "only he is moved");
        foreach (int n in w.Clients.Keys) Assert.True(w.Of<HeroDownEvent>(n).Any(e => e.NetId == down && !e.Down), $"player {n} sees him stand");
    }

    static void Pvp()
    {
        var w = Clans();
        var hut = w.Place("building.storehouse", 32, 10, w.Clan);
        long worker = w.A.SpawnWorker(w.Clan, 30.5, 10.5);
        void Blows()
        {
            for (int i = 0; i < 3; i++)
            {
                w.Do(Carl, new HitBuildingCommand(hut.Id));
                w.Run(2);
                var u = w.A.Units.Get(worker);
                if (u != null) (u.X, u.Z) = (30.5, 10.5);
                w.Do(Carl, new HitEnemyCommand(worker));
                w.Run(2);
            }
        }
        float Hurt() => hut.Damage + (w.A.Units.Get(worker)?.Damage ?? 100f);
        Blows();
        Assert.Near(0, Hurt(), 1e-6, "PvP off, no war");
        Assert.True(w.Told(Carl, DiplomacyRules.TextPvpOff), "and he is told why");
        w.Do(Carl, new DiplomacyCommand("war", w.Clan));
        Assert.True(w.Clients[Anna].Teams.Stance(w.Clan, w.Foreign) == DiplomacyStance.War, "Anna sees the war");
        Blows();
        Assert.Near(0, Hurt(), 1e-6, "war, but the server has PvP off");
        w.A.Teams.Data.Pvp = true;
        w.Do(Carl, new DiplomacyCommand("peace", w.Clan));
        w.Do(Anna, new DiplomacyCommand("peace", w.Foreign));
        Assert.Equal(DiplomacyStance.Neutral, w.A.StanceOf(w.Clan, w.Foreign), "peace");
        Blows();
        Assert.Near(0, Hurt(), 1e-6, "PvP on, but no war");
        Assert.True(w.Told(Carl, DiplomacyRules.TextNotAtWar), "and he is told why");
        w.Do(Ben, new HitBuildingCommand(hut.Id));
        Assert.Near(0, hut.Damage, 1e-6, "never the own clan's building");
        w.Do(Carl, new DiplomacyCommand("war", w.Clan));
        w.Do(Carl, new HitBuildingCommand(hut.Id));
        Assert.True(hut.Damage > 0, "PvP and war: the blow lands");
        w.Run(1.2);
        Assert.Near(hut.Damage, w.Clients[Ben].Buildings.Get(hut.Id).Damage, 1e-3, "and shows on the other clients");
    }

    static void Events()
    {
        var w = Clans();
        w.Stock(w.Clan, Wood, 50);
        w.Stock(w.Foreign, Wood, 50);
        w.A.FireEvent("event.wolf_tracks", 0, w.Clan);
        var q = w.A.WorldEvents.OpenQuestionOf(w.Clan);
        Assert.True(q != null && w.Clients[Ben].WorldEvents.OpenQuestionOf(w.Clan)?.Id == q.Id, "the clan is asked");
        Assert.True(w.Clients[Carl].WorldEvents.OpenQuestionOf(w.Foreign) == null, "Carl's clan is not");
        w.Do(Carl, new EventChoiceCommand(q.Id, 0));
        Assert.True(q.Open && w.Notice(Carl) == EventRules.TextOtherClan, "his answer does not count");
        int cost = EventDatabase.Get("event.wolf_tracks").Choices[0].Cost.Where(c => c.Item == Wood).Sum(c => c.Amount);
        Assert.True(cost > 0, "the first answer costs wood");
        w.Do(Ben, new EventChoiceCommand(q.Id, 0));
        Assert.True(!q.Open && w.A.VillageCount(w.Clan, Wood) == 50 - cost && w.A.VillageCount(w.Foreign, Wood) == 50, "Ben answers, his clan pays once");
        w.Got.Clear();
        w.Do(Anna, new EventChoiceCommand(q.Id, 1));
        Assert.True(w.A.WorldEvents.Data.Log.Single(e => e.Id == q.Id).Chosen == 0 && w.A.VillageCount(w.Clan, Wood) == 50 - cost, "Ben's answer stays");
        Assert.True(w.Notice(Anna) == EventRules.TextDecided, "Anna is told that it is decided: " + w.Notice(Anna));
        AllKnow(w, "answered question");
    }

    static void Troops()
    {
        var w = Clans();
        w.LearnAll(w.Clan);
        Fill(w, Wood, Stone, Planks, Bread, "item.iron_bar", "item.sword");
        w.Place("building.house", 60, 60, w.Clan);
        var barracks = w.Place("building.barracks", 32, 10, w.Clan);
        var kind = MilitaryRules.Get(MilitaryRules.Warrior);
        int food = w.A.Village.FoodPoints(w.Clan);
        w.Do(Anna, new TrainTroopsCommand(barracks.Id, kind.Id, 1));
        Assert.True(barracks.Troops?.Queue.Count == 1 && w.A.Village.FoodPoints(w.Clan) == food - kind.Cost.Where(c => c.Item == VillageRules.Food).Sum(c => c.Amount), "paid with food: " + w.Notice(Anna));
        AllKnow(w, "training");
        Assert.True(w.RunUntil(() => w.A.Units.All.Any(u => u.Kind == kind.Id), 300), "trained");
        var s = w.A.Units.All.Single(u => u.Kind == kind.Id);
        Assert.Equal(1, w.Clients[Ben].Village.Soldiers(w.Clan), "Ben's bar counts him");
        w.Do(Carl, new TroopCommand(new List<long> { s.Id }, "hold", Value: 0));
        Assert.False(s.Holding, "a stranger's order is refused");
        w.Do(Ben, new TroopCommand(new List<long> { s.Id }, "hold", Value: 0));
        Assert.True(s.Holding, "the clan mate's works");
        AllKnow(w, "hold");
        w.Do(Ben, new UnitOrderCommand(new List<long> { s.Id }, UnitOrder.Move, 50, 30));
        Assert.True(w.RunUntil(() => Math.Abs(s.X - 50) < 1 && Math.Abs(s.Z - 30) < 1, 60), "and he walks there");
        AllKnow(w, "arrived");
    }

    static void Trade()
    {
        var w = Clans();
        w.Give(Anna, Wood, 12);
        w.Give(Carl, Stone, 8);
        w.Do(Anna, new TradeCommand("offer", To: Carl, Give: new List<ItemStack> { new(Wood, 10) }, Want: new List<ItemStack> { new(Stone, 5) }));
        var offer = w.Clients[Carl].Teams.Data.Trades.Single();
        w.Do(Ben, new TradeCommand("accept", offer.Id));
        Assert.Equal(1, w.A.Teams.Data.Trades.Count, "the sender's clan cannot accept its own offer");
        int store = w.A.VillageCount(w.Clan, Wood);
        w.Do(Carl, new TradeCommand("accept", offer.Id));
        foreach (var (net, wood, stone) in new[] { (Anna, 2, 5), (Carl, 10, 3) })
        {
            Assert.True(w.A.InventoryOf(net).Count(Wood) == wood && w.A.InventoryOf(net).Count(Stone) == stone, $"server: backpack of {net}");
            Assert.True(w.Clients[net].Inventory.Count(Wood) == wood && w.Clients[net].Inventory.Count(Stone) == stone, $"client: backpack of {net}");
        }
        Assert.Equal(store, w.A.VillageCount(w.Clan, Wood), "the store is not touched");
        AllKnow(w, "trade");
    }

    static void Ownership()
    {
        var w = Clans();
        w.LearnAll(w.Clan);
        w.LearnAll(w.Foreign);
        foreach (int team in new[] { w.Clan, w.Foreign })
            foreach (string i in new[] { Wood, Stone, Planks, "item.sticks" }) w.Stock(team, i, 400);
        w.Do(Ben, new PlaceBuildingCommand("building.storehouse", 34, 10, 0));
        Assert.Equal(w.Clan, Last(w, "building.storehouse")?.Team ?? 0, "Ben's building is the clan's: " + w.Notice(Ben));
        w.Do(Carl, new PlaceBuildingCommand("building.storehouse", 24, 10, 0));
        Assert.Equal(w.Foreign, Last(w, "building.storehouse").Team, "Carl's is his clan's: " + w.Notice(Carl));
        int foreignWood = w.A.VillageCount(w.Foreign, Wood);
        int each = CostOf("building.palisade", Wood), wood = w.A.VillageCount(w.Clan, Wood), before = w.Of<BuildingsPlacedEvent>(Ben).Count;
        w.Do(Ben, new PlaceWallCommand("building.palisade", 28, 16, 33, 16));
        var line = w.A.Buildings.All.Where(b => b.Def == "building.palisade").ToList();
        Assert.True(line.Count == 6 && line.All(b => b.Team == w.Clan), $"six pieces of the clan ({line.Count}; {w.Notice(Ben)})");
        Assert.Equal(wood - 6 * each, w.A.VillageCount(w.Clan, Wood), "paid piece by piece");
        Assert.Equal(foreignWood, w.A.VillageCount(w.Foreign, Wood), "the other clan pays nothing");
        Assert.Equal(before + 1, w.Of<BuildingsPlacedEvent>(Ben).Count, "one event for the whole line");
        AllKnow(w, "wall line");
        // The same line by the other clan: nothing is replaced.
        w.Do(Carl, new PlaceWallCommand("building.palisade", 28, 16, 33, 16));
        Assert.True(line.All(b => w.A.Buildings.Get(b.Id)?.Team == w.Clan), "nobody takes the line over");
        // Beside a foreign town centre nobody builds (30 m, HomeClanRules).
        var tc = w.Centre(w.Clan).GetFootprint();
        w.Go(Carl, tc.CenterX + 16, tc.CenterZ);
        int n = w.A.Buildings.All.Count;
        w.Do(Carl, new PlaceBuildingCommand("building.storehouse", (int)tc.CenterX + 18, (int)tc.CenterZ, 0));
        Assert.True(w.A.Buildings.All.Count == n && w.Notice(Carl) == HomeClanRules.TextForeignCentre, "land of the other clan: " + w.Notice(Carl));
    }

    static void Private()
    {
        var w = Clans();
        w.Run(1);
        w.Got.Clear();
        var tree = Tree(w, 45, 30);
        w.Do(Ben, new MarkNodesCommand(MarkNodesCommand.Mark, new List<ResourceId> { tree }));
        w.Do(Ben, new WaypointCommand("add", X: 40, Z: 40, Name: "Clan", Share: (int)WaypointShare.Clan));
        w.Do(Ben, new WaypointCommand("add", X: 41, Z: 40, Name: "Mein", Share: (int)WaypointShare.Me));
        w.Give(Ben, Stone, 3);
        w.Run(2);
        bool Knows(int net, string name) => w.Of<WaypointsEvent>(net).Any(e => e.Upserts?.Any(p => p.Name == name) == true);
        bool Mark(int net) => w.Of<ClearMarksEvent>(net).Any(e => e.Added?.Contains(tree) == true);
        Assert.True(Knows(Ben, "Clan") && Knows(Ben, "Mein") && Knows(Anna, "Clan") && !Knows(Anna, "Mein") && !Knows(Carl, "Clan") && !Knows(Carl, "Mein"), "waypoints go to whom they are shared with");
        Assert.True(Mark(Anna) && Mark(Ben) && !Mark(Carl), "marks go to the clan");
        Assert.True(w.Of<InventorySyncEvent>(Ben).Count > 0 && w.Of<InventorySyncEvent>(Anna).Count == 0 && w.Of<InventorySyncEvent>(Carl).Count == 0, "a backpack goes to its owner");
        w.Got.Clear();
        w.Do(Carl, new RemoveBuildingCommand(w.Centre(w.Clan).Id));
        Assert.True(w.Of<NoticeEvent>(Carl).Count > 0 && w.Of<NoticeEvent>(Ben).Count == 0, "a refusal is told to the sender only");
    }

    static void Damage()
    {
        var w = Clans();
        Fill(w, Wood, Stone, Planks);
        var house = w.Place("building.house", 34, 10, w.Clan);
        w.A.HurtBuilding(house, 25, 0);
        w.Run(1.2);
        foreach (var (net, c) in w.Clients) Assert.Near(25, c.Buildings.Get(house.Id).Damage, 1e-3, $"player {net} sees 25 damage");
        w.A.HurtBuilding(house, 1e6f, 0);
        AllKnow(w, "ruin");
        var ruin = w.Clients[Carl].Buildings.Ruins.All.Single();
        int wood = w.A.VillageCount(w.Clan, Wood);
        w.Do(Ben, new RuinCommand(ruin.Id, true));
        Assert.True(Last(w, "building.house") != null && w.A.Buildings.Ruins.All.Count == 0, "rebuilt: " + w.Notice(Ben));
        Assert.Equal(wood - (int)Math.Ceiling(CostOf("building.house", Wood) / 2.0), w.A.VillageCount(w.Clan, Wood), "for half the wood");
        AllKnow(w, "rebuilt");
    }
}
