using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;
using static System.FormattableString;

namespace Gnomeworks;

// 0.46 late military (LateMilitary46.cs, GameAuthority.LateMilitary46.cs): tour step "military46" and the multiplayer group
// "military46" (host "m6a", guest "m6b").
public partial class Main
{
    bool _military46Done;

    /// <summary>
    /// Tour step "military46" (after workers, village): (1) windows of the Kanonenturm (crew, its shot) and of the Teslaturm (no
    /// crew, power). (2) Panzerbanditen come: ball and flash are seen, the coil glows, both hurt them. (3) Without fuel the
    /// Teslaturm is silent. (4) A Kampfdrohne hovers, rises over a roof, shoots darts at a Räuberdrohne; the Schießstand offers it.
    /// Prints "[auto] military46: … ok=…".
    /// </summary>
    async Task TourMilitary46(string dir)
    {
        var view = _world?.Buildings;
        const int team = VillageRules.DefaultTeam;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        if (view == null || _authority == null || tc == null)
        {
            GD.Print("[auto] military46: no world ok=False");
            return;
        }
        var rig = _world.Rig;
        int me = _session.Actions.LocalNetId;
        var tech = _authority.Tech;
        string age0 = tech.Team(team).Age;
        var techs0 = tech.Team(team).Researched.ToList();
        var mode0 = _authority.EnemyMode;
        double hours0 = _authority.Clock.TotalHours;
        double px = _world.Player.WorldX, pz = _world.Player.WorldZ;
        var placed = new List<long>();
        string owner = GameSettings.Current.PlayerId;
        var heard = new HashSet<string>(); // 0.49: the late weapons have sounds of their own
        void OnSound(string id, bool at) => heard.Add(id);
        AudioManager.Started += OnSound;
        Building Put(string def, int x, int z, int wood = 0)
        {
            var b = new Building { Def = def, X = x, Z = z, Team = team, Owner = owner };
            if (wood > 0) b.Storage = new List<SlotData> { new() { Slot = 0, Item = "item.wood", Count = wood } };
            b = _session.Buildings.Add(b);
            placed.Add(b.Id);
            return b;
        }
        async Task Look(double x, double z, float zoom, float pitch = 40f)
        {
            _world.TeleportPlayer(x, z);
            rig.RotateTo(0f);
            rig.ZoomTo(zoom, pitch);
            rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
        }
        Unit Foe(string kind, double x, double z) => _authority.Units.Get(_authority.SpawnEnemy(kind, x, z, x, z));
        bool Gone(Unit u) => _authority.Units.Get(u.Id) == null;
        try
        {
            _authority.Clock.TotalHours = Math.Floor(hours0 / 24) * 24 + 11;
            _authority.EnemyMode = EnemyMode.Peaceful;
            _authority.ClearEnemies();
            _authority.ClearTroops(team);
            tech.Team(team).Age = "age.gnometech";
            foreach (string t in new[] { LateTowerRules.TechCannon, LateTowerRules.TechTesla, LateTowerRules.TechDrone }) tech.Team(team).Researched.Add(t);
            tech.Raise(team);
            var tf = tc.GetFootprint();
            if (OpenGround(BuildingDatabase.Get(DefenseRules.StoneTower), tf.CenterX + 40, tf.CenterZ + 40, 16, 300, noUnits: true) is not { } field)
            {
                GD.Print("[auto] military46: free ground ok=False");
                return;
            }
            int gx = (int)Math.Floor(field.X), gz = (int)Math.Floor(field.Z);

            // 1) The towers and their windows.
            var cannon = Put(LateTowerRules.CannonTower, gx - 5, gz - 8);
            var tesla = Put(LateTowerRules.TeslaTower, gx + 3, gz - 8);
            Put(PowerRules.Pole, gx + 1, gz - 11);
            var fires = new[] { Put(PowerRules.BurnerGenerator, gx - 1, gz - 12, 30), Put(PowerRules.BurnerGenerator, gx + 3, gz - 12, 30), Put(PowerRules.BurnerGenerator, gx + 1, gz - 13, 30) };
            var crew = new[] { _authority.SpawnSoldier(team, MilitaryRules.Archer, gx - 5, gz - 4), _authority.SpawnSoldier(team, MilitaryRules.Archer, gx - 3, gz - 4) };
            _authority.Handle(me, new TroopCommand(crew.Select(u => u.Id).ToList(), "garrison", Target: cannon.Id));
            await Look(gx, gz - 9.5, 17f, 24f);
            bool manned = await WaitFor(() => cannon.Garrison == 2 && view.GuardShown(cannon.Id), 25);
            await Wait(5); // the banner of the new age is over
            await Shot(dir, "military46_towers");
            UseBuildingNow(cannon);
            await Wait(0.5);
            var ts = _hud.Storage.Tower;
            bool cw = _hud.Storage.IsOpen && ts.Visible && ts.StatsText.Contains("Kugel") && ts.CrewText.Contains('2');
            string cannonText = ts.StatsText;
            await Shot(dir, "military46_cannon_window");
            UseBuildingNow(tesla);
            await Wait(0.5);
            bool tw = ts.Visible && ts.StatsText.Contains("Blitz") && ts.CrewText.StartsWith("Ohne Besatzung");
            await Shot(dir, "military46_tesla_window");
            _hud.Storage.Close();
            CloseWindows49();
            GD.Print($"[auto] military46: crew {manned}, window of the cannon {cw} ('{cannonText}'), of the Teslaturm {tw} ('{ts.StatsText}', '{ts.CrewText}') ok={manned && cw && tw}");

            // 2) Panzerbanditen.
            int balls0 = view.BallsSeen, landed0 = view.BallsLandedSeen, flashes0 = view.FlashesSeen;
            _authority.EnemyMode = EnemyMode.Normal;
            await Look(gx - 7, gz + 2, 27f, 38f);
            var foes = new[] { Foe(WarbandRules.BanditIronclad, gx - 1, gz + 12), Foe(WarbandRules.BanditIronclad, gx + 1, gz + 12.6), Foe(WarbandRules.BanditIronclad, gx + 2.4, gz + 13.6) };
            bool ball = await WaitFor(() => view.BallsSeen > balls0, 12);
            await Shot(dir, "military46_ball");
            bool flash = await WaitFor(() => view.FlashesSeen > flashes0, 15);
            await Frames(1);
            await Shot(dir, "military46_flash");
            bool glow = view.CoilGlows(tesla.Id);
            bool landed = await WaitFor(() => view.BallsLandedSeen > landed0, 6);
            bool beaten = await WaitFor(() => foes.All(Gone), 60);
            GD.Print($"[auto] military46: ball seen {ball}, landed {landed}, flash {flash} (jumps to {view.FlashTargetsSeen} targets in {view.FlashesSeen}), coil glows {glow}, three Panzerbanditen beaten {beaten} ok={ball && landed && flash && glow && beaten && view.FlashTargetsSeen > view.FlashesSeen}");

            // 3) The fires go out.
            foreach (var g in fires)
            {
                g.Storage.Clear();
                g.BurnLeft = 0;
            }
            foreach (var u in crew) _authority.Units.Remove(u.Id); // nobody at the cannon either
            var lone = Foe(CombatRules.Bandit, gx + 4, gz + 16);
            bool dark = await WaitFor(() => !_authority.HasRequiredPower(tesla) && !view.CoilGlows(tesla.Id), 20);
            int flashes1 = _authority.TeslaFlashes;
            await Wait(5);
            bool silent = _authority.TeslaFlashes == flashes1;
            GD.Print($"[auto] military46: without fuel dark {dark}, silent {silent} ok={dark && silent}");
            if (!Gone(lone)) _authority.RemoveUnit(lone.Id);

            // 4) The Kampfdrohne.
            _authority.EnemyMode = EnemyMode.Peaceful;
            var range = Put(MilitaryRules.ArcheryRange, gx - 3, gz);
            var drone = _authority.SpawnSoldier(team, FlightRules.Drone, gx - 8, gz + 8);
            await Look(gx - 1, gz + 8, 15f, 30f);
            await Wait(0.7);
            float low = view.AltitudeOf(drone.Id);
            await Shot(dir, "military46_drone");
            var rf = range.GetFootprint();
            _session.Actions.Send(new UnitOrderCommand(new List<long> { drone.Id }, UnitOrder.Move, rf.CenterX, rf.CenterZ));
            bool above = await WaitFor(() => rf.DistanceTo(drone.X, drone.Z) <= 0.01 && view.AltitudeOf(drone.Id) > low + 1.5f, 15);
            float high = view.AltitudeOf(drone.Id);
            await Shot(dir, "military46_drone_roof");
            int darts0 = view.DartsSeen;
            var theirs = Foe(WarbandRules.BanditDrone, gx + 4, gz + 9);
            _session.Actions.Send(new UnitOrderCommand(new List<long> { drone.Id }, UnitOrder.Attack, theirs.X, theirs.Z, null, theirs.Id));
            bool darts = await WaitFor(() => view.DartsSeen > darts0, 15);
            await Shot(dir, "military46_drone_fight");
            bool won = await WaitFor(() => Gone(theirs), 60);
            UseBuildingNow(range);
            await Wait(0.5);
            var w = TroopWindow.Find(_hud);
            bool offered = w?.IsOpen == true && w.BuildingId == range.Id && w.LockText(FlightRules.Drone) == "";
            await Shot(dir, "military46_schiessstand");
            w?.Close();
            GD.Print(Invariant($"[auto] military46: drone hovers at {low:0.0} m, over the roof {above} at {high:0.0} m, darts {darts}, Räuberdrohne beaten {won}, offered by the Schießstand {offered} ok={low > 2.5f && above && darts && won && offered}"));
        }
        finally
        {
            AudioManager.Started -= OnSound;
            GD.Print($"[auto] military46: own sounds of cannon, impact, Tesla flash and drone ok={new[] { Sfx.CannonShot, Sfx.CannonHit, Sfx.TeslaZap, Sfx.DroneShot }.All(heard.Contains)}");
            TroopWindow.Find(_hud)?.Close();
            _authority.ClearEnemies();
            _authority.ClearTroops(team);
            foreach (long id in placed) _session.Buildings.Remove(id);
            tech.Team(team).Age = age0;
            tech.Team(team).Researched.Clear();
            foreach (string t in techs0) tech.Team(team).Researched.Add(t);
            tech.Raise(team);
            _authority.EnemyMode = mode0;
            _authority.Clock.TotalHours = hours0;
            _world.TeleportPlayer(px, pz);
        }
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// MP group "military46": the guest founds "Blitzfeind"; the host puts a powered Teslaturm and a manned Kanonenturm of her
    /// clan beside both heroes and a Kampfdrohne of the guest's clan in front of them. Nothing in peace; at war the guest sees
    /// ball and flash, and his drone falls.
    /// </summary>
    async Task MpMilitary46(string role, IPlayerDirectory dir)
    {
        try
        {
            await WaitFor(() => !InGame || dir.Players.Count >= 2, 100);
            if (!InGame) return;
            await Wait(3);
            int other = dir.Players.FirstOrDefault(pl => pl.NetId != dir.LocalNetId)?.NetId ?? -1;
            if (role == "m6a") await MpMilitary46Host(dir, other);
            else await MpMilitary46Guest();
        }
        catch (Exception e)
        {
            GD.Print($"[mp] military46: failed {e.Message} ok=False");
        }
        finally
        {
            _military46Done = true;
        }
    }

    async Task MpMilitary46Host(IPlayerDirectory dir, int guest)
    {
        var a = _authority;
        int team = a.TeamOf(dir.LocalNetId);
        a.ClearEnemies();
        bool clan = await WaitFor(() => !InGame || a.TeamOf(guest) != team, 60);
        if (!InGame) return;
        int theirs = a.TeamOf(guest);
        var p = _world.Player;
        if (OpenGround(BuildingDatabase.Get(DefenseRules.StoneTower), p.WorldX + 12, p.WorldZ, 13, 250, noUnits: true) is not { } s)
        {
            GD.Print("[mp] military46: host: free ground ok=False");
            return;
        }
        a.AllowDebugCommands = true;
        a.PvpEnabled = true;
        _world.TeleportPlayer(s.X, s.Z - 4);
        a.Handle(guest, new DebugInterestCommand("teleport", s.X, s.Z - 6));
        await Wait(4);
        Building Put(string def, double x, double z, int wood = 0)
        {
            var b = new Building { Def = def, X = (int)Math.Floor(x), Z = (int)Math.Floor(z), Team = team, Owner = GameSettings.Current.PlayerId };
            if (wood > 0) b.Storage = new List<SlotData> { new() { Slot = 0, Item = "item.wood", Count = wood } };
            b = a.Buildings.Add(b);
            a.Sink.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
            return b;
        }
        var cannon = Put(LateTowerRules.CannonTower, s.X - 5, s.Z - 8);
        var tesla = Put(LateTowerRules.TeslaTower, s.X + 3, s.Z - 8);
        Put(PowerRules.Pole, s.X + 1, s.Z - 11);
        for (int i = 0; i < 3; i++) Put(PowerRules.BurnerGenerator, s.X - 1 + i * 2, s.Z - 13, 30);
        var crew = new[] { a.SpawnSoldier(team, MilitaryRules.Archer, s.X - 5, s.Z - 5), a.SpawnSoldier(team, MilitaryRules.Archer, s.X - 3, s.Z - 5) };
        a.Handle(dir.LocalNetId, new TroopCommand(crew.Select(u => u.Id).ToList(), "garrison", Target: cannon.Id));
        bool ready = await WaitFor(() => !InGame || cannon.Garrison == 2, 30);
        var drone = a.SpawnSoldier(theirs, FlightRules.Drone, s.X + 2, s.Z + 7);
        var knight = a.SpawnSoldier(theirs, MilitaryRules.Knight, s.X + 4, s.Z + 8);
        foreach (var u in new[] { drone, knight }) u.Stance = (int)TroopStance.StandFast;
        await Wait(8);
        bool peace = a.TeslaFlashes == 0 && a.BallsLanded == 0 && drone.Damage == 0 && knight.Damage == 0;
        a.Teams.Relation(team, theirs).Stance = DiplomacyStance.War;
        bool fight = await WaitFor(() => !InGame || a.Units.Get(drone.Id) == null && a.BallHits > 0 && knight.Damage > 0, 40);
        GD.Print($"[mp] military46: host: guest clan {clan}, crew {ready}, peace {peace}, at war the drone fell {fight} ({a.TeslaFlashes} flashes, {a.BallsLanded} balls, power {a.HasRequiredPower(tesla)}) ok={clan && ready && peace && fight}");
        await WaitFor(() => !InGame || dir.Players.Count < 2, 60);
    }

    async Task MpMilitary46Guest()
    {
        _session.Actions.Send(new DiplomacyCommand("found", Name: "Blitzfeind"));
        bool own = await WaitFor(() => !InGame || VillageRules.LocalTeam != VillageRules.DefaultTeam, 30);
        var view = _world.Buildings;
        bool hover = await WaitFor(() => !InGame || _session.Units.All.Any(u => u.Kind == FlightRules.Drone && view.AltitudeOf(u.Id) > 2.5f), 90);
        // The tower's figures come with the next refresh of its view, which may be later than the drone (the host keeps peace for 8 s).
        bool guards = await WaitFor(() => !InGame || _session.Buildings.All.Any(b => b.Def == LateTowerRules.CannonTower && view.GuardShown(b.Id)), 8);
        bool flash = await WaitFor(() => !InGame || view.FlashesSeen > 0 && view.FlashTargetsSeen > 0, 60);
        bool glow = _session.Buildings.All.Any(b => b.Def == LateTowerRules.TeslaTower && view.CoilGlows(b.Id));
        bool ball = await WaitFor(() => !InGame || view.BallsLandedSeen > 0, 30);
        bool fell = await WaitFor(() => !InGame || _session.Units.All.All(u => u.Kind != FlightRules.Drone), 30);
        GD.Print($"[mp] military46: guest: own clan {own}, sees his drone hover {hover}, the gunners {guards}, the flash {flash}, the coil glow {glow}, the ball land {ball}, his drone fall {fell} ok={own && hover && guards && flash && glow && ball && fell}");
        await Wait(3);
    }
}
