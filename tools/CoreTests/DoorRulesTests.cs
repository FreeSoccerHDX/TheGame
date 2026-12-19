using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>Doors lead somewhere (DoorRules): towers turn theirs to a free side, nothing shuts a door in.</summary>
public static class DoorRulesTests
{
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("doors: a tower turns its door away from a neighbour and, in a wall, to the village", TowerPicks);
        add("doors: a tower without a free side is refused, as is what takes its last one", TowerClosed);
        add("doors: walls drawn past a tower turn its door, the garrison gets in", WallsTurn);
        add("doors: no door is shut in by a fence; a gate or a wide yard is fine", ShutIn);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<string> Rejected = new();
        public void Send(int netId, GameEvent e) { if (e is NoticeEvent n) Rejected.Add(n.Text); else Rejected.Add(e.ToString()); }
        public void Broadcast(GameEvent e) { }
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts) { facts = default; return false; }
    }

    static (GameAuthority A, Sink S) New(double px = 14, double pz = 14)
    {
        Program.LoadRealData();
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var s = new Sink();
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = s, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false, AllowDebugCommands = true,
        };
        a.Village = new VillageStore();
        a.Village.Add(Team, "item.wood", 5000);
        a.Village.Add(Team, "item.stone", 5000);
        a.AddPlayer(1, new Inventory(24), px, pz);
        return (a, s);
    }

    static Building Add(GameAuthority a, string def, int x, int z, int rotation = 0) => a.Buildings.Add(new Building { Def = def, X = x, Z = z, Rotation = rotation, Team = Team });

    static string Problem(GameAuthority a, string def, int x, int z, int rotation = 0) =>
        GameAuthority.PlacementProblem(BuildingDatabase.Get(def), x, z, rotation, a.GroundAt, null, null, a.Buildings);

    static Building Place(GameAuthority a, string def, int x, int z, int rotation = 0)
    {
        a.Handle(1, new PlaceBuildingCommand(def, x, z, rotation));
        var b = a.Buildings.All.FirstOrDefault(b => b.Def == def && b.X == x && b.Z == z);
        Assert.True(b != null, $"{def} placed at {x},{z}: {string.Join(" | ", ((Sink)a.Sink).Rejected)}");
        return b;
    }

    static bool DoorFree(GameAuthority a, Building b) =>
        !EntranceRules.Cells(b.GetFootprint(), b.Rotation).Any(c => a.Buildings.All.Any(o => o.Id != b.Id && o.GetFootprint().Overlaps(new Footprint(c.X, c.Z, 1, 1))));

    static void TowerPicks()
    {
        for (int r = 0; r < 4; r++)
        {
            var (a, _) = New(5.5, 5.5);
            Add(a, VillageRules.House, 0, 0); // x 0..4, z 0..4
            var t = Place(a, DefenseRules.Watchtower, 1, 4, r); // right behind it: its north side touches the house
            Assert.True(t != null && DoorFree(a, t) && t.Rotation != 0, $"wanted {r}: turned to {t?.Rotation}");
            if (r != 0) Assert.Equal(r, t.Rotation, "a free side the player chose stays");
        }
        foreach (bool south in new[] { true, false })
        {
            var (a, _) = New();
            Add(a, VillageRules.TownCenter, 8, south ? 22 : -8);
            for (int x = 0; x < 20; x++) Add(a, DefenseRules.Palisade, x, 10);
            var t = Place(a, DefenseRules.Watchtower, 9, 10, south ? 0 : 2); // over the wall, turned to the enemy
            Assert.Equal(south ? 2 : 0, t?.Rotation ?? -1, $"in a wall the door is on the village's side (south {south})");
        }
    }

    static void TowerClosed()
    {
        var (a, _) = New();
        Add(a, VillageRules.House, 8, 4);   // north of the spot (9, 8)
        Add(a, VillageRules.House, 8, 10, 2); // south
        Add(a, VillageRules.House, 5, 8 - 2); // west (x 5..9)
        Assert.Equal(null, Problem(a, DefenseRules.Watchtower, 9, 8), "the east side is free");
        var t = Place(a, DefenseRules.Watchtower, 9, 8);
        Assert.Equal(1, t?.Rotation ?? -1, "door to the east");
        Assert.True(Problem(a, "building.chest", 11, 8)?.Contains("Wachturm") == true, $"a chest on its last free side: {Problem(a, "building.chest", 11, 8)}");
        a.Buildings.Remove(t.Id);
        Add(a, "building.chest", 11, 8);
        Assert.Equal(DoorRules.TextTowerClosed, Problem(a, DefenseRules.Watchtower, 9, 8), "no side left");
    }

    static void WallsTurn()
    {
        var (a, _) = New();
        Add(a, VillageRules.TownCenter, 8, 22);
        var t = Place(a, DefenseRules.Watchtower, 10, 10, 1); // free-standing, door to the east
        Assert.Equal(1, t.Rotation, "free-standing: as chosen");
        a.Handle(1, new PlaceWallCommand(DefenseRules.Palisade, 4, 10, 18, 10));
        Assert.True(a.Buildings.All.Count(b => b.Def == DefenseRules.Palisade) >= 10, "the line goes past it on both sides");
        Assert.True(t.Rotation == 2 && DoorFree(a, t), $"the door turned to the village ({t.Rotation})");
        var u = a.SpawnSoldier(Team, MilitaryRules.Archer, 11, 17);
        (u.Order, u.Target) = (UnitOrder.Work, t.Id);
        for (int i = 0; i < 300 && u.Activity != UnitActivity.Inside; i++) a.Tick(0.1);
        Assert.True(u.Activity == UnitActivity.Inside && EntranceRules.InFront(t.GetFootprint(), 2, u.X, u.Z, 2.4), $"the archer went in by the door: {u.X:0.0},{u.Z:0.0}");
    }

    static void ShutIn()
    {
        var (a, _) = New();
        Add(a, VillageRules.House, 8, 8); // door to the north: cells (9, 7), (10, 7)
        var fence = new List<(int X, int Z)>();
        var gap = (X: 9, Z: 5);
        for (int x = 7; x <= 12; x++) fence.Add((x, 5));
        for (int z = 6; z <= 8; z++) { fence.Add((7, z)); fence.Add((12, z)); }
        foreach (var (x, z) in fence.Where(c => c != gap)) Add(a, DefenseRules.Palisade, x, z);
        Assert.Equal(null, Problem(a, DefenseRules.Palisade, 3, 5), "a wall beside the fence");
        Assert.Equal(string.Format(EntranceRules.TextBlocksEntrance, "Hütte"), Problem(a, DefenseRules.Palisade, gap.X, gap.Z), "the piece that closes it");
        Assert.Equal(null, Problem(a, "building.wattle_fence", 20, 5), "far away");
        // Closed all the same (an older fence): the next wall is not blamed.
        Add(a, DefenseRules.Palisade, gap.X, gap.Z);
        Assert.Equal(null, Problem(a, DefenseRules.Palisade, 6, 5), "shut in before: not this one's fault");
        Assert.True(Problem(a, VillageRules.Storehouse, 9, 0, 2) == null, "a store whose door opens outside the fence");
        // A yard of 8 × 5 cells in front is wide enough.
        (a, _) = New();
        Add(a, VillageRules.House, 8, 8);
        fence.Clear();
        gap = (9, 1);
        for (int x = 5; x <= 14; x++) fence.Add((x, 1));
        for (int z = 2; z <= 8; z++) { fence.Add((5, z)); fence.Add((14, z)); }
        foreach (int x in new[] { 6, 7, 12, 13 }) fence.Add((x, 8));
        foreach (var (x, z) in fence.Where(c => c != gap)) Add(a, DefenseRules.Palisade, x, z);
        Assert.Equal(null, Problem(a, DefenseRules.Palisade, gap.X, gap.Z), "a wide yard");
    }
}
