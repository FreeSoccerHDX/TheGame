using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.33 military (roadmap stage 54): tour steps "cavalry", "siege", "raids" and the multiplayer step MpSiege
// (roles "sga" / "sgb", groups cavalry, siege, raids in tools/mp_test.ps1).
public partial class Main
{
    /// <summary>
    /// Tour step "cavalry": a Stall on free ground ("Handwerk" age); its troop window shows the Reiter locked
    /// ("Benötigt: Forschung Reiterei", button off; also at 1280×720); "Forschung" (real click) opens the Stall's
    /// research, "Reiterei" is researched (time skipped by debug), the card unlocks; two Reiter are trained (real
    /// clicks) and charge two bandits (the first blow after a run hits double). Prints "[auto] cavalry: … ok=…".
    /// </summary>
    async Task TourCavalry(string dir)
    {
        var p = _world?.Player;
        var tech = _session?.Tech;
        const int team = VillageRules.DefaultTeam;
        var me = NetConst.HostNetId;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        if (p == null || _authority == null || tc == null || tech == null)
        {
            GD.Print("[auto] cavalry: setup ok=False (no player, authority or town centre)");
            return;
        }
        var rig = _world.Rig;
        var mode0 = _authority.EnemyMode;
        string age0 = tech.Team(team).Age;
        bool had = tech.Team(team).Researched.Contains(MilitaryRules.TechCavalry);
        var placed = new List<long>();
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnEvent;
        _authority.EnemyMode = EnemyMode.Normal;
        try
        {
            // 0) The age of the Reiterei (data), Reiterei not yet researched, a Stall and room for two Reiter.
            _authority.Handle(me, new DebugTroopsCommand("age", TechDatabase.Get(MilitaryRules.TechCavalry).Age));
            tech.Team(team).Researched.Remove(MilitaryRules.TechCavalry);
            tech.Raise(team);
            var sdef = BuildingDatabase.Get(MilitaryRules.Stable);
            _authority.VillageDeposit(team, "item.wood", 300);
            _authority.VillageDeposit(team, "item.stone", 200);
            _authority.VillageDeposit(team, "item.planks", 100); // 0.36: the research costs planks, 0.45: and iron
            _authority.VillageDeposit(team, IronRules.Bar, 10);
            _authority.VillageDeposit(team, "item.bread", 120);
            _authority.VillageDeposit(team, "item.apple", 120);
            _authority.VillageDeposit(team, "item.dried_meat", 120);
            var tf = tc.GetFootprint();
            if (OpenGround(sdef, tf.CenterX + 22, tf.CenterZ - 20, 10, 160, noUnits: true) is not { } g)
            {
                GD.Print("[auto] cavalry: free ground ok=False");
                return;
            }
            int gx = (int)Math.Floor(g.X), gz = (int)Math.Floor(g.Z);
            string owner = Gnomeworks.Core.GameSettings.Current.PlayerId;
            var stable = _session.Buildings.Add(new Building { Def = MilitaryRules.Stable, X = gx - 2, Z = gz - 2, Team = team, Owner = owner });
            placed.Add(stable.Id);
            var academy = _session.Buildings.Add(new Building { Def = WarAcademyRules.WarAcademy, X = gx + 5, Z = gz - 2, Team = team, Owner = owner }); // 0.37: Reiterei is researched there
            placed.Add(academy.Id);
            int residents = _session.Units.All.Count(u => u.Team == team);
            for (int i = 0; VillageRules.Capacity(_session.Buildings.All, team) < residents + 4 && i < 60; i++)
                placed.Add(_session.Buildings.Add(new Building { Def = "building.house", X = gx + 60 + (i % 10) * 5, Z = gz - 40 - (i / 10) * 5, Team = team, Owner = owner }).Id);
            _world.TeleportPlayer(gx + 3.5, gz - 5.5);
            rig.RotateTo(Mathf.Pi); // looking south at the open front of the Stall
            rig.ZoomTo(13f, 42f);
            rig.SnapToTarget();
            await Wait(5); // the "Neues Zeitalter" banner fades
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            await Frames(3);
            bool model = _world.Buildings.NodeOf(stable.Id)?.GetNodeOrNull("Model") != null;
            await Shot(dir, "cavalry_stable");
            GD.Print($"[auto] cavalry: Stall #{stable.Id} at ({gx}, {gz}), model {model}, only trains (0.37) {!TechRules.IsResearchBuilding(MilitaryRules.Stable)} ok={model && !TechRules.IsResearchBuilding(MilitaryRules.Stable)}");

            TourGrantWeapons(); // 0.34: Reiter pay a sword (TourWeapons.cs)
            // 1) The troop window shows the Reiter locked (also at 1280×720).
            UseBuildingNow(stable);
            await Wait(0.5);
            var w = TroopWindow.Find(_hud);
            bool open = w != null && w.IsOpen && w.BuildingId == stable.Id;
            string lockText = w?.LockText(MilitaryRules.Cavalry) ?? "";
            bool disabled = w?.TrainDisabled(MilitaryRules.Cavalry) == true;
            string tip = w?.TrainTooltip(MilitaryRules.Cavalry) ?? "";
            await Shot(dir, "cavalry_locked");
            var window = GetWindow();
            var oldSize = window.Size;
            window.Size = new Vector2I(1280, 720);
            await Wait(0.5);
            var screen = GetViewport().GetVisibleRect().Size;
            var pr = w?.PanelRect ?? new Rect2();
            bool fits = pr.Position.X >= 0 && pr.Position.Y >= 0 && pr.End.X <= screen.X && pr.End.Y <= screen.Y;
            await Shot(dir, "cavalry_locked_720p");
            window.Size = oldSize;
            await Wait(0.4);
            GD.Print($"[auto] cavalry: window {open}, Reiter locked '{lockText}', button off {disabled}, tooltip '{tip.Replace("\n", " | ")}', 720p fits {fits} ({pr.Size.X:0}×{pr.Size.Y:0}) ok={open && lockText.Contains("Reiterei") && disabled && tip.Contains("Benötigt: Forschung") && fits}");

            // 2) "Forschung" opens the Kriegsakademie's research (0.37); "Reiterei" is researched there (real clicks, time skipped).
            if (open) Click(w.ResearchRect.GetCenter());
            await Wait(0.5);
            var rw = ResearchWindow.Find(_hud);
            bool rOpen = rw != null && rw.IsOpen && rw.Building == WarAcademyRules.WarAcademy;
            if (rOpen)
            {
                rw.ShowEntry(MilitaryRules.TechCavalry); // 0.37: the tree scrolls
                await Frames(3);
                Click(rw.ButtonRect(MilitaryRules.TechCavalry).GetCenter());
                await Frames(6);
            }
            bool queued = tech.Of(team).Queue.Any(j => j.Id == MilitaryRules.TechCavalry);
            await Shot(dir, "cavalry_research");
            for (int i = 0; i < 4 && !tech.Of(team).Has(MilitaryRules.TechCavalry); i++)
            {
                _authority.Handle(me, new DebugTroopsCommand("research", Value: 60));
                await Wait(0.4);
            }
            bool researched = await WaitFor(() => tech.Of(team).Has(MilitaryRules.TechCavalry), 10);
            rw?.Close();
            GD.Print($"[auto] cavalry: research window {rOpen} ({rw?.Building}), Reiterei queued {queued}, researched {researched} ok={rOpen && queued && researched}");

            // 3) The card unlocks; two Reiter are trained (real clicks) and come out.
            UseBuildingNow(stable);
            await Wait(0.5);
            bool unlocked = w.IsOpen && w.LockText(MilitaryRules.Cavalry) == "" && !w.TrainDisabled(MilitaryRules.Cavalry);
            if (unlocked)
            {
                Click(w.TrainRect(MilitaryRules.Cavalry).GetCenter());
                await Frames(3);
                Click(w.TrainRect(MilitaryRules.Cavalry).GetCenter());
                await Frames(6);
            }
            int inQueue = stable.Troops?.Queue?.Count ?? 0;
            await Shot(dir, "cavalry_unlocked");
            w.Close();
            int before = _session.Units.All.Count(u => u.Kind == MilitaryRules.Cavalry && u.Team == team);
            for (int i = 0; i < 4; i++)
            {
                _authority.Handle(me, new DebugTroopsCommand("advance", Building: stable.Id, Value: 40));
                await Wait(0.3);
            }
            bool trained = await WaitFor(() => _session.Units.All.Count(u => u.Kind == MilitaryRules.Cavalry && u.Team == team) >= before + 2, 10);
            var riders = _session.Units.All.Where(u => u.Kind == MilitaryRules.Cavalry && u.Team == team).OrderByDescending(u => u.Id).Take(2).ToList();
            GD.Print($"[auto] cavalry: unlocked {unlocked}, queued {inQueue}, trained {riders.Count} Reiter ok={unlocked && inQueue == 2 && trained}");

            // 4) A charge: two bandits 14 m away, the Reiter attack; the first blow after the run hits double.
            int charges0 = _authority.TroopCharges;
            double bx = gx + 0.5, bz = gz - 20;
            _authority.Handle(me, new DebugSpawnEnemyCommand(CombatRules.Bandit, bx, bz, 2));
            var bandits = _session.Units.All.Where(u => u.Kind == CombatRules.Bandit && Dist(u.X, u.Z, bx, bz) < 8).Select(u => u.Id).ToList();
            _world.TeleportPlayer(gx + 4, gz - 12);
            rig.SnapToTarget();
            await Wait(0.4);
            var ids = riders.Select(u => u.Id).ToList();
            if (bandits.Count > 0 && ids.Count > 0)
            {
                var first = _session.Units.Get(bandits[0]);
                _authority.Handle(me, new UnitOrderCommand(ids, UnitOrder.Attack, first.X, first.Z, null, first.Id));
            }
            bool charged = await WaitFor(() => _authority.TroopCharges > charges0, 20);
            await Wait(0.3);
            await Shot(dir, "cavalry_charge");
            bool won = await WaitFor(() => bandits.All(id => _session.Units.Get(id) == null), 30);
            for (int round = 0; !won && round < 3; round++)
            {
                var left = bandits.Select(id => _session.Units.Get(id)).Where(u => u != null).ToList();
                var alive = ids.Where(id => _session.Units.Get(id) != null).ToList();
                if (left.Count > 0 && alive.Count > 0) _authority.Handle(me, new UnitOrderCommand(alive, UnitOrder.Attack, left[0].X, left[0].Z, null, left[0].Id));
                won = await WaitFor(() => bandits.All(id => _session.Units.Get(id) == null), 20);
            }
            GD.Print($"[auto] cavalry: {bandits.Count} bandits, charges {_authority.TroopCharges - charges0}, all dead {won}, Reiter alive {ids.Count(id => _session.Units.Get(id) != null)}/2 ok={bandits.Count == 2 && charged && won}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] cavalry: failed {e.Message} ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            TroopWindow.Find(_hud)?.Close();
            ResearchWindow.Find(_hud)?.Close();
            _authority.ClearEnemies();
            _authority.ClearTroops(team);
            foreach (long id in placed) _authority.Buildings.Remove(id);
            var t = tech.Team(team);
            t.Queue.RemoveAll(j => j.Id == MilitaryRules.TechCavalry);
            if (!had) t.Researched.Remove(MilitaryRules.TechCavalry);
            t.Age = age0;
            tech.Raise(team);
            _authority.EnemyMode = mode0;
        }
        GD.Print("[auto] cavalry: done");
    }

    /// <summary>
    /// Tour step "siege": a Kaserne trains a Rammbock (Belagerungsbau researched by debug; window also at 1280×720);
    /// against the palisade of a clan at war (PvP on) a right click with the ram selected makes it beat the wall
    /// down; then a bandit warband with a ram and an archer comes at the own palisade: the ram hits the wall, the
    /// archer shoots, the own Krieger fight them. Restores PvP, the relation and the ground. Prints "[auto] siege: … ok=…".
    /// </summary>
    async Task TourSiege(string dir)
    {
        var p = _world?.Player;
        var units = _world?.Units;
        var tech = _session?.Tech;
        const int team = VillageRules.DefaultTeam;
        const int foe = 90; // a clan only for this step (relation "war"), removed afterwards
        var me = NetConst.HostNetId;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        if (p == null || units == null || _authority == null || tc == null || tech == null || _authority.Teams == null)
        {
            GD.Print("[auto] siege: setup ok=False (no player, units, authority, teams or town centre)");
            return;
        }
        var rig = _world.Rig;
        var mode0 = _authority.EnemyMode;
        bool pvp0 = _authority.PvpEnabled;
        bool had = tech.Team(team).Researched.Contains(MilitaryRules.TechRam);
        var placed = new List<long>();
        _authority.EnemyMode = EnemyMode.Normal;
        try
        {
            if (TechRules.AgeIndex(tech.Of(team)) < TechDatabase.AgeIndex("age.village"))
            {
                tech.Team(team).Age = "age.village";
                tech.Raise(team);
            }
            _authority.VillageDeposit(team, "item.wood", 400);
            _authority.VillageDeposit(team, "item.stone", 100);
            _authority.VillageDeposit(team, "item.bread", 80);
            var bdef = BuildingDatabase.Get(MilitaryRules.Barracks);
            var tf = tc.GetFootprint();
            if (OpenGround(bdef, tf.CenterX - 24, tf.CenterZ - 22, 14, 160, noUnits: true) is not { } g)
            {
                GD.Print("[auto] siege: free ground ok=False");
                return;
            }
            int gx = (int)Math.Floor(g.X), gz = (int)Math.Floor(g.Z);
            string owner = Gnomeworks.Core.GameSettings.Current.PlayerId;
            var barracks = _session.Buildings.Add(new Building { Def = MilitaryRules.Barracks, X = gx - 2, Z = gz + 4, Team = team, Owner = owner });
            placed.Add(barracks.Id);
            int residents = _session.Units.All.Count(u => u.Team == team);
            for (int i = 0; VillageRules.Capacity(_session.Buildings.All, team) < residents + 6 && i < 60; i++)
                placed.Add(_session.Buildings.Add(new Building { Def = "building.house", X = gx - 60 - (i % 10) * 5, Z = gz - 40 - (i / 10) * 5, Team = team, Owner = owner }).Id);
            _authority.Handle(me, new DebugTroopsCommand("unlock", MilitaryRules.TechRam));
            _world.TeleportPlayer(gx + 0.5, gz);
            rig.RotateTo(0f);
            rig.ZoomTo(16f, 52f);
            rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            var cam = GetViewport().GetCamera3D();
            Vector2 Screen(double x, double z, float up = 0f)
            {
                float gh = Mathf.Max(TileBuilder.SurfaceHeight(_world.Generator, x, z), 0f);
                return cam.UnprojectPosition(new Vector3((float)(x - _world.OriginX), gh + up, (float)(z - _world.OriginZ)));
            }

            // 1) The Kaserne trains a Rammbock (window at 1280×720 too: three cards).
            UseBuildingNow(barracks);
            await Wait(0.5);
            var w = TroopWindow.Find(_hud);
            bool open = w != null && w.IsOpen && w.BuildingId == barracks.Id;
            bool ramFree = open && w.LockText(MilitaryRules.Ram) == "" && !w.TrainDisabled(MilitaryRules.Ram);
            if (ramFree) Click(w.TrainRect(MilitaryRules.Ram).GetCenter());
            await Frames(6);
            int queued = barracks.Troops?.Queue?.Count(k => k == MilitaryRules.Ram) ?? 0;
            var window = GetWindow();
            var oldSize = window.Size;
            window.Size = new Vector2I(1280, 720);
            await Wait(0.5);
            var screen = GetViewport().GetVisibleRect().Size;
            var pr = w?.PanelRect ?? new Rect2();
            bool fits = pr.Position.X >= 0 && pr.Position.Y >= 0 && pr.End.X <= screen.X && pr.End.Y <= screen.Y;
            await Shot(dir, "siege_kaserne_720p");
            window.Size = oldSize;
            await Wait(0.4);
            await Shot(dir, "siege_kaserne");
            w?.Close();
            for (int i = 0; i < 4; i++)
            {
                _authority.Handle(me, new DebugTroopsCommand("advance", Building: barracks.Id, Value: 40));
                await Wait(0.3);
            }
            bool trained = await WaitFor(() => _session.Units.All.Any(u => u.Kind == MilitaryRules.Ram && u.Team == team), 10);
            var ram = _session.Units.All.Where(u => u.Kind == MilitaryRules.Ram && u.Team == team).OrderByDescending(u => u.Id).FirstOrDefault();
            GD.Print($"[auto] siege: Kaserne window {open}, Rammbock unlocked {ramFree}, queued {queued}, trained {ram != null}, 720p fits {fits} ({pr.Size.X:0}×{pr.Size.Y:0}) ok={open && ramFree && queued == 1 && trained && fits}");
            if (ram == null) return;

            // 2) A palisade of a clan at war (PvP on): right click with the ram selected, it beats the wall.
            _authority.PvpEnabled = true;
            _authority.Teams.Relation(team, foe).Stance = DiplomacyStance.War;
            // 0.37: away from the (now bigger) Kaserne, so its box does not catch the right click aimed at the wall.
            var bfp = barracks.GetFootprint();
            double ax = ram.X - bfp.CenterX, az = ram.Z - bfp.CenterZ, al = Math.Max(0.1, Math.Sqrt(ax * ax + az * az));
            double wx = ram.X + ax / al * 9, wz = ram.Z + az / al * 9;
            var wall = _session.Buildings.Add(new Building { Def = DefenseRules.Palisade, X = (int)Math.Floor(wx), Z = (int)Math.Floor(wz), Team = foe, Owner = "tour:foe" });
            placed.Add(wall.Id);
            _world.TeleportPlayer(wx + 4, wz + 3);
            rig.SnapToTarget();
            await Wait(0.6);
            units.Select(new[] { ram.Id });
            await Frames(2);
            var wf = wall.GetFootprint();
            Click(Screen(wf.CenterX, wf.CenterZ, 0.8f), MouseButton.Right);
            await Frames(4);
            bool order = units.LastOrder?.Order == UnitOrder.Build && ram.Order == UnitOrder.Build && ram.Target == wall.Id;
            int blows0 = _authority.RamBlows;
            float hp0 = DefenseRules.Health(wall);
            bool hit = await WaitFor(() => _authority.RamBlows >= blows0 + 2, 40);
            await Shot(dir, "siege_ram_wall");
            float hp1 = _session.Buildings.Get(wall.Id) is { } ww ? DefenseRules.Health(ww) : 0f;
            units.Select(Array.Empty<long>());
            GD.Print($"[auto] siege: right click order {order} ({units.LastOrder?.Order} -> #{units.LastOrder?.Target}; ram {ram.Order} -> #{ram.Target}, wall #{wall.Id}), ram blows {_authority.RamBlows - blows0}, enemy palisade {hp0:0} -> {hp1:0} ok={order && hit && hp1 < hp0}");
            _authority.PvpEnabled = pvp0;
            _authority.Teams.Relation(team, foe).Stance = DiplomacyStance.Neutral;

            // 3) A warband with a ram and an archer comes at the own palisade; Krieger guard behind it.
            int arrows0 = _authority.EnemyArrows;
            blows0 = _authority.RamBlows;
            double ox = tf.CenterX + 30, oz = tf.CenterZ; // the warband comes from the east
            var own = new List<long>();
            if (OpenGround(BuildingDatabase.Get(DefenseRules.Palisade), tf.CenterX + 16, tf.CenterZ, 8, 60, noUnits: true) is { } pg)
                for (int i = -1; i <= 1; i++)
                {
                    var seg = _session.Buildings.Add(new Building { Def = DefenseRules.Palisade, X = (int)Math.Floor(pg.X), Z = (int)Math.Floor(pg.Z) + i * 2, Team = team, Owner = owner });
                    placed.Add(seg.Id);
                    own.Add(seg.Id);
                }
            float ownHp0 = own.Sum(id => DefenseRules.Health(_session.Buildings.Get(id)));
            var plan = new RaidPlan { Warriors = 2, Archers = 1, Rams = 1 };
            _authority.Handle(me, new DebugTroopsCommand("warband", X: ox, Z: oz, Count: plan.Warriors, Value: plan.Archers, Building: plan.Rams));
            var band = _session.Units.All.Where(u => WarbandRules.IsMember(u)).Select(u => u.Id).ToList();
            var center = own.Count > 0 ? _session.Buildings.Get(own[0]).GetFootprint() : tf;
            _authority.Handle(me, new DebugTroopsCommand("spawn", MilitaryRules.Warrior, center.CenterX - 4, center.CenterZ, 3));
            _world.TeleportPlayer(center.CenterX - 6, center.CenterZ - 8);
            rig.RotateTo(0f);
            rig.ZoomTo(24f, 55f);
            rig.SnapToTarget();
            bool rammed = await WaitFor(() => _authority.RamBlows > blows0, 60);
            bool shot = await WaitFor(() => _authority.EnemyArrows > arrows0, 20);
            await Shot(dir, "siege_warband");
            float ownHp1 = own.Sum(id => _session.Buildings.Get(id) is { } b ? DefenseRules.Health(b) : 0f);
            var kinds = band.Select(id => _session.Units.Get(id)?.Kind).Where(k => k != null).GroupBy(k => k).Select(k => $"{k.Count()}× {k.Key}");
            GD.Print($"[auto] siege: warband {band.Count} ({string.Join(", ", kinds)}), ram blows {_authority.RamBlows - blows0}, archer arrows {_authority.EnemyArrows - arrows0}, own palisade {ownHp0:0} -> {ownHp1:0} ok={band.Count == plan.Total && rammed && shot}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] siege: failed {e.Message} ok=False");
        }
        finally
        {
            TroopWindow.Find(_hud)?.Close();
            units?.Select(Array.Empty<long>());
            _authority.ClearEnemies();
            _authority.ClearTroops(team);
            foreach (long id in placed) _authority.Buildings.Remove(id);
            _authority.PvpEnabled = pvp0;
            var rel = _authority.Teams.RelationOf(team, foe);
            if (rel != null) _authority.Teams.Data.Relations.Remove(rel);
            if (!had) tech.Team(team).Researched.Remove(MilitaryRules.TechRam);
            tech.Raise(team);
            _authority.EnemyMode = mode0;
        }
        GD.Print("[auto] siege: done");
    }

    /// <summary>
    /// Tour step "raids": a bandit camp 70 m from the town centre announces a raid (debug "camp-raid" with 8 s of warning:
    /// notice and countdown); then the attackers the threat budget allows come from the camp's side and walk towards the
    /// village, while the camp's own bandits stay at home. Prints "[auto] raids: … ok=…".
    /// </summary>
    async Task TourRaids(string dir)
    {
        var p = _world?.Player;
        var tech = _session?.Tech;
        const int team = VillageRules.DefaultTeam;
        var me = NetConst.HostNetId;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        if (p == null || _authority == null || tc == null || tech == null)
        {
            GD.Print("[auto] raids: setup ok=False (no player, authority or town centre)");
            return;
        }
        var rig = _world.Rig;
        var mode0 = _authority.EnemyMode;
        var notices = new List<string>();
        var sent = new List<(int Team, RaidPlan Plan, string Source)>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        void OnSent(int t, RaidPlan plan, string source) => sent.Add((t, plan, source));
        _session.Actions.EventReceived += OnEvent;
        _authority.WarbandSent += OnSent;
        _authority.EnemyMode = EnemyMode.Normal;
        try
        {
            _authority.ClearEnemies();
            bool raised = TechRules.AgeIndex(tech.Of(team)) < TechDatabase.AgeIndex("age.village");
            if (raised)
            {
                tech.Team(team).Age = "age.village";
                tech.Raise(team);
            }
            var tf = tc.GetFootprint();
            double cx = tf.CenterX, cz = tf.CenterZ + 70; // the camp lies south
            _authority.Handle(me, new DebugSpawnEnemyCommand(CombatRules.Bandit, cx, cz, 3));
            await Wait(0.3);
            _authority.Handle(me, new DebugTroopsCommand("camp-raid", X: cx, Z: cz, Value: 8));
            bool warned = await WaitFor(() => notices.Any(n => n.StartsWith("Angriff in")) && UI.RaidHud.Find(_hud)?.Showing == true, 3) && sent.Count == 0;
            await Shot(dir, "raids_warning");
            bool came = await WaitFor(() => sent.Count > 0, 14);
            var band = _session.Units.All.Where(u => WarbandRules.IsMember(u)).ToList();
            var plan = sent.Count > 0 ? sent[0].Plan : new RaidPlan();
            var facts = _authority.FactsOf(team);
            bool notice = await WaitFor(() => notices.Any(n => n.Contains("aus Süd")), 5); // 0.43: from where they really appeared (Süden, Südosten or Südwesten)
            double d0 = band.Count == 0 ? 0 : band.Average(u => tf.DistanceTo(u.X, u.Z));
            if (band.Count > 0)
            {
                _world.TeleportPlayer(band[0].X - 2, band[0].Z - 6);
                rig.RotateTo(Mathf.Pi); // looking south at the warband
                rig.ZoomTo(18f, 50f);
                rig.SnapToTarget();
            }
            await Wait(raised ? 4 : 1.2); // the "Neues Zeitalter" banner fades
            await Shot(dir, "raids_warband");
            await Wait(4);
            bool home = _session.Units.All.Count(u => u.Kind == CombatRules.Bandit && !WarbandRules.IsMember(u) && Dist(u.X, u.Z, cx, cz) < 25) == 3;
            double d1 = band.Count == 0 ? 0 : band.Where(u => _session.Units.Get(u.Id) != null).DefaultIfEmpty(band[0]).Average(u => tf.DistanceTo(u.X, u.Z));
            GD.Print($"[auto] raids: warband came {came} ({(sent.Count > 0 ? sent[0].Source : "-")}: {plan.Text()}; budget for {facts}), camp at home {home}, members {band.Count}, warned {warned}, notice '{notices.LastOrDefault(n => n.Contains("aus Süd"))}', distance to the town centre {d0:0} -> {d1:0} m ok={came && sent[0].Source == "camp" && band.Count == plan.Total && plan.Total >= 1 && warned && home && notice && d1 < d0}");
            _world.TeleportPlayer(tf.CenterX - 4, tf.CenterZ - 8);
        }
        catch (Exception e)
        {
            GD.Print($"[auto] raids: failed {e.Message} ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _authority.WarbandSent -= OnSent;
            _authority.ClearEnemies();
            _authority.EnemyMode = mode0;
        }
        GD.Print("[auto] raids: done");
    }

    // ---------------------------------------------------------------- multiplayer (groups cavalry, siege, raids)

    bool _siegeDone;

    /// <summary>
    /// MP roles "sga" (Reni) and "sgb" (Bodo) on their own server with PvP on, both team 1 at first.
    /// cavalry: Reni builds a Stall (debug), training a Reiter is refused ("Benötigt: Forschung"), she researches
    /// "Reiterei" there (time skipped), trains two Reiter; Bodo sees them. raids: Reni calls a warband (debug); both
    /// see its bandit warriors and archer, Bodo sees an archer's arrow; the Reiter and Krieger beat it. siege: Bodo
    /// founds "Burgmark" and puts up a Kaserne; Reni's Rammbock order on it is refused (no war), Bodo declares war,
    /// the order works and Bodo sees his Kaserne lose health. Prints "[mp] cavalry|raids|siege: … ok=…".
    /// </summary>
    async Task MpSiege(string role, IPlayerDirectory dir)
    {
        bool a = role == "sga";
        var notices = new List<string>();
        int arrows = 0;
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
            if (e is TroopArrowEvent t && _session.Units.Get(t.Unit) is { } s && s.Kind == WarbandRules.BanditArcher) arrows++;
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            await WaitFor(() => dir.Players.Count >= 2 || !InGame, 60);
            if (!InGame) return;
            var p = _world.Player;
            const int team = VillageRules.DefaultTeam;
            List<Unit> Mine(string kind) => _session.Units.All.Where(u => u.Kind == kind && u.Team == team).OrderBy(u => u.Id).ToList();
            if (a)
            {
                // cavalry
                _session.Actions.Send(new DebugTroopsCommand("age", TechDatabase.Get(MilitaryRules.TechCavalry).Age));
                int sx = (int)Math.Floor(p.WorldX) + 3, sz = (int)Math.Floor(p.WorldZ) - 2;
                _session.Actions.Send(new DebugTroopsCommand("building", MilitaryRules.Stable, sx, sz));
                _session.Actions.Send(new DebugTroopsCommand("building", MilitaryRules.Barracks, sx - 9, sz));
                _session.Actions.Send(new DebugTroopsCommand("building", WarAcademyRules.WarAcademy, sx - 9, sz - 7)); // 0.37: Reiterei is researched there; 0.39: 6×6
                _session.Actions.Send(new DebugGrantCommand(VillageRules.Food, 400));
                _session.Actions.Send(new DebugGrantCommand("item.wood", 400));
                _session.Actions.Send(new DebugGrantCommand("item.stone", 180));
                _session.Actions.Send(new DebugGrantCommand("item.planks", 100)); // 0.36: the research costs planks, 0.45: and iron
                _session.Actions.Send(new DebugGrantCommand(IronRules.Bar, 10));
                TourGrantWeapons(); // 0.34: Reiter pay a sword
                await WaitFor(() => !InGame || _session.Village.Count(team, "item.stone") >= 100 && _session.Buildings.All.Any(b => b.Def == MilitaryRules.Stable && b.X == sx && b.Z == sz), 15);
                var stable = _session.Buildings.All.FirstOrDefault(b => b.Def == MilitaryRules.Stable && b.X == sx && b.Z == sz);
                var barracks = _session.Buildings.All.FirstOrDefault(b => b.Def == MilitaryRules.Barracks && b.X == sx - 9 && b.Z == sz);
                Building academy = null;
                await WaitFor(() => !InGame || (academy = _session.Buildings.All.FirstOrDefault(b => b.Def == WarAcademyRules.WarAcademy && b.X == sx - 9 && b.Z == sz - 7)) != null, 10);
                if (stable == null || barracks == null || academy == null)
                {
                    GD.Print("[mp] cavalry: Stall, Kaserne or Kriegsakademie missing ok=False");
                    return;
                }
                int n0 = notices.Count;
                _session.Actions.Send(new TrainTroopsCommand(stable.Id, MilitaryRules.Cavalry, 1));
                bool refused = await WaitFor(() => !InGame || notices.Skip(n0).Any(n => n.Contains("Benötigt: Forschung")), 10);
                bool empty = (_session.Buildings.Get(stable.Id)?.Troops?.Queue?.Count ?? 0) == 0;
                _session.Actions.Send(new ResearchCommand(MilitaryRules.TechCavalry, academy.Id)); // 0.37
                bool queuedTech = await WaitFor(() => !InGame || _session.Tech.Of(team).Queue.Any(j => j.Id == MilitaryRules.TechCavalry), 10);
                for (int i = 0; i < 4 && !_session.Tech.Of(team).Has(MilitaryRules.TechCavalry); i++)
                {
                    _session.Actions.Send(new DebugTroopsCommand("research", Value: 60));
                    await Wait(0.6);
                }
                bool researched = await WaitFor(() => !InGame || _session.Tech.Of(team).Has(MilitaryRules.TechCavalry), 10);
                foreach (var c in MilitaryRules.Get(MilitaryRules.Cavalry).Cost) // 0.45: the research took most of the stock
                    _session.Actions.Send(new DebugGrantCommand(c.Item, c.Amount * 2));
                await WaitFor(() => !InGame || MilitaryRules.Get(MilitaryRules.Cavalry).Cost.All(c => _session.Village.Count(team, c.Item) >= c.Amount * 2), 5);
                _session.Actions.Send(new TrainTroopsCommand(stable.Id, MilitaryRules.Cavalry, 2));
                await WaitFor(() => !InGame || _session.Buildings.Get(stable.Id)?.Troops?.Queue?.Count == 2, 10);
                for (int i = 0; i < 4 && Mine(MilitaryRules.Cavalry).Count < 2; i++)
                {
                    _session.Actions.Send(new DebugTroopsCommand("advance", Building: stable.Id, Value: 40));
                    await Wait(0.6);
                }
                bool trained = await WaitFor(() => !InGame || Mine(MilitaryRules.Cavalry).Count >= 2, 10);
                GD.Print(Inv($"[mp] cavalry: locked refused={refused} queue empty={empty} research queued={queuedTech} researched={researched} Reiter={Mine(MilitaryRules.Cavalry).Count} ok={refused && empty && queuedTech && researched && trained}"));

                // raids
                await Wait(2); // Bodo checks the Reiter
                _session.Actions.Send(new DebugTroopsCommand("spawn", MilitaryRules.Warrior, p.WorldX - 3, p.WorldZ + 3, 4));
                _session.Actions.Send(new DebugTroopsCommand("warband", X: p.WorldX + 30, Z: p.WorldZ + 4, Count: 2, Value: 1));
                bool seen = await WaitFor(() => !InGame || _session.Units.All.Count(u => WarbandRules.IsMember(u)) >= 3 || _session.Units.All.Count(u => CombatRules.IsBanditKind(u.Kind) && u.Kind != CombatRules.Bandit) >= 3, 15);
                var band = _session.Units.All.Where(u => CombatRules.IsBanditKind(u.Kind) && u.Kind != CombatRules.Bandit).Select(u => u.Id).ToList();
                var kinds = band.Select(id => _session.Units.Get(id)?.Kind).Where(k => k != null).Distinct().OrderBy(k => k).ToList();
                var riderIds = Mine(MilitaryRules.Cavalry).Select(u => u.Id).ToList();
                bool beaten = await WaitFor(() => !InGame || band.All(id => _session.Units.Get(id) == null), 60);
                for (int round = 0; !beaten && round < 3; round++)
                {
                    var left = band.Select(id => _session.Units.Get(id)).FirstOrDefault(u => u != null);
                    var ids = _session.Units.All.Where(u => u.Team == team && MilitaryRules.IsSoldier(u) && !MilitaryRules.IsSiege(u)).Select(u => u.Id).ToList();
                    if (left != null && ids.Count > 0) _session.Actions.Send(new UnitOrderCommand(ids, UnitOrder.Attack, left.X, left.Z, null, left.Id));
                    beaten = await WaitFor(() => !InGame || band.All(id => _session.Units.Get(id) == null), 30);
                }
                GD.Print(Inv($"[mp] raids: warband seen={seen} units={band.Count} kinds={string.Join(",", kinds)} beaten={beaten} ok={seen && band.Count == 3 && kinds.Contains(WarbandRules.BanditArcher) && kinds.Contains(WarbandRules.BanditWarrior) && beaten}"));

                // siege (the soldiers of the raid leave: room for the ram)
                _session.Actions.Send(new DebugTroopsCommand("clear"));
                await WaitFor(() => !InGame || !_session.Units.All.Any(u => u.Team == team && MilitaryRules.IsSoldier(u)), 10);
                _session.Actions.Send(new DebugTroopsCommand("unlock", MilitaryRules.TechRam));
                await WaitFor(() => !InGame || _session.Tech.Of(team).Has(MilitaryRules.TechRam), 10);
                // 0.36: the ram costs stone and wood from the stockpile; the steps before may have used it up ("Dem Dorf fehlen: 20 Stein")
                foreach (var item in new[] { "item.stone", "item.wood" })
                    if (_session.Village.Count(team, item) < 60) _session.Actions.Send(new DebugGrantCommand(item, 60 - _session.Village.Count(team, item)));
                await WaitFor(() => !InGame || (_session.Village.Count(team, "item.stone") >= 60 && _session.Village.Count(team, "item.wood") >= 60), 5);
                _session.Actions.Send(new TrainTroopsCommand(barracks.Id, MilitaryRules.Ram, 1));
                await WaitFor(() => !InGame || _session.Buildings.Get(barracks.Id)?.Troops?.Queue?.Count == 1, 10);
                for (int i = 0; i < 4 && Mine(MilitaryRules.Ram).Count < 1; i++)
                {
                    _session.Actions.Send(new DebugTroopsCommand("advance", Building: barracks.Id, Value: 40));
                    await Wait(0.6);
                }
                await WaitFor(() => !InGame || Mine(MilitaryRules.Ram).Count >= 1, 10);
                var ram = Mine(MilitaryRules.Ram).FirstOrDefault();
                // Bodo's Kaserne (another clan)
                bool target = await WaitFor(() => !InGame || _session.Buildings.All.Any(b => b.Def == MilitaryRules.Barracks && VillageRules.TeamOf(b) != team), 90);
                var foeBuilding = _session.Buildings.All.FirstOrDefault(b => b.Def == MilitaryRules.Barracks && VillageRules.TeamOf(b) != team);
                if (ram == null || foeBuilding == null)
                {
                    GD.Print(Inv($"[mp] siege: ram={ram != null} target={target} ok=False"));
                    return;
                }
                int foe = VillageRules.TeamOf(foeBuilding);
                var ff = foeBuilding.GetFootprint();
                n0 = notices.Count;
                _session.Actions.Send(new UnitOrderCommand(new List<long> { ram.Id }, UnitOrder.Build, ff.CenterX, ff.CenterZ, null, foeBuilding.Id));
                bool noWar = await WaitFor(() => !InGame || notices.Skip(n0).Any(n => n == DiplomacyRules.TextNotAtWar), 10);
                bool war = await WaitFor(() => !InGame || _session.Teams.Stance(team, foe) == DiplomacyStance.War, 60);
                _session.Actions.Send(new UnitOrderCommand(new List<long> { ram.Id }, UnitOrder.Build, ff.CenterX, ff.CenterZ, null, foeBuilding.Id));
                bool ordered = await WaitFor(() => !InGame || _session.Units.Get(ram.Id) is { } r && r.Order == UnitOrder.Build && r.Target == foeBuilding.Id, 10);
                float hp0 = DefenseRules.Health(foeBuilding);
                bool hurt = await WaitFor(() => !InGame || _session.Buildings.Get(foeBuilding.Id) is not { } fb || DefenseRules.Health(fb) < hp0, 60);
                var fbNow = _session.Buildings.Get(foeBuilding.Id);
                GD.Print(Inv($"[mp] siege: refused without war={noWar} war={war} ram ordered={ordered} enemy Kaserne {hp0:0} -> {(fbNow == null ? 0 : DefenseRules.Health(fbNow)):0} ok={noWar && war && ordered && hurt}"));
                await Wait(6); // Bodo checks
                _session.Actions.Send(new DebugTroopsCommand("clear"));
                await Wait(1);
            }
            else
            {
                // cavalry: Bodo sees Reni's Reiter.
                bool riders = await WaitFor(() => !InGame || Mine(MilitaryRules.Cavalry).Count >= 2, 120);
                GD.Print(Inv($"[mp] cavalry: other sees Reiter={Mine(MilitaryRules.Cavalry).Count} ok={riders && Mine(MilitaryRules.Cavalry).Count >= 2}"));
                // raids: the warband and an archer's arrow
                bool seen = await WaitFor(() => !InGame || _session.Units.All.Count(u => CombatRules.IsBanditKind(u.Kind) && u.Kind != CombatRules.Bandit) >= 3, 40);
                var kinds = _session.Units.All.Where(u => CombatRules.IsBanditKind(u.Kind) && u.Kind != CombatRules.Bandit).Select(u => u.Kind).Distinct().OrderBy(k => k).ToList();
                bool arrow = await WaitFor(() => !InGame || arrows > 0, 30);
                GD.Print(Inv($"[mp] raids: other sees warband={seen} kinds={string.Join(",", kinds)} archer arrows={arrows} ok={seen && kinds.Contains(WarbandRules.BanditArcher) && arrow}"));
                await WaitFor(() => !InGame || !_session.Units.All.Any(u => CombatRules.IsBanditKind(u.Kind) && u.Kind != CombatRules.Bandit), 90);
                // siege: own clan, a Kaserne, war once Reni's ram was refused.
                bool ram = await WaitFor(() => !InGame || Mine(MilitaryRules.Ram).Count >= 1, 60);
                _session.Actions.Send(new DiplomacyCommand("found", Name: "Burgmark"));
                await WaitFor(() => !InGame || VillageRules.LocalTeam != team, 15);
                int mine = VillageRules.LocalTeam;
                var r0 = Mine(MilitaryRules.Ram).FirstOrDefault();
                double kx = (r0?.X ?? p.WorldX) + 2, kz = (r0?.Z ?? p.WorldZ) + 10;
                _session.Actions.Send(new DebugTroopsCommand("building", MilitaryRules.Barracks, kx, kz));
                await WaitFor(() => !InGame || _session.Buildings.All.Any(b => b.Def == MilitaryRules.Barracks && VillageRules.TeamOf(b) == mine), 15);
                var own = _session.Buildings.All.FirstOrDefault(b => b.Def == MilitaryRules.Barracks && VillageRules.TeamOf(b) == mine);
                await Wait(8); // Reni's order without war is refused first
                _session.Actions.Send(new DiplomacyCommand("war", team));
                bool war = await WaitFor(() => !InGame || _session.Teams.Stance(mine, team) == DiplomacyStance.War, 15);
                float hp0 = own == null ? 0 : DefenseRules.Health(own);
                bool hurt = own != null && await WaitFor(() => !InGame || _session.Buildings.Get(own.Id) is not { } b || DefenseRules.Health(b) < hp0, 60);
                var now = own == null ? null : _session.Buildings.Get(own.Id);
                GD.Print(Inv($"[mp] siege: other clan team={mine} ram seen={ram} war={war} own Kaserne {hp0:0} -> {(now == null ? 0 : DefenseRules.Health(now)):0} ok={ram && mine != team && war && hurt}"));
                await Wait(4);
            }
        }
        catch (Exception e)
        {
            GD.Print($"[mp] siege: failed {e.Message} ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _siegeDone = true;
        }
    }
}
