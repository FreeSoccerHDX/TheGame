using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.49 test rebuild (package K): a dedicated server and its players without a network. Every command and every event goes
/// through the real message codec (NetCodec), broadcasts are filtered per player like in NetServer.Broadcast, and every
/// player only knows what his ClientMirror was told. Time runs in simulation ticks only.
/// </summary>
sealed class MpWorld49 : IEventSink
{
    public const int Anna = 2, Ben = 3, Carl = 4, Dora = 5;

    public readonly GameAuthority A;
    public readonly Nodes49 Nodes = new();
    public readonly Dictionary<int, ClientMirror> Clients = new();
    public readonly List<(int To, GameEvent E)> Got = new();
    /// <summary>Changes of the simulated time per tick (1/30 s, as the game runs).</summary>
    public const double Step = GameAuthority.TickSeconds;

    internal sealed class Nodes49 : INodeLookup
    {
        public readonly Dictionary<ResourceId, NodeFacts> Map = new();
        public bool TryGet(ResourceId id, out NodeFacts facts) => Map.TryGetValue(id, out facts);
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) =>
            Map.Where(n => Math.Sqrt((n.Value.X - x) * (n.Value.X - x) + (n.Value.Z - z) * (n.Value.Z - z)) <= radius).Select(n => (n.Key, n.Value));
    }

    public MpWorld49()
    {
        string Data(string file) => File.ReadAllText(Path.Combine(Program.DataFolder, file));
        BuildingDatabase.LoadFromJson(Data("buildings.json"));
        RecipeDatabase.LoadFromJson(Data("recipes.json"));
        TechDatabase.LoadTechsFromJson(Data("techs.json"));
        EnemyDatabase.LoadFromJson(Data("enemies.json"));
        EventDatabase.LoadFromJson(Data("events.json"));
        AttributeDatabase.LoadFromJson(Data("attributes.json"));
        RuneDatabase.LoadFromJson(Data("runes.json"));
        SkillDatabase.LoadFromJson(Data("skills.json"));
        EquipmentDatabase.LoadFromJson(Data("equipment.json"));
        A = new GameAuthority(new WorldChanges(49) { Now = 1000 }, new PileStore(), Nodes)
        {
            Sink = this, Events = new EventBus(), GroundAt = (_, _) => 2f, EnemySpawning = false, RandomEvents = false,
            Terrain = new TerrainEditStore(), ConstructionSites = _ => true, TechGating = _ => true, TimedDemolish = true, // as MainVillage, MainTech and Main set up a real game
        };
        A.SeedStartStock(VillageRules.DefaultTeam);
        A.EnsureTownCenter(VillageRules.DefaultTeam, -200, -200);
    }

    // ---------------------------------------------------------------- the wire

    public static T Wire<T>(T message) where T : NetMessage
    {
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(message), out var m, out string err), $"{typeof(T).Name} decodes: {err}");
        return (T)m;
    }

    public void Send(int netId, GameEvent e)
    {
        if (!Clients.TryGetValue(netId, out var c)) return;
        Got.Add((netId, e));
        c.Deliver(Wire(new EventMsg(e)).Event);
    }

    public void Broadcast(GameEvent e)
    {
        var scope = A.ScopeOf(e);
        foreach (int id in Clients.Keys.ToList())
            if (A.Wants(id, scope)) Send(id, e);
    }

    /// <summary>A player joins like in NetServer: hero on the authority, then the welcome with the snapshot of his area.</summary>
    public ClientMirror Join(int net, string id, double x, double z)
    {
        A.AddPlayer(net, new Inventory(24), x, z);
        A.SetPlayerId(net, id);
        var c = new ClientMirror(new WorldChanges(49), new PileStore(), new Inventory(24), net, command => A.Handle(net, Wire(new CommandMsg(command)).Command));
        c.ApplySnapshot(Wire(new WelcomeMsg(net, "t", null, A.JoinSnapshot(net), null, null, 0)).Snapshot);
        Clients[net] = c;
        return c;
    }

    public void Leave(int net)
    {
        Clients.Remove(net);
        A.RemovePlayer(net);
        A.EndInterest(net);
    }

    /// <summary>What the client of <paramref name="net"/> sends arrives at the server as bytes.</summary>
    public void Do(int net, GameCommand command) => Clients[net].Send(command);

    public void Go(int net, double x, double z)
    {
        A.UpdatePosition(net, x, z, false);
        A.RefreshInterest(net);
    }

    public void Run(double seconds) => RunUntil(() => false, seconds);

    /// <summary>Ticks until <paramref name="done"/>, at most <paramref name="seconds"/> of game time.</summary>
    public bool RunUntil(Func<bool> done, double seconds)
    {
        for (long n = (long)Math.Ceiling(seconds / Step); n > 0; n--)
        {
            if (done()) return true;
            A.Changes.Now += Step;
            A.Tick(Step);
        }
        return done();
    }

    public List<T> Of<T>(int net) where T : GameEvent => Got.Where(g => g.To == net).Select(g => g.E).OfType<T>().ToList();
    public string Notice(int net) => Of<NoticeEvent>(net).LastOrDefault()?.Text;
    public bool Told(int net, string text) => Of<NoticeEvent>(net).Any(n => n.Text.Contains(text));

    // ---------------------------------------------------------------- the usual players

    public int Clan, Foreign;

    /// <summary>Anna's clan "Nordbund" with the member Ben; Carl has a clan of his own. Everybody stands at (x, z).</summary>
    public static MpWorld49 Clans(double x = 30, double z = 10)
    {
        var w = new MpWorld49();
        w.Join(Anna, "anna", 0, 0);
        w.Do(Anna, new DiplomacyCommand("found", Name: "Nordbund"));
        w.Join(Ben, "ben", 2, 0);
        w.Clan = w.A.TeamOf(Anna);
        w.Do(Anna, new DiplomacyCommand("invite", Player: Ben));
        w.Do(Ben, new DiplomacyCommand("join", w.Clan));
        w.Join(Carl, "carl", 400, 400);
        w.Do(Carl, new DiplomacyCommand("found", Name: "Suedmark"));
        w.Foreign = w.A.TeamOf(Carl);
        Assert.True(w.Clan > 1 && w.A.TeamOf(Ben) == w.Clan && w.Foreign > 1 && w.Foreign != w.Clan, "two clans, Ben is a member of the first");
        foreach (int n in new[] { Anna, Ben, Carl }) w.Go(n, x, z);
        return w;
    }

    public Building Centre(int team) => A.Buildings.All.First(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team);

    /// <summary>A finished building of a clan; every client is told (as if it had just been built).</summary>
    public Building Place(string def, int x, int z, int team, string owner = "anna")
    {
        var d = BuildingDatabase.Get(def);
        Assert.True(d != null, def + " exists");
        var b = new Building { Def = def, X = x, Z = z, Owner = owner, Team = team };
        if (d.StorageSlots > 0) b.Storage = new List<SlotData>();
        A.Buildings.Add(b);
        Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
        return b;
    }

    public void Give(int net, string item, int count)
    {
        Assert.Equal(0, A.InventoryOf(net).Add(item, count), "room for " + item);
        Send(net, new InventorySyncEvent(A.InventoryOf(net).ToData(), A.InventoryOf(net).GearToData()));
    }

    public int Slot(int net, string item)
    {
        var inv = A.InventoryOf(net);
        return Enumerable.Range(0, inv.SlotCount).First(i => inv[i].Item == item);
    }

    /// <summary>Sets a stock and tells the clients like GameAuthority.SyncVillage.</summary>
    public void Stock(int team, string item, int count)
    {
        A.Village.Set(team, item, count);
        var items = VillageRules.ExpandKeys(new[] { item }).Distinct().ToDictionary(k => k, k => A.Village.RawCount(team, k));
        var (workers, capacity) = A.Village.Population(team);
        Broadcast(new VillageEvent(team, items, workers, capacity) { Soldiers = A.Village.Soldiers(team) });
    }

    public void Learn(int team, params string[] techs)
    {
        var t = A.Tech.Team(team);
        foreach (string id in techs)
        {
            Assert.True(TechDatabase.Get(id) != null, id + " exists");
            if (!t.Has(id)) t.Researched.Add(id);
        }
        A.Tech.Raise(team);
        Broadcast(new TechEvent(t.Clone()));
    }

    public void LearnAll(int team)
    {
        A.Tech.Team(team).Age = TechDatabase.Ages.Last().Id;
        Learn(team, TechDatabase.All.Select(t => t.Id).ToArray());
    }

    // ---------------------------------------------------------------- comparing

    static readonly JsonSerializerOptions Json = new() { IncludeFields = false };
    public static string Text(object o) => JsonSerializer.Serialize(o, Json);

    /// <summary>Everything a clan has, as text: what a foreign command must never change.</summary>
    public string Belongings(int team)
    {
        var parts = new List<string>();
        parts.AddRange(A.Buildings.All.Where(b => VillageRules.TeamOf(b) == team).OrderBy(b => b.Id).Select(b => "building " + Text(b)));
        parts.AddRange(A.Buildings.Ruins.All.Where(r => VillageRules.TeamOf(r.Of) == team).OrderBy(r => r.Id).Select(r => "ruin " + Text(r)));
        parts.AddRange(A.Units.All.Where(u => u.Team == team).OrderBy(u => u.Id).Select(u => "unit " + Text(u)));
        parts.AddRange(A.Boats.All.Where(b => b.Team == team).OrderBy(b => b.Id).Select(b => "boat " + Text(b)));
        parts.Add("village " + Text(A.Village.ToData().FirstOrDefault(v => v.Team == team)));
        parts.Add("tech " + Text(A.Tech.Of(team)));
        parts.Add("clan " + Text(A.Teams.Get(team)));
        if (A.ClearMarks != null) parts.Add("marks " + string.Join(" ", A.ClearMarks.Of(team).Select(i => i.ToString()).OrderBy(i => i)));
        if (A.Waypoints != null) parts.AddRange(A.Waypoints.All.Where(p => p.Team == team).OrderBy(p => p.Id).Select(p => "waypoint " + Text(p)));
        if (A.WorldEvents != null) parts.AddRange(A.WorldEvents.Data.Log.Where(e => e.Team == team).Select(e => "event " + Text(e)));
        return string.Join("\n", parts);
    }

    /// <summary>The first line two texts differ in (for messages).</summary>
    public static string Difference(string a, string b)
    {
        string[] x = a.Split('\n'), y = b.Split('\n');
        for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            string p = i < x.Length ? x[i] : "-", q = i < y.Length ? y[i] : "-";
            if (p == q) continue;
            int k = 0;
            while (k < p.Length && k < q.Length && p[k] == q[k]) k++;
            string Cut(string s) => s.Substring(Math.Max(0, Math.Min(k, s.Length) - 60), Math.Min(s.Length - Math.Max(0, Math.Min(k, s.Length) - 60), 160));
            return $"{p.Substring(0, Math.Min(40, p.Length))} … <{Cut(p)}> / <{Cut(q)}>";
        }
        return "nothing";
    }
}
