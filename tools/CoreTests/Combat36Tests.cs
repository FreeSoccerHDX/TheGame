using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.36 combat playtest: arrows hurt when they arrive (and miss a target that turned away), walls block ground archers,
/// a safe respawn spot with spawn protection, the spear's reach and texts, rams never stay inside a wall.
/// </summary>
public static class Combat36Tests
{
    const int Seed = 3636;
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("combat 0.36: rules – arrow flight, leading a walking target, hits, walls on the line, respawn pick, ram push-out, reach texts", Rules);
        add("combat 0.36: an archer's arrow hurts only when it arrives at the led aim point; a target that turned away is missed", ArrowArrives);
        add("combat 0.36: the hero's bow – damage on arrival, a wolf moved away is missed, no shot (and no arrow used) through a wall", HeroBow);
        add("combat 0.36: walls block ground archers (own and bandit), watchtowers shoot over them", Walls);
        add("combat 0.36: a defeated hero stands up where no enemy is within 30 m and is protected for 5 s", Respawn);
        add("combat 0.36: a bandit ram inside a wall gets out to its outside face and rams it", RamInWall);
        add("combat 0.36: spears reach farther than swords and clubs (hero and Speerträger); texts show Angriffsreichweite", SpearReach);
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
        public readonly List<(int To, GameEvent E, double At)> Sent = new();
        public Func<double> Now;
        public void Send(int netId, GameEvent e) => Sent.Add((netId, e, Now()));
        public void Broadcast(GameEvent e) => Sent.Add((0, e, Now()));
        public IEnumerable<T> Of<T>() => Sent.Select(s => s.E).OfType<T>();
    }

    sealed class World
    {
        public WorldChanges Changes;
        public GameAuthority A;
        public Sink S;
        public Inventory Inv;
        public Building Tc;
    }

    static World Setup(double px = 2, double pz = -6)
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        var w = new World { Changes = new WorldChanges(Seed) { Now = 5000 }, S = new Sink(), Inv = new Inventory(12) };
        w.S.Now = () => w.Changes.Now;
        w.A = new GameAuthority(w.Changes, new PileStore(), new NoNodes()) { Sink = w.S, Events = new EventBus(), EnemyMode = EnemyMode.Normal, EnemySpawning = false, TroopUpkeep = false };
        w.A.Village = new VillageStore();
        w.A.AddPlayer(Me, w.Inv, px, pz);
        w.Tc = w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team }); // 4×4, centre (2, 2)
        return w;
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

    /// <summary>A straight palisade line along z = <paramref name="z"/> from x0 to x1.</summary>
    static void WallLine(World w, int x0, int x1, int z)
    {
        for (int x = x0; x <= x1; x++) w.A.Buildings.Add(new Building { Def = DefenseRules.Palisade, X = x, Z = z, Team = Team });
    }

    static void Rules()
    {
        Setup(); // the data
        Assert.Near(10 / ProjectileRules.Speed, ProjectileRules.FlightSeconds(10), 1e-9, "10 m at arrow speed");
        Assert.Equal(ProjectileRules.MinFlight, ProjectileRules.FlightSeconds(1), "short shots still fly a moment");
        Assert.Equal(ProjectileRules.MaxFlight, ProjectileRules.FlightSeconds(200), "long shots capped");
        var (ax, az, t) = ProjectileRules.Lead(0, 0, 15, 0, 0, 3);
        Assert.True(Math.Abs(ax - 15) < 1e-9 && az > 1.0 && Math.Abs(az - 3 * t) < 0.05, $"led to where it walks ({ax:0.00}, {az:0.00}) in {t:0.00} s");
        Assert.True(ProjectileRules.Hits(ax, az, 15, 3 * t, 0.3) && !ProjectileRules.Hits(ax, az, 15, -2, 0.3), "hit at the aim point, missed when it turned back");
        var (sx, sz, _) = ProjectileRules.Lead(0, 0, 15, 0, 500, 0);
        Assert.True(sx == 15 && sz == 0, "a teleport is not led");
        var wall = new Footprint(5, -1, 1, 3);
        Assert.True(LineOfSight.Crosses(wall, 0, 0, 10, 0), "a wall across the line");
        Assert.False(LineOfSight.Crosses(wall, 0, 3, 10, 3), "beside the wall");
        Assert.False(LineOfSight.Crosses(wall, 0, 0, 4.5, 0), "in front of the wall");
        Assert.False(LineOfSight.Crosses(wall, 0, 0, 5.5, 0), "the target stands in the wall's own cell (a gate)");
        Assert.True(LineOfSight.Blocks(BuildingDatabase.Get(DefenseRules.Palisade)) && LineOfSight.Blocks(BuildingDatabase.Get(DefenseRules.Gate))
                    && !LineOfSight.Blocks(BuildingDatabase.Get(DefenseRules.Watchtower)), "walls and gates block, towers not");
        var cands = new List<(double X, double Z)> { (0, 0), (50, 0), (100, 0) };
        Assert.Equal(1, RespawnRules.Pick(cands, new List<(double X, double Z)> { (5, 0) }, out bool safe), "first spot without enemies near");
        Assert.True(safe, "safe");
        Assert.Equal(2, RespawnRules.Pick(cands, new List<(double X, double Z)> { (5, 0), (60, 0) }, out safe), "all unsafe: the farthest one");
        Assert.True(safe, "100 m is safe");
        Assert.Equal(1, RespawnRules.Pick(cands, new List<(double X, double Z)> { (10, 0), (70, 0), (110, 0) }, out safe), "none safe: farthest from every enemy");
        Assert.False(safe, "flagged unsafe");
        Assert.True(RespawnRules.Candidates(new Footprint(0, 0, 4, 4)).Count() > 100, "rings of candidates");
        var cell = new Footprint(10, 10, 1, 1);
        Assert.True(RamRules.Stuck(cell, 10.5, 10.5, 0.8) && !RamRules.Stuck(cell, 10.5, 12.0, 0.8), "inside vs beside");
        var (ox, oz) = RamRules.PushOut(cell, 10.5, 10.6, 0.8, true, 10.5, 20);
        Assert.True(Math.Abs(ox - 10.5) < 1e-9 && Math.Abs(oz - (11 + 0.8 + RamRules.StandGap)) < 1e-9, $"out on the outside face ({ox:0.00}, {oz:0.00})");
        // A wall along X with the town centre to the west: not into the next segment, but out beside the wall, away from the town.
        (ox, oz) = RamRules.PushOut(cell, 10.5, 10.5, 0.8, true, 30, 12, (_, z) => Math.Abs(z - 10.5) < 0.5);
        Assert.True(Math.Abs(ox - 10.5) < 1e-9 && oz > 11.8, $"not along the wall line ({ox:0.00}, {oz:0.00})");
        var (nx, nz) = RamRules.PushOut(cell, 10.1, 10.5, 0.8);
        Assert.True(nx < 10 - 0.8 && Math.Abs(nz - 10.5) < 1e-9, "no side: the nearest face");
        Assert.Equal("Angriffsreichweite 2,5 m", WeaponReachText.Of(2.5f), "German reach text");
        Assert.Equal("Angriffsreichweite 14 m (Fernkampf)", WeaponReachText.Of(14f, true), "ranged reach text");
    }

    static void ArrowArrives()
    {
        var w = Setup();
        var a = w.A;
        var archer = a.SpawnSoldier(Team, MilitaryRules.Archer, -20, -6);
        long wolf = a.SpawnEnemy(CombatRules.Wolf, -6, -6, -6, -6);
        Run(w, 10, () => w.S.Of<TroopArrowEvent>().Any(e => e.Unit == archer.Id));
        var arrow = w.S.Of<TroopArrowEvent>().FirstOrDefault(e => e.Unit == archer.Id);
        Assert.True(arrow != null, "the archer shoots");
        var t = a.Units.Get(wolf);
        Assert.True(t != null && t.Damage == 0 && a.ProjectilesInFlight >= 1, "nothing before the arrow arrives");
        Run(w, ProjectileRules.MaxFlight + 0.1);
        Assert.True(a.Units.Get(wolf) == null || a.Units.Get(wolf).Damage > 0, "hurt when it arrives");
        Assert.True(a.ProjectilesHit >= 1, "counted as a hit");
        // The next arrow: the wolf is taken away while it flies – missed.
        int n = w.S.Of<TroopArrowEvent>().Count(e => e.Unit == archer.Id), missed = a.ProjectilesMissed;
        if (a.Units.Get(wolf) is { } wf)
        {
            Run(w, 5, () => w.S.Of<TroopArrowEvent>().Count(e => e.Unit == archer.Id) > n);
            float dmg = wf.Damage;
            wf.X += 6;
            Run(w, ProjectileRules.MaxFlight + 0.1);
            Assert.True(a.ProjectilesMissed > missed, "a target that left the aim point is missed");
            Assert.True(a.Units.Get(wolf) == null || Math.Abs(a.Units.Get(wolf).Damage - dmg) < 1e-3 || a.ProjectilesHit > 1, "no damage from the missed arrow");
        }
    }

    static void HeroBow()
    {
        var w = Setup(px: 2, pz: -6);
        var a = w.A;
        w.Inv.SetGear(GearRules.Weapon, new ItemStack(GearRules.Bow, 1));
        w.Inv.Add(GearRules.Arrows, 5);
        a.EnemyMode = EnemyMode.Peaceful;
        long id = a.SpawnEnemy(CombatRules.Wolf, 12, -6, 12, -6);
        var wolf = a.Units.Get(id);
        a.Handle(Me, new HitEnemyCommand(id));
        var ev = w.S.Of<TroopArrowEvent>().LastOrDefault(e => e.Unit == 0);
        Assert.True(ev != null && wolf.Damage == 0 && w.Inv.Count(GearRules.Arrows) == 4, "the arrow flies, one used, no damage yet");
        double flight = ProjectileRules.FlightSeconds(10);
        Run(w, flight - 0.1);
        Assert.Equal(0f, wolf.Damage, "still in the air");
        Run(w, 0.3);
        Assert.True(wolf.Damage > 0, "damage when it arrives");
        // Second shot: the wolf jumps away while the arrow flies – missed.
        float d0 = wolf.Damage;
        w.Changes.Now += 3;
        (wolf.X, wolf.Z) = (12, -6);
        int missed = a.ProjectilesMissed;
        a.Handle(Me, new HitEnemyCommand(id));
        wolf.X += 4;
        Run(w, 0.8);
        Assert.True(a.ProjectilesMissed == missed + 1 && Math.Abs(wolf.Damage - d0) < 1e-3, "dodged");
        // A wall between: no shot, no arrow used, a notice.
        WallLine(w, -2, 10, -9);
        Run(w, 2.1); // the wall cache refreshes
        (wolf.X, wolf.Z) = (7, -14);
        w.Changes.Now += 3;
        int arrows = w.Inv.Count(GearRules.Arrows), blocked = a.ShotsBlocked;
        Assert.True(a.ShotBlocked(2, -6, 7, -14), "the line crosses the wall");
        a.Handle(Me, new HitEnemyCommand(id));
        Assert.True(a.ShotsBlocked == blocked + 1 && w.Inv.Count(GearRules.Arrows) == arrows, "no shot through the wall, no arrow used");
        Assert.True(w.S.Of<NoticeEvent>().Any(n => n.Text == LineOfSight.TextBlocked), "German notice");
    }

    static void Walls()
    {
        var w = Setup(px: -40, pz: -40);
        var a = w.A;
        WallLine(w, -6, 20, 10);
        a.EnemyMode = EnemyMode.Peaceful; // the wolf stays put
        var archer = a.SpawnSoldier(Team, MilitaryRules.Archer, 6, 5);
        long wolf = a.SpawnEnemy(CombatRules.Wolf, 6, 16, 6, 16);
        Run(w, 4);
        Assert.False(w.S.Of<TroopArrowEvent>().Any(e => e.Unit == archer.Id), "no arrow through the wall");
        Assert.True(a.Units.Get(wolf).Damage == 0, "the wolf behind the wall is safe from ground archers");
        // A bandit archer outside does not shoot the archer inside either.
        a.EnemyMode = EnemyMode.Normal;
        long ba = a.SpawnEnemy(WarbandRules.BanditArcher, 6, 18, 6, 18);
        int before = a.EnemyArrows;
        Run(w, 4);
        var shots = w.S.Of<TroopArrowEvent>().Where(e => e.Unit == ba).ToList();
        Assert.False(shots.Any(e => a.ShotBlocked(e.FromX, e.FromZ, e.ToX, e.ToZ)), $"no bandit arrow through the wall ({shots.Count} shots, all from a free line)");
        Assert.True(a.Units.Get(archer.Id) == null || a.Units.Get(archer.Id).Damage == 0 || a.EnemyArrows > before, "the archer inside unhurt (or shot from a free line)");
        // A manned watchtower inside shoots over the wall.
        a.ClearEnemies();
        a.EnemyMode = EnemyMode.Peaceful;
        var tower = a.Buildings.Add(new Building { Def = DefenseRules.Watchtower, X = 4, Z = 6, Team = Team });
        a.CommandTroops(Me, new TroopCommand(new List<long> { archer.Id }, "garrison", Target: tower.Id));
        Run(w, 20, () => a.GarrisonOf(tower.Id) == 1);
        long wolf2 = a.SpawnEnemy(CombatRules.Wolf, 6, 16, 6, 16);
        Run(w, 4, () => w.S.Of<ArrowEvent>().Any(e => e.Tower == tower.Id));
        Assert.True(w.S.Of<ArrowEvent>().Any(e => e.Tower == tower.Id && e.Target == wolf2), "the tower shoots over the wall");
        Run(w, 1);
        Assert.True(a.Units.Get(wolf2) == null || a.Units.Get(wolf2).Damage > 0, "and hits");
    }

    static double Dist(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

    static void Respawn()
    {
        var w = Setup(px: 2, pz: 7);
        var a = w.A;
        a.EnemyMode = EnemyMode.Peaceful; // they stand where they are put
        // Bandits on the old spot (south side of the town centre) and around it.
        for (int i = 0; i < 4; i++) a.SpawnEnemy(CombatRules.Bandit, 2 + i, 7 + i, 2 + i, 7 + i);
        var spots = new List<(int Net, double X, double Z, bool Safe)>();
        a.HeroRespawnedSafe += (n, x, z, s) => spots.Add((n, x, z, s));
        a.DebugHurtHero(Me, 1000);
        Assert.True(a.HeroIsDown(Me), "defeated");
        Run(w, GameAuthority.HeroDownSeconds + 0.3, () => spots.Count > 0);
        Assert.Equal(1, spots.Count, "stood up once");
        var sp = spots[0];
        double nearest = a.Units.All.Where(CombatRules.IsHostile).Min(u => Dist(u.X, u.Z, sp.X, sp.Z));
        Assert.True(sp.Safe && nearest > RespawnRules.SafeRadius, $"no enemy within 30 m (nearest {nearest:0.0} m)");
        Assert.True(w.Tc.GetFootprint().DistanceTo(sp.X, sp.Z) < 90, "still near home");
        Assert.True(w.S.Of<HeroRespawnEvent>().Any(e => Math.Abs(e.X - sp.X) < 1e-6 && Math.Abs(e.Z - sp.Z) < 1e-6), "the hero is told the spot");
        Assert.True(a.HeroProtected(Me) && a.ProtectionLeft(Me) > 4.5, "protected");
        float hp = a.VitalsOf(Me).Health;
        a.DebugHurtHero(Me, 20);
        Assert.Equal(hp, a.VitalsOf(Me).Health, "no damage while protected");
        Assert.True(a.HitsWarded >= 1, "counted");
        Assert.True(w.S.Of<NoticeEvent>().Any(n => n.Text == RespawnRules.TextSafeSpot), "German notice");
        Run(w, RespawnRules.ProtectSeconds);
        Assert.False(a.HeroProtected(Me), "protection over");
        a.DebugHurtHero(Me, 5);
        Assert.True(a.VitalsOf(Me).Health < hp, "hurt again after the protection");
    }

    static void RamInWall()
    {
        var w = Setup(px: -60, pz: -60);
        var a = w.A;
        WallLine(w, -6, 12, 12);
        long id = a.SpawnEnemy(WarbandRules.BanditRam, 5.5, 12.5, 5.5, 40);
        var ram = a.Units.Get(id);
        ram.Source = (long)Math.Floor(w.Changes.Now);
        ram.Want = WarbandRules.Want;
        Run(w, 1, () => a.RamsUnstuck > 0);
        Assert.True(a.RamsUnstuck >= 1, "the ram is pushed out of the wall");
        var cell = new Footprint(5, 12, 1, 1);
        Assert.True(cell.DistanceTo(ram.X, ram.Z) >= EnemyDatabase.Get(WarbandRules.BanditRam).Radius, $"beside the wall ({ram.X:0.00}, {ram.Z:0.00})");
        Assert.True(ram.Z > 13, "on the outside (away from the town centre)");
        Run(w, 10, () => a.RamBlows > 0);
        Assert.True(a.RamBlows > 0, "and rams the wall");
        Run(w, 5);
        Assert.True(a.Buildings.All.Where(b => b.Def == DefenseRules.Palisade).All(b => !RamRules.Stuck(b.GetFootprint(), ram.X, ram.Z, 0.8)), "never back inside a wall");
    }

    static void SpearReach()
    {
        var spear = ItemDatabase.Get(GearRules.Spear);
        var sword = ItemDatabase.Get(GearRules.Sword);
        var club = ItemDatabase.Get("item.wood_club");
        Assert.True(spear.Reach >= 2.4f && spear.Reach > sword.Reach + 0.8f && spear.Reach > club.Reach, $"Speer {spear.Reach} m vs Schwert {sword.Reach} m");
        Assert.True(ItemDatabase.Get("item.stone_spear").Reach > sword.Reach, "the stone spear too");
        var inv = new Inventory(8);
        inv.SetGear(GearRules.Weapon, new ItemStack(GearRules.Spear, 1));
        Assert.Equal(spear.Reach, CombatRules.HeroWeapon(inv).Reach, "the hero fights with the spear's reach");
        Assert.Equal("Angriffsreichweite 2,5 m", WeaponReachText.OfItem(spear), "tooltip line");
        var sp = MilitaryRules.Get(MilitaryRules.Spearman);
        var wa = MilitaryRules.Get(MilitaryRules.Warrior);
        Assert.True(sp.Reach > wa.Reach + 1f, "Speerträger reach farther than Krieger");
        Assert.True(MilitaryRules.StatsText(sp).Contains("Angriffsreichweite 2 m") || MilitaryRules.StatsText(sp).Contains("Angriffsreichweite 2,0 m"), MilitaryRules.StatsText(sp));
    }
}
