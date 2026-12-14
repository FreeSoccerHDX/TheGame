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

// 0.30 military: the single-player tour step "military" and the multiplayer step (MpMilitary).
public partial class Main
{
    /// <summary>
    /// Tour step "military" (after workers, village): a Kaserne, a Schießstand and a house on free ground; a click
    /// on the Kaserne opens the troop window, "Ausbilden" (real clicks) queues two Krieger and a Speerträger, the
    /// rally point is set by "Sammelpunkt setzen" + right click; the Schießstand trains two Bogenschützen (training
    /// time skipped by debug command). The soldiers are box-selected (rings, panel "… Soldaten ausgewählt"), moved
    /// by right click, G holds the position, V switches the stance, Ctrl+1 / 1 store and recall the group; three
    /// bandits come and die (arrows fly, experience); T + right click starts a patrol. Prints "[auto] military: … ok=…".
    /// </summary>
    async Task TourMilitary(string dir)
    {
        var p = _world?.Player;
        var units = _world?.Units;
        var tech = _session?.Tech;
        const int team = VillageRules.DefaultTeam;
        var me = NetConst.HostNetId;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        if (p == null || units == null || _authority == null || tc == null || tech == null)
        {
            GD.Print("[auto] military: setup ok=False (no player, units, authority or town centre)");
            return;
        }
        var rig = _world.Rig;
        var mode0 = _authority.EnemyMode;
        _authority.EnemyMode = EnemyMode.Normal;
        try
        {
            // 0) Dorf age, a Kaserne, a Schießstand and a house on free ground; stock for the training.
            if (TechRules.AgeIndex(tech.Of(team)) < TechDatabase.AgeIndex("age.village"))
            {
                tech.Team(team).Age = "age.village";
                tech.Raise(team);
            }
            // 0.33: Speerträger and Bogenschützen need their research (TourCavalry shows the unlock itself).
            foreach (var id in new[] { MilitaryRules.TechSpearman, MilitaryRules.TechArcher })
                if (!tech.Team(team).Researched.Contains(id)) tech.Team(team).Researched.Add(id);
            tech.Raise(team);
            _authority.VillageDeposit(team, "item.wood", 300); // 0.33: before OpenGround (it checks the cost too)
            _authority.VillageDeposit(team, "item.stone", 120);
            _authority.VillageDeposit(team, "item.bread", 60);
            var bdef = BuildingDatabase.Get(MilitaryRules.Barracks);
            var tf = tc.GetFootprint();
            if (OpenGround(bdef, tf.CenterX - 20, tf.CenterZ + 20, 12, 160, noUnits: true) is not { } g)
            {
                GD.Print("[auto] military: free ground ok=False");
                return;
            }
            int gx = (int)Math.Floor(g.X), gz = (int)Math.Floor(g.Z);
            string owner = Gnomeworks.Core.GameSettings.Current.PlayerId;
            var barracks = _session.Buildings.Add(new Building { Def = MilitaryRules.Barracks, X = gx - 5, Z = gz - 2, Team = team, Owner = owner });
            var range = _session.Buildings.Add(new Building { Def = MilitaryRules.ArcheryRange, X = gx + 2, Z = gz - 2, Team = team, Owner = owner });
            _session.Buildings.Add(new Building { Def = "building.house", X = gx - 1, Z = gz + 5, Team = team, Owner = owner });
            _session.Buildings.Add(new Building { Def = "building.house", X = gx + 3, Z = gz + 5, Team = team, Owner = owner });
            // Full tour: earlier steps leave many workers (manygnomes); extra houses out of view give room for 12 soldiers.
            int residents = _session.Units.All.Count(u => u.Team == team);
            for (int i = 0; VillageRules.Capacity(_session.Buildings.All, team) < residents + 12 && i < 60; i++)
                _session.Buildings.Add(new Building { Def = "building.house", X = gx - 60 - (i % 10) * 5, Z = gz + 40 + (i / 10) * 5, Team = team, Owner = owner });
            _world.TeleportPlayer(gx - 3.5, gz - 5);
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
            await Frames(3);
            bool models = _world.Buildings.NodeOf(barracks.Id)?.GetNodeOrNull("Model") != null && _world.Buildings.NodeOf(range.Id)?.GetNodeOrNull("Model") != null;
            await Shot(dir, "military_buildings");
            GD.Print($"[auto] military: Kaserne #{barracks.Id}, Schießstand #{range.Id} at ({gx}, {gz}), models {models}, hover verb '{BuildingUseRules.Verb(BuildingDatabase.Get(MilitaryRules.ArcheryRange))}' ok={models && BuildingUseRules.Verb(bdef) == "ausbilden"}");

            TourGrantWeapons(); // 0.34: every soldier costs a weapon from the stockpile (TourWeapons.cs)
            // 1) The Kaserne opens the troop window; "Ausbilden" queues two Krieger and a Speerträger (real clicks).
            UseBuildingNow(barracks);
            await Wait(0.4); // the cards are laid out

            var w = TroopWindow.Find(_hud);
            bool open = w != null && w.IsOpen && w.BuildingId == barracks.Id;
            int food0 = _authority.Village.Count(team, VillageRules.Food);
            if (open)
            {
                Click(w.TrainRect(MilitaryRules.Warrior).GetCenter());
                await Frames(3);
                Click(w.TrainRect(MilitaryRules.Warrior).GetCenter());
                await Frames(3);
                Click(w.TrainRect(MilitaryRules.Spearman).GetCenter());
                await Frames(6);
            }
            int queued = barracks.Troops?.Queue?.Count ?? 0;
            bool paid = _authority.Village.Count(team, VillageRules.Food) < food0;
            await Wait(0.4);
            await Shot(dir, "military_troop_window");
            GD.Print($"[auto] military: troop window open {open}, queue {queued} ('{w?.QueueText}'), paid {paid}, '{w?.PopulationText}' ok={open && queued == 3 && paid}");

            // 2) Rally point: "Sammelpunkt setzen", then a left click on the ground.
            double rx = gx - 3.5, rz = gz - 12;
            if (open) Click(w.RallyRect.GetCenter());
            await Frames(3);
            bool pending = TroopWindow.PendingRally == barracks.Id && !w.IsOpen;
            Click(Screen(rx, rz));
            await Frames(6);
            bool rally = barracks.Troops?.Rally == true && Math.Abs(barracks.Troops.RallyX - rx) < 1.5 && Math.Abs(barracks.Troops.RallyZ - rz) < 1.5;
            GD.Print($"[auto] military: rally pending {pending}, set {rally} ({barracks.Troops?.RallyX:0.0}, {barracks.Troops?.RallyZ:0.0}) ok={pending && rally && TroopWindow.PendingRally == 0}");

            // 3) The Schießstand trains two archers; the training time is skipped (debug), the soldiers come out.
            _world.TeleportPlayer(gx + 4, gz - 3.6); // in reach of the Schießstand (the authority checks it)
            await Wait(0.5);
            UseBuildingNow(range);
            await Wait(0.4);
            bool rangeOpen = w.IsOpen && w.BuildingId == range.Id;
            if (rangeOpen)
            {
                Click(w.TrainRect(MilitaryRules.Archer).GetCenter());
                await Frames(3);
                Click(w.TrainRect(MilitaryRules.Archer).GetCenter());
                await Frames(4);
            }
            int archersQueued = range.Troops?.Queue?.Count ?? 0;
            w.Close();
            int before = _session.Units.All.Count(u => MilitaryRules.IsSoldier(u) && u.Team == team);
            for (int i = 0; i < 4; i++)
            {
                _authority.Handle(me, new DebugTroopsCommand("advance", Building: barracks.Id, Value: 40));
                _authority.Handle(me, new DebugTroopsCommand("advance", Building: range.Id, Value: 40));
                await Wait(0.3);
            }
            bool trained = await WaitFor(() => _session.Units.All.Count(u => MilitaryRules.IsSoldier(u) && u.Team == team) >= before + 5, 10);
            var soldiers = _session.Units.All.Where(u => MilitaryRules.IsSoldier(u) && u.Team == team).OrderByDescending(u => u.Id).Take(5).ToList();
            bool atRally = await WaitFor(() => soldiers.Where(u => u.Kind != MilitaryRules.Archer).All(u => Math.Abs(u.X - rx) < 4 && Math.Abs(u.Z - rz) < 4), 20);
            GD.Print($"[auto] military: Schießstand window {rangeOpen}, archers queued {archersQueued}, trained {soldiers.Count} ({string.Join(", ", soldiers.Select(u => MilitaryRules.Get(u.Kind).Name))}), Kaserne troops at the rally point {atRally} ok={rangeOpen && archersQueued == 2 && trained && atRally}");

            // 4) Box selection: rings, the panel and the hint.
            _world.TeleportPlayer(rx + 1, rz + 4); // 0.37: north of the bigger Kaserne, so its model does not cover the view
            rig.SnapToTarget();
            await Wait(0.6);
            var archers = soldiers.Where(u => u.Kind == MilitaryRules.Archer).ToList();
            _authority.OrderUnits(me, new UnitOrderCommand(archers.Select(u => u.Id).ToList(), UnitOrder.Move, rx + 3, rz));
            await WaitFor(() => archers.All(u => Math.Abs(u.X - rx - 3) < 3 && Math.Abs(u.Z - rz) < 3), 20);
            await Wait(0.3);
            var pts = soldiers.Select(u => Screen(u.X, u.Z, 0.55f)).ToList();
            var rect = new Rect2(pts.Aggregate((a, b) => new Vector2(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y))) - new Vector2(30, 30), Vector2.Zero);
            rect = rect.Expand(pts.Aggregate((a, b) => new Vector2(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y))) + new Vector2(30, 30));
            int boxed = units.BoxSelect(rect, false);
            bool allSel = soldiers.All(u => units.Selected.Contains(u.Id));
            await Wait(0.4);
            await Shot(dir, "military_selected");
            string panel = units.Panel.PanelText;
            GD.Print($"[auto] military: box selected {boxed} (all five {allSel}), panel '{panel}', hint '{units.Panel.Hint}' ok={allSel && panel.Contains("Soldaten ausgewählt") && units.Panel.Hint == UnitView.TroopHintText}");

