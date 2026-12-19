using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.CoreTests;

/// <summary>0.34 conquest: bandit camps with hit points (ram and soldiers destroy them for good, loot, no new camp there),
/// NPC settlements besieged only at war (rams break their buildings; at 0 the settlement surrenders: unterworfen, no
/// raids, trade, tribute), German refusals, sync (events, interest scope, mirror), mending, saves and old worlds.</summary>
public static class ConquestTests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;
    const int Seed = 1234;

    public static void Register(Action<string, Action> add)
    {
        add("conquest 0.34: target ids, camp stages and loot, tributes, the camp spawn rule after a destruction", Rules);
        add("conquest 0.34: ram and soldiers destroy a bandit camp: blows, the bandits flee, loot, ruin; no new orders on it", CampSiege);
        add("conquest 0.34: soldiers alone beat a camp at half their blow; camps mend after a quiet while", TroopsAndMending);
        add("conquest 0.34: settlement siege only at war (refusals), the ram breaks building after building, the settlement surrenders", SettlementSiege);
        add("castle45: a Katapult throws at a bandit camp and, at war only, at a settlement's houses, both from afar", StoneSiege);
        add("conquest 0.34: a subjugated settlement: no raids, trade like friends, tribute every 5 ticks, war again ends it", Subjugated);
        add("conquest 0.34: events: hit scoped to the region, the mirror follows, snapshot holds the camps", Sync);
        add("conquest 0.34: factions.json with camps and damage: sync = capture, round trip; old saves get camps from their bandits", Saves);
    }

    // ---------------------------------------------------------------- fixtures

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public IEnumerable<T> Of<T>() => Events.Select(x => x.Event).OfType<T>();
        public string LastNotice => Events.Select(x => x.Event).OfType<NoticeEvent>().LastOrDefault()?.Text;
        public IEnumerable<string> Notices => Of<NoticeEvent>().Select(n => n.Text);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static void LoadData()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        CaveDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "caves.json")));
        FactionDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "factions.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
    }

    sealed class W
    {
        public GameAuthority A;
        public Sink S;
        public readonly List<string> Log = new();
    }

    /// <summary>Flat world: town centre at (0, 0), the hero beside it, stock for upkeep.</summary>
    static W Flat()
    {
        LoadData();
        var w = new W { S = new Sink() };
        w.A = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = w.S, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false, AllowDebugCommands = true,
        };
        w.A.AddPlayer(Me, new Inventory(24), 9.5, -1);
        w.A.SetPlayerId(Me, "p1");
        w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        w.A.Village.Add(Team, VillageRules.Food, 400);
        w.A.ConquestChanged += w.Log.Add;
        w.A.MilitaryChanged += w.Log.Add;
        return w;
    }

    static WorldGenerator _gen;

    static WorldGenerator Gen()
    {
        LoadData();
        return _gen ??= new WorldGenerator(Seed, 4096, 4096);
    }

    /// <summary>A world with the generated settlements; the hero and town centre near the settlement of <paramref name="archetype"/>.</summary>
    static (W W, SettlementSite Site) WithSettlements(string archetype)
    {
        var gen = Gen();
        var w = new W { S = new Sink() };
        w.A = new GameAuthority(new WorldChanges(Seed) { Now = 1000 }, new PileStore(), new NoNodes())
        {
            Sink = w.S, Events = new EventBus(), EnemyMode = EnemyMode.Normal, EnemySpawning = false, GroundAt = gen.Height,
            Settlements = gen.Factions, FactionStates = new FactionStore(), AllowDebugCommands = true, FactionRaids = false,
        };
        w.A.Village = new VillageStore();
        var site = gen.Factions.Sites.First(s => s.Archetype == archetype);
        w.A.EnsureTownCenter(Team, site.X + 60, site.Z);
        w.A.EnsureFactionStates();
        var hall = site.Hall;
        w.A.AddPlayer(Me, new Inventory(16), hall.X, hall.Footprint.Z1 + 4);
        w.A.Village.Add(Team, VillageRules.Food, 400);
        w.A.ConquestChanged += w.Log.Add;
        w.A.MilitaryChanged += w.Log.Add;
        return (w, site);
    }

    static void Run(W w, double seconds, Func<bool> until = null, double step = 0.05)
    {
        for (double t = 0; t < seconds; t += step)
        {
            w.A.Changes.Now += step;
            w.A.Tick(step);
            if (until != null && until()) return;
        }
    }

    static double Dist(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

    static List<long> Spawn(W w, string kind, double x, double z, int n)
    {
        var before = w.A.Units.All.Select(u => u.Id).ToHashSet();
        w.A.Handle(Me, new DebugTroopsCommand("spawn", kind, x, z, n));
        return w.A.Units.All.Where(u => !before.Contains(u.Id) && u.Kind == kind).Select(u => u.Id).ToList();
    }

    // ---------------------------------------------------------------- tests

    static void Rules()
    {
        LoadData();
        long ct = ConquestRules.CampTarget(7), ht = ConquestRules.HouseTarget(3, 5);
        Assert.True(ConquestRules.IsSiegeTarget(ct) && ConquestRules.IsSiegeTarget(ht) && !ConquestRules.IsSiegeTarget(12345) && !ConquestRules.IsSiegeTarget(0), "siege ids never clash with buildings");
        Assert.True(ConquestRules.IsCampTarget(ct, out int camp) && camp == 7 && !ConquestRules.IsHouseTarget(ct, out _, out _), "camp id round trip");
        Assert.True(ConquestRules.IsHouseTarget(ht, out int site, out int index) && site == 3 && index == 5 && !ConquestRules.IsCampTarget(ht, out _), "house id round trip");
        var c = new BanditCamp { Id = 1, X = 10, Z = 10 };
        Assert.Equal(0, ConquestRules.CampStage(c), "whole");
        c.Damage = ConquestRules.CampHealth * 0.5f;
        Assert.Equal(1, ConquestRules.CampStage(c), "damaged");
        c.Damage = ConquestRules.CampHealth * 0.8f;
        Assert.Equal(2, ConquestRules.CampStage(c), "badly damaged");
        c.Destroyed = true;
        Assert.Equal(3, ConquestRules.CampStage(c), "ruin");
        Assert.True(ConquestRules.CampLoot(1, 5).SequenceEqual(ConquestRules.CampLoot(1, 5)), "loot deterministic");
        Assert.True(ConquestRules.CampLoot(1, 5).All(l => ItemDatabase.Get(l.Item) != null && l.Count > 0), "loot items exist");
        // Spawn rule: none within the spacing of a camp or ruin, none at all for an hour after a destruction.
        c.DestroyedAt = 1000;
        var camps = new List<BanditCamp> { c };
        Assert.False(ConquestRules.CampAllowed(camps, 2000, 2000, 1500), "nowhere right after a destruction");
        Assert.False(ConquestRules.CampAllowed(camps, 50, 50, 1000 + ConquestRules.CampRespawnBlock + 1), "not at the ruin");
        Assert.True(ConquestRules.CampAllowed(camps, 2000, 2000, 1000 + ConquestRules.CampRespawnBlock + 1), "far away after the block");
        var farmers = new FactionState { Archetype = "farmers", Level = 1 };
        var tribute = ConquestRules.SurrenderTribute(farmers);
        Assert.True(tribute.Any(t => t.Item == "item.gold_nugget" && t.Count == 10) && tribute.Any(t => t.Item == "item.bread" && t.Count == 8), $"surrender tribute ({ConquestRules.Text(tribute)})");
        Assert.Equal(new ItemStack("item.bread", 8), ConquestRules.TickTribute(farmers), "tribute per 5 ticks by level");
        Assert.Equal("unterworfen", FactionRules.StanceText(FactionStance.Subjugated), "German stance");
        Assert.Equal("Tribut zahlen", FactionRules.GoalText("tribute"), "German goal");
    }

    static void CampSiege()
    {
        var w = Flat();
        var a = w.A;
        a.Handle(Me, new DebugConquestCommand("camp", 40, 0, Value: 2));
        var camp = a.FactionStates.Camps.Single();
        Assert.True(w.S.Of<CampsEvent>().Any(e => e.Camps.Any(c => c.Id == camp.Id)), "a new camp goes to everybody");
        var bandits = a.Units.All.Where(u => u.Kind == CombatRules.Bandit).Select(u => u.Id).ToList();
        Assert.Equal(2, bandits.Count, "two bandits live there");
        a.Handle(Me, new DebugTroopsCommand("unlock", MilitaryRules.TechRam));
        var ram = Spawn(w, MilitaryRules.Ram, 25, 0, 1).Single();
        var men = Spawn(w, MilitaryRules.Warrior, 27, 3, 3);
        var ids = men.Append(ram).ToList();
        long target = ConquestRules.CampTarget(camp.Id);
        a.Handle(Me, new UnitOrderCommand(ids, UnitOrder.Build, camp.X, camp.Z, null, target));
        Assert.True(ids.All(id => a.Units.Get(id).Order == UnitOrder.Build && a.Units.Get(id).Target == target), "ram and Krieger take the camp as their target");
        Run(w, 200, () => camp.Destroyed);
        Assert.True(camp.Destroyed, $"the camp falls (damage {camp.Damage:0}, blows {a.CampBlows})");
        Assert.True(a.CampBlows >= 5, "several blows");
        Assert.True(bandits.All(id => a.Units.Get(id) == null), "the bandits are beaten or fled");
        Assert.True(w.S.Of<SiegeHitEvent>().Any(h => h.Id == camp.Id && h.Index == -1 && h.Broken), "the last blow says destroyed");
        Assert.True(w.S.Notices.Contains(ConquestRules.TextCampDestroyed), "German notice");
        var pile = a.Piles.All.FirstOrDefault(p => Dist(p.X, p.Z, camp.X, camp.Z) < 3);
        Assert.True(pile != null && pile.Items.Any(i => i?.Item == "item.gold_nugget"), "loot at the fire");
        Assert.True(w.Log.Any(l => l.StartsWith($"camp #{camp.Id} destroyed by team {Team}")), "logged");
        Run(w, 2);
        Assert.True(ids.All(id => a.Units.Get(id) is not { } u || u.Order != UnitOrder.Build), "the attackers stop");
        // A ruin is no target any more.
        a.Handle(Me, new UnitOrderCommand(new List<long> { ram }, UnitOrder.Build, camp.X, camp.Z, null, target));
        Assert.True(a.Units.Get(ram).Order != UnitOrder.Build && w.S.LastNotice == ConquestRules.TextCampGone, "refused: destroyed");
        Assert.True(w.Log.Any(l => l.Contains($"refused siege on camp #{camp.Id}")), "refusal logged");
        // Workers given the order do nothing with it (only soldiers besiege).
        long worker = a.SpawnWorker(Team, 20, 0);
        Assert.Equal(0, a.OrderUnits(Me, new UnitOrderCommand(new List<long> { worker }, UnitOrder.Build, camp.X, camp.Z, null, target)), "workers: no siege");
    }

    static void TroopsAndMending()
    {
        var w = Flat();
        var a = w.A;
        a.Handle(Me, new DebugConquestCommand("camp", 40, 0, Value: 0));
        var camp = a.FactionStates.Camps.Single();
        var men = Spawn(w, MilitaryRules.Warrior, 30, 0, 1);
        a.Handle(Me, new UnitOrderCommand(men, UnitOrder.Build, camp.X, camp.Z, null, ConquestRules.CampTarget(camp.Id)));
        Run(w, 40, () => a.CampBlows >= 2);
        var def = MilitaryRules.Get(MilitaryRules.Warrior);
        float blow = def.Damage * ConquestRules.TroopCampFactor;
        Assert.True(a.CampBlows >= 2 && Math.Abs(camp.Damage - a.CampBlows * blow) < 0.6f, $"half a blow each ({camp.Damage:0.0} after {a.CampBlows})");
        Assert.True(w.S.Of<UnitStrikeEvent>().Any(e => e.Unit == men[0]), "the soldier swings (UnitStrikeEvent)");
        // Mending: after the quiet while the camp regains health.
        a.Handle(Me, new UnitOrderCommand(men, UnitOrder.Move, 0, 10));
        float hurt = camp.Damage;
        Run(w, ConquestRules.MendDelay + ConquestRules.MendSeconds * 2 + 1, step: 0.5);
        Assert.True(camp.Damage < hurt, $"mended ({hurt:0} -> {camp.Damage:0})");
    }

    /// <summary>0.45: the Katapult (GameAuthority.Siege45.cs) against camps and settlements.</summary>
    static void StoneSiege()
    {
        var w = Flat();
        var a = w.A;
        a.Handle(Me, new DebugConquestCommand("camp", 40, 0, Value: 0));
        var camp = a.FactionStates.Camps.Single();
        long cat = Spawn(w, MilitaryRules.Catapult, 5, 0, 1).Single();
        a.Handle(Me, new UnitOrderCommand(new List<long> { cat }, UnitOrder.Build, camp.X, camp.Z, null, ConquestRules.CampTarget(camp.Id)));
        Run(w, 60, () => camp.Damage > 0);
        Assert.True(camp.Damage > 0 && a.StonesThrown == 1 && a.StoneHits == 1, $"the stone hurts the camp ({a.StonesThrown}, {camp.Damage})");
        Assert.True(Math.Abs(a.Units.Get(cat).X - camp.X) > 20, "from afar");
        Run(w, 300, () => camp.Destroyed);
        Assert.True(camp.Destroyed, "in the end the camp falls");
        Run(w, 2);
        Assert.True(a.Units.Get(cat).Order == UnitOrder.Idle, "then it rests");

        var (w2, site) = WithSettlements("farmers");
        a = w2.A;
        a.FactionStates.Get(site.Id).Strength = 0;
        var hall = site.Hall.Footprint;
        cat = Spawn(w2, MilitaryRules.Catapult, hall.CenterX, hall.Z1 + 14, 1).Single();
        var order = new UnitOrderCommand(new List<long> { cat }, UnitOrder.Build, hall.CenterX, hall.CenterZ, null, ConquestRules.HouseTarget(site.Id, site.Buildings.IndexOf(site.Hall)));
        a.Handle(Me, order);
        Assert.True(a.Units.Get(cat).Order != UnitOrder.Build, "no war: refused");
        a.Handle(Me, new FactionCommand(site.Id, FactionAction.War));
        a.Handle(Me, order);
        Run(w2, 60, () => a.StoneHits > 0);
        Assert.True(a.StoneHits > 0, $"at war it throws at the hall ({a.StonesThrown})");
    }

    static void SettlementSiege()
    {
        var (w, site) = WithSettlements("farmers");
        var a = w.A;
        var s = a.FactionStates.Get(site.Id);
        a.Handle(Me, new DebugTroopsCommand("unlock", MilitaryRules.TechRam));
        var hall = site.Hall.Footprint;
        var ram = Spawn(w, MilitaryRules.Ram, hall.CenterX, hall.Z1 + 6, 1).Single();
        var man = Spawn(w, MilitaryRules.Warrior, hall.CenterX + 2, hall.Z1 + 6, 1).Single();
        int hallIndex = site.Buildings.IndexOf(site.Hall);
        long target = ConquestRules.HouseTarget(site.Id, hallIndex);
        // Not at war: refused with a German notice.
        a.Handle(Me, new UnitOrderCommand(new List<long> { ram }, UnitOrder.Build, hall.CenterX, hall.CenterZ, null, target));
        Assert.True(a.Units.Get(ram).Order != UnitOrder.Build && w.S.LastNotice == ConquestRules.TextNotAtWar(site.Name), $"no war: refused ('{w.S.LastNotice}')");
        s.Strength = 0; // no guards (TownTests)
        // Soldiers without a ram cannot break houses.
        a.Handle(Me, new FactionCommand(site.Id, FactionAction.War));
        Assert.Equal(FactionStance.Hostile, FactionRules.Stance(s, Team), "war declared: hostile");
        Assert.True(w.S.Notices.Contains(ConquestRules.TextWarDeclared(site.Name)), "war notice");
        a.Handle(Me, new FactionCommand(site.Id, FactionAction.War));
        Assert.Equal(ConquestRules.TextAlreadyWar(site.Name), w.S.LastNotice, "twice: already at war");
        a.Handle(Me, new UnitOrderCommand(new List<long> { man }, UnitOrder.Build, hall.CenterX, hall.CenterZ, null, target));
        Assert.True(a.Units.Get(man).Order != UnitOrder.Build && w.S.LastNotice == ConquestRules.TextRamOnly, "only rams break houses");
        // At war the ram beats the hall.
        a.Handle(Me, new UnitOrderCommand(new List<long> { ram }, UnitOrder.Build, hall.CenterX, hall.CenterZ, null, target));
        Assert.True(a.Units.Get(ram).Order == UnitOrder.Build && a.Units.Get(ram).Target == target, "the ram besieges the hall");
        Run(w, 40, () => a.HouseBlows >= 1);
        Assert.True(a.HouseBlows >= 1 && ConquestRules.DamageOf(s, hallIndex) >= 49, $"the hall takes the blow ({ConquestRules.DamageOf(s, hallIndex):0})");
        Assert.True(w.S.Of<SiegeHitEvent>().Any(h => h.Id == site.Id && h.Index == hallIndex), "hit event");
        // A house breaks: the ram goes on by itself to the next building; with the hall the settlement falls (no guards here).
        int first = ConquestRules.StandingIndexes(site, s).First(i => site.Buildings[i].Kind == "house");
        s.Damage[first] = ConquestRules.BuildingHealth("house") - 10;
        s.Damage[hallIndex] = ConquestRules.BuildingHealth("hall") - 10;
        foreach (int i in ConquestRules.StandingIndexes(site, s).Where(i => i != hallIndex && i != first)) s.Damage[i] = ConquestRules.BuildingHealth(site.Buildings[i].Kind);
        a.Handle(Me, new UnitOrderCommand(new List<long> { ram }, UnitOrder.Build, hall.CenterX, hall.CenterZ, null, ConquestRules.HouseTarget(site.Id, first)));
        Run(w, 120, () => ConquestRules.IsSubjugated(s, Team));
        Assert.True(ConquestRules.Broken(s, site, hallIndex) && ConquestRules.Broken(s, site, first), "the ram went on to the hall");
        Assert.True(ConquestRules.IsSubjugated(s, Team) && FactionRules.Stance(s, Team) == FactionStance.Subjugated, "the settlement surrendered");
        Assert.True(a.FactionStates.Get(site.Id) != null && !s.Abandoned, "not removed");
        Assert.True(w.S.Notices.Any(n => n.StartsWith($"{site.Name} ergibt sich!")), "surrender notice");
        Assert.True(a.Village.Count(Team, "item.gold_nugget") >= 5 && a.Village.Count(Team, "item.bread") >= 1, $"tribute at once (gold {a.Village.Count(Team, "item.gold_nugget")}, bread {a.Village.Count(Team, "item.bread")})");
        Assert.True(w.S.Of<FactionStateEvent>().Any(e => e.State.Id == site.Id && e.State.Subjugated?.ContainsKey(Team) == true), "everybody hears it");
        Run(w, 4);
        Assert.True(a.Units.Get(ram).Order != UnitOrder.Build, "the ram stops");
        a.Handle(Me, new UnitOrderCommand(new List<long> { ram }, UnitOrder.Build, hall.CenterX, hall.CenterZ, null, target));
        Assert.Equal(ConquestRules.TextSubjugated(site.Name), w.S.LastNotice, "subjugated: no siege");
    }

    static void Subjugated()
    {
        var (w, site) = WithSettlements("raiders");
        var a = w.A;
        var s = a.FactionStates.Get(site.Id);
        Assert.Equal(FactionStance.Hostile, FactionRules.Stance(s, Team), "the Grauwolf-Clan is hostile from the start (no declaration needed)");
        a.Handle(Me, new DebugTroopsCommand("unlock", MilitaryRules.TechRam));
        var hall = site.Hall.Footprint;
        var ram = Spawn(w, MilitaryRules.Ram, hall.CenterX, hall.Z1 + 6, 1).Single();
        a.Handle(Me, new DebugConquestCommand("weaken", hall.CenterX, hall.CenterZ, site.Id, 40));
        int keep = ConquestRules.NearestStanding(site, s, hall.CenterX, hall.CenterZ);
        Assert.True(keep >= 0 && ConquestRules.StandingIndexes(site, s).Count(i => !ConquestRules.Broken(s, site, i)) == 1, "debug: one building left");
        a.Handle(Me, new UnitOrderCommand(new List<long> { ram }, UnitOrder.Build, hall.CenterX, hall.CenterZ, null, ConquestRules.HouseTarget(site.Id, keep)));
        Run(w, 60, () => ConquestRules.IsSubjugated(s, Team));
        Assert.True(ConquestRules.IsSubjugated(s, Team), "surrendered");
        Assert.Equal("tribute", s.Goal, "goal: Tribut zahlen");
        Assert.Equal(0.0, s.Strength, "no strength left");
        // No raids on the team, trade possible (also offers that are not tributes), friendly bonus.
        s.Strength = 100;
        Assert.False(FactionRules.WantsRaid(s, Team, 1e9, 0), "no raids on a subjugated team");
        var arch = FactionDatabase.Archetype("raiders");
        Assert.True(FactionRules.TradeRefusal(s, 0, Team) == null, "trade possible");
        Assert.True(FactionRules.GetCount(arch.Offers[0], FactionRules.Stance(s, Team)) > arch.Offers[0].GetCount, "trades like a friend");
        // Tribute every 5 strategy ticks.
        var t = ConquestRules.TickTribute(s).Value;
        int before = a.Village.Count(Team, t.Item);
        Run(w, FactionDatabase.Data.TickSeconds * ConquestRules.TributeEveryTicks + 2, step: 1.0);
        Assert.True(a.Village.Count(Team, t.Item) > before, $"tribute paid ({before} -> {a.Village.Count(Team, t.Item)} {t.Item})");
        Assert.True(w.S.Notices.Any(n => n.StartsWith($"Tribut von {site.Name}")), "tribute notice");
        Assert.Equal("tribute", s.Goal, "the strategy tick keeps the goal");
        // War again ends the surrender.
        a.Handle(Me, new FactionCommand(site.Id, FactionAction.War));
        Assert.False(ConquestRules.IsSubjugated(s, Team), "war again: free");
        Assert.Equal(FactionStance.Hostile, FactionRules.Stance(s, Team), "hostile again");
    }

    static void Sync()
    {
        var w = Flat();
        var a = w.A;
        a.Handle(Me, new DebugConquestCommand("camp", 40, 0, Value: 0));
        var camp = a.FactionStates.Camps.Single();
        a.Handle(Me, new DebugConquestCommand("camp-damage", Id: camp.Id, Value: 300));
        var hit = w.S.Of<SiegeHitEvent>().Last();
        Assert.True(hit.Id == camp.Id && Math.Abs(hit.Left - 600) < 0.5f && !hit.Broken, "hit event: health left");
        var scope = a.ScopeOf(hit);
        Assert.True(!scope.Global && scope.Region.Equals(NetInterest.RegionOf(camp.X, camp.Z)), "only to the interest areas holding the camp");
        Assert.True(a.ScopeOf(w.S.Of<CampsEvent>().Last()).Global, "camp state changes go to everybody");
        // A guest's mirror: snapshot, then the hit and the destruction.
        var mirror = new ClientMirror(new WorldChanges(5), new PileStore(), new Inventory(8), 2, _ => { });
        mirror.ApplySnapshot(a.Snapshot());
        Assert.True(mirror.Factions.Camps.Count == 1 && Math.Abs(mirror.Factions.Camps[0].Damage - 300) < 0.5f, "snapshot holds the camp and its damage");
        int changes = 0;
        mirror.Factions.CampChanged += _ => changes++;
        int n0 = w.S.Events.Count;
        a.Handle(Me, new DebugConquestCommand("camp-damage", Id: camp.Id, Value: 700));
        foreach (var (_, e) in w.S.Events.Skip(n0)) mirror.Deliver(e);
        var mc = mirror.Factions.Camp(camp.Id);
        Assert.True(mc.Destroyed && changes > 0, "the mirror sees the ruin");
    }

    static void Saves()
    {
        var (w, site) = WithSettlements("farmers");
        var a = w.A;
        a.Handle(Me, new DebugConquestCommand("camp", site.X + 300, site.Z, Value: 0));
        var camp = a.FactionStates.Camps.Single();
        a.Handle(Me, new DebugConquestCommand("camp-damage", Id: camp.Id, Value: 120));
        var s = a.FactionStates.Get(site.Id);
        s.Damage = new Dictionary<int, float> { [0] = 77 };
        s.Subjugated = new Dictionary<int, double> { [Team] = 900 };
        string sa = Program.NewTempFolder("conquest_sync"), sb = Program.NewTempFolder("conquest_capture");
        a.FactionStates.Save(sa);
        var batch = new SaveBatch(sb);
        batch.Add(a.FactionStates.CaptureSave(sb));
        Assert.True(SaveWriter.Run(batch).Ok, "capture written");
        Assert.True(File.ReadAllBytes(Path.Combine(sa, FactionStore.FileName)).SequenceEqual(File.ReadAllBytes(Path.Combine(sb, FactionStore.FileName))), "factions.json: same bytes");
        var back = new FactionStore();
        back.Load(sa);
        var bc = back.Camp(camp.Id);
        Assert.True(bc != null && Math.Abs(bc.Damage - 120) < 0.01f && !bc.Destroyed, "camp round trip");
        var bs = back.Get(site.Id);
        Assert.True(bs.Damage[0] == 77 && ConquestRules.IsSubjugated(bs, Team), "damage and surrender round trip");
    }
}
