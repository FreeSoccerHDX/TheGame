using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;

namespace ModularSandbox;

// Automated checks of 0.30 worker intelligence levels 0-2 (roadmap stage 31): single-player tour step "workerlevels" and
// the multiplayer step MpWorkerLevels (group "workerlevels", tools/mp_test.ps1).
public partial class Main
{
    /// <summary>
    /// Tour step "workerlevels": "Neue Welt" offers the option "Arbeiter" (Stufe 2 default, Stufe 0 reaches the request);
    /// in this level-2 world "Gewohnheit" is not needed; a worker held at "Nur Befehle" by click in its panel hauls one
    /// load from a pile and waits (panel "Stufe 0 – Befehlsempfänger (gehalten …)"), held at "Wiederholen" it goes back to
    /// the pile; "Wie das Dorf" lets it go. Then the world's start is set to 0: the town centre shows "Stufe 0 –
    /// Befehlsempfänger", and "Gewohnheit" and "Selbstständige Arbeiter" learned by click climb to level 2. Prints
    /// "[auto] workerlevels: … ok=…". Restores the start level 2, the hero and the automatic jobs of earlier steps' workers.
    /// </summary>
    async Task TourWorkerLevels(string dir)
    {
        var p = _world?.Player;
        var units = _world?.Units;
        var store = _session?.Village;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
        var cw = CharacterWindow.Find(_hud);
        if (p == null || units == null || store == null || _authority == null || tc == null || cw == null || SkillDatabase.Node("leader.repeat") == null)
        {
            GD.Print("[auto] workerlevels: setup ok=False (no player, units, village, town centre, character window or Führung skills)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        const string Wood = "item.wood";
        var g = _session.Progress;
        int start0 = _authority.WorkerStart;
        var autoBefore = _session.Units.All.Where(u => u.Team == team && u.Auto).Select(u => (u.Id, u.Order)).ToList();
        var ids = new List<long>();
        VillageWindow window = null;
        var rig = _world.Rig;
        _authority.DropOffOverride = null;
        _authority.DepositOverride = null;
        try
        {
            await ResetHeroProgress();
            int free = _authority.StorageFree(team, Wood);
            if (free < 100) store.Take(team, Wood, 100 - free);

            // 0) "Neue Welt": the option "Arbeiter" (Stufe 2 default; Stufe 0 reaches the request).
            var dialog = new NewWorldDialog();
            var opt = dialog.FindChild("WorkerStart", true, false) as OptionButton;
            string first = opt != null && opt.ItemCount > 0 ? opt.GetItemText(opt.Selected) : "";
            NewWorldRequest req = null;
            dialog.CreateRequested += r => req = r;
            dialog.Fill("Stufentest", "1", 0, needs: false);
            opt?.Select(2);
            dialog.Submit();
            int choices = opt?.ItemCount ?? 0;
            dialog.Free();
            bool ok0 = choices == 3 && first.Contains("Stufe 2 – Aufgabenwahl") && req?.WorkerStart == 0;
            GD.Print($"[auto] workerlevels: new world option '{first}', {choices} choices, request start {req?.WorkerStart.ToString() ?? "-"} ok={ok0}");

            // 1) Level-2 world: Gewohnheit is not needed.
            _session.Actions.Send(new DebugHeroXpCommand(SkillRules.XpToReach(4)));
            await WaitFor(() => g.Level == 4, 3);
            cw.Open();
            cw.ShowTab(CharacterWindow.TabSkills);
            await Frames(4);
            string repeatRow = cw.RowText("node:leader.repeat");
            cw.Close();
            bool ok1 = repeatRow.Contains("Nicht nötig") && _authority.IntelligenceOf(team) == 2;
            GD.Print($"[auto] workerlevels: level-2 world, Gewohnheit '{repeatRow}' ok={ok1}");

            // 2) A worker held at "Nur Befehle" by click: one load from a pile, then it waits.
            var tf = tc.GetFootprint();
            var spot = OpenGround(BuildingDatabase.Get(VillageRules.House), tf.CenterX + 12, tf.Z0 + tf.D + 10, half: 3, maxR: 60, noUnits: true);
            double px = spot?.X ?? tf.CenterX + 12, pz = spot?.Z ?? tf.Z0 + tf.D + 10;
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
            bool once = await WaitFor(() => _authority.OrdersEndedAtLevel0 > ended0 && w.Order == UnitOrder.Idle, 40);
            int left = _authority.Piles.Get(pile?.Id ?? 0)?.Items?.Sum(i => i.Count) ?? 0;
            await Wait(3);
            bool stays = w.Order == UnitOrder.Idle;
            bool ok2 = held && panel0.Contains("Stufe 0 – Befehlsempfänger (gehalten: Nur Befehle)") && state0 == "Selbstständigkeit: Nur Befehle" && once && stays && left > 0;
            GD.Print($"[auto] workerlevels: held by click {held}, panel '{panel0}', '{state0}', one load hauled then waits {once}, still idle {stays}, {left} wood left on the pile ok={ok2}");

            // 3) "Wiederholen": the same order goes back to the pile after unloading.
            var repRect = units.Panel.Mind.ButtonOf(IntelligenceRules.RepeatLevel)?.GetGlobalRect() ?? new Rect2();
            if (repRect.Size.X > 0) Click(repRect.GetCenter());
            bool held1 = await WaitFor(() => w.Mind == IntelligenceRules.MindOf(IntelligenceRules.RepeatLevel), 3);
            int deposits = 0;
            void Count(Unit unit, string item, int offered, int accepted)
            {
                if (unit.Id == w.Id && accepted > 0) deposits++;
            }
            _authority.UnitDeposited += Count;
            if (_authority.Piles.Get(pile?.Id ?? 0) is { } pile2)
                _session.Actions.Send(new UnitOrderCommand(new List<long> { w.Id }, UnitOrder.Haul, pile2.X, pile2.Z, null, pile2.Id));
            long pid = pile?.Id ?? 0;
            int PileLeft() => _authority.Piles.Get(pid)?.Items?.Sum(i => i.Count) ?? 0;
            // full tour: other workers may empty the pile meanwhile; then there is nothing left to repeat on
            bool repeated = await WaitFor(() => deposits >= 2 || (deposits >= 1 && (w.Order == UnitOrder.Haul && w.CarryCount > 0 || PileLeft() == 0)), 40);
            _authority.UnitDeposited -= Count;
            // "Wie das Dorf" lets it go.
            var teamRect = units.Panel.Mind.ButtonOf(-1)?.GetGlobalRect() ?? new Rect2();
            if (teamRect.Size.X > 0) Click(teamRect.GetCenter());
            bool free2 = await WaitFor(() => w.Mind == IntelligenceRules.MindTeam, 3);
            await Wait(0.3);
            string panel2 = units.Panel.IntelligenceText;
            bool ok3 = held1 && repeated && free2 && panel2.Contains("Stufe 2 – Aufgabenwahl") && !panel2.Contains("gehalten");
            GD.Print($"[auto] workerlevels: Wiederholen by click {held1}, back to the pile after unloading {repeated} ({deposits} loads), Wie das Dorf {free2}, panel '{panel2}' ok={ok3}");
            units.Select(null);
            if (_authority.Piles.Get(pile?.Id ?? 0) != null)
            {
                _authority.Piles.Remove(pile.Id);
                _authority.Sink?.Broadcast(new PileRemovedEvent(pile.Id));
            }

            // 4) A world that starts at level 0: the town centre shows it; Gewohnheit and Selbstständige Arbeiter by click.
            _authority.WorkerStart = 0;
            await ResetHeroProgress();
            bool level0 = await WaitFor(() => _authority.IntelligenceOf(team) == 0 && store.RulesOf(team) is { Level: 0, Start: 0 }, 4);
            _world.TeleportPlayer(tf.CenterX, tf.Z0 + tf.D + 1.2);
            await Wait(0.3);
            p.RaiseBuildingUsed(tc);
            await Frames(3);
            window = VillageWindow.Find(_hud);
            await Frames(3);
            string line0 = window?.IntelligenceText ?? "";
            await Shot(dir, "workerlevels_level0");
            window?.Close();
            _hud.Inventory.Close();
            _session.Actions.Send(new DebugHeroXpCommand(SkillRules.XpToReach(4)));
            await WaitFor(() => g.Level == 4, 3);
            cw.Open();
            cw.ShowTab(CharacterWindow.TabSkills);
            await Frames(4);
            string choiceBefore = cw.RowText("node:leader.choice");
            cw.ButtonRect("Learn_leader.repeat"); // 0.31: scrolls it into view
            await Frames(2);
            var learn1 = cw.ButtonRect("Learn_leader.repeat");
            if (learn1.Size.X > 0) Click(learn1.GetCenter());
            bool level1 = await WaitFor(() => _authority.IntelligenceOf(team) == 1 && store.RulesOf(team)?.Level == 1, 3);
            await Frames(4);
            cw.ButtonRect("Learn_leader.choice"); // 0.31: scrolls it into view
            await Frames(2);
            var learn2 = cw.ButtonRect("Learn_leader.choice");
            if (learn2.Size.X > 0) Click(learn2.GetCenter());
            bool level2 = await WaitFor(() => _authority.IntelligenceOf(team) == 2 && store.RulesOf(team)?.Level == 2, 3);
            await Frames(4);
            string choiceRow = cw.RowText("node:leader.choice");
            await Shot(dir, "workerlevels_tree");
            cw.Close();
            bool ok4 = level0 && line0.Contains("Stufe 0 – Befehlsempfänger") && line0.Contains("nur direkte Befehle") && choiceBefore.Contains("Benötigt Arbeiter-Intelligenz Stufe 1")
                       && level1 && level2 && choiceRow.Contains("Gelernt");
            GD.Print($"[auto] workerlevels: start 0 {level0}, town centre '{line0.Replace('\n', ' ')}', Selbstständige Arbeiter before '{choiceBefore}', Gewohnheit by click -> 1 {level1}, Selbstständige Arbeiter by click -> 2 {level2} ok={ok4}");
        }
        finally
        {
            window?.Close();
            _hud.Inventory.Close();
            cw.Close();
            units.Select(null);
            _authority.WorkerStart = start0;
            await ResetHeroProgress(); // later steps run with a fresh hero (level 2)
            await WaitFor(() => _authority.IntelligenceOf(team) == IntelligenceRules.BaseLevel, 3);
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
    /// Multiplayer step (roles "a" and "walk", group "workerlevels"): in the level-2 test world "Gewohnheit" is refused
    /// (not needed); a worker spawned next to the hero is held at "Nur Befehle" (WorkerMindCommand), the mirror shows it
    /// held at level 0 and the board does not take it; then it is let go (team level 2 again in the mirror). Prints
    /// "[mp] workerlevels: … ok=…" with the unit id; the authority logs "[intel] unit #… mind=…".
    /// </summary>
    async Task MpWorkerLevels()
    {
        string result = "no Führung skills";
        bool ok = false;
        var g = _session.Progress;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        try
        {
            if (SkillDatabase.Node("leader.repeat") == null || store == null || _world?.Player == null) return;
            await ResetHeroProgress();
            if (!InGame) return;
            _session.Actions.Send(new DebugHeroXpCommand(SkillRules.XpToReach(3)));
            await WaitFor(() => !InGame || g.Level == 3, 5);
            _session.Actions.Send(new LearnSkillCommand("leader.repeat"));
            await Wait(1.0);
            bool refused = !g.Has("leader.repeat") && (store.RulesOf(team)?.Level ?? IntelligenceRules.BaseLevel) == IntelligenceRules.BaseLevel;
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
                result = $"refused Gewohnheit {refused}, no new worker seen";
                return;
            }
            _session.Actions.Send(new WorkerMindCommand(new List<long> { w.Id }, IntelligenceRules.OrdersLevel));
            bool held = await WaitFor(() => !InGame || _session.Units.Get(w.Id)?.Mind == IntelligenceRules.MindOf(IntelligenceRules.OrdersLevel), 5);
            int level = IntelligenceRules.Effective(store.RulesOf(team)?.Level ?? IntelligenceRules.BaseLevel, _session.Units.Get(w.Id)?.Mind ?? 0);
            await Wait(6); // the board's grace and a scan: a held worker stays idle
            bool idle = _session.Units.Get(w.Id)?.Order == UnitOrder.Idle;
            _session.Actions.Send(new WorkerMindCommand(new List<long> { w.Id }, -1));
            bool free = await WaitFor(() => !InGame || _session.Units.Get(w.Id)?.Mind == IntelligenceRules.MindTeam, 5);
            ok = refused && held && level == 0 && idle && free;
            result = $"netid=#{_session.Actions.LocalNetId} refused Gewohnheit {refused}, unit #{w.Id} held {held} at level {level}, idle {idle}, let go {free}";
        }
        finally
        {
            if (InGame) GD.Print($"[mp] workerlevels: {result} ok={ok}");
        }
    }
}