            // 5) Groups (Ctrl+1 / 1), move by right click, G = hold, V = stance.
            PushKeyCtrl(Key.Key1);
            await Frames(3);
            units.Select(Array.Empty<long>());
            await Frames(2);
            PressKey(Key.Key1);
            await Frames(3);
            bool group = soldiers.All(u => units.Selected.Contains(u.Id));
            double mx = rx + 2, mz = rz + 6; // 0.37: further from the bigger (5 m high) Kaserne, whose model covered the old spot
            Click(Screen(mx, mz), MouseButton.Right);
            await Frames(3);
            bool moveSent = units.LastOrder?.Order == UnitOrder.Move;
            bool moved = await WaitFor(() => soldiers.All(u => Dist(u.X, u.Z, mx, mz) < 4.5), 20);
            PressKey(Key.G);
            await Wait(0.4);
            bool hold = soldiers.All(u => u.Holding && u.Stance == (byte)TroopStance.Attack); // 0.34: a flag apart from the stance
            PressKey(Key.V);
            await Wait(0.4);
            bool defend = soldiers.All(u => u.Stance == (byte)TroopStance.Defend && u.Holding);
            PressKey(Key.G);
            for (int i = 0; i < 3; i++)
            {
                await Wait(0.3);
                PressKey(Key.V); // Fliehen, Standhaft, Angreifen
            }
            await Wait(0.4);
            bool aggressive = soldiers.All(u => u.Stance == (byte)TroopStance.Attack && !u.Holding);
            GD.Print($"[auto] military: group 1 recalled {group}, move by right click {moveSent} arrived {moved}, G hold {hold}, V Verteidigen {defend}, G off and V round to Angreifen {aggressive} ok={group && moveSent && moved && hold && defend && aggressive}");

