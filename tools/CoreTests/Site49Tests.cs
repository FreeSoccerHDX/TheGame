using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.49 building sites: trees and rocks are cleared first, cancelling gives back exactly what was paid, "Rückgängig", whole lines, reasons of blocked cells.</summary>
public static class Site49Tests
{
    const int Me = NetConst.HostNetId, Other = 2;
    const int Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood";

    public static void Register(Action<string, Action> add)
    {
        add("sites49: a site on trees is paid and marks them; nobody builds before they are gone, then the workers do", ClearsFirst);
        add("sites49: a worker sent by hand to a site on trees clears it and builds it with every priority off", OrderedClears);
        add("sites49: cancelling a waiting site gives back exactly what store and backpack paid and takes its marks away", CancelExact);
        add("sites49: a mark a site needs stays when it is taken away by hand; a second site on the same tree keeps it", MarksStay);
        add("sites49: undo takes a whole line back at full price, begun pieces stay; the building of another clan never goes", UndoLine);
        add("sites49: many at once: tear-downs start and stop, sites go at once, rights and reach are checked", ManyAtOnce);
        add("sites49: a line names its blocked cells (most frequent reason first), goes over own pieces, says what is missing", LineReasons);
        add("sites49: LineOf takes joined pieces of the same type and clan only", Lines);
        add("sites49: ramp and levelling on trees wait for the clearing, a building in the way is named", GroundWork);
        add("sites49: Clear and FromPack survive saving; an old world without them loads", Saving);
    }

