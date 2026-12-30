using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.CoreTests;

/// <summary>0.53: soldiers clear caves: chance, losses, the whole trip with the chest, orders on the way, saving.</summary>
public static class CaveRaids53Tests
{
    const int Me = NetConst.HostNetId, Guest = 7;

    public static void Register(Action<string, Action> add)
    {
        add("caveraid53: more, stronger and healthier soldiers raise the chance, higher levels lower it", Chances);
        add("caveraid53: at 70 % about 40-50 % fall, survivors are wounded, the rolls match the shown numbers", Losses);
        add("caveraid53: victory: squad goes in, clears the cave, carries the chest home, a hero of the clan opens it", Victory);
        add("caveraid53: defeat: the cave stays, survivors come back wounded; nobody left frees the places in the village", Defeat);
        add("caveraid53: heroes stay outside, refusals, another order ends the trip, the chest changes hands", Orders);
        add("caveraid53: squads, soldiers inside and chests survive saving; clans merge", Saving);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent E)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public T Last<T>(int to) where T : GameEvent => Events.Where(e => e.To == to).Select(e => e.E).OfType<T>().LastOrDefault();
    }

    /// <summary>Dice that always fall on one number (0 = every chance comes true, near 1 = none).</summary>
    sealed class Fixed : Random
    {
        readonly double[] _values;
        int _at;
        public Fixed(params double[] values) => _values = values;
        protected override double Sample() => _values[Math.Min(_at++, _values.Length - 1)];
        public override double NextDouble() => Sample();
    }

    static string Read(string file) => File.ReadAllText(Path.Combine(Program.DataFolder, file));

    sealed class World
    {
        public GameAuthority A;
        public Sink S;
        public WorldChanges Changes;
        public CaveSite Site;
        public Building Tc;
        public int Team;
        public List<Unit> Squad = new();
        public List<long> Ids => Squad.Select(u => u.Id).ToList();

        public void Run(double seconds, Func<bool> until = null)
        {
            for (double t = 0; t < seconds; t += 0.05)
            {
                Changes.Now += 0.05;
                A.Tick(0.05);
                if (until?.Invoke() == true) return;
            }
        }
    }

    static WorldGenerator _gen;

    /// <summary>A flat world around the first cave: the squad 15 m in front of the mouth, the town centre 40 m away.</summary>
    static World Setup(int soldiers = 10, string kind = MilitaryRules.Warrior)
    {
        ItemDatabase.LoadFromJson(Read("items.json"));
        EnemyDatabase.LoadFromJson(Read("enemies.json"));
        CaveDatabase.LoadFromJson(Read("caves.json"));
        BuildingDatabase.LoadFromJson(Read("buildings.json"));
        TroopDatabase.LoadFromJson(Read("troops.json"));
        CaveRaidRules.HeroEntersForTest = null;
        _gen ??= new WorldGenerator(1234, 10000, 10000);
        var w = new World { S = new Sink(), Changes = new WorldChanges(1234) { Now = 1000 }, Site = _gen.Caves.Open.OrderBy(s => s.Level).First() };
        w.A = new GameAuthority(w.Changes, new PileStore(), new NoNodes())
        {
            Sink = w.S, Events = new EventBus(), EnemyMode = EnemyMode.Normal, EnemySpawning = false, GroundAt = (x, z) => 20f, Caves = _gen.Caves,
            AllowDebugCommands = true, Village = new VillageStore(),
        };
        var (x, z) = w.Site.OutsidePos;
        var (fx, fz) = w.Site.FrontDir;
        w.A.AddPlayer(Me, new Inventory(24), x + fx * 6, z + fz * 6);
        w.A.SetPlayerId(Me, "p1");
        w.Team = w.A.TeamOf(Me);
        w.Tc = w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = (int)(x + fx * 40), Z = (int)(z + fz * 40), Team = w.Team });
        w.A.FindCave(w.Team, w.Site.Id);
        for (int i = 0; i < soldiers; i++)
        {
            var (ox, oz) = UnitRules.FormationOffset(i, soldiers);
            w.Squad.Add(w.A.SpawnSoldier(w.Team, kind, x + fx * 15 + ox, z + fz * 15 + oz));
        }
        return w;
    }

    static CaveFighter Fighter(string kind, double share = 1)
    {
        var d = MilitaryRules.Get(kind);
        return new CaveFighter(d.Health * share, d.Health, d.Damage, d.AttackSeconds, d.Armour);
    }

    static List<CaveFighter> Many(int n, string kind = MilitaryRules.Warrior, double share = 1) => Enumerable.Range(0, n).Select(_ => Fighter(kind, share)).ToList();

    static void Chances()
    {
        var w = Setup(0);
        var foes = CaveRaidRules.Foes(w.Site, null, EnemyMode.Normal);
        Assert.True(foes.Strength > 0 && foes.Count == w.Site.Monsters.Count(), "every monster counts");
        double last = 0;
        for (int n = 1; n <= 12; n++)
        {
            double c = CaveRaidRules.Chance(Many(n), foes);
            Assert.True(c > last, $"{n} warriors: {c:0.00} > {last:0.00}");
            last = c;
        }
        double three = CaveRaidRules.Chance(Many(3), foes), eight = CaveRaidRules.Chance(Many(8), foes);
        Assert.True(three is > 0.15 and < 0.55 && eight is > 0.65 and < 0.95, $"easiest cave: 3 warriors {three:0.00}, 8 warriors {eight:0.00}");
        Assert.True(CaveRaidRules.Chance(Many(5, MilitaryRules.Knight), foes) > CaveRaidRules.Chance(Many(5), foes) + 0.05, "knights beat warriors");
        Assert.True(CaveRaidRules.Chance(Many(5, share: 0.4), foes) < CaveRaidRules.Chance(Many(5), foes) - 0.1, "wounded soldiers are worth less");
        var hard = _gen.Caves.Open.OrderByDescending(s => s.Level).First();
        Assert.True(hard.Level > w.Site.Level && CaveRaidRules.Chance(Many(8), CaveRaidRules.Foes(hard, null, EnemyMode.Normal)) < eight - 0.1, "a harder cave");
        var half = new CaveState { Killed = w.Site.Monsters.Take(8).Select(m => m.Index).ToList() };
        Assert.True(CaveRaidRules.Foes(w.Site, half, EnemyMode.Normal).Strength < foes.Strength, "slain monsters do not count");
        Assert.Equal(1.0, CaveRaidRules.Chance(Many(1), CaveRaidRules.Foes(w.Site, null, EnemyMode.Off)), "without enemies always won");
        Assert.Equal(0.0, CaveRaidRules.Chance(Many(0), foes), "nobody wins nothing");
    }

    static void Losses()
    {
        Setup(0);
        // Foes exactly so strong that ten warriors have 70 %.
        var squad = Many(10);
        var foes = new CaveFoes(CaveRaidRules.Strength(squad, 6) * 3 / 7, 6, 15);
        double chance = CaveRaidRules.Chance(squad, foes);
        Assert.True(Math.Abs(chance - 0.7) < 1e-6, $"70 % ({chance})");
        var (won, lost) = CaveRaidRules.Returning(squad, foes, chance);
        double fall = 1 - (chance * won + (1 - chance) * lost) / 10;
        Assert.True(fall is >= 0.4 and <= 0.5, $"{fall:0.00} fall, more than 30 %");
        Assert.True(won > lost, "a victory costs less than a defeat");
        double before = 1;
        foreach (double share in new[] { 0.2, 0.5, 0.7, 0.9 })
        {
            double risk = CaveRaidRules.Risks(squad, foes, share, true)[0];
            Assert.True(risk < before && risk > 0, $"chance {share}: risk {risk:0.00}");
            Assert.True(0.9 * Math.Pow(1 - share, 0.56) > 1 - share || share < 0.25, "the risk is higher than 100 % minus the chance");
            before = risk;
        }
        var mixed = new List<CaveFighter> { Fighter(MilitaryRules.Knight), Fighter(MilitaryRules.Archer), Fighter(MilitaryRules.Knight, 0.3) };
        var risks = CaveRaidRules.Risks(mixed, foes, 0.7, true);
        Assert.True(risks[0] < risks[1] && risks[0] < risks[2], "tough and healthy ones fall less often");
        // Many fights: as often won and as many back as the window says; everybody wounded.
        var rng = new Random(5);
        int wins = 0, backWon = 0, backLost = 0;
        const int fights = 4000;
        for (int i = 0; i < fights; i++)
        {
            var r = CaveRaidRules.Roll(rng, squad, foes);
            int back = r.Fell.Count(f => !f);
            if (r.Won) (wins, backWon) = (wins + 1, backWon + back);
            else backLost += back;
            Assert.True(!r.Won || back > 0, "a victory leaves somebody for the chest");
            Assert.True(r.HealthLeft.All(h => h is >= 0.15 and <= 0.55), "wounded");
        }
        Assert.True(Math.Abs(wins / (double)fights - 0.7) < 0.03, $"won {wins / (double)fights:0.000}");
        Assert.True(Math.Abs(backWon / (double)wins - won) < 0.2 && Math.Abs(backLost / (double)(fights - wins) - lost) < 0.2, $"back {backWon / (double)wins:0.0}/{won:0.0} and {backLost / (double)(fights - wins):0.0}/{lost:0.0}");
    }

    static void Victory()
    {
        var w = Setup();
        w.A.Handle(Me, new CaveRaidCommand("odds", w.Site.Id, w.Ids));
        var odds = w.S.Last<CaveRaidOddsEvent>(Me);
        Assert.True(odds is { Count: 10, Problem: null } && odds.Chance is > 0.5 and < 1 && odds.BackWon > odds.BackLost, $"{odds}");
        int people = w.A.WorkerCount(w.Team);
        w.A.CaveRaidDice = new Fixed(0, 0.99); // won, nobody falls
        w.A.Handle(Me, new CaveRaidCommand("start", w.Site.Id, w.Ids));
        var raids = w.A.CaveStates.Raids;
        Assert.Equal(1, raids.Raids.Count, "a squad");
        w.Run(60, () => raids.Raids[0].Phase == CaveRaidPhase.Inside);
        Assert.True(raids.Raids[0].Phase == CaveRaidPhase.Inside && raids.Raids[0].Crew.Count == 10, "all ten went in");
        Assert.True(w.Ids.All(id => w.A.Units.Get(id) == null) && w.A.WorkerCount(w.Team) == people && w.A.SoldierCount(w.Team) == 10, "out of sight, but they keep their places");
        Assert.True(w.S.Last<CaveRaidsEvent>(Me).Raids.Single() is { Phase: CaveRaidPhase.Inside, Count: 10 }, "the clan is told");
        w.A.Handle(Me, new CaveRaidCommand("odds", w.Site.Id, new List<long>()));
        Assert.Equal(CaveRaidRules.TextBusy, w.S.Last<CaveRaidOddsEvent>(Me).Problem, "one squad at a time");
        w.Run(CaveRaidRules.SecondsInside(w.Site.Level) + 1, () => raids.Raids.Count == 0 || raids.Raids[0].Phase == CaveRaidPhase.Home);
        var state = w.A.CaveStates.Get(w.Site.Id);
        Assert.True(state.Cleared && state.Looted && state.Chest.Count == 0, "cleared, the chest is out");
        var chest = raids.Chests.Single();
        Assert.True(chest.Items.Count > 0 && w.Ids.Contains(chest.Carrier), "somebody carries it");
        Assert.True(w.Ids.All(id => w.A.Units.Get(id) is { } u && CombatRules.Fraction(u) is > 0.05f and < 0.6f && u.Xp > 0), "all back, wounded, experienced");
        w.A.Handle(Me, new CaveRaidCommand("open", Chest: chest.Id));
        Assert.True(raids.Chests.Count == 1, "not while it is carried");
        w.Run(90, () => chest.Carrier == 0);
        double toTown = w.Tc.GetFootprint().DistanceTo(chest.X, chest.Z);
        Assert.True(chest.Carrier == 0 && toTown < 9, $"it stands at the town centre ({toTown:0.0} m)");
        w.Run(20, () => raids.Raids.Count == 0);
        Assert.Equal(0, raids.Raids.Count, "the trip is over");
        w.A.Handle(Me, new CaveRaidCommand("open", Chest: chest.Id));
        Assert.True(raids.Chests.Count == 1 && w.S.Last<NoticeEvent>(Me).Text == GameAuthority.TextTooFar, "the hero has to come");
        w.A.UpdatePosition(Me, chest.X + 1, chest.Z, false);
        var want = chest.Items.ToList();
        w.A.Handle(Me, new CaveRaidCommand("open", Chest: chest.Id));
        var inv = w.A.InventoryOf49(Me);
        Assert.True(raids.Chests.Count == 0 && want.All(s => inv.Count(s.Item) >= s.Count), "the treasure is his");
        // They heal by and by.
        var hurt = w.A.Units.Get(w.Ids[0]);
        float before = CombatRules.Health(hurt);
        w.Run(40);
        Assert.True(CombatRules.Health(hurt) > before, "he recovers");
    }

    static void Defeat()
    {
        var w = Setup(4);
        // Lost; the first two fall, the others live.
        w.A.CaveRaidDice = new Fixed(0.999, 0, 0, 0.99, 0.99, 0.5);
        w.A.Handle(Me, new CaveRaidCommand("start", w.Site.Id, w.Ids));
        string ended = null;
        w.A.CaveRaidChanged += (op, _, n) => ended = op is "won" or "lost" ? $"{op} {n}" : ended;
        w.Run(120, () => ended != null);
        Assert.Equal("lost 2", ended, "two come back");
        Assert.True(w.A.CaveStates.Get(w.Site.Id) is { Cleared: false } && w.A.CaveStates.Raids.Chests.Count == 0, "the cave stays, no chest");
        Assert.True(w.A.SoldierCount(w.Team) == 2 && w.Squad.Count(u => w.A.Units.Get(u.Id) is { } b && CombatRules.Fraction(b) < 0.6f) == 2, "two wounded");
        w.Run(60, () => w.A.CaveStates.Raids.Raids.Count == 0);
        Assert.Equal(0, w.A.CaveStates.Raids.Raids.Count, "they are home");
        // Nobody left.
        w = Setup(2);
        w.A.CaveRaidDice = new Fixed(0.999, 0);
        ended = null;
        w.A.CaveRaidChanged += (op, _, n) => ended = op is "won" or "lost" ? $"{op} {n}" : ended;
        w.A.Handle(Me, new CaveRaidCommand("start", w.Site.Id, w.Ids));
        w.Run(120, () => ended != null);
        Assert.True(ended == "lost 0" && w.A.SoldierCount(w.Team) == 0 && w.A.CaveStates.Raids.Raids.Count == 0, $"{ended}: all fell");
    }

    static void Orders()
    {
        var w = Setup(3);
        w.A.UpdatePosition(Me, w.Site.EntranceX, w.Site.EntranceZ, false);
        w.A.Handle(Me, new CaveCommand(w.Site.Id, CaveAction.Enter));
        w.Run(5);
        Assert.True(w.A.CaveOf(Me) < 0 && w.S.Last<NoticeEvent>(Me).Text == CaveRaidRules.TextHeroStays && w.A.CaveGateTrips == 0, "the hero stays outside, also when he waits in the mouth");
        var ram = w.A.SpawnSoldier(w.Team, MilitaryRules.Ram, w.Squad[0].X + 3, w.Squad[0].Z);
        w.A.Handle(Me, new CaveRaidCommand("start", w.Site.Id, new List<long> { ram.Id }));
        Assert.True(w.S.Last<NoticeEvent>(Me).Text == CaveRaidRules.TextSiege && w.A.CaveStates.Raids.Raids.Count == 0, "no siege engine");
        var unknown = w.A.Caves.Open.First(s => !w.A.CaveStates.Finds.Has(w.Team, s.Id));
        w.A.Handle(Me, new CaveRaidCommand("start", unknown.Id, w.Ids));
        Assert.Equal(CaveRaidRules.TextUnknown, w.S.Last<NoticeEvent>(Me).Text, "an unknown cave");
        // A stranger can neither send them nor open the chest.
        w.A.AddPlayer(Guest, new Inventory(24), w.Site.EntranceX + 5, w.Site.EntranceZ);
        w.A.SetPlayerId(Guest, "p2");
        w.A.Handle(Guest, new DiplomacyCommand("found", Name: "Erlenbund"));
        w.A.FindCave(w.A.TeamOf(Guest), w.Site.Id);
        w.A.Handle(Guest, new CaveRaidCommand("start", w.Site.Id, w.Ids));
        Assert.Equal(0, w.A.CaveStates.Raids.Raids.Count, "foreign soldiers do not obey");
        // Stop on the way there.
        w.A.Handle(Me, new CaveRaidCommand("start", w.Site.Id, w.Ids));
        w.A.Handle(Me, new TroopCommand(w.Ids, "stop"));
        Assert.Equal(0, w.A.CaveStates.Raids.Raids.Count, "another order ends the trip");
        w.A.Handle(Me, new CaveRaidCommand("start", w.Site.Id, w.Ids));
        w.A.Handle(Me, new UnitOrderCommand(w.Ids, UnitOrder.Move, w.Squad[0].X + 5, w.Squad[0].Z, Queue: true));
        Assert.Equal(0, w.A.CaveStates.Raids.Raids.Count, "an appended order too");
        // On the way home the carrier is ordered away: the next one takes the chest; then the others: it stands there.
        w.A.CaveRaidDice = new Fixed(0, 0.99);
        w.A.Handle(Me, new CaveRaidCommand("start", w.Site.Id, w.Ids));
        var raids = w.A.CaveStates.Raids;
        w.Run(150, () => raids.Chests.Count > 0);
        var chest = raids.Chests.Single();
        long first = chest.Carrier;
        w.A.Handle(Me, new TroopCommand(new List<long> { first }, "stop"));
        Assert.True(chest.Carrier != 0 && chest.Carrier != first, "a comrade takes over");
        w.A.Handle(Me, new TroopCommand(w.Ids, "stop"));
        Assert.True(chest.Carrier == 0 && raids.Raids.Count == 0, "nobody left: it stands on the ground");
        w.A.UpdatePosition(Guest, chest.X, chest.Z, false);
        w.A.Handle(Guest, new CaveRaidCommand("open", Chest: chest.Id));
        Assert.True(raids.Chests.Count == 1 && w.S.Last<NoticeEvent>(Guest).Text == CaveRaidRules.TextNotYourChest, "not his");
    }

    static void Saving()
    {
        var w = Setup(5);
        w.A.Handle(Me, new CaveRaidCommand("start", w.Site.Id, w.Ids));
        w.Run(60, () => w.A.CaveStates.Raids.Raids[0].Phase == CaveRaidPhase.Inside);
        w.A.CaveStates.Raids.Chests.Add(new CaveChest { Id = 9, Team = w.Team, Cave = w.Site.Id, X = 1, Z = 2, Items = { new ItemStack("item.gold_nugget", 3) } });
        string folder = Path.Combine(Path.GetTempPath(), "gw_raid53_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        try
        {
            w.A.CaveStates.Save(folder);
            Assert.True(w.A.CaveStates.LastError == null, $"saved ({w.A.CaveStates.LastError})");
            var back = new CaveStore();
            back.Load(folder);
            var r = back.Raids.Raids.Single();
            Assert.True(r.Phase == CaveRaidPhase.Inside && r.Crew.Count == 5 && r.Left > 0 && r.Cave == w.Site.Id && r.Crew.All(u => u.Kind == MilitaryRules.Warrior), "the squad inside");
            Assert.True(back.Raids.Chests.Single() is { Id: 9 } c && c.Items.Single().Count == 3, "the chest");
            Assert.Equal(w.Ids.Max(), back.Raids.MaxUnitId, "their ids stay taken");
            Assert.Equal(10, back.Raids.NextId, "new numbers");
            back.Raids.Merge(w.Team, 42);
            Assert.True(back.Raids.Raids[0].Team == 42 && back.Raids.Raids[0].Crew.All(u => u.Team == 42) && back.Raids.Chests[0].Team == 42, "a clan took over");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
