using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>Workers look at what they work on: sites placed around them, wall lines, repairs, tear-downs.</summary>
public static class FacingTests
{
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("facing: builders look at the site, also when it was placed on top of them", Sites);
        add("facing: workers look at what they repair and tear down", Others);
    }

    /// <summary>A client that keeps what it is told about the units.</summary>
    sealed class Sink : IEventSink
    {
        public readonly UnitStore Units = new();

        public void Send(int netId, GameEvent e)
        {
            if (e is UnitUpsertEvent u) Units.Upsert(u.Unit);
            else if (e is UnitPosesEvent p) Units.ApplyPoses(UnitPoseCodec.Decode(p.Data));
        }

        public void Broadcast(GameEvent e) { }
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts) { facts = default; return false; }
    }

    static (GameAuthority, Sink) New()
    {
        Program.LoadRealData();
        var client = new Sink();
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes()) { Sink = client, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false };
        a.Village = new VillageStore();
        a.ConstructionSites = _ => true;
        a.AddPlayer(1, new Inventory(24), 60, 60);
        a.Village.Add(Team, "item.wood", 500);
        a.Village.Add(Team, "item.stone", 500);
        return (a, client);
    }

    static double Off(Unit u, double x, double z)
    {
        double want = Math.Atan2(-(x - u.X), -(z - u.Z)), d = Math.Abs(want - u.Facing) % Math.Tau;
        return (d > Math.PI ? Math.Tau - d : d) * 180 / Math.PI;
    }

    /// <summary>Runs and checks every working unit: after a third of a second at the same building it looks at it. Returns the samples.</summary>
    static int Watch(GameAuthority a, Sink client, double seconds, string what)
    {
        var since = new Dictionary<long, (long Target, int Ticks)>();
        int samples = 0;
        Run(a, seconds, () =>
        {
            foreach (var u in a.Units.All)
            {
                var b = u.Activity == UnitActivity.Work ? a.Buildings.Get(u.Target) : null;
                if (b is { Construction: null, Damage: <= 0, Demolish: null }) b = null; // just finished
                var last = since.GetValueOrDefault(u.Id);
                int n = b != null && last.Target == u.Target ? last.Ticks + 1 : 0;
                since[u.Id] = (b?.Id ?? 0, n);
                if (b == null || n < 10) continue;
                var f = b.GetFootprint();
                if (Math.Abs(f.CenterX - u.X) + Math.Abs(f.CenterZ - u.Z) < 0.4) continue; // he stands on it (a path)
                samples++;
                Assert.True(Off(u, f.CenterX, f.CenterZ) < 5, $"{what}: #{u.Id} at {u.X:0.0},{u.Z:0.0} looks {Off(u, f.CenterX, f.CenterZ):0} degrees past the building");
                var seen = client.Units.Get(u.Id);
                Assert.True(seen != null && Off(seen, f.CenterX, f.CenterZ) < 15, $"{what}: the client sees #{u.Id} look {(seen == null ? -1 : Off(seen, f.CenterX, f.CenterZ)):0} degrees past it");
            }
        });
        Assert.True(samples > 100, $"{what}: somebody works ({samples})");
        return samples;
    }

    static void Sites()
    {
        foreach (string def in new[] { "building.house", "building.palisade", "building.field", "building.path", "building.archery_range", "building.watchtower" })
        {
            var (a, client) = New();
            for (int i = 0; i < 8; i++) a.SpawnWorker(Team, 50 + i % 3, 50 + i / 3);
            Run(a, 1);
            for (int k = 0; k < (def is "building.palisade" or "building.path" ? 8 : 1); k++)
            {
                int n0 = a.Buildings.All.Count;
                a.Handle(1, new PlaceBuildingCommand(def, 50 + k, 50, 0));
                if (a.Buildings.All.Count == n0) a.Buildings.Add(new Building { Def = def, X = 50 + k, Z = 50, Team = Team, Construction = 0f });
            }
            Order(a);
            Watch(a, client, 12, def);
        }
    }

    static void Order(GameAuthority a)
    {
        foreach (var u in a.Units.All) (u.Order, u.Target, u.Auto) = (UnitOrder.Build, a.Buildings.All.First().Id, false);
    }

    static void Others()
    {
        foreach (string what in new[] { "repair", "tear-down" })
        {
            var (a, client) = New();
            var b = a.Buildings.Add(new Building { Def = "building.house", X = 50, Z = 50, Team = Team });
            if (what == "repair") b.Damage = 250;
            else b.Demolish = 0.01f;
            for (int i = 0; i < 6; i++) a.SpawnWorker(Team, 46 + i * 2, 44 + i % 2 * 14);
            Order(a);
            Watch(a, client, 12, what);
        }
    }

    static void Run(GameAuthority a, double seconds, Action each = null)
    {
        for (double t = 0; t < seconds; t += GameAuthority.TickSeconds)
        {
            a.Changes.Now += GameAuthority.TickSeconds;
            a.Tick(GameAuthority.TickSeconds);
            each?.Invoke();
        }
    }
}
