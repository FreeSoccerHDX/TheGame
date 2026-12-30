using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// Automated check of the carriers (GameAuthority.Transport.cs, TransportSection, village window tab "Arbeit").
public partial class Main
{
    /// <summary>
    /// Tour step "transport": a mill whose output is full while Transport is off: the players get the notice, its window
    /// says what is wrong and "Träger schicken" by click empties it once. Then the village window's number of carriers: "+"
    /// by click makes idle workers carriers, "Automatisch" lets the village decide again. Prints "[auto] transport: … ok=…".
    /// </summary>
    async Task TourTransport(string dir)
    {
        var p = _world?.Player;
        var store = _session?.Village;
        const int team = VillageRules.DefaultTeam;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        if (p == null || store == null || _authority == null || tc == null)
        {
            GD.Print("[auto] transport: setup ok=False (no player, village, authority or town centre)");
            return;
        }
        var prios0 = JobRules.Keys.ToDictionary(k => k, k => JobRules.Priority(store.JobsOf(team), JobRules.Parse(k).Value));
        var placed = new List<Building>();
        var ids = new List<long>();
        var notices = new List<string>();
        void OnNotice(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnNotice;
        VillageWindow window = null;
        try
        {
            if (_hud.Storage.IsOpen) _hud.Storage.Close();
            CloseWindows49();
            _authority.ClearEnemies();
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            _session.Actions.Send(new TransportCommand(TransportCommand.Count, Value: -1));
            var def = BuildingDatabase.Get(FoodRules.Mill);
            var tf = tc.GetFootprint();
            // The camera stands 14 m in front of the mill (north): it goes to the south end of a free patch, or a house of an
            // earlier step stands between them and takes the click.
            const int half = 12;
            var mill = OpenGround(def, tf.CenterX + 18, tf.CenterZ + 16, half, 400, noUnits: true) is { } o
                ? await Place38(FoodRules.Mill, (int)Math.Floor(o.X) - 1, (int)Math.Floor(o.Z) + half - 6, placed) : null;
            if (mill == null)
            {
                GD.Print("[auto] transport: no mill ok=False");
                return;
            }
            long id = mill.Id;
            Building M() => _session.Buildings.Get(id);
            int Bread(Building b) => GameAuthority.StoredCount(b, FoodRules.Bread);
            int cap = TransportRules.OutputCap(M(), def);
            int free = _authority.StorageFree(team, FoodRules.Bread);
            if (free < cap * 2) store.Take(team, FoodRules.Bread, cap * 2 - free);
            var f = M().GetFootprint();
            ids.Add(_authority.SpawnWorker(team, f.CenterX + 1, f.Z0 - 3));

            // 1) Full output, nobody carries: notice and window.
            int n0 = notices.Count;
            _authority.InsertInto(M(), FoodRules.Bread, cap);
            bool warned = await WaitFor(() => notices.Skip(n0).Any(n => n.Contains("Mühle") && n.Contains("Ausgang voll")), TransportRules.WarnAfterSeconds + 12);
            string notice = notices.Skip(n0).FirstOrDefault(n => n.Contains("Ausgang voll")) ?? "-";
            await LookAtFront38(M(), 14f, 35f);
            var click = await Click38(M());
            await Wait(0.5);
            var sec = TransportSection.Last;
            string state = sec?.StateText ?? "-", advice = sec?.AdviceText ?? "";
            bool button = sec?.SendButton.IsVisibleInTree() == true; // 0.54: in a new village the button alone says what to do
            for (Node n = sec?.SendButton; n != null; n = n.GetParent())
                if (n is ScrollContainer sc) sc.EnsureControlVisible(sec.SendButton);
            await Frames(3);
            await Shot(dir, "transport_window");
            bool ok1 = warned && click.Opened && sec?.BuildingId == id && state.Contains("Ausgang voll") && button;
            GD.Print($"[auto] transport: notice '{notice}', mill picked {click.Picked}, window open {click.Opened} (#{sec?.BuildingId ?? 0} of #{id}) '{state}' / '{advice}' ok={ok1}");

            // 2) "Träger schicken": one worker empties the mill and is free again.
            int stock0 = store.Count(team, FoodRules.Bread);
            if (sec != null && UiDialogs.InView(sec.SendButton)) Click(sec.SendButton.GetGlobalRect().GetCenter());
            bool going = await WaitFor(() => _session.Units.All.Any(u => u.Order == UnitOrder.Carry && u.PorterAt == id), 3);
            await Wait(0.4);
            string during = _hud.Storage.Workplace.WorkersText; // 0.54: the carriers stand in the line of the workers
            var carrier = _session.Units.All.FirstOrDefault(u => u.PorterAt == id);
            bool emptied = await WaitFor(() => Bread(M()) == 0 && carrier is { CarryCount: 0, PorterAt: 0 }, 90);
            await Wait(0.3);
            bool ok2 = going && during.Contains("1 Träger unterwegs") && emptied && store.Count(team, FoodRules.Bread) > stock0 && !sec.Visible; // 0.54: nothing to say while everything runs
            GD.Print($"[auto] transport: Träger schicken by click {going} ('{during}'), emptied {emptied}, bread {stock0}->{store.Count(team, FoodRules.Bread)}, then problem shown {sec?.Visible} ok={ok2}");
            _hud.Storage.Close();
            CloseWindows49();

            // 3) The number of carriers in the village window.
            var prio = JobRules.OffPriorities.ToDictionary(kv => kv.Key, kv => kv.Value);
            prio["transport"] = JobRules.Normal;
            _authority.SetJobPriorities(team, prio);
            for (int i = 0; i < 3; i++) ids.Add(_authority.SpawnWorker(team, tf.CenterX + 3 + i, tf.Z0 + tf.D + 3));
            _world.TeleportPlayer(tf.CenterX, tf.Z0 + tf.D + 1.2);
            await Wait(0.3);
            UseBuildingNow(tc);
            await Frames(3);
            window = VillageWindow.Find(_hud);
            window?.ShowTab(VillageWindow.TabWork);
            await Wait(0.6);
            string auto = window?.PortersText ?? "-";
            async Task<bool> Press(Button b)
            {
                for (Node n = b; n != null; n = n.GetParent())
                    if (n is ScrollContainer sc) sc.EnsureControlVisible(b);
                await Frames(2);
                if (b == null || b.Disabled || !UiDialogs.InView(b)) return false;
                Click(b.GetGlobalRect().GetCenter());
                await Wait(0.5);
                return true;
            }
            bool more = await Press(window?.PorterMore);
            int want = store.RulesOf(team)?.Porters ?? -1;
            bool got = want > 0 && await WaitFor(() => _session.Units.All.Count(u => u.Team == team && u.Porter != 0) >= want, 15);
            await Wait(0.6);
            string fixedText = window?.PortersText ?? "-";
            await Shot(dir, "transport_village");
            bool back = await Press(window?.PorterAuto) && await WaitFor(() => store.RulesOf(team)?.Porters == null, 3);
            bool ok3 = more && got && back && auto != fixedText;
            GD.Print($"[auto] transport: carriers '{auto}', + by click {more} -> {want}, '{fixedText}', there {got}, automatic again {back} ok={ok3}");
        }
        finally
        {
            Unwatch(OnNotice);
            window?.Close();
            _hud.Storage.Close();
            CloseWindows49();
            _session.Actions.Send(new TransportCommand(TransportCommand.Count, Value: -1));
            foreach (long i in ids) _authority.RemoveUnit(i);
            foreach (var b in placed)
                if (_session.Buildings.Get(b.Id) is { } live) _hud.Build.RemoveBuilding(live);
            _authority.SetJobPriorities(team, prios0);
        }
    }
}