    sealed class FakeNodes : INodeLookup
    {
        public readonly Dictionary<ResourceId, NodeFacts> Map = new();
        public bool TryGet(ResourceId id, out NodeFacts facts) => Map.TryGetValue(id, out facts);
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) =>
            Map.Where(kv => Math.Sqrt((kv.Value.X - x) * (kv.Value.X - x) + (kv.Value.Z - z) * (kv.Value.Z - z)) <= radius + kv.Value.ReachRadius)
               .Select(kv => (kv.Key, kv.Value)).ToList();
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
        public string Notice => Events.OfType<NoticeEvent>().LastOrDefault()?.Text;
    }

    sealed class World
    {
        public WorldChanges Changes = new(9) { Now = 100 };
        public FakeNodes Nodes = new();
        public Sink Sink = new();
        public Inventory Pack = new(24);
        public GameAuthority A;
        public int Stock(string item) => A.Village.Count(Team, item);
    }

    static World Setup(int stock = 500)
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var w = new World();
        w.A = new GameAuthority(w.Changes, new PileStore(), w.Nodes) { Sink = w.Sink, GroundAt = (x, z) => 2f, Events = new EventBus(), ConstructionSites = _ => true, TimedDemolish = true };
        w.A.AddPlayer(Me, w.Pack, 0, 0);
        w.A.SetPlayerId(Me, "p1");
        Priorities(w);
        if (stock > 0) foreach (var item in new[] { Wood, "item.stone", "item.planks" }) w.A.VillageDeposit(Team, item, stock);
        return w;
    }

    static void Priorities(World w, int wood = 0, int build = 0) =>
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = wood, ["stone"] = 0, ["food"] = 0, ["build"] = build, ["transport"] = 0 });

    static ResourceId Tree(World w, long n, double x, double z)
    {
        var id = new ResourceId(ResourceKind.Tree, n, n);
        w.Nodes.Map[id] = new NodeFacts(ResourceDatabase.Get(ResourceDatabase.BroadleafTree), x, z, 1f, 3, 0f, 0.3f);
        return id;
    }

    static void Run(World w, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            w.Changes.Now += 0.05;
            w.A.Tick(0.05);
            if (until != null && until()) return;
        }
    }

    static BuildingDef Store => BuildingDatabase.Get(VillageRules.Storehouse);
    static Building Place(World w, BuildingDef def, int x, int z)
    {
        w.A.Handle(Me, new PlaceBuildingCommand(def.Id, x, z, 0));
        return w.A.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == x && b.Z == z);
    }

    static void ClearsFirst()
    {
        var w = Setup();
        var a = Tree(w, 1, 11.5, 11.5);
        var b = Tree(w, 2, 12.5, 11.5);
        var away = Tree(w, 3, 30, 30);
        var site = Place(w, Store, 10, 10);
        Assert.True(site is { Construction: 0f } && site.Clear?.Count == 2, "site with two trees to clear: " + w.Sink.Notice);
        Assert.Equal(500 - Store.Cost.First(c => c.Item == Wood).Amount, w.Stock(Wood), "paid at once");
        Assert.True(w.A.ClearMarks.Has(Team, a) && w.A.ClearMarks.Has(Team, b) && !w.A.ClearMarks.Has(Team, away), "exactly its trees are marked");
        w.A.AddBuildWork(site.Id, 5);
        Assert.Equal(0f, site.Construction.Value, "nobody builds before the ground is free");
        w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -14, Z = -14, Team = Team }); // where the wood goes
        w.A.SpawnWorker(Team, 6, 6);
        w.A.SpawnWorker(Team, 7, 6);
        Priorities(w, build: 2);
        bool early = false;
        Run(w, 240, () =>
        {
            early |= site.Clear != null && site.Construction > 0;
            return site.Construction == null;
        });
        Assert.True(!early && w.Changes.IsDepleted(a) && w.Changes.IsDepleted(b), $"trees felled first: early {early}, {w.Changes.IsDepleted(a)} {w.Changes.IsDepleted(b)}, site {site.Construction} waits for {site.Clear?.Count}, marks {w.A.ClearMarks.CountOf(Team)}: " + string.Join(" | ", w.A.Units.All.Where(u => u.Team == Team).Select(u => $"{u.Order} {u.Activity} clearing={u.Clearing} node={u.Node} {u.X:0},{u.Z:0} {u.WaitReason}")));
        Assert.True(w.A.Buildings.Get(site.Id) is { Construction: null, Clear: null, FromPack: null }, "then built and nothing left of the notes");
        Assert.False(w.Changes.IsDepleted(away), "the other tree stands");
    }

    static void OrderedClears()
    {
        var w = Setup();
        var t = Tree(w, 1, 11.5, 11.5);
        var site = Place(w, Store, 10, 10);
        w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -14, Z = -14, Team = Team });
        long worker = w.A.SpawnWorker(Team, 6, 6);
        w.A.Handle(Me, new UnitOrderCommand(new List<long> { worker }, UnitOrder.Build, site.X, site.Z, Target: site.Id));
        Run(w, 240, () => site.Construction == null);
        Assert.True(w.Changes.IsDepleted(t), $"he fells the tree: {w.A.Units.Get(worker)?.Order} {w.A.Units.Get(worker)?.Activity} {w.A.Units.Get(worker)?.WaitReason}, waits for {site.Clear?.Count}");
        Assert.True(site.Construction == null, $"and builds: {w.A.Units.Get(worker)?.Order} {w.A.Units.Get(worker)?.WaitReason}");
    }

    static void CancelExact()
    {
        var w = Setup(0);
        int cost = Store.Cost.First(c => c.Item == Wood).Amount;
        foreach (var c in Store.Cost)
        {
            if (c.Item != Wood) w.A.VillageDeposit(Team, c.Item, c.Amount);
            else w.A.VillageDeposit(Team, Wood, 5); // the rest from the backpack
        }
        w.Pack.Add(Wood, cost + 2);
        var mine = Tree(w, 1, 11.5, 11.5);
        var marked = Tree(w, 2, 12.5, 11.5);
        w.A.Handle(Me, new MarkNodesCommand(MarkNodesCommand.Mark, new List<ResourceId> { marked }));
        var before = Store.Cost.ToDictionary(c => c.Item, c => w.Stock(c.Item));
        for (int round = 0; round < 3; round++) // no gain however often
        {
            var site = Place(w, Store, 10, 10);
            Assert.True(site != null, "placed: " + w.Sink.Notice);
            Assert.Equal(7, w.Pack.Count(Wood), "backpack paid the rest");
            Assert.Equal(0, w.Stock(Wood), "store paid first");
            w.A.Handle(Me, new RemoveBuildingCommand(site.Id));
            Assert.Equal(0, w.A.Buildings.All.Count, "gone");
            Assert.Equal(cost + 2, w.Pack.Count(Wood), "backpack exactly as before");
            foreach (var (item, n) in before) Assert.Equal(n, w.Stock(item), "store exactly as before: " + item);
            Assert.True(!w.A.ClearMarks.Has(Team, mine) && w.A.ClearMarks.Has(Team, marked), "its own mark is gone, the player's stays");
        }
        Assert.Equal(0, w.A.Piles.All.Count, "nothing on the ground");
    }

    static void MarksStay()
    {
        var w = Setup();
        var t = Tree(w, 1, 12.0, 11.5);
        var pal = BuildingDatabase.Get(DefenseRules.Palisade);
        var one = Place(w, pal, 11, 11);
        var two = Place(w, pal, 12, 11);
        Assert.True(SiteRules.Waits(one) && SiteRules.Waits(two), "both wait for the tree between them");
        w.A.Handle(Me, new MarkNodesCommand(MarkNodesCommand.Unmark, new List<ResourceId> { t }));
        Assert.True(w.A.ClearMarks.Has(Team, t), "needed by a site: stays marked");
        Assert.Equal(SiteRules.TextNeededBySite, w.Sink.Notice, "and says why");
        w.A.Handle(Me, new MarkNodesCommand(MarkNodesCommand.Clear));
        Assert.True(w.A.ClearMarks.Has(Team, t), "also with all marks off");
        w.A.Handle(Me, new RemoveBuildingCommand(one.Id));
        Assert.True(w.A.ClearMarks.Has(Team, t), "the other site still needs it");
        w.A.Handle(Me, new RemoveBuildingCommand(two.Id));
        Assert.False(w.A.ClearMarks.Has(Team, t), "nobody needs it any more");
    }

    static void UndoLine()
    {
        var w = Setup();
        w.A.Handle(Me, new PlaceWallCommand(DefenseRules.Palisade, 10, 10, 19, 10));
        var line = w.A.Buildings.All.ToList();
        int each = BuildingDatabase.Get(DefenseRules.Palisade).Cost.First(c => c.Item == Wood).Amount;
        Assert.True(line.Count == 10 && w.Stock(Wood) == 500 - 10 * each, "ten sites paid");
        w.A.AddBuildWork(line[0].Id, 0.5);
        var foreign = w.A.Buildings.Add(new Building { Def = DefenseRules.Palisade, X = 30, Z = 30, Team = Team + 1, Construction = 0f, Owner = "x" });
        w.A.Handle(Me, new RemoveBuildingsCommand(line.Select(b => b.Id).Append(foreign.Id).ToList(), Undo: true));
        Assert.True(w.A.Buildings.All.Count == 2 && w.A.Buildings.Get(line[0].Id) != null && w.A.Buildings.Get(foreign.Id) != null, "nine taken back; the begun one and the foreign one stay");
        Assert.Equal(500 - each, w.Stock(Wood), "nine at full price");
        Assert.Equal("9 Baustellen zurückgenommen, Material zurück · 1 ist schon angefangen und bleibt", w.Sink.Notice, "notice");
        w.A.Handle(Me, new RemoveBuildingsCommand(line.Select(b => b.Id).ToList(), Undo: true));
        Assert.Equal(500 - each, w.Stock(Wood), "a second time gives nothing");
    }

    static void ManyAtOnce()
    {
        var w = Setup();
        for (int i = 0; i < 4; i++) w.A.Buildings.Add(new Building { Def = DefenseRules.Palisade, X = 10 + i, Z = 10, Team = Team });
        w.A.Handle(Me, new PlaceWallCommand(DefenseRules.Palisade, 14, 10, 15, 10));
        w.A.Buildings.Add(new Building { Def = DefenseRules.Palisade, X = 900, Z = 10, Team = Team, Construction = 0f });
        var all = w.A.Buildings.All.Select(b => b.Id).ToList();
        w.Sink.Events.Clear();
        w.A.Handle(Me, new RemoveBuildingsCommand(all));
        Assert.Equal(5, w.A.Buildings.All.Count, "the two sites in reach are gone at once");
        Assert.Equal(4, w.A.Buildings.All.Count(b => b.Demolish != null), "four tear-downs run");
        Assert.Equal("2 Baustellen entfernt, Material zurück · 4 Gebäude werden abgerissen · 1 ist zu weit weg", w.Sink.Notice, "one notice for all");
        Assert.Equal(1, w.Sink.Events.OfType<NoticeEvent>().Count(), "only one");
        w.A.Handle(Me, new RemoveBuildingsCommand(all, Cancel: true));
        Assert.True(w.A.Buildings.All.All(b => b.Demolish == null) && w.Sink.Notice == "4 Abrisse angehalten", "stopped again: " + w.Sink.Notice);
        w.A.AddPlayer(Other, new Inventory(8), 0, 0);
        w.A.SetPlayerId(Other, "p2");
        w.A.Handle(Other, new DiplomacyCommand("found", Name: "Andere"));
        Assert.True(w.A.TeamOf(Other) != Team, "the other player has an own clan");
        w.A.Handle(Other, new RemoveBuildingsCommand(all));
        Assert.True(all.Count(id => w.A.Buildings.Get(id) != null) == 5 && w.A.Buildings.All.All(b => b.Demolish == null) && w.Sink.Notice == DemolishManyRules.TextNotYours, "another team: nothing happens: " + w.Sink.Notice);
    }

    static void LineReasons()
    {
        var p = new LineProblems();
        p.Add("Zu steil");
        p.Add("Im Weg: Hütte");
        p.Add("Im Weg: Hütte");
        p.Add(null);
        Assert.Equal("3 Felder blockiert: Im Weg: Hütte · Zu steil", p.Text(), "most frequent first");
        Assert.True(new LineProblems().Text() == null, "nothing blocked");

        var w = Setup();
        w.A.Buildings.Add(new Building { Def = "building.chest", X = 13, Z = 10, Team = Team });
        w.A.Handle(Me, new PlaceWallCommand(DefenseRules.Palisade, 10, 10, 19, 10));
        string chest = BuildingDatabase.Get("building.chest").Name, pal = BuildingDatabase.Get(DefenseRules.Palisade).Name;
        Assert.Equal(9, w.A.Buildings.All.Count(b => b.Def == DefenseRules.Palisade), "nine pieces around the chest");
        Assert.Equal($"{pal}: 1 Feld blockiert: Im Weg: {chest}", w.Sink.Notice, "the gap is told");
        w.Sink.Events.Clear();
        w.A.Handle(Me, new PlaceWallCommand(DefenseRules.Palisade, 19, 10, 24, 10));
        Assert.True(w.A.Buildings.All.Count(b => b.Def == DefenseRules.Palisade) == 14 && w.Sink.Notice == null, "drawn on from the end: no complaint about the own piece: " + w.Sink.Notice);
        w.A.Handle(Me, new PlaceWallCommand(DefenseRules.Palisade, 13, 10, 13, 10));
        Assert.Equal($"{pal}: Nichts gebaut – 1 Feld blockiert: Im Weg: {chest}", w.Sink.Notice, "nothing built");

        var poor = Setup(0);
        poor.A.VillageDeposit(Team, Wood, 9);
        poor.A.Handle(Me, new PlaceWallCommand(DefenseRules.Palisade, 10, 10, 14, 10));
        Assert.True(poor.A.Buildings.All.Count == 2 && poor.Sink.Notice.Contains("reicht nur für 2 Felder") && poor.Sink.Notice.Contains("11 "), "5 pieces cost 20, 9 there: " + poor.Sink.Notice);
    }

    static void Lines()
    {
        var s = new BuildingStore();
        Building Add(int x, int z, string def = null, int team = Team) => s.Add(new Building { Def = def ?? DefenseRules.Palisade, X = x, Z = z, Team = team });
        var from = Add(0, 0);
        Add(1, 0);
        Add(2, 1); // over a corner
        Add(4, 1); // a gap
        Add(0, 1, team: Team + 1);
        Add(-1, 0, "building.chest");
        Assert.True(DemolishManyRules.LineOf(from, s).Select(b => (b.X, b.Z)).SequenceEqual(new[] { (0, 0), (1, 0), (2, 1) }), "joined pieces");
        Assert.Equal(1, DemolishManyRules.LineOf(s.All.First(b => b.Def == "building.chest"), s).Count, "another building: only itself");
    }

    static void GroundWork()
    {
        var w = Setup();
        w.A.GroundAt = (x, z) => 2f + (float)Math.Clamp((z - 10) * 0.25, 0, 2);
        w.A.Terrain = new TerrainEditStore();
        var t = Tree(w, 1, 20, 14);
        w.A.Handle(Me, new PlaceRampCommand(20, 8, 20, 22));
        var ramp = w.A.Buildings.All.FirstOrDefault(b => b.Def == RampRules.SiteDef);
        Assert.True(ramp != null && SiteRules.Waits(ramp) && w.A.ClearMarks.Has(Team, t), "ramp waits for the tree: " + w.Sink.Notice);
        w.A.Handle(Me, new RemoveBuildingCommand(ramp.Id));
        Assert.True(w.A.Buildings.All.Count == 0 && !w.A.ClearMarks.Has(Team, t), "cancelled");
        Run(w, 0.5); // the plan of the cancelled ramp goes with the next look at the ground
        w.A.Buildings.Add(new Building { Def = "building.chest", X = 20, Z = 14, Team = Team });
        w.A.Handle(Me, new PlaceRampCommand(20, 8, 20, 22));
        Assert.Equal(SiteRules.BlockedBy(BuildingDatabase.Get("building.chest"), null), w.Sink.Notice, "the chest is named");
    }

    static void Saving()
    {
        var s = new BuildingStore();
        s.Add(new Building { Def = "building.chest", X = 1, Z = 1, Team = Team, Construction = 0f, Clear = new List<SiteNode> { new() { Id = new ResourceId(ResourceKind.Tree, 3, -4).ToString(), Own = true } }, FromPack = new Dictionary<string, int> { [Wood] = 3 } });
        s.Add(new Building { Def = "building.chest", X = 5, Z = 1, Team = Team });
        string folder = Path.Combine(Path.GetTempPath(), "gw49_site_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            s.Save(folder);
            string text = File.ReadAllText(Path.Combine(folder, BuildingStore.FileName));
            Assert.Equal(1, text.Split("FromPack", StringSplitOptions.None).Length - 1 + (text.Split("fromPack", StringSplitOptions.None).Length - 1), "only the site writes the new fields (worlds of 0.48 look the same)");
            var back = new BuildingStore();
            back.Load(folder);
            var b = back.All.First(x => x.X == 1);
            Assert.True(SiteRules.Waits(b) && b.Clear[0].Own && b.Clear[0].Node == new ResourceId(ResourceKind.Tree, 3, -4) && b.FromPack[Wood] == 3, "read back");
            Assert.True(back.All.First(x => x.X == 5) is { Clear: null, FromPack: null }, "none on a finished one");
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}
