using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.45 handcarts: data, load, taking and giving back without loss or duplication, carrier places, workshop, saving.</summary>
public static class Handcarts45Tests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood", Planks = "item.planks", Mill = "building.test_mill45", Cart = CartRules.Item;

    public static void Register(Action<string, Action> add)
    {
        add("handcarts45: data – item, research in age.craft, workshop, texts", Data);
        add("handcarts45: the carriers the player set are the workers near a store", NearCarriers);
        add("handcarts45: load three times as much, ground slower than path, stairs half speed", Rules);
        add("handcarts45: a carrier takes a cart at the store and brings three loads at once", TakesAndCarries);
        add("handcarts45: carrier places count the real load (one cart instead of three carriers)", Places);
        add("handcarts45: back into the stock on a role change, other work, death and boarding – none lost, none doubled", ComesBack);
        add("handcarts45: stairs – half speed, also on the way of a real walk; normal again beside them", Stairs);
        add("handcarts45: a clan joins another: its carts come along, in use and in the stock, none lost, none doubled", ClanChange);
        add("handcarts45: many carriers and few carts over time: the number stays the same", Conserved);
        add("handcarts45: the Werkzeugmacher makes them only after the research, one per carrier and a spare", Workshop);
        add("handcarts45: saved and copied with the unit, the load is not cut", SaveLoad);
    }

    sealed class Sink : IEventSink
    {
        public void Send(int netId, GameEvent e) { }
        public void Broadcast(GameEvent e) { }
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

    /// <summary>Town centre at (0, 0); the test mill wants 30 wood.</summary>
    static GameAuthority Setup(bool tech = true, int porters = -1)
    {
        LoadBench.LoadData(Program.DataFolder);
        string json = File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json"));
        const string fake = "{ \"id\": \"building.test_mill45\", \"name\": \"Testmühle\", \"category\": \"Test\", \"sizeX\": 2, \"sizeZ\": 2, \"height\": 2, "
            + "\"cost\": [ { \"item\": \"item.wood\", \"amount\": 1 } ], \"storageSlots\": 4, \"workerSlots\": 1, \"inputs\": [ { \"item\": \"item.wood\", \"amount\": 30 } ] },";
        int at = json.LastIndexOf("\"buildings\": [", StringComparison.Ordinal) + "\"buildings\": [".Length;
        BuildingDatabase.LoadFromJson(json.Insert(at, fake));
        var a = new GameAuthority(new WorldChanges(9) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = new Sink(), GroundAt = (x, z) => 2f, Events = new EventBus(), EnemyMode = EnemyMode.Normal, EnemySpawning = false, WorkerStart = 2,
        };
        a.AddPlayer(Me, new Inventory(24), 0, 0);
        Add(a, VillageRules.TownCenter, 0, 0);
        a.Village.Add(Team, VillageRules.Food, 500);
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["craft"] = 0, ["transport"] = JobRules.VeryHigh });
        if (tech) Learn(a);
        if (porters >= 0) a.Handle(Me, new TransportCommand(TransportCommand.Count, Value: porters));
        return a;
    }

    static void Learn(GameAuthority a)
    {
        a.Tech.Team(Team).Researched.Add(CartRules.Tech);
        a.Tech.Raise(Team);
    }

    static Building Add(GameAuthority a, string def, int x, int z) => a.Buildings.Add(new Building { Def = def, X = x, Z = z, Team = Team });

    static double Run(GameAuthority a, double seconds, Func<bool> until = null, Action each = null)
    {
        double t = 0;
        for (; t < seconds; t += GameAuthority.TickSeconds)
        {
            a.Changes.Now += GameAuthority.TickSeconds;
            a.Tick(GameAuthority.TickSeconds);
            each?.Invoke();
            if (until != null && until()) break;
        }
        return t;
    }

    /// <summary>Every cart of the world, as an item or pulled by a carrier.</summary>
    static int Carts(GameAuthority a) => a.Village.Count(Team, Cart) + a.CartsInUse(Team)
        + a.Units.All.Where(u => u.Carry == Cart).Sum(u => u.CarryCount)
        + a.Buildings.All.Sum(b => GameAuthority.StoredCount(b, Cart))
        + a.Piles.All.Sum(p => p.Items.Where(i => i.Item == Cart).Sum(i => i.Count));

    static Unit Porter(GameAuthority a, double x = 4, double z = -4)
    {
        var u = a.Units.Get(a.SpawnWorker(Team, x, z));
        a.Handle(Me, new TransportCommand(TransportCommand.Role, Units: new List<long> { u.Id }, Value: 1));
        Assert.True(u.Porter != 0, "a carrier");
        return u;
    }

    static void NearCarriers()
    {
        var a = Setup();
        foreach (var u in a.Units.All.ToList()) a.RemoveUnit(u.Id);
        long far = a.SpawnWorker(Team, 149, 20), near = a.SpawnWorker(Team, 8, 0);
        a.Handle(Me, new TransportCommand(TransportCommand.Count, Value: 1));
        Run(a, 10, () => a.Units.All.Any(u => u.Porter != 0));
        Assert.True(a.Units.Get(near).Porter != 0 && a.Units.Get(far).Porter == 0, "the worker beside the store, not the first of the list 149 m away");
    }

    static void Data()
    {
        LoadBench.LoadData(Program.DataFolder);
        var item = ItemDatabase.Get(Cart);
        Assert.True(item != null && item.Name == "Handkarren" && !item.IsTool, "the item");
        var p = ToolMakingRules.Products.SingleOrDefault(x => x.Item == Cart);
        Assert.True(p != null && p.Inputs.Any(i => i.Item == Wood) && p.Inputs.Any(i => i.Item == Planks), "made of wood and planks");
        var shop = BuildingDatabase.Get(ToolMakingRules.Toolmaker);
        foreach (var c in p.Inputs)
            Assert.True(shop.Inputs.Any(i => i.Item == c.Item && i.Amount >= c.Amount), $"the workshop stores enough {c.Item}");
        var tech = TechDatabase.Get(CartRules.Tech);
        Assert.True(tech != null && tech.Age == "age.craft" && tech.Requires.Contains("tech.wheelbarrow"), "research");
        Assert.True(tech.Effects.Any(e => TechRules.EffectText(e).Contains("200 % Tragkraft mit Handkarren")), "effect text");
        Assert.True(VillageRules.CanDeposit(Cart), "may lie in the stock");
        Assert.Equal("Handkarren: 3 im Einsatz, 2 im Lager", CartRules.Text(3, 2, true), "window");
        Assert.Equal("", CartRules.Text(0, 0, false), "nothing before the research");
    }

    static void Rules()
    {
        Assert.Equal(10, CartRules.Capacity(10, false, 200), "by hand");
        Assert.Equal(30, CartRules.Capacity(10, true, 200), "three times");
        Assert.Equal(45, CartRules.Capacity(15, true, 200), "on top of the other research");
        Assert.Equal(10, CartRules.Capacity(10, true, 0), "never less");
        var a = Setup();
        var u = Porter(a);
        var speed = typeof(GameAuthority).GetMethod("CartSpeed", BindingFlags.Instance | BindingFlags.NonPublic);
        double Speed() => (double)speed.Invoke(a, new object[] { u });
        Assert.Equal(1.0, Speed(), "no cart: as always");
        u.Cart = true;
        Assert.Equal(CartRules.GroundSpeed, Speed(), "open ground");
        var path = Add(a, "building.path", 10, 10);
        var f = path.GetFootprint();
        (u.X, u.Z) = (f.CenterX, f.CenterZ);
        Assert.Equal(CartRules.PathSpeed, Speed(), "on a path");
        Assert.True(a.CarryCapacityOf(u) == 3 * a.WorkerCarryCapacity(Team), "load of the unit");
    }

    static void TakesAndCarries()
    {
        var a = Setup();
        a.Village.Add(Team, Wood, 200);
        a.Village.Add(Team, Cart, 1);
        var mill = Add(a, Mill, 24, 0);
        var u = Porter(a);
        int most = 0, deliveries = 0, last = 0;
        Run(a, 120, () => GameAuthority.StoredCount(mill, Wood) >= 30, () =>
        {
            most = Math.Max(most, u.CarryCount);
            int now = GameAuthority.StoredCount(mill, Wood);
            if (now > last) deliveries++;
            last = now;
            Assert.Equal(1, Carts(a), "one cart at every moment");
        });
        Assert.True(most == 30 && deliveries == 1 && last == 30, $"30 wood in one go (load {most}, {deliveries} deliveries, {last} there)");
        Assert.True(u.Cart && a.Village.Count(Team, Cart) == 0, "he keeps it");
        Assert.True(UnitRules.JobText(u).Contains("Handkarren"), UnitRules.JobText(u));
        // Without the research nobody touches it.
        a = Setup(tech: false);
        a.Village.Add(Team, Wood, 200);
        a.Village.Add(Team, Cart, 1);
        mill = Add(a, Mill, 24, 0);
        u = Porter(a);
        most = 0;
        Run(a, 120, () => GameAuthority.StoredCount(mill, Wood) >= 30, () => most = Math.Max(most, u.CarryCount));
        Assert.True(most == a.WorkerCarryCapacity(Team) && !u.Cart && a.Village.Count(Team, Cart) == 1, "not researched: by hand");
    }

    /// <summary>Carriers sent for the mill's 30 wood with this many carts in the stock.</summary>
    static int Sent(int carts)
    {
        var a = Setup(porters: 4);
        a.Village.Add(Team, Wood, 400);
        a.Village.Add(Team, Cart, carts);
        var mill = Add(a, Mill, 24, 0);
        for (int i = 0; i < 4; i++) a.SpawnWorker(Team, 6, -6 - i * 2);
        var sent = new HashSet<long>();
        a.JobAssigned += (u, c) => { if (c == JobCategory.Transport && u.Target == mill.Id && u.Want == Wood) sent.Add(u.Id); };
        Run(a, 20, () => sent.Count > 0);
        Run(a, 1.5);
        return sent.Count;
    }

    static void Places()
    {
        Assert.Equal(3, Sent(0), "load 10: three carriers for 30 wood");
        Assert.Equal(1, Sent(4), "load 30: one is enough");
    }

    static void ComesBack()
    {
        // The role is taken away.
        var a = Setup();
        a.Village.Add(Team, Cart, 1);
        var u = Porter(a);
        u.Cart = true;
        a.Village.Take(Team, Cart, 1);
        a.Handle(Me, new TransportCommand(TransportCommand.Role, Units: new List<long> { u.Id }, Value: 0));
        Run(a, 3);
        Assert.True(!u.Cart && a.Village.Count(Team, Cart) == 1, "no carrier any more: back at once");
        // Other work by order.
        a = Setup();
        u = Porter(a);
        u.Cart = true;
        var site = Add(a, Mill, 20, 0);
        site.Construction = 0.1f;
        var f = site.GetFootprint();
        a.Handle(Me, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Build, f.CenterX, f.CenterZ, null, site.Id));
        Run(a, 3);
        Assert.True(!u.Cart && Carts(a) == 1, $"ordered to build ({u.Order}): back in the stock");
        // Dies, also with a load: the cart once.
        a = Setup();
        u = Porter(a);
        (u.Cart, u.Carry, u.CarryCount) = (true, Wood, 30);
        Assert.True(a.RemoveUnit(u.Id) && a.Units.Get(u.Id) == null, "dead");
        Run(a, 3);
        Assert.True(Carts(a) == 1 && a.Village.Count(Team, Cart) == 1, "the cart of a dead carrier");
        // Aboard a ship.
        a = Setup();
        u = Porter(a);
        u.Cart = true;
        var ship = a.SpawnBoat(BoatRules.Small, Team, 8, 0);
        typeof(GameAuthority).GetMethod("TakeAboard", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(a, new object[] { u, ship });
        Assert.True(ship.Crew.Count == 1 && !ship.Crew[0].Cart && Carts(a) == 1, "boarding: the cart stays ashore, once");
    }

    static void Stairs()
    {
        var a = Setup();
        var u = Porter(a);
        var stairs = Add(a, "building.stairs", 20, 20);
        var f = stairs.GetFootprint();
        var speed = typeof(GameAuthority).GetMethod("CartSpeed", BindingFlags.Instance | BindingFlags.NonPublic);
        double Speed() => (double)speed.Invoke(a, new object[] { u });
        (u.X, u.Z) = (f.CenterX, f.CenterZ);
        Assert.Equal(1.0, Speed(), "by hand: as always");
        u.Cart = true;
        Assert.Equal(0.5, CartRules.StairSpeed, "the rule");
        Assert.Equal(0.5, Speed(), "on the stairs");
        u.X = f.CenterX + 3;
        Assert.Equal(CartRules.GroundSpeed, Speed(), "beside them");
        // A real walk over the steps: half as fast as the same steps without a cart.
        double cart = 0, hand = 0;
        foreach (bool with in new[] { false, true })
        {
            u.Cart = with;
            double steps = 0;
            (u.X, u.Z) = (f.CenterX, stairs.Z - 2);
            a.Handle(Me, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Move, f.CenterX, stairs.Z + 3.5));
            double z = u.Z;
            Run(a, 30, () => u.Order == UnitOrder.Idle, () =>
            {
                if (a.Ways.Elevated(u.X, u.Z, u.Up) != null && a.Ways.Elevated(u.X, z, u.Up) != null) steps = Math.Max(steps, Math.Abs(u.Z - z) / GameAuthority.TickSeconds);
                z = u.Z;
            });
            if (with) cart = steps;
            else hand = steps;
        }
        Assert.True(hand > 0, "the walk led over the stairs");
        Assert.Near(0.5, cart / hand, 0.02, $"walking speed on the stairs ({cart:0.00} of {hand:0.00} m/s)");
    }

    static void ClanChange()
    {
        foreach (bool known in new[] { true, false })
        {
            const int Friend = 2;
            var a = Setup(tech: false);
            a.AddPlayer(Friend, new Inventory(24), 60, 0);
            a.SetPlayerId(Me, "p1");
            a.SetPlayerId(Friend, "p2");
            string log = "";
            a.DiplomacyChanged += x => log += x + "; ";
            a.Handle(Me, new DiplomacyCommand("found", Name: "Südbund"));
            a.Handle(Friend, new DiplomacyCommand("found", Name: "Nordbund"));
            int mine = a.TeamOf(Me), old = a.TeamOf(Friend);
            Assert.True(mine != old && mine > 0 && old > 0, $"two clans ({log})");
            if (known)
            {
                a.Tech.Team(mine).Researched.Add(CartRules.Tech);
                a.Tech.Raise(mine);
            }
            a.Tech.Team(old).Researched.Add(CartRules.Tech);
            a.Tech.Raise(old);
            a.Village.Add(old, Cart, 2);
            a.Village.Add(mine, Cart, 1);
            var u = a.Units.Get(a.SpawnWorker(old, 64, -4));
            a.Handle(Friend, new TransportCommand(TransportCommand.Role, Units: new List<long> { u.Id }, Value: 1));
            Assert.True(u.Porter != 0, "a carrier of the other clan");
            Assert.Equal(1, a.Village.Take(old, Cart, 1), "his cart");
            (u.Cart, u.Carry, u.CarryCount) = (true, Wood, 30);
            int All() => a.Village.Count(mine, Cart) + a.Village.Count(old, Cart) + a.Units.All.Count(x => x.Cart)
                + a.Units.All.Where(x => x.Carry == Cart).Sum(x => x.CarryCount) + a.Piles.All.Sum(p => p.Items.Where(i => i.Item == Cart).Sum(i => i.Count));
            Assert.Equal(3, All(), "before");
            a.Handle(Me, new DiplomacyCommand("invite", Player: Friend));
            a.Handle(Friend, new DiplomacyCommand("join", mine));
            string how = known ? "both know carts" : "the new clan does not know carts";
            Assert.True(a.TeamOf(Friend) == mine && a.Teams.Get(old) == null && u.Team == mine, $"{how}: joined, the carrier too ({log})");
            Assert.True(All() == 3 && a.Village.Count(old, Cart) == 0, $"{how}: right after ({All()})");
            Run(a, 30, each: () => Assert.Equal(3, All(), how));
            Assert.Equal(known, u.Cart, $"{how}: he keeps it only if it helps");
            a.Handle(Me, new TransportCommand(TransportCommand.Role, Units: new List<long> { u.Id }, Value: 0));
            Run(a, 60, () => !u.Cart, () => Assert.Equal(3, All(), how));
            Assert.Equal(3, a.Village.Count(mine, Cart), $"{how}: no carrier any more, all in the new clan's stock");
        }
    }

    static void Conserved()
    {
        const int carts = 3;
        var a = Setup(porters: 6);
        a.Village.Add(Team, Wood, 600);
        a.Village.Add(Team, Cart, carts);
        var mills = new[] { Add(a, Mill, 22, 0), Add(a, Mill, -24, 6), Add(a, Mill, 4, 26) };
        for (int i = 0; i < 8; i++) a.SpawnWorker(Team, 6, -10 + i * 2);
        int used = 0, changes = 0;
        a.CartChanged += (_, _) => changes++;
        for (int round = 0; round < 6; round++)
        {
            Run(a, 25, each: () =>
            {
                Assert.Equal(carts, Carts(a), "carts in the world");
                used = Math.Max(used, a.CartsInUse(Team));
            });
            foreach (var m in mills) m.Storage?.Clear();
            a.Piles.Drop(-12, -14, new[] { new ItemStack(Wood, 25) });
            if (round == 2 && a.Units.All.FirstOrDefault(u => u.Cart) is { } dead) a.RemoveUnit(dead.Id);
            if (round == 3) a.Handle(Me, new TransportCommand(TransportCommand.Count, Value: 1));
        }
        Assert.True(used == carts && changes > carts, $"they were used ({used}) and changed hands ({changes})");
        a.Handle(Me, new TransportCommand(TransportCommand.Count, Value: 0));
        Run(a, 60, () => a.CartsInUse(Team) == 0);
        Assert.Equal(carts, a.Village.Count(Team, Cart), "no carriers: all in the stock");
    }

    static void Workshop()
    {
        var a = Setup(tech: false, porters: 2);
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["craft"] = JobRules.VeryHigh, ["transport"] = JobRules.VeryHigh });
        a.Village.Add(Team, Wood, 200);
        a.Village.Add(Team, Planks, 200);
        a.Village.Add(Team, "item.stone", 200);
        var shop = Add(a, ToolMakingRules.Toolmaker, 12, 0);
        for (int i = 0; i < 4; i++) a.SpawnWorker(Team, 6, -6 - i * 2);
        Run(a, 120);
        Assert.True(Carts(a) == 0 && GameAuthority.StoredCount(shop, Planks) == 0, "before the research: no cart, no planks brought");
        Learn(a);
        Run(a, 600, () => a.CartsInUse(Team) >= 1 && Carts(a) >= 3);
        Assert.True(a.CartsInUse(Team) >= 1 && Carts(a) == 3, $"one per carrier and a spare ({a.CartsInUse(Team)} used, {Carts(a)} in all)");
        Run(a, 120);
        Assert.Equal(3, Carts(a), "then it stops");
        Assert.True(a.Village.Count(Team, Planks) >= 200 - 4 * 10, "planks only for carts");
    }

    static void SaveLoad()
    {
        var a = Setup();
        var u = Porter(a);
        (u.Cart, u.Carry, u.CarryCount) = (true, Wood, 75);
        a.Village.Add(Team, Cart, 2);
        string folder = Program.NewTempFolder("handcart45");
        a.Units.Save(folder);
        a.Village.Save(folder);
        var units = new UnitStore();
        units.Load(folder);
        var village = new VillageStore();
        village.Load(folder);
        Assert.True(units.Get(u.Id) is { Cart: true, CarryCount: 75, Carry: Wood }, "unit with cart and load");
        Assert.Equal(2, village.Count(Team, Cart), "stock");
        var copy = new Unit();
        copy.CopyFrom(u);
        Assert.True(copy.Cart && u.Clone().Cart, "CopyFrom and Clone");
        Assert.True(!JsonSerializer.Serialize(new Unit()).Contains("Cart\"", StringComparison.Ordinal), "nothing in the JSON without a cart");
    }
}
