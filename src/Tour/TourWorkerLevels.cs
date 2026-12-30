using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// Automated checks of worker intelligence levels 0-2: single-player tour step "workerlevels" and
// the multiplayer step MpWorkerLevels (group "workerlevels", tools/mp_test.ps1).
public partial class Main
{
    /// <summary>
    /// Tour step "workerlevels": "Neue Welt" offers the option "Arbeiter" (Stufe 0 default with its sentence, Stufe 2 reaches
    /// the request); in this level-2 world "Arbeiter: Wiederholen" is not needed; a worker held at "Befehle" by click in its
    /// panel clears one pile and waits, held at "Wiederholen" it goes on to the next pile nearby; "Wie das Dorf" lets it go.
    /// Then the world's start is set to 0: the town centre shows "Stufe 0 – Befehle" and what comes next, and the first two
    /// worker techs researched by click climb to level 2. Prints "[auto] workerlevels: … ok=…". Restores the start level 2,
    /// the hero and the automatic jobs of earlier steps' workers.
    /// </summary>
    async Task TourWorkerLevels(string dir)
    {
        var p = _world?.Player;
        var units = _world?.Units;
        var store = _session?.Village;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
        var cw = CharacterWindow.Find(_hud);
        if (p == null || units == null || store == null || _authority == null || tc == null || cw == null || TechDatabase.Get(TechWorkersRepeat) == null)
        {
            GD.Print("[auto] workerlevels: setup ok=False (no player, units, village, town centre, character window or worker techs)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        const string Wood = "item.wood";
        var g = _session.Progress;
        int start0 = _authority.WorkerStart;
        var autoBefore = _session.Units.All.Where(u => u.Team == team && u.Auto).Select(u => (u.Id, u.Order)).ToList();
        var ids = new List<long>();
        VillageWindow window = null;
        long depot = 0;
        var rig = _world.Rig;
        _authority.DropOffOverride = null;
        _authority.DepositOverride = null;
        try
        {
            await ResetHeroProgress();
            await SetWorkerTechs(0); // 0.36: the ladder is research
            int free = _authority.StorageFree(team, Wood);
            if (free < 100) store.Take(team, Wood, 100 - free);

            // 0) "Neue Welt": the option "Arbeiter" (Stufe 1 default since 0.52.1; Stufe 2 reaches the request).
            var dialog = new NewWorldDialog();
            var opt = dialog.FindChild("WorkerStart", true, false) as OptionButton;
            string first = opt != null && opt.ItemCount > 0 ? opt.GetItemText(opt.Selected) : "";
            string sentence = (dialog.FindChild("WorkerText", true, false) as Label)?.Text ?? "";
            NewWorldRequest req = null;
            dialog.CreateRequested += r => req = r;
            dialog.Fill("Stufentest", "1", 0, needs: false);
            opt?.Select(2);
            dialog.Submit();
            int choices = opt?.ItemCount ?? 0;
            dialog.Free();
            bool ok0 = choices == 3 && first.Contains(IntelligenceRules.LevelText(IntelligenceRules.WorldStart)) && sentence == IntelligenceRules.Description(IntelligenceRules.WorldStart) && req?.WorkerStart == 2;
            GD.Print($"[auto] workerlevels: new world option '{first}' ({sentence}), {choices} choices, request start {req?.WorkerStart.ToString() ?? "-"} ok={ok0}");

            // 1) Level-2 world: "Wiederholen" is not needed (research card "Vorhanden (Start der Welt)").
            string repeatRow = string.Join(" ", await WorkerTechCard(TechWorkersRepeat));
            bool ok1 = repeatRow.Contains("Vorhanden") && _authority.IntelligenceOf(team) == 2;
            GD.Print($"[auto] workerlevels: level-2 world, Wiederholen '{repeatRow}' ok={ok1}");

            // 2) A worker held at "Befehle" by click: the whole pile, then it waits.
            var tf = tc.GetFootprint();
            var spot = OpenGround(BuildingDatabase.Get(VillageRules.House), tf.CenterX + 12, tf.Z0 + tf.D + 10, half: 3, maxR: 60, noUnits: true);
            double px = spot?.X ?? tf.CenterX + 12, pz = spot?.Z ?? tf.Z0 + tf.D + 10;
            // 0.49: an own store beside the piles. The free spot may lie 60 m from the town centre (crowded village), and at five
            // trips for one pile the walk alone decided whether the worker finished in time.
            var storeDef = BuildingDatabase.Get(VillageRules.Storehouse);
            foreach (var (dx, dz) in new[] { (2, -8), (-3, -8), (7, -8), (10, -3), (-9, -3), (2, -11), (12, -8), (-9, -9), (2, 9), (10, 6) })
            {
                int sx = (int)Math.Floor(px) + dx, sz = (int)Math.Floor(pz) + dz;
                if (_hud.Build.CheckPlacement(storeDef, sx, sz, 0, true, 0) != null) continue;
                depot = _session.Buildings.Add(new Building { Def = storeDef.Id, X = sx, Z = sz, Team = team, Owner = Gnomeworks.Core.GameSettings.Current.PlayerId }).Id;
                break;
            }
            _world.TeleportPlayer(px - 3, pz + 5);
            rig.ZoomTo(20f, 50f);
            rig.SnapToTarget();
            await Wait(0.4);
            AddId(ids, _authority.SpawnWorker(team, px - 1.5, pz + 2));
            var w = _session.Units.Get(ids.FirstOrDefault());
            units.Select(ids);
            await Wait(0.4);
            var holdRect = units.Panel.Mind.ButtonOf(IntelligenceRules.OrdersLevel)?.GetGlobalRect() ?? new Rect2();
            if (holdRect.Size.X > 0) Click(holdRect.GetCenter());
            bool held = await WaitFor(() => w?.Mind == IntelligenceRules.MindOf(IntelligenceRules.OrdersLevel), 3);
            await Wait(0.4);
            string panel0 = units.Panel.IntelligenceText, state0 = units.Panel.Mind.StateText;
            await Shot(dir, "workerlevels_panel");
            var pile = _authority.Piles.Drop(px, pz, new[] { new ItemStack(Wood, 25) });
            if (pile != null) _authority.Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
            int ended0 = _authority.OrdersEndedAtLevel0;
            if (pile != null) _session.Actions.Send(new UnitOrderCommand(new List<long> { w.Id }, UnitOrder.Haul, pile.X, pile.Z, null, pile.Id));
            bool once = await WaitFor(() => _authority.OrdersEndedAtLevel0 > ended0 && w.Order == UnitOrder.Idle, 100);
            int left = _authority.Piles.Get(pile?.Id ?? 0)?.Items?.Sum(i => i.Count) ?? 0;
            await Wait(3);
            bool stays = w.Order == UnitOrder.Idle;
            bool ok2 = held && panel0.Contains("Stufe 0 – Befehle (gehalten: Befehle)") && state0 == "Arbeiter-Stufe: Befehle" && once && stays && left == 0;
            GD.Print($"[auto] workerlevels: held by click {held}, panel '{panel0}', '{state0}', the pile cleared then waits {once}, still idle {stays}, {left} wood left on the pile ok={ok2}");
            if (!ok2) GD.Print(Inv($"[auto] workerlevels: worker {w.Order} #{w.Target} carries {w.CarryCount}, waits '{w.WaitReason}', {Dist(w.X, w.Z, px, pz):0.0} m from the pile, store #{depot}, town centre {tf.DistanceTo(px, pz):0.0} m, room for wood {_authority.StorageFree(team, Wood)}"));

            // 3) "Wiederholen": after the pile the next one nearby.
            var repRect = units.Panel.Mind.ButtonOf(IntelligenceRules.RepeatLevel)?.GetGlobalRect() ?? new Rect2();
            if (repRect.Size.X > 0) Click(repRect.GetCenter());
            bool held1 = await WaitFor(() => w.Mind == IntelligenceRules.MindOf(IntelligenceRules.RepeatLevel), 3);
            var piles = new List<ItemPile>();
            foreach (double dx in new[] { 0.0, 6.0 })
                if (_authority.Piles.Drop(px + dx, pz, new[] { new ItemStack(Wood, 5) }) is { } np)
                {
                    piles.Add(np);
                    _authority.Sink?.Broadcast(new PileUpsertEvent(np.Clone(), 0));
                }
            if (piles.Count == 2) _session.Actions.Send(new UnitOrderCommand(new List<long> { w.Id }, UnitOrder.Haul, piles[0].X, piles[0].Z, null, piles[0].Id));
            bool repeated = piles.Count == 2 && await WaitFor(() => piles.All(x => _authority.Piles.Get(x.Id) == null), 60);
            // "Wie das Dorf" lets it go.
            var teamRect = units.Panel.Mind.ButtonOf(-1)?.GetGlobalRect() ?? new Rect2();
            if (teamRect.Size.X > 0) Click(teamRect.GetCenter());
            bool free2 = await WaitFor(() => w.Mind == IntelligenceRules.MindTeam, 3);
            await Wait(0.3);
            string panel2 = units.Panel.IntelligenceText;
            bool ok3 = held1 && repeated && free2 && panel2.Contains(IntelligenceRules.LevelText(2)) && !panel2.Contains("gehalten");
            GD.Print($"[auto] workerlevels: Wiederholen by click {held1}, the next pile too {repeated}, Wie das Dorf {free2}, panel '{panel2}' ok={ok3}");
            units.Select(null);
            foreach (var x in piles.Append(pile).Where(x => x != null && _authority.Piles.Get(x.Id) != null))
            {
                _authority.Piles.Remove(x.Id);
                _authority.Sink?.Broadcast(new PileRemovedEvent(x.Id));
            }

            // 4) A world that starts at level 0: the town centre shows it; the first two worker techs by click.
            _authority.WorkerStart = 0;
            await ResetHeroProgress();
            await SetWorkerTechs(0);
            bool level0 = await WaitFor(() => _authority.IntelligenceOf(team) == 0 && store.RulesOf(team) is { Level: 0, Start: 0 }, 4);
            _world.TeleportPlayer(tf.CenterX, tf.Z0 + tf.D + 1.2);
            await Wait(0.3);
            UseBuildingNow(tc);
            await Frames(3);
            window = VillageWindow.Find(_hud);
            await Frames(3);
            string line0 = window?.IntelligenceText ?? "";
            await Shot(dir, "workerlevels_level0");
            window?.Close();
            CloseWindows49();
            // 0.36: the research cards in the town centre: level 2 needs level 1 first (fixed order).
            await WaitFor(() => TechRules.WorkerLevelOf(_session.Tech.Of(team)) == 0, 3);
            string choiceBefore = string.Join(" ", await WorkerTechCard(TechWorkersChoice));
            var (r1, _) = await ResearchWorkerTechByClick(TechWorkersRepeat, null, null);
            bool level1 = r1 && await WaitFor(() => _authority.IntelligenceOf(team) == 1 && store.RulesOf(team)?.Level == 1, 3);
            var (r2, choiceRow) = await ResearchWorkerTechByClick(TechWorkersChoice, dir, "workerlevels_tree");
            bool level2 = r2 && await WaitFor(() => _authority.IntelligenceOf(team) == 2 && store.RulesOf(team)?.Level == 2, 3);
            bool ok4 = level0 && line0.Contains(IntelligenceRules.LevelText(0)) && line0.Contains("Danach: ") && choiceBefore.Contains("Benötigt: Arbeiter: Wiederholen")
                       && level1 && level2 && choiceRow.Contains("Erforscht");
            GD.Print($"[auto] workerlevels: start 0 {level0}, town centre '{line0.Replace('\n', ' ')}', Dorf koordiniert before '{choiceBefore}', Wiederholen by click -> 1 {level1}, Dorf koordiniert by click -> 2 {level2} ok={ok4}");
        }
        finally
        {
            window?.Close();
            CloseWindows49();
            cw.Close();
            units.Select(null);
            if (depot != 0) RemoveTourWalls(new[] { depot });
            _authority.WorkerStart = start0;
            await ResetHeroProgress(); // later steps run with a fresh hero (level 2)
            await SetWorkerTechs(0); // 0.36
            await WaitFor(() => _authority.IntelligenceOf(team) == IntelligenceRules.BoardLevel, 3);
            // Workers of earlier steps whose automatic job became their own at level 0 get it back as automatic.
            foreach (var (id, order) in autoBefore)
                if (_session.Units.Get(id) is { } u && u.Order == order && !u.Auto && u.Mind == IntelligenceRules.MindTeam) u.Auto = true;
            foreach (long id in ids)
                if (_session.Units.Get(id) != null) _authority.Handle(NetConst.HostNetId, new UnitOrderCommand(new List<long> { id }, UnitOrder.Idle, 0, 0));
        }

        static void AddId(List<long> list, long unit)
        {
            if (unit > 0) list.Add(unit);
        }
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// Multiplayer step (roles "a" and "walk", group "workerlevels"): in the level-2 test world "Arbeiter: Wiederholen" is refused
    /// (not needed); a worker spawned next to the hero is held at "Befehle" (WorkerMindCommand), the mirror shows it
    /// held at level 0 and the board does not take it; then it is let go (team level 2 again in the mirror). Prints
    /// "[mp] workerlevels: … ok=…" with the unit id; the authority logs "[intel] unit #… mind=…".
    /// </summary>
    async Task MpWorkerLevels()
    {
        string result = "no worker techs";
        bool ok = false;
        var g = _session.Progress;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        try
        {
            if (TechDatabase.Get(TechWorkersRepeat) == null || store == null || _world?.Player == null) return;
            await ResetHeroProgress();
            if (!InGame) return;
            // 0.36: research "Arbeiter: Wiederholen" in a level-2 world is refused (not needed).
            foreach (var c in TechRules.CostOf(TechWorkersRepeat)) _session.Actions.Send(new DebugGrantCommand(c.Item, c.Amount + 5));
            await Wait(0.5);
            _session.Actions.Send(new ResearchCommand(TechWorkersRepeat));
            await Wait(1.0);
            var tr = _session.Tech.Of(team);
            bool refused = tr?.Has(TechWorkersRepeat) != true && tr?.Queue?.Any(j => j.Id == TechWorkersRepeat) != true
                           && (store.RulesOf(team)?.Level ?? IntelligenceRules.BoardLevel) == IntelligenceRules.BoardLevel;
            await ResetHeroProgress();
            if (!InGame) return;
            var pl = _world.Player;
            double x = pl.WorldX + 3, z = pl.WorldZ + 3;
            var before = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(1, x, z));
            await WaitFor(() => !InGame || _session.Units.All.Any(u => !before.Contains(u.Id) && u.Team == VillageRules.LocalTeam && u.Kind == UnitRules.Worker), 5);
            var w = _session.Units.All.FirstOrDefault(u => !before.Contains(u.Id) && u.Team == VillageRules.LocalTeam && u.Kind == UnitRules.Worker);
            if (w == null || !InGame)
            {
                result = $"refused Wiederholen {refused}, no new worker seen";
                return;
            }
            _session.Actions.Send(new WorkerMindCommand(new List<long> { w.Id }, IntelligenceRules.OrdersLevel));
            bool held = await WaitFor(() => !InGame || _session.Units.Get(w.Id)?.Mind == IntelligenceRules.MindOf(IntelligenceRules.OrdersLevel), 5);
            int level = IntelligenceRules.Effective(store.RulesOf(team)?.Level ?? IntelligenceRules.BoardLevel, _session.Units.Get(w.Id)?.Mind ?? 0);
            await Wait(6); // the board's grace and a scan: a held worker stays idle
            bool idle = _session.Units.Get(w.Id)?.Order == UnitOrder.Idle;
            _session.Actions.Send(new WorkerMindCommand(new List<long> { w.Id }, -1));
            bool free = await WaitFor(() => !InGame || _session.Units.Get(w.Id)?.Mind == IntelligenceRules.MindTeam, 5);
            // Carriers: role of this worker and their number, both as commands and back in the mirror.
            _session.Actions.Send(new TransportCommand(TransportCommand.Role, Units: new List<long> { w.Id }, Value: 1));
            _session.Actions.Send(new TransportCommand(TransportCommand.Count, Value: 1));
            bool carrier = await WaitFor(() => !InGame || (_session.Units.Get(w.Id)?.Porter == TransportRules.PlayerPorter && store.RulesOf(team)?.Porters == 1), 5);
            _session.Actions.Send(new TransportCommand(TransportCommand.Role, Units: new List<long> { w.Id }, Value: 0));
            _session.Actions.Send(new TransportCommand(TransportCommand.Count, Value: -1));
            carrier &= await WaitFor(() => !InGame || (_session.Units.Get(w.Id)?.Porter != TransportRules.PlayerPorter && store.RulesOf(team)?.Porters == null), 5);
            ok = refused && held && level == 0 && idle && free && carrier;
            result = $"netid=#{_session.Actions.LocalNetId} refused Wiederholen {refused}, unit #{w.Id} held {held} at level {level}, idle {idle}, let go {free}, carrier and number {carrier}";
        }
        finally
        {
            if (InGame) GD.Print($"[mp] workerlevels: {result} ok={ok}");
        }
    }
}