            // 6) Bandits come: the soldiers fight them (arrows fly), gain experience.
            int arrows0 = _world.Buildings.ArrowsSeen;
            int xp0 = soldiers.Sum(u => u.Xp);
            _authority.Handle(me, new DebugSpawnEnemyCommand(CombatRules.Bandit, mx + 1, mz + 13, 3));
            var bandits = _session.Units.All.Where(u => u.Kind == CombatRules.Bandit && Dist(u.X, u.Z, mx, mz) < 25).Select(u => u.Id).ToList();
            bool engaged = await WaitFor(() => soldiers.Any(u => u.Activity == UnitActivity.Work), 15);
            await Wait(0.6);
            await Shot(dir, "military_fight");
            bool won = await WaitFor(() => bandits.All(id => _session.Units.Get(id) == null), 30);
            // A bandit that ran out of the guard radius is attacked on order, like a player would.
            for (int round = 0; !won && round < 3; round++)
            {
                var left = bandits.Select(id => _session.Units.Get(id)).Where(u => u != null).ToList();
                var ids = soldiers.Where(u => _session.Units.Get(u.Id) != null).Select(u => u.Id).ToList();
                if (left.Count > 0 && ids.Count > 0) _authority.Handle(me, new UnitOrderCommand(ids, UnitOrder.Attack, left[0].X, left[0].Z, null, left[0].Id));
                won = await WaitFor(() => bandits.All(id => _session.Units.Get(id) == null), 20);
            }
            await Wait(0.5);
            int alive = soldiers.Count(u => _session.Units.Get(u.Id) != null);
            int xp1 = soldiers.Where(u => _session.Units.Get(u.Id) != null).Sum(u => u.Xp);
            await Shot(dir, "military_after_fight");
            GD.Print($"[auto] military: {bandits.Count} bandits, engaged {engaged}, all dead {won}, arrows seen {_world.Buildings.ArrowsSeen - arrows0}, soldiers alive {alive}/5, xp {xp0} -> {xp1} ok={bandits.Count == 3 && engaged && won && _world.Buildings.ArrowsSeen > arrows0 && alive >= 3 && xp1 > xp0}");

