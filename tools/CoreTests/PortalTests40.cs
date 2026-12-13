using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>
/// 0.40 portals: 6×3 with a walk-through gate (src/Game/PortalGate.cs), conversion of older worlds, walking in, the warm-up
/// (src/Net/GameAuthority.PortalGate.cs) and the arrival in front of the gate. Timing only by simulation ticks.
/// </summary>
public static class PortalTests40
{
    const int Me = NetConst.HostNetId, Two = 2, Foe = 3;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("portals 0.40: the first arrival place is in front of the middle of the gate at every rotation (before: 1.8 m aside), facing out", Arrival);
        add("portals 0.40: a 0.39 world – only portals grow (3×3 -> 6×3 around their centre), a blocked one moves, no room: it stays and is reported; nothing is lost, bindings stay", Convert);
        add("portals 0.40: the gate – pillars block, the passage does not; ways lead round a portal, only a walk into the gate enters, from the front", Gate);
        add("portals 0.40: walking into a bound portal starts the trip; the fee is paid at the departure; no new trip until the hero left the gate; loading inside starts nothing", WalkIn);
        add("portals 0.40: damage, walking away, a broken portal, an empty store or leaving the game end the warm-up without any cost", Cancel);
        add("portals 0.40: no Heimportal, too little in the store, a foreign portal: no trip, the own client is told once", Closed);
        add("portals 0.40: arrival – trees, buildings, water, steep ground and other heroes in front are avoided; covered front: another side; all covered: in the gate", Spots);
        add("portals 0.40: several heroes travel at once and stand side by side; everybody gets start and arrival; events cross the net", Several);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent E)> Sent = new();
        public void Send(int netId, GameEvent e) => Sent.Add((netId, e));
        public void Broadcast(GameEvent e) => Sent.Add((0, e));
        public IEnumerable<PortalGateEvent> Gates(string op) => Sent.Select(s => s.E).OfType<PortalGateEvent>().Where(g => g.Op == op);
        public IEnumerable<PortalTravelEvent> Trips => Sent.Select(s => s.E).OfType<PortalTravelEvent>();
        public string LastNotice => Sent.Select(s => s.E).OfType<NoticeEvent>().LastOrDefault()?.Text ?? "";
    }

    sealed class Trees : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static (GameAuthority A, Sink S) Setup(Func<double, double, float> ground = null)
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
        var sink = new Sink();
        var a = new GameAuthority(new WorldChanges(7) { Now = 100 }, new PileStore(), new Trees())
        {
            Sink = sink, GroundAt = ground ?? ((x, z) => 2f), EnemyMode = EnemyMode.Normal, EnemySpawning = false, AllowDebugCommands = true,
        };
        a.Village = new VillageStore();
        a.ConstructionSites = null;
        a.AddPlayer(Me, new Inventory(24), 0, 30);
        a.SetPlayerId(Me, "p1");
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -30, Z = -30, Team = Team });
        a.Village.Add(Team, "item.bread", 60);
        a.Village.Add(Team, "item.stone", 100);
        a.Village.Add(Team, "item.wood", 300);
        return (a, sink);
    }

    static Building Portal(GameAuthority a, int x, int z, int rot = 0, int team = Team) =>
        a.Buildings.Add(new Building { Def = PortalRules.Portal, X = x, Z = z, Rotation = rot, Team = team });

    static void Run(GameAuthority a, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds - 1e-9; t += 0.05)
        {
            a.Changes.Now += 0.05;
            a.Tick(0.05);
            if (until != null && until()) return;
        }
    }

    static BuildingDef Def => BuildingDatabase.Get(PortalRules.Portal);

    /// <summary>The hero stands outside, then in the middle of the gate.</summary>
    static void StepIn(GameAuthority a, Building b, int who = Me)
    {
        var (ox, oz) = PortalGateRules.At(b, Def, 0, 5);
        a.UpdatePosition(who, ox, oz, false);
        Run(a, 0.1);
        var (x, z) = PortalGateRules.Middle(b, Def);
        a.UpdatePosition(who, x, z, false);
    }

    static (double Side, double Out) Local(Building b, double x, double z)
    {
        var (mx, mz) = PortalGateRules.Middle(b, Def);
        var (dx, dz) = MineRules.Front(b.Rotation);
        return (Math.Abs((x - mx) * dz - (z - mz) * dx), (x - mx) * dx + (z - mz) * dz);
    }

    static int Stone(GameAuthority a) => a.Village.Count(Team, "item.stone");

    static void Arrival()
    {
        Setup();
        Assert.Equal((6, 3), (Def.SizeX, Def.SizeZ), "twice as wide, same depth");
        for (int r = 0; r < 4; r++)
        {
            var (a, s) = Setup();
            var from = Portal(a, 0, 0);
            var to = Portal(a, 100, 50, r);
            var (px, pz) = PortalRules.Arrival(to);
            Assert.Near(0, Local(to, px, pz).Side, 1e-6, $"rotation {r}: rule");
            from.PortalHome = to.Id;
            StepIn(a, from);
            Run(a, 4);
            Assert.True(a.TryGetPosition(Me, out double x, out double z), "hero");
            var (side, forward) = Local(to, x, z);
            Assert.True(side < 0.05 && forward > 1.5 + 0.4 && forward < 4, $"rotation {r}: {side:0.00} m beside, {forward:0.00} m before the middle");
            var t = s.Trips.Single();
            var (dx, dz) = MineRules.Front(r);
            Assert.True(t.Facing is { } f && Math.Abs(-Math.Sin(f) - dx) < 1e-3 && Math.Abs(-Math.Cos(f) - dz) < 1e-3, $"rotation {r}: looks out ({t.Facing})");
            Assert.True(t.X == x && t.Z == z, "the event names the place");
        }
    }

    static void Convert()
    {
        var (a, _) = Setup();
        var p1 = Portal(a, 0, 0);
        var p2 = Portal(a, 40, 0, 1); // turned: grows along Z
        var blocked = Portal(a, 80, 0);
        p1.PortalHome = blocked.Id;
        var walls = new[] { a.Buildings.Add(new Building { Def = "building.stone_wall", X = 79, Z = 1, Team = Team }), a.Buildings.Add(new Building { Def = "building.stone_wall", X = 83, Z = 1, Team = Team }) };
        var hut = a.Buildings.Add(new Building { Def = ForestryRules.WoodcutterHut, X = 20, Z = 20, Team = Team });
        var academy = a.Buildings.Add(new Building { Def = WarAcademyRules.WarAcademy, X = 30, Z = 30, Team = Team });
        int n = a.Buildings.All.Count();
        var r = a.ConvertBuildingSizes(BuildingSizeRules.Version039);
        Assert.True(r.Grown == 3 && r.Moved == 1 && r.Unplaced == 0, $"three portals, one moved ({r})");
        Assert.True(p1.GetFootprint() is { W: 6, D: 3, Z0: 0 } f1 && f1.Contains(1.5, 1.5) && Math.Abs(f1.CenterX - 1.5) <= 0.5, $"in place {p1.GetFootprint()}");
        Assert.True(p2.GetFootprint() is { W: 3, D: 6, X0: 40 } f2 && Math.Abs(f2.CenterZ - 1.5) <= 0.5, $"turned {p2.GetFootprint()}");
        Assert.True(blocked.GetFootprint().DistanceTo(81.5, 1.5) < 24 && walls.All(w => !blocked.GetFootprint().Overlaps(w.GetFootprint())), $"moved {blocked.GetFootprint()}");
        Assert.Equal(blocked.Id, p1.PortalHome, "the binding stays");
        Assert.True(hut.X == 20 && academy.X == 30 && a.Buildings.All.Count() == n, "0.39 sizes and everything else stay");
        Assert.Equal(0, a.ConvertBuildingSizes(BuildingSizeRules.Version).Grown, "once");
        // No room anywhere: a small island; it stays at its centre, overlapping, and is reported.
        var (b, _) = Setup((x, z) => Math.Abs(x - 1.5) < 2.2 && Math.Abs(z - 1.5) < 2.2 ? 3f : -2f);
        var lone = Portal(b, 0, 0);
        var wall = b.Buildings.Add(new Building { Def = "building.stone_wall", X = 3, Z = 1, Team = Team });
        var rb = b.ConvertBuildingSizes(BuildingSizeRules.Version039);
        Assert.True(rb.Unplaced == 1 && b.Buildings.Get(lone.Id) != null && b.Buildings.Get(wall.Id) != null && lone.GetFootprint().Contains(1.5, 1.5), $"reported, nothing removed ({rb})");
        // Older worlds: everything in one step.
        Assert.True(BuildingSizeRules.Grew(p1, Def, out var old, BuildingSizeRules.Version037) && old == (3, 3), "0.38: 3×3 too");
        Assert.Equal("vor-groesse-040", BuildingSizeRules.BackupReasonFor(BuildingSizeRules.Version039), "backup kind");
        Assert.Equal("vor-groesse-039", BuildingSizeRules.BackupReasonFor(BuildingSizeRules.Version037), "backup kind of 0.37/0.38");
        Assert.False(BuildingSizeRules.PaidOldPrices(BuildingSizeRules.Version039), "a 0.39 world paid the new prices: not marked again");
        Assert.True(BuildingSizeRules.PaidOldPrices(BuildingSizeRules.Version037), "a 0.38 world did not");
        var s = BuildingSizeRules.Section(new BuildingSizeReport(2, 1, 0, 0, 0, 0, 0), "x.zip", BuildingSizeRules.Version039);
        string text = s.Title + s.Summary + string.Join(" ", s.Details);
        Assert.True(text.Contains("0.40") && text.Contains("6×3") && !text.Contains("Kriegsakademie"), "notice: " + text);
        Assert.Equal(9, BuildingSizeRules.BalanceCells(Def), "building effort as before");
    }

    static List<NavPoint> Walk(GameAuthority a, double sx, double sz, double gx, double gz, out NavStatus status)
    {
        var w = new NavWorld { Ground = (x, z) => 2f, Natural = (x, z, r) => false, Buildings = a.Buildings, Radius = 0.35f, WaterLevel = 0, WadeDepth = 1, MaxGrade = 1 };
        var s = new NavSearch(w, sx, sz, 2f, 0, false, gx, gz, -1);
        while (!s.Step(500)) { }
        status = s.Status;
        return s.Path;
    }

    static void Gate()
    {
        for (int r = 0; r < 4; r++)
        {
            var (a, _) = Setup();
            var b = Portal(a, 0, 0, r);
            var solid = PortalGateRules.SolidParts(b, Def).ToList();
            var p = PortalGateRules.Passage(b, Def);
            Assert.True(solid.Count == 2 && solid.Sum(f => f.W * f.D) == 6 && p.W * p.D == 12 && solid.All(f => !f.Overlaps(p)), $"rotation {r}: two pillars, 4×3 free");
            var (mx, mz) = PortalGateRules.Middle(b, Def);
            Assert.True(PortalGateRules.Takes(b, Def, mx, mz), "the middle takes");
            var (ex, ez) = PortalGateRules.At(b, Def, 0, 1.4);
            Assert.True(!PortalGateRules.Takes(b, Def, ex, ez) && PortalGateRules.Inside(b, Def, ex, ez), "the threshold does not, but counts as inside");
            // From behind into the gate: round to the front.
            var (hx, hz) = PortalGateRules.At(b, Def, 0.3, -5);
            var path = Walk(a, hx, hz, mx, mz, out var st);
            Assert.Equal(NavStatus.Found, st, $"rotation {r}: a way in");
            var before = path[^2];
            Assert.True(Local(b, before.X, before.Z).Out > 1.0, $"rotation {r}: enters from the front ({before.X:0.0}, {before.Z:0.0})");
            // Past the portal: never through the gate.
            var (gx, gz) = PortalGateRules.At(b, Def, 0.3, 5);
            path = Walk(a, hx, hz, gx, gz, out st);
            Assert.True(st == NavStatus.Found && path.Count >= 3, $"rotation {r}: a way round");
            double px = hx, pz = hz;
            foreach (var q in path)
            {
                for (int k = 0; k <= 10; k++) Assert.False(p.Contains(px + (q.X - px) * k / 10, pz + (q.Z - pz) * k / 10), "not through the gate");
                (px, pz) = (q.X, q.Z);
            }
            // Out of the gate (after a trip that ended there): both sides are open.
            Walk(a, mx, mz, hx, hz, out st);
            Assert.Equal(NavStatus.Found, st, "a way out");
            b.Construction = 0f;
            Assert.True(PortalGateRules.SolidParts(b, Def).Single().Equals(b.GetFootprint()) && !PortalGateRules.Takes(b, Def, mx, mz), "a site has no gate");
            b.Construction = null;
            // A building covers the front: in from behind.
            var (cx, cz) = PortalGateRules.At(b, Def, 0, 3.1);
            foreach (int i in Enumerable.Range(-3, 6))
            {
                var (wx, wz) = PortalGateRules.At(b, Def, i + 0.5, 2.0);
                a.Buildings.Add(new Building { Def = "building.stone_wall", X = (int)Math.Floor(wx), Z = (int)Math.Floor(wz), Team = Team });
            }
            Walk(a, hx, hz, mx, mz, out st);
            Assert.Equal(NavStatus.Found, st, $"rotation {r}: front walled up, in from behind");
        }
    }

    static void WalkIn()
    {
        var (a, s) = Setup();
        var from = Portal(a, 0, 0);
        var home = Portal(a, 900, 0);
        from.PortalHome = home.Id;
        home.PortalHome = from.Id;
        int stone0 = Stone(a);
        StepIn(a, from);
        Run(a, 1.0);
        Assert.Equal(1, s.Gates("start").Count(), "one start");
        Assert.True(a.PortalJourneys == 1 && !s.Trips.Any() && Stone(a) == stone0, "warming up, nothing paid yet");
        Run(a, PortalGateRules.WarmupSeconds - 1.3);
        Assert.True(!s.Trips.Any(), "not before the warm-up is over");
        Run(a, 0.6);
        Assert.True(s.Trips.Single().To == home.Id && Stone(a) == stone0 - 10 && a.PortalJourneys == 0, "departed, fee paid once");
        a.TryGetPosition(Me, out double x, out _);
        Assert.True(x > 890, "at the Heimportal");
        // He stands before the gate: nothing happens by itself.
        Run(a, 5);
        Assert.Equal(1, s.Gates("start").Count(), "no trip back by itself");
        // Going in again travels back; a hero who arrives IN the gate must leave it first.
        StepIn(a, home);
        Run(a, 3);
        Assert.Equal(2, s.Trips.Count(), "back again");
        var (b, sb) = Setup();
        var f = Portal(b, 0, 0);
        var h = Portal(b, 100, 0);
        f.PortalHome = h.Id;
        var (mx, mz) = PortalGateRules.Middle(f, Def);
        b.AddPlayer(Two, new Inventory(4), mx, mz); // loaded or joined inside the gate
        Run(b, 4);
        Assert.Equal(0, sb.Gates("start").Count(), "standing in the gate when the game starts: no trip");
        var (ox, oz) = PortalGateRules.At(f, Def, 0, 1.6);
        b.UpdatePosition(Two, ox, oz, false);
        Run(b, 0.2);
        b.UpdatePosition(Two, mx, mz, false);
        Run(b, 0.2);
        Assert.Equal(0, sb.Gates("start").Count(), "10 cm outside is not out yet");
        StepIn(b, f, Two);
        Run(b, 0.2);
        Assert.Equal(1, sb.Gates("start").Count(), "really out and in again: the trip starts");
    }

    static void Cancel()
    {
        void Case(string name, Action<GameAuthority, Building, Building> what, string text, bool gone = false)
        {
            var (a, s) = Setup();
            var from = Portal(a, 0, 0);
            var home = Portal(a, 100, 0);
            from.PortalHome = home.Id;
            StepIn(a, from);
            Run(a, 1.5);
            Assert.Equal(1, a.PortalJourneys, name + ": warming up");
            int stone0 = Stone(a), wood0 = a.Village.Count(Team, "item.wood"), food0 = a.Village.Count(Team, VillageRules.Food);
            what(a, from, home);
            if (name == "empty") (stone0, wood0) = (Stone(a), a.Village.Count(Team, "item.wood"));
            Run(a, 3);
            Assert.True(s.Gates("cancel").Count() == 1 && !s.Trips.Any() && a.PortalJourneys == 0, $"{name}: ended ({s.Gates("cancel").Count()} cancel, {s.Trips.Count()} trips)");
            Assert.True(Stone(a) == stone0 && a.Village.Count(Team, "item.wood") == wood0 && a.Village.Count(Team, VillageRules.Food) == food0, name + ": nothing paid");
            Assert.True(text == null || s.LastNotice.Contains(text), $"{name}: notice '{s.LastNotice}'");
            if (gone) return;
            Assert.Equal(1, s.Gates("start").Count(), name + ": does not start again while he stands there");
        }
        Case("hurt", (a, f, h) => a.DebugHurtHero(Me, 5), "getroffen");
        Case("away", (a, f, h) => { var (x, z) = PortalGateRules.At(f, Def, 0, 3); a.UpdatePosition(Me, x, z, false); }, "verlassen");
        Case("target gone", (a, f, h) => a.Handle(Me, new DebugDamageBuildingCommand(h.Id, 1e6f)), "abgebrochen");
        Case("portal gone", (a, f, h) => a.Handle(Me, new DebugDamageBuildingCommand(f.Id, 1e6f)), "abgebrochen");
        Case("empty", (a, f, h) => a.Village.Take(Team, "item.stone", Stone(a)), "fehlt");
        Case("left the game", (a, f, h) => a.RemovePlayer(Me), null, gone: true);
        // Moving inside the gate is fine.
        var (b, sb) = Setup();
        var p = Portal(b, 0, 0);
        p.PortalHome = Portal(b, 100, 0).Id;
        StepIn(b, p);
        Run(b, 0.5);
        var (ix, iz) = PortalGateRules.At(p, Def, 0.8, 0.9);
        b.UpdatePosition(Me, ix, iz, false);
        Run(b, 3);
        Assert.Equal(1, sb.Trips.Count(), "a step aside in the gate does not end it");
    }

    static void Closed()
    {
        var (a, s) = Setup();
        var from = Portal(a, 0, 0);
        var home = Portal(a, 100, 0);
        StepIn(a, from);
        Run(a, 3);
        Assert.Equal(1, s.Gates("closed").Count(), "told once");
        Assert.True(s.Sent.Any(e => e.To == Me && e.E is PortalGateEvent { Op: "closed" }) && s.LastNotice == PortalGateRules.TextNoTarget, "only to him, with the hint: " + s.LastNotice);
        from.PortalHome = home.Id;
        a.Village.Take(Team, "item.stone", Stone(a));
        StepIn(a, from);
        Run(a, 3);
        Assert.True(s.Gates("closed").Count() == 2 && s.LastNotice.StartsWith("Dem Dorf fehlt"), "too little stone: " + s.LastNotice);
        a.Handle(Me, new DebugDamageBuildingCommand(home.Id, 1e6f));
        StepIn(a, from);
        Run(a, 1);
        Assert.True(s.Gates("closed").Count() == 3 && s.LastNotice.StartsWith(PortalRules.TextHomeGone), "Heimportal gone: " + s.LastNotice);
        var foreign = Portal(a, 0, 50, team: 7);
        foreign.PortalHome = from.Id;
        StepIn(a, foreign);
        Run(a, 3);
        Assert.True(!s.Gates("start").Any() && s.LastNotice == PortalRules.TextNotOwn && s.Gates("closed").Count() == 3, "another team's portal: a notice, no window");
    }

    static void Spots()
    {
        var (a, _) = Setup();
        var to = Portal(a, 100, 0);
        var wall = a.Buildings.Add(new Building { Def = "building.stone_wall", X = 102, Z = -3, Team = Team }); // before the left half
        var (x, z, rot) = a.PortalArrivalSpot(to);
        Assert.True(rot == 0 && z < 0 && wall.GetFootprint().DistanceTo(x, z) > 0.35, $"beside the wall ({x:0.0}, {z:0.0})");
        // A wall across the whole front: the next side, not the strip behind the wall.
        for (int i = 98; i < 108; i++) a.Buildings.Add(new Building { Def = "building.stone_wall", X = i, Z = -1, Team = Team });
        (x, z, rot) = a.PortalArrivalSpot(to);
        Assert.True(rot != 0 && !a.Buildings.All.Any(b => b.GetFootprint().DistanceTo(x, z) < 0.35), $"another side ({rot}: {x:0.0}, {z:0.0})");
        // Everything built up: the gate itself.
        for (int i = 94; i < 112; i++)
            for (int k = -6; k < 10; k++)
                if (!a.Buildings.All.Any(b => b.GetFootprint().Contains(i + 0.5, k + 0.5))) a.Buildings.Add(new Building { Def = "building.stone_wall", X = i, Z = k, Team = Team });
        (x, z, rot) = a.PortalArrivalSpot(to, hero: true);
        Assert.True(PortalGateRules.Takes(to, Def, x, z), $"in the gate ({x:0.0}, {z:0.0})");
        // Water before the front, a cliff on the right: to a side that is dry and level.
        var (w, _) = Setup((px, pz) => pz < 0 ? -3f : px > 106 ? 9f : 2f);
        var shore = Portal(w, 100, 0);
        (x, z, rot) = w.PortalArrivalSpot(shore);
        Assert.True(rot != 0 && z > 0 && x < 106, $"dry and level ({rot}: {x:0.0}, {z:0.0})");
        // A gentle slope is fine.
        var (g, _) = Setup((px, pz) => 2f + (float)(pz * 0.12));
        Assert.Equal(0, g.PortalArrivalSpot(Portal(g, 100, 0)).Rotation, "gentle slope: the front");
    }

    static void Several()
    {
        var (a, s) = Setup();
        a.AddPlayer(Two, new Inventory(4), 0, 30);
        a.SetPlayerId(Two, "p2");
        var from = Portal(a, 0, 0);
        var home = Portal(a, 300, 0);
        from.PortalHome = home.Id;
        a.Village.Add(Team, "item.bread", 60);
        int stone0 = Stone(a);
        StepIn(a, from);
        StepIn(a, from, Two);
        Run(a, 1);
        Assert.Equal(2, a.PortalJourneys, "both warm up");
        a.DebugHurtHero(Two, 3);
        Run(a, 3);
        Assert.True(s.Trips.Single().NetId == Me && s.Gates("cancel").Single().NetId == Two, "a hit on one does not stop the other");
        StepIn(a, from, Two);
        Run(a, 3);
        Assert.True(s.Trips.Count() == 2 && Stone(a) == stone0 - 20, "the second one follows, each pays");
        a.TryGetPosition(Me, out double x1, out double z1);
        a.TryGetPosition(Two, out double x2, out double z2);
        double d = Math.Sqrt((x1 - x2) * (x1 - x2) + (z1 - z2) * (z1 - z2));
        Assert.True(d > 0.7 && d < 3 && x2 > 290, $"side by side ({d:0.0} m)");
        Assert.True(s.Sent.Where(e => e.E is PortalGateEvent { Op: "start" or "cancel" } or PortalTravelEvent).All(e => e.To == 0), "everybody sees it");
        var bytes = NetCodec.Encode(new EventMsg(new PortalGateEvent("start", 2, 3, 4, 2.5)));
        Assert.True(NetCodec.TryDecode(bytes, out var msg, out _) && (msg as EventMsg)?.Event is PortalGateEvent { Op: "start", NetId: 2, From: 3, To: 4, Seconds: 2.5 }, "start crosses the net");
        bytes = NetCodec.Encode(new EventMsg(new PortalTravelEvent(2, 0, 3, 4, 1.5, 2.5, 1.25)));
        Assert.True(NetCodec.TryDecode(bytes, out msg, out _) && (msg as EventMsg)?.Event is PortalTravelEvent { Facing: 1.25 }, "facing crosses the net");
    }
}
