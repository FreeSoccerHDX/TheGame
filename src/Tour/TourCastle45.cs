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

// 0.45 military of the iron and knight ages (Siege45.cs, GameAuthority.Siege45.cs): tour step "castle45" and the
// multiplayer group "castle45" (host "c5a", guest "c5b").
public partial class Main
{
    bool _castle45Done;

    /// <summary>
    /// Tour step "castle45" (after workers, village): (1) the Burg: three shooters go in, its window shows them and trains a
    /// Ritter, a second Burg is refused in the preview. (2) The Kaserne's window with four kinds fits at 1280×720 and trains a
    /// Katapult. (3) A right click on a tower of a clan at war: the Katapult throws from afar, the stone is seen flying and
    /// hurts the tower when it lands. (4) Armbrustschützen and Ritter fight bandits. Prints "[auto] castle45: … ok=…".
    /// </summary>
    async Task TourCastle45(string dir)
    {
        var units = _world?.Units;
        var view = _world?.Buildings;
        const int team = VillageRules.DefaultTeam, foe = 7;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        if (units == null || view == null || _authority == null || tc == null)
        {
            GD.Print("[auto] castle45: setup ok=False (no units, view, authority or town centre)");
            return;
        }
        var rig = _world.Rig;
        int me = _session.Actions.LocalNetId;
        var tech = _authority.Tech;
        string age0 = tech.Team(team).Age;
        var techs0 = tech.Team(team).Researched.ToList();
        bool pvp0 = _authority.PvpEnabled;
        var mode0 = _authority.EnemyMode;
        double px = _world.Player.WorldX, pz = _world.Player.WorldZ;
        var relation = _authority.Teams.Relation(team, foe);
        var stance0 = relation.Stance;
        var placed = new List<long>();
        string owner = GameSettings.Current.PlayerId;
        _authority.EnemyMode = EnemyMode.Normal;
        Building Put(string def, int x, int z, int t = team, int rotation = 0)
        {
            var b = _session.Buildings.Add(new Building { Def = def, X = x, Z = z, Rotation = rotation, Team = t, Owner = t == team ? owner : "tour:foe" });
            placed.Add(b.Id);
            return b;
        }
        Vector2 Screen(double x, double z, float up)
        {
            float gh = Mathf.Max(TileBuilder.SurfaceHeight(_world.Generator, x, z), 0f);
            return GetViewport().GetCamera3D().UnprojectPosition(new Vector3((float)(x - _world.OriginX), gh + up, (float)(z - _world.OriginZ)));
        }
        async Task Look(double x, double z, float zoom, float pitch = 48f)
        {
            _world.TeleportPlayer(x, z);
            rig.RotateTo(0f);
            rig.ZoomTo(zoom, pitch);
            rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
        }
        try
        {
            _authority.ClearEnemies();
            _authority.ClearTroops(team);
            units.Select(Array.Empty<long>());
            if (_hud.Inventory.IsOpen) _hud.Inventory.Close(); // an earlier step may leave it open over the world
            tech.Team(team).Age = "age.castle";
            foreach (string t in new[] { MilitaryRules.TechCrossbow, MilitaryRules.TechKnight, MilitaryRules.TechRam, MilitaryRules.TechCatapult }) tech.Team(team).Researched.Add(t);
            tech.Raise(team);
            foreach (var (item, n) in new[] { ("item.bread", 120), ("item.wood", 500), ("item.stone", 300), ("item.iron_bar", 20), (GearRules.Sword, 2), (GearRules.PlateArmour, 2), (GearRules.Crossbow, 2) })
                _authority.Village.Add(team, item, n);
            var cdef = BuildingDatabase.Get(CastleRules.Castle);
            foreach (var c in cdef.Cost) _authority.Village.Add(team, c.Item, c.Amount); // more than the small store takes: the placement check asks for the price
            var tf = tc.GetFootprint();
            if (OpenGround(cdef, tf.CenterX - 30, tf.CenterZ - 30, 8, 250, noUnits: true) is not { } g
                || OpenGround(BuildingDatabase.Get(MilitaryRules.Barracks), g.X + 24, g.Z, 5, 120, noUnits: true) is not { } bg
                || OpenGround(BuildingDatabase.Get(DefenseRules.StoneTower), g.X - 40, g.Z - 40, 15, 300, noUnits: true) is not { } field)
            {
                GD.Print($"[auto] castle45: free ground ok=False ({_hud.Build.CheckPlacement(cdef, (int)tf.CenterX - 40, (int)tf.CenterZ - 40, 0, true, 0)})");
                return;
            }
            int gx = (int)Math.Floor(g.X), gz = (int)Math.Floor(g.Z);
            int residents = _session.Units.All.Count(u => u.Team == team);
            for (int i = 0; VillageRules.Capacity(_session.Buildings.All, team) < residents + 24 && i < 80; i++) Put("building.house", gx - 90 - (i % 10) * 5, gz - 60 - (i / 10) * 5);

            // 1) The Burg: garrison, window, training, the limit.
            var burg = Put(CastleRules.Castle, gx - 4, gz - 8, rotation: 2);
            await Look(gx, gz + 3, 27f, 42f);
            var crew = new List<Unit>
            {
                _authority.SpawnSoldier(team, MilitaryRules.Archer, gx - 2, gz + 4), _authority.SpawnSoldier(team, MilitaryRules.Crossbow, gx, gz + 4), _authority.SpawnSoldier(team, MilitaryRules.Crossbow, gx + 2, gz + 4),
            };
            await Wait(0.6);
            await Shot(dir, "castle45_burg_empty");
            var cf = burg.GetFootprint();
            _session.Actions.Send(new UnitOrderCommand(crew.Select(u => u.Id).ToList(), UnitOrder.Build, cf.CenterX, cf.CenterZ, null, burg.Id));
            bool manned = await WaitFor(() => burg.Garrison >= 3, 20);
            bool shown = await WaitFor(() => view.GuardShown(burg.Id), 5);
            await Shot(dir, "castle45_burg");
            UseBuildingNow(burg);
            await Wait(0.6);
            var w = TroopWindow.Find(_hud);
            bool open = w != null && w.IsOpen && w.BuildingId == burg.Id && w.Tower.Visible && w.Tower.ArcherIds.Count() == 3;
            bool free = open && w.LockText(MilitaryRules.Knight) == "" && !w.TrainDisabled(MilitaryRules.Knight);
            if (free) Click(w.TrainRect(MilitaryRules.Knight).GetCenter());
            bool queued = await WaitFor(() => burg.Troops?.Queue.Count == 1, 5);
            await Wait(0.4);
            await Shot(dir, "castle45_window");
            w?.Close();
            _authority.Handle(me, new DebugTroopsCommand("advance", Building: burg.Id, Value: 60));
            bool trained = await WaitFor(() => _session.Units.All.Any(u => u.Kind == MilitaryRules.Knight && u.Team == team), 10);
            string limit = PortalPreviewProblem(cdef, Footprint.Of(cdef, gx + 30, gz, 0));
            GD.Print($"[auto] castle45: Burg manned {manned}, guards shown {shown}, window {open} ('{w?.Tower.CrewText}'), Ritter free {free}, queued {queued}, trained {trained}, second one '{limit}' ok={manned && shown && open && free && queued && trained && limit != null}");

            // 2) The Kaserne: four kinds, at 1280×720 too.
            var barracks = Put(MilitaryRules.Barracks, (int)Math.Floor(bg.X) - 3, (int)Math.Floor(bg.Z) - 3);
            await Look(bg.X, bg.Z + 6, 18f);
            UseBuildingNow(barracks);
            await Wait(0.5);
            w = TroopWindow.Find(_hud);
            bool four = w.IsOpen && w.BuildingId == barracks.Id && w.LockText(MilitaryRules.Catapult) == "";
            await Shot(dir, "castle45_kaserne");
            var window = GetWindow();
            var oldSize = window.Size;
            window.Size = new Vector2I(1280, 720);
            await Wait(0.5);
            var screen = GetViewport().GetVisibleRect();
            bool fits = screen.Encloses(w.PanelRect);
            await Shot(dir, "castle45_kaserne_720p");
            window.Size = oldSize;
            await Wait(0.5);
            w.Close();
            _session.Actions.Send(new TrainTroopsCommand(barracks.Id, MilitaryRules.Catapult, 1));
            await WaitFor(() => barracks.Troops?.Queue.Count > 0, 5);
            _authority.Handle(me, new DebugTroopsCommand("advance", Building: barracks.Id, Value: 90));
            bool built = await WaitFor(() => _session.Units.All.Any(u => u.Kind == MilitaryRules.Catapult && u.Team == team), 10);
            GD.Print($"[auto] castle45: Kaserne {four}, 720p fits {fits}, Katapult built {built} ok={four && fits && built}");
            var cat = _session.Units.All.FirstOrDefault(u => u.Kind == MilitaryRules.Catapult && u.Team == team);
            if (cat == null) return;

            (gx, gz) = ((int)Math.Floor(field.X) - 14, (int)Math.Floor(field.Z) - 11); // open ground

            // 3) The new troops side by side, then a stone at a tower of a clan at war.
            var knight = _session.Units.All.First(u => u.Kind == MilitaryRules.Knight && u.Team == team);
            var bowman = _authority.SpawnSoldier(team, MilitaryRules.Crossbow, gx, gz + 11);
            void Stand(Unit u, double x, double z)
            {
                (u.Order, u.Activity) = (UnitOrder.Idle, UnitActivity.Idle);
                (u.X, u.Z, u.AnchorX, u.AnchorZ) = (x, z, x, z);
            }
            Stand(knight, gx - 2, gz + 11);
            Stand(cat, gx + 3, gz + 11);
            await Look(gx, gz + 13.5, 7f, 30f);
            rig.RotateTo(2.7f);
            rig.SnapToTarget();
            await Wait(0.5);
            await Shot(dir, "castle45_troops");
            _authority.PvpEnabled = true;
            relation.Stance = DiplomacyStance.War;
            // From here on: an idle Katapult (stance Angreifen) throws at an enemy tower in range by itself, so its first stone
            // may leave during the Look below. The tower's damage is taken when the first stone is announced (not when a later
            // check happens to run), and the counters start before the tower stands.
            int seen0 = view.StonesSeen, landed0 = view.StonesLanded, hits0 = _authority.StoneHits;
            float? atThrow = null;
            Building tower = null;
            void OnStone(GameEvent e)
            {
                if (e is StoneThrowEvent && tower != null) atThrow ??= tower.Damage;
            }
            _session.Actions.EventReceived += OnStone;
            tower = Put(DefenseRules.StoneTower, gx + 27, gz + 10, foe);
            await Look(gx + 15, gz + 14, 26f);
            if (_hud.Inventory.IsOpen) _hud.Inventory.Close(); // opened meanwhile (Burg/Kaserne steps), it would take the right click
            units.Select(new[] { cat.Id });
            await Frames(2);
            var f = tower.GetFootprint();
            Click(Screen(f.CenterX, f.CenterZ, 1.5f), MouseButton.Right);
            bool order = await WaitFor(() => cat.Order == UnitOrder.Build && cat.Target == tower.Id, 3);
            bool flies = await WaitFor(() => view.StonesSeen > seen0 && atThrow != null, 20);
            _session.Actions.EventReceived -= OnStone;
            bool early = atThrow is > 0f;
            await Wait(0.5);
            await Shot(dir, "castle45_stone");
            bool hit = await WaitFor(() => _authority.StoneHits > hits0 && view.StonesLanded > landed0, 10);
            await Shot(dir, "castle45_hit");
            double far = f.DistanceTo(cat.X, cat.Z);
            GD.Print(Invariant($"[auto] castle45: right click order {order}, stone flies {flies}, damage before it lands {early}, lands {hit}, tower damage {tower.Damage:0}, from {far:0.0} m ok={order && flies && !early && hit && tower.Damage >= 70 && far > 9}"));
            units.Select(Array.Empty<long>());
            relation.Stance = stance0;
            _authority.PvpEnabled = pvp0;

            // 4) Bandits come: bolts from afar, the Ritter in front.
            var second = _authority.SpawnSoldier(team, MilitaryRules.Crossbow, gx - 1, gz + 12);
            Stand(knight, gx + 2, gz + 12);
            Stand(bowman, gx - 1, gz + 10);
            await Look(gx + 3, gz + 14, 13f);
            int arrows0 = view.ArrowsSeen;
            _authority.Handle(me, new DebugSpawnEnemyCommand(WarbandRules.BanditCrossbow, gx + 15, gz + 11, 1));
            _authority.Handle(me, new DebugSpawnEnemyCommand(WarbandRules.BanditWarrior, gx + 11, gz + 12, 1));
            await WaitFor(() => view.ArrowsSeen > arrows0 + 1, 15);
            await Shot(dir, "castle45_fight");
            bool won = await WaitFor(() => !_session.Units.All.Any(CombatRules.IsHostile), 60);
            GD.Print($"[auto] castle45: bolts seen {view.ArrowsSeen - arrows0}, bandits beaten {won}, Ritter {CombatRules.Fraction(knight):0.00} ok={won && view.ArrowsSeen > arrows0 && _session.Units.Get(second.Id) != null}");
        }
        finally
        {
            units.Select(Array.Empty<long>());
            TroopWindow.Find(_hud)?.Close();
            relation.Stance = stance0;
            _authority.PvpEnabled = pvp0;
            _authority.ClearEnemies();
            _authority.ClearTroops(team);
            foreach (long id in placed) _session.Buildings.Remove(id);
            foreach (string item in new[] { GearRules.Sword, GearRules.PlateArmour, GearRules.Crossbow }) _authority.Village.Take(team, item, _authority.Village.Count(team, item));
            tech.Team(team).Age = age0;
            tech.Team(team).Researched.Clear();
            foreach (string t in techs0) tech.Team(team).Researched.Add(t);
            tech.Raise(team);
            _authority.EnemyMode = mode0;
            _world.TeleportPlayer(px, pz);
        }
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// MP group "castle45": the guest founds "Burgfeind"; the host puts a tower of the guest's clan and a Katapult beside both
    /// heroes. In peace the host's order does nothing; at war the guest sees the stone fly and then the damage of his tower.
    /// A second Burg of the host's clan is refused by the server.
    /// </summary>
    async Task MpCastle45(string role, IPlayerDirectory dir)
    {
        try
        {
            await WaitFor(() => !InGame || dir.Players.Count >= 2, 100);
            if (!InGame) return;
            await Wait(3);
            int other = dir.Players.FirstOrDefault(pl => pl.NetId != dir.LocalNetId)?.NetId ?? -1;
            if (role == "c5a") await MpCastle45Host(dir, other);
            else await MpCastle45Guest(other);
        }
        catch (Exception e)
        {
            GD.Print($"[mp] castle45: failed {e.Message} ok=False");
        }
        finally
        {
            _castle45Done = true;
        }
    }

    async Task MpCastle45Host(IPlayerDirectory dir, int guest)
    {
        var a = _authority;
        var p = _world.Player;
        int team = a.TeamOf(dir.LocalNetId);
        a.ClearEnemies();
        bool clan = await WaitFor(() => !InGame || a.TeamOf(guest) != team, 60);
        if (!InGame) return;
        int theirs = a.TeamOf(guest);
        double gx = 0, gz = 0;
        bool near = await WaitFor(() => !InGame || _world.Remotes?.TryGetPosition(guest, out gx, out gz) == true, 20);
        var spot = OpenGround(BuildingDatabase.Get(DefenseRules.StoneTower), gx + 12, gz, 12, 200, noUnits: true);
        if (spot is not { } s)
        {
            GD.Print("[mp] castle45: host: free ground ok=False");
            return;
        }
        _world.TeleportPlayer(s.X, s.Z + 2);
        await Wait(8); // the guest follows
        a.PvpEnabled = true;
        a.AllowDebugCommands = true;
        a.Handle(guest, new DebugTroopsCommand("tower", DefenseRules.StoneTower, s.X + 8, s.Z)); // tells every player about it
        var tower = _session.Buildings.All.Last(b => b.Def == DefenseRules.StoneTower && VillageRules.TeamOf(b) == theirs);
        var cat = a.SpawnSoldier(team, MilitaryRules.Catapult, s.X - 8, s.Z);
        await Wait(1);
        var order = new UnitOrderCommand(new List<long> { cat.Id }, UnitOrder.Build, tower.X, tower.Z, null, tower.Id);
        _session.Actions.Send(order);
        await Wait(10);
        bool peace = a.StonesThrown == 0 && tower.Damage == 0;
        a.Teams.Relation(team, theirs).Stance = DiplomacyStance.War;
        _session.Actions.Send(order);
        bool hit = await WaitFor(() => !InGame || a.StoneHits > 0, 40);
        GD.Print(Invariant($"[mp] castle45: host: guest clan {clan}, near {near}, peace keeps the tower whole {peace}, at war hit {hit}, damage {tower.Damage:0} ok={clan && near && peace && hit && tower.Damage >= 70}"));

        // One Burg per clan, also by command.
        var cdef = BuildingDatabase.Get(CastleRules.Castle);
        a.Handle(dir.LocalNetId, new DebugTroopsCommand("tower", cdef.Id, s.X - 80, s.Z));
        int n0 = _session.Buildings.All.Count(b => b.Def == cdef.Id);
        _session.Actions.Send(new PlaceBuildingCommand(cdef.Id, (int)s.X - 4, (int)s.Z + 8, 0));
        await Wait(2);
        int n1 = _session.Buildings.All.Count(b => b.Def == cdef.Id);
        GD.Print($"[mp] castle45: host: second Burg refused {n0} -> {n1} ok={n0 == 1 && n1 == 1}");
        await WaitFor(() => !InGame || dir.Players.Count < 2, 60);
    }

    async Task MpCastle45Guest(int host)
    {
        _session.Actions.Send(new DiplomacyCommand("found", Name: "Burgfeind"));
        bool own = await WaitFor(() => !InGame || VillageRules.LocalTeam != VillageRules.DefaultTeam, 30);
        var view = _world.Buildings;
        Building Tower() => _session.Buildings.All.FirstOrDefault(b => b.Def == DefenseRules.StoneTower && VillageRules.TeamOf(b) == VillageRules.LocalTeam);
        // The host looks for open ground and goes there: stand beside him.
        double hx = 0, hz = 0;
        await Wait(5);
        if (_world.Remotes?.TryGetPosition(host, out hx, out hz) == true) _world.TeleportPlayer(hx + 2, hz + 2);
        bool there = await WaitFor(() => !InGame || Tower() != null, 60);
        // The order in the server's simulation ticks (GameEvent.Tick): the stone leaves, its flight later the tower is hit.
        long leftAt = -1, hitAt = -1;
        double flight = 0;
        float damage0 = Tower()?.Damage ?? -1;
        void OnEvent(GameEvent e)
        {
            if (e is StoneThrowEvent t && leftAt < 0) (leftAt, flight) = (t.Tick, t.Flight);
            else if (e is BuildingHitEvent h && h.Building == Tower()?.Id && hitAt < 0) hitAt = h.Tick;
        }
        _session.Actions.EventReceived += OnEvent;
        bool landed, hurt;
        try
        {
            landed = await WaitFor(() => !InGame || view.StonesLanded > 0 && hitAt >= 0, 60);
            hurt = await WaitFor(() => !InGame || Tower()?.Damage >= 70, 15);
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
        }
        double late = (hitAt - leftAt) * GameAuthority.TickSeconds;
        bool flies = view.StonesSeen > 0 && leftAt >= 0 && Math.Abs(late - flight) <= 0.15;
        bool unit = _session.Units.All.Any(u => u.Kind == MilitaryRules.Catapult && u.Team != VillageRules.LocalTeam);
        GD.Print(Invariant($"[mp] castle45: guest: own clan {own}, tower {there} (damage {damage0:0}), sees the Katapult {unit}, its stone {flies} (hit {late:0.00} s after the throw, flight {flight:0.00} s), landed {landed}, tower damage {Tower()?.Damage ?? 0:0} ok={own && there && damage0 == 0 && unit && flies && landed && hurt}"));
        await Wait(5);
    }
}
