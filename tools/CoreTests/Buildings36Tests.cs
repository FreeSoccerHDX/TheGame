using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>
/// 0.36 (agent B) buildings: gates at 45° (BuildAngle, diagonal footprint, placed over a diagonal wall, saved),
/// buildings below 20 % do not work (Wrecked: refused commands, no workers, no deliveries, hero click repairs),
/// the Flechtzaun and the Reisigbündel, the military buildings in "Verteidigung".
/// </summary>
public static class Buildings36Tests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("buildings36: gates turn in 45° steps (rotation 4..7), a diagonal gate covers its 3×3 square; other buildings quarter turns only", Angles);
        add("buildings36: a 45° gate goes over a diagonal wall line and replaces its segments; the rotation is synced and saved (sync = capture)", DiagonalGate);
        add("buildings36: below 20 % a building does not work (commands refused, workers leave, no drop-off), the hero's click repairs it", Wrecked);
        add("buildings36: Flechtzaun (3 Äste, first age, tier −1, a palisade replaces it), Reisigbündel (5 Äste, workbench, fuel), barracks in Verteidigung", Data);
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
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    static void LoadData()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
    }

    static (GameAuthority A, WorldChanges C, Sink S, Inventory Inv) Setup()
    {
        LoadData();
        var changes = new WorldChanges(9) { Now = 100 };
        var sink = new Sink();
        var inv = new Inventory(24);
        var a = new GameAuthority(changes, new PileStore(), new NoNodes()) { Sink = sink, GroundAt = (x, z) => 2f, Events = new EventBus() };
        a.Village = new VillageStore();
        a.ConstructionSites = null;
        a.AddPlayer(Me, inv, 0, 0);
        return (a, changes, sink, inv);
    }

    static void Run(GameAuthority a, WorldChanges c, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            c.Now += 0.05;
            a.Tick(0.05);
            if (until != null && until()) return;
        }
    }

    static void Angles()
    {
        LoadData();
        var gate = BuildingDatabase.Get(DefenseRules.Gate);
        var house = BuildingDatabase.Get(VillageRules.House);
        Assert.True(BuildAngle.AllowsDiagonal(gate) && BuildAngle.AllowsDiagonal(BuildingDatabase.Get(DefenseRules.StoneGate)), "gates may stand at 45°");
        Assert.False(BuildAngle.AllowsDiagonal(house) || BuildAngle.AllowsDiagonal(BuildingDatabase.Get(DefenseRules.Palisade)), "houses and walls not");
        var seen = new List<int>();
        int r = 0;
        for (int i = 0; i < 8; i++)
        {
            seen.Add(BuildAngle.Degrees(r));
            r = BuildAngle.Next(r, true);
        }
        Assert.True(seen.SequenceEqual(new[] { 0, 45, 90, 135, 180, 225, 270, 315 }) && r == 0, "45° steps round: " + string.Join(",", seen));
        Assert.Equal(1, BuildAngle.Next(0, false), "quarter turn");
        Assert.Equal(0, BuildAngle.Next(3, false), "wraps");
        Assert.Equal(0, BuildAngle.Next(4, false), "a 45° turn of another type drops to the quarter turn below");
        Assert.True(BuildAngle.Valid(gate, 5) && !BuildAngle.Valid(house, 5) && !BuildAngle.Valid(gate, 8) && !BuildAngle.Valid(gate, -1), "valid rotations");
        Assert.Equal(1, BuildAngle.Normalize(5, house), "a house loses the 45°");
        Assert.Equal(5, BuildAngle.Normalize(5, gate), "a gate keeps it");
        var f = Footprint.Of(gate, 10, 20, 4);
        Assert.True(f.W == 3 && f.D == 3 && f.X0 == 10 && f.Z0 == 20, $"diagonal gate square 3×3 ({f.W}×{f.D})");
        Assert.True(Footprint.Of(gate, 0, 0, 1).W == 1 && Footprint.Of(gate, 0, 0, 1).D == 3, "quarter turn unchanged");
        Assert.True(GameAuthority.PlacementProblem(house, 0, 0, 4, (x, z) => 2f, new NoNodes(), new WorldChanges(1), new BuildingStore()) != null, "the authority refuses a 45° house");
    }

    static void DiagonalGate()
    {
        var (a, c, s, inv) = Setup();
        a.Village.Add(Team, "item.wood", 200);
        // A diagonal palisade line (5, 5) .. (11, 11).
        a.Handle(Me, new PlaceWallCommand(DefenseRules.Palisade, 5, 5, 11, 11));
        Assert.Equal(7, a.Buildings.All.Count(b => b.Def == DefenseRules.Palisade), "seven diagonal segments");
        // The wall joints of the line: diagonal arms (no gaps).
        var cells = WallJoin.Cells(a.Buildings.All);
        int mask = WallJoin.Mask(8, 8, 0, (x, z) => cells.Contains((x, z)));
        Assert.Equal(WallJoin.SE | WallJoin.NW, mask, "a middle segment reaches its diagonal neighbours");
        // A 45° gate on (7, 7) .. (9, 9) replaces three segments; its ends join the wall diagonally.
        a.UpdatePosition(Me, 8.5, 6.5, false);
        a.Handle(Me, new PlaceBuildingCommand(DefenseRules.Gate, 7, 7, 4));
        var gate = a.Buildings.All.SingleOrDefault(b => b.Def == DefenseRules.Gate);
        Assert.True(gate != null && gate.Rotation == 4, "45° gate placed: " + string.Join("; ", s.Events.OfType<NoticeEvent>().Select(n => n.Text)));
        Assert.Equal(4, a.Buildings.All.Count(b => b.Def == DefenseRules.Palisade), "three segments replaced");
        cells = WallJoin.Cells(a.Buildings.All);
        Assert.Equal(WallJoin.SE | WallJoin.NW, WallJoin.Mask(6, 6, 0, (x, z) => cells.Contains((x, z))), "the segment before the gate reaches its corner");
        Assert.Equal(WallJoin.SE | WallJoin.NW, WallJoin.Mask(10, 10, 0, (x, z) => cells.Contains((x, z))), "the segment after the gate too");
        // Rotation 4..7 travels and is saved.
        var bytes = NetCodec.Encode(new EventMsg(new BuildingUpsertEvent(gate.Clone(), 1)));
        Assert.True(NetCodec.TryDecode(bytes, out var msg, out _) && ((msg as EventMsg)?.Event as BuildingUpsertEvent)?.Building.Rotation == 4, "net keeps the 45° turn");
        string dir = Program.NewTempFolder("gate45_save"), cap = Program.NewTempFolder("gate45_cap");
        a.Buildings.Save(dir);
        Assert.True(a.Buildings.CaptureSave(cap).Bytes.SequenceEqual(File.ReadAllBytes(Path.Combine(dir, BuildingStore.FileName))), "sync save = capture");
        var store = new BuildingStore();
        store.Load(dir);
        Assert.Equal(4, store.Get(gate.Id)?.Rotation ?? -1, "saved 45° gate");
    }

    static void Wrecked()
    {
        var (a, c, s, inv) = Setup();
        var tc = a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -20, Z = 0, Team = Team });
        var mill = a.Buildings.Add(new Building { Def = SawmillRules.Sawmill, X = 4, Z = 4, Team = Team });
        a.InsertInto(mill, SawmillRules.Wood, 5);
        float max = DefenseRules.MaxHealth(mill);
        mill.Damage = max * 0.5f;
        Assert.False(DefenseRules.Wrecked(mill), "50 %: works");
        Assert.False(DefenseRules.HeroRepairs(mill), "50 %: a click opens the window (Shift + click repairs)");
        mill.Damage = max * 0.85f;
        Assert.True(DefenseRules.Wrecked(mill), "15 %: wrecked");
        Assert.True(DefenseRules.HeroRepairs(mill), "15 %: a click repairs");
        var wall = a.Buildings.Add(new Building { Def = DefenseRules.Palisade, X = 30, Z = 30, Team = Team });
        wall.Damage = DefenseRules.MaxHealth(wall) * 0.9f;
        Assert.False(DefenseRules.Wrecked(wall), "walls keep blocking (never 'wrecked')");
        // The worker employed there leaves and nobody takes the job.
        long id = a.SpawnWorker(Team, 6, 2);
        a.Handle(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Work, 5, 5, null, mill.Id));
        Run(a, c, 3);
        var u = a.Units.Get(id);
        Assert.False(u.Order == UnitOrder.Work && u.Target == mill.Id, $"no work at a wrecked building ({u.Order} #{u.Target})");
        // Commands at a wrecked building are refused with a notice.
        tc.Damage = DefenseRules.MaxHealth(tc) * 0.9f;
        Assert.False(a.IsDropOff(tc), "no deliveries into a wrecked town centre");
        a.Village.Add(Team, VillageRules.Food, 100);
        int refused = a.WreckedRefusals;
        a.Handle(Me, new TrainUnitCommand(tc.Id, 1));
        Assert.Equal(refused + 1, a.WreckedRefusals, "training refused");
        Assert.True((tc.Training?.Queued ?? 0) == 0, "nothing queued");
        Assert.True(s.Events.OfType<NoticeEvent>().Any(n => n.Text.Contains("erst reparieren")), "notice");
        // Repaired above 20 %: it works again.
        tc.Damage = DefenseRules.MaxHealth(tc) * 0.5f;
        Assert.True(a.IsDropOff(tc), "drop-off again");
        a.Handle(Me, new TrainUnitCommand(tc.Id, 1));
        Assert.Equal(refused + 1, a.WreckedRefusals, "not refused above 20 %");
    }

    static void Data()
    {
        LoadData();
        var fence = BuildingDatabase.Get(DefenseRules.WattleFence);
        Assert.True(fence != null && DefenseRules.IsWall(fence) && fence.Category == "Verteidigung" && string.IsNullOrEmpty(fence.Age), "Flechtzaun: a wall of the first age in Verteidigung");
        Assert.True(fence.Cost.Count == 1 && fence.Cost[0].Item == "item.sticks", "built from branches");
        Assert.True(DefenseRules.MaxHealth(fence) < DefenseRules.MaxHealth(BuildingDatabase.Get(DefenseRules.Palisade)), "weaker than the palisade");
        Assert.True(DefenseRules.Replaces(BuildingDatabase.Get(DefenseRules.Palisade), fence) && !DefenseRules.Replaces(fence, BuildingDatabase.Get(DefenseRules.Palisade)), "a palisade replaces it, not the other way");
        Assert.True(DefenseRules.Replaces(BuildingDatabase.Get(DefenseRules.Gate), fence), "a gate goes over it");
        Assert.True(ItemDatabase.Get("item.brushwood")?.Name == "Reisigbündel", "Reisigbündel item");
        var r = RecipeDatabase.Get("recipe.brushwood");
        Assert.True(r != null && r.Station == "workbench" && r.Inputs.Single().Item == "item.sticks" && r.Outputs.Single().Item == "item.brushwood", "bound at the workbench");
        Assert.True(BuildingDatabase.Get("building.furnace").Fuel.Any(f => f.Item == "item.brushwood"), "furnace fuel");
        Assert.True(PowerRules.IsFuel("item.brushwood") && PowerRules.FuelSeconds["item.brushwood"] > 5 * PowerRules.FuelSeconds["item.sticks"] - 1, "generator fuel, worth its branches");
        foreach (var id in new[] { "building.barracks", "building.archery_range", "building.stable" })
            Assert.Equal("Verteidigung", BuildingDatabase.Get(id)?.Category, id + " in Verteidigung");
        Assert.True(VillageRules.TestVillageBuilding(BuildingDatabase.Get("building.barracks")), "tests keep gating the barracks");
        Assert.True(BuildingDatabase.Warnings.Count == 0, "no data warnings: " + string.Join("; ", BuildingDatabase.Warnings));
    }
}