            // 7) T, a left click for the point, a right click to finish: patrol.
            var living = soldiers.Where(u => _session.Units.Get(u.Id) != null).Select(u => u.Id).ToList();
            units.Select(living);
            await Frames(2);
            _hud.Inventory.Close(); // an earlier step may have left it open over the spot
            PressKey(Key.T);
            await Frames(3);
            bool patrolMode = units.PatrolMode;
            Click(Screen(mx + 10, mz));
            await Frames(3);
            Click(Screen(mx + 10, mz), MouseButton.Right);
            await Frames(4);
            bool patrol = living.All(id => _session.Units.Get(id)?.Order == UnitOrder.Patrol);
            await Wait(1.5);
            await Shot(dir, "military_patrol");
            GD.Print($"[auto] military: patrol mode {patrolMode}, patrolling {patrol}, hint '{units.Panel.Hint}' ok={patrolMode && patrol && units.LastTroopCommand?.Op == "patrol"}");
            units.Select(Array.Empty<long>());
        }
        catch (Exception e)
        {
            GD.Print($"[auto] military: failed {e.Message} ok=False");
        }
        finally
        {
            TroopWindow.Find(_hud)?.Close();
            TroopWindow.PendingRally = 0;
            _authority.ClearEnemies();
            _authority.ClearTroops(team);
            _authority.EnemyMode = mode0;
        }
        GD.Print("[auto] military: done");
    }

    // ---------------------------------------------------------------- server log and multiplayer

    /// <summary>Authority side: "[military] …" lines (commands, training, refusals) for the MP test.</summary>
    void InitMilitary(GameAuthority authority)
    {
        authority.MilitaryChanged -= OnMilitaryChanged;
        authority.MilitaryChanged += OnMilitaryChanged;
    }

    static void OnMilitaryChanged(string text) => GD.Print($"[military] {text}");

    bool _milDone;

    /// <summary>
    /// MP group "military" (roles "mila" and "milb" on their own server, both team 1 at first): mila puts up a Kaserne
    /// (debug), trains two Krieger from the stockpile (training time skipped by debug command), moves them and sets
    /// them defensive; milb (same team) sees them, holds them and moves them – mila sees that. Then milb founds an own
    /// faction: his stance and move orders for the same soldiers are refused (notice) and change nothing; mila checks
    /// the soldiers kept her team's orders. Prints "[mp] military: … ok=…".
    /// </summary>
    async Task MpMilitary(string role, IPlayerDirectory dir)
    {
        bool a = role == "mila";
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            await WaitFor(() => dir.Players.Count >= 2 || !InGame, 60);
            if (!InGame) return;
            var p = _world.Player;
            List<Unit> Troops() => _session.Units.All.Where(u => MilitaryRules.IsSoldier(u) && u.Team == VillageRules.DefaultTeam).OrderBy(u => u.Id).ToList();
            if (a)
            {
                // 1) Kaserne next to the hero, stock, train two Krieger.
                int bx = (int)Math.Floor(p.WorldX) + 2, bz = (int)Math.Floor(p.WorldZ) - 1;
                _session.Actions.Send(new DebugTroopsCommand("building", MilitaryRules.Barracks, bx, bz));
                await WaitFor(() => !InGame || _session.Buildings.All.Any(b => b.Def == MilitaryRules.Barracks && b.X == bx && b.Z == bz), 15);
                var barracks = _session.Buildings.All.FirstOrDefault(b => b.Def == MilitaryRules.Barracks && b.X == bx && b.Z == bz);
                if (barracks == null)
                {
                    GD.Print("[mp] military: train Kaserne missing ok=False");
                    return;
                }
                _session.Actions.Send(new DebugGrantCommand(VillageRules.Food, 200));
                _session.Actions.Send(new DebugGrantCommand("item.wood", 200));
                _session.Actions.Send(new DebugGrantCommand("item.stone", 60));
                TourGrantWeapons(); // 0.34: troops pay a weapon
                await WaitFor(() => !InGame || _session.Village.Count(VillageRules.DefaultTeam, "item.stone") >= 20, 15);
                int food0 = _session.Village.Count(VillageRules.DefaultTeam, VillageRules.Food);
                _session.Actions.Send(new TrainTroopsCommand(barracks.Id, MilitaryRules.Warrior, 2));
                bool queued = await WaitFor(() => !InGame || _session.Buildings.Get(barracks.Id)?.Troops?.Queue?.Count == 2, 15); // the mirror replaces the building on every update
                bool paid = _session.Village.Count(VillageRules.DefaultTeam, VillageRules.Food) < food0;
                for (int i = 0; i < 3 && Troops().Count < 2; i++)
                {
                    _session.Actions.Send(new DebugTroopsCommand("advance", Building: barracks.Id, Value: 30));
                    await Wait(0.5);
                }
                bool trained = await WaitFor(() => !InGame || Troops().Count >= 2, 15);
                var troops = Troops();
                GD.Print(Inv($"[mp] military: train queued={queued} paid={paid} soldiers={troops.Count} ({string.Join(", ", troops.Select(u => $"#{u.Id} {u.Kind}"))}) ok={queued && paid && trained && troops.Count == 2}"));
                if (troops.Count < 2) return;
                var ids = troops.Select(u => u.Id).ToList();
                // 2) Move and stance defensive.
                double mx = p.WorldX - 6, mz = p.WorldZ + 6;
                _session.Actions.Send(new UnitOrderCommand(ids, UnitOrder.Move, mx, mz));
                bool moved = await WaitFor(() => !InGame || troops.All(u => Dist(u.X, u.Z, mx, mz) < 4), 25);
                _session.Actions.Send(new TroopCommand(ids, "stance", Value: (int)TroopStance.Defensive));
                bool defensive = await WaitFor(() => !InGame || troops.All(u => u.Stance == (byte)TroopStance.Defensive), 15);
                GD.Print(Inv($"[mp] military: commands moved={moved} defensive={defensive} at ({troops[0].X:0.0}, {troops[0].Z:0.0}) ok={moved && defensive}"));
                // 3) milb (same team) holds and moves them.
                bool held = await WaitFor(() => !InGame || troops.All(u => u.Holding && u.Stance == (byte)TroopStance.Defend), 40); // 0.34: hold is a flag, the stance stays
                bool movedByOther = await WaitFor(() => !InGame || troops.All(u => Dist(u.X, u.Z, mx, mz) > 4), 25);
                GD.Print(Inv($"[mp] military: other member's orders seen hold={held} moved={movedByOther} ok={held && movedByOther}"));
                // 4) milb founds an own faction: his orders must change nothing.
                await WaitFor(() => !InGame || _session.Teams.Teams.Count >= 1, 30);
                double sx = troops[0].X, sz = troops[0].Z;
                await Wait(8);
                bool kept = troops.All(u => u.Holding && u.Stance == (byte)TroopStance.Defend && u.Team == VillageRules.DefaultTeam) && Dist(troops[0].X, troops[0].Z, sx, sz) < 1.5;
                GD.Print(Inv($"[mp] military: after the other faction's orders stance={string.Join(",", troops.Select(u => MilitaryRules.StanceText(u)))} still={Dist(troops[0].X, troops[0].Z, sx, sz) < 1.5} ok={kept}"));
                await MpTroopControl(troops); // 0.34: stances, patrol points, archers in a tower (TourTroopControl.cs)
                _session.Actions.Send(new DebugTroopsCommand("clear"));
                await Wait(1);
            }
            else
            {
                // Same team: sees the soldiers, holds and moves them.
                bool seen = await WaitFor(() => !InGame || Troops().Count >= 2 && Troops().All(u => u.Stance == (byte)TroopStance.Defensive), 120);
                var troops = Troops();
                var ids = troops.Select(u => u.Id).ToList();
                if (!seen || ids.Count < 2)
                {
                    GD.Print($"[mp] military: member sees troops {troops.Count} ok=False");
                    return;
                }
                _session.Actions.Send(new TroopCommand(ids, "hold"));
                bool held = await WaitFor(() => !InGame || troops.All(u => u.Holding), 15); // 0.34
                double tx = troops[0].X + 7, tz = troops[0].Z;
                _session.Actions.Send(new UnitOrderCommand(ids, UnitOrder.Move, tx, tz));
                bool moved = await WaitFor(() => !InGame || troops.All(u => Dist(u.X, u.Z, tx, tz) < 4), 25);
                // Move resets to guarding with the hold stance kept.
                await Wait(1);
                GD.Print(Inv($"[mp] military: member (same team) hold={held} moved={moved} stance={MilitaryRules.StanceText(troops[0])} ok={held && moved}"));
                // Own faction: refused.
                _session.Actions.Send(new DiplomacyCommand("found", Name: "Grenzmark"));
                await WaitFor(() => !InGame || VillageRules.LocalTeam != VillageRules.DefaultTeam, 15);
                int n0 = notices.Count;
                double sx = troops[0].X, sz = troops[0].Z;
                _session.Actions.Send(new TroopCommand(ids, "stance", Value: (int)TroopStance.Aggressive));
                _session.Actions.Send(new UnitOrderCommand(ids, UnitOrder.Move, sx - 10, sz));
                bool notice = await WaitFor(() => !InGame || notices.Skip(n0).Contains(MilitaryRules.TextNotYourTroops), 10);
                await Wait(3);
                bool unchanged = troops.All(u => u.Holding && u.Stance == (byte)TroopStance.Defend) && Dist(troops[0].X, troops[0].Z, sx, sz) < 1.5;
                GD.Print(Inv($"[mp] military: other faction team={VillageRules.LocalTeam} refused notice={notice} unchanged={unchanged} ok={VillageRules.LocalTeam != VillageRules.DefaultTeam && notice && unchanged}"));
                await Wait(8);
            }
        }
        catch (Exception e)
        {
            GD.Print($"[mp] military: failed {e.Message} ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _milDone = true;
        }
    }

    void PushKeyCtrl(Key key)
    {
        var vp = GetViewport();
        vp.PushInput(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true, CtrlPressed = true });
        vp.PushInput(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false, CtrlPressed = true });
    }
}
