using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;

namespace ModularSandbox;

// Automated checks of the town centre services (0.13): taking items out of the stockpile and drinking
// for free at the town centre. Single-player tour step "towncentre" and multiplayer step (group "towncentre").
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots, key "towncentre"; works on its own): the town centre window
    /// (screenshot "towncentre"), a real click on the wood entry selects it, "+5" and "Entnehmen" move 5 wood (0.32: steps snap to multiples)
    /// into the inventory; Nahrung cannot be selected and the authority refuses it; a huge amount is cut
    /// to what fits. "Trinken" (real click) raises the water over several seconds (screenshot
    /// "towncentre_drink") until full, paid from the water stock; walking away stops it; an empty stock is
    /// refused; a well with a worker fills the stock (screenshot "well"); with hunger and thirst off the
    /// section is hidden and the authority refuses. The window fits a 1024×600 window with the inventory open
    /// (screenshot "towncentre_small"). Prints "[auto] towncentre: …".
    /// </summary>
    async Task TourTownCentre(string dir)
    {
        var p = _world?.Player;
        var inv = _authority?.InventoryOf(NetConst.HostNetId);
        var vitals = _authority?.VitalsOf(NetConst.HostNetId);
        var store = _session?.Village;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
        if (p == null || inv == null || vitals == null || store == null || tc == null)
        {
            GD.Print("[auto] towncentre: setup ok=False (no player, authority or town centre)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        const string Wood = "item.wood";
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnEvent;
        var window = GetWindow();
        var oldSize = window.Size;
        bool needs0 = _authority.NeedsEnabled;
        try
        {
            // 1) Open the town centre window next to it.
            var f = tc.GetFootprint();
            _world.TeleportPlayer(f.CenterX, f.Z0 + f.D + 1.2);
            p.Facing = 0f;
            _world.Rig.ZoomTo(18f, 50f);
            _world.Rig.SnapToTarget();
            if (store.Count(team, Wood) < 40) _authority.VillageDeposit(team, Wood, 40);
            _authority.VillageDeposit(team, "item.stone", 10);
            await Wait(0.5);
            p.RaiseBuildingUsed(tc);
            await Frames(3);
            var w = VillageWindow.Find(_hud);
            if (w == null || !w.IsOpen)
            {
                GD.Print("[auto] towncentre: window did not open ok=False");
                return;
            }
            await Wait(0.3);
            await Shot(dir, "towncentre");
            bool researchShown = w.ResearchRect.Size.X > 0;

            // 2) "Entnehmen" with real clicks: select wood, +5, take (0.32: on the tab "Lager"; +5 from 1 snaps to 5).
            Click(w.TabRect(VillageWindow.TabStock).GetCenter());
            await Frames(3);
            int stock0 = store.Count(team, Wood), inv0 = inv.Count(Wood);
            Click(w.StockRowRect(Wood).GetCenter());
            await Frames(3);
            bool selected = w.TakeKey == Wood;
            Click(w.TakeAmountButtonRect("+5").GetCenter());
            await Frames(3);
            int chosen = w.TakeCount;
            Click(w.TakeRect.GetCenter());
            await Frames(4);
            bool took = store.Count(team, Wood) < stock0 && inv.Count(Wood) == inv0 + 5; // workers may hand in wood meanwhile (r36b: 454 -> 451)
            await Shot(dir, "towncentre_take");
            GD.Print($"[auto] towncentre: research button {researchShown}, wood selected {selected}, amount {chosen}, stockpile {stock0} -> {store.Count(team, Wood)}, inventory {inv0} -> {inv.Count(Wood)} ok={researchShown && selected && chosen == 5 && took && w.Tab == VillageWindow.TabStock}");

            // 3) Nahrung stays; a huge amount is cut to what fits; the window refuses Nahrung too.
            int food0 = store.Count(team, VillageRules.Food);
            notices.Clear();
            bool foodPress = w.PressTake(VillageRules.Food, 5);
            _session.Actions.Send(new VillageWithdrawCommand(tc.Id, VillageRules.Food, 5));
            await Frames(2);
            bool foodKept = !foodPress && store.Count(team, VillageRules.Food) == food0;
            int stock1 = store.Count(team, Wood), inv1 = inv.Count(Wood), space = inv.SpaceFor(Wood);
            int expect = Math.Min(stock1, space);
            _session.Actions.Send(new VillageWithdrawCommand(tc.Id, Wood, 100000));
            await Frames(2);
            bool capped = inv.Count(Wood) == inv1 + expect && store.Count(team, Wood) == stock1 - expect;
            GD.Print($"[auto] towncentre: Nahrung kept {foodKept}, huge amount -> {inv.Count(Wood) - inv1} of {stock1} (space {space}) ok={foodKept && capped}");
            // Put it back so later steps find their stockpile.
            _session.Actions.Send(new VillageDepositCommand(tc.Id, Wood));
            await Frames(2);

            // 4) Drinking at the town centre (0.34: no "Dorfbrunnen" part in the window any more; the command still works):
            // water rises over several seconds until full, paid from the water stock.
            const string W = VillageRules.Water;
            store.Take(team, W, store.Count(team, W));
            _authority.Village.Add(team, W, 60);
            store.Raise(team);
            vitals.Set(vitals.Food, 30f);
            await Frames(3);
            Click(w.TabRect(VillageWindow.TabVillage).GetCenter()); // 0.32: the well sits on the tab "Dorf"
            await Frames(3);
            bool shown = !w.DrinkShown; // 0.34: gone
            ulong t0 = SimMsec();
            _session.Actions.Send(new TownDrinkCommand(tc.Id));
            await Frames(3);
            bool started = _authority.IsDrinkingAtTownCentre(NetConst.HostNetId);
            await Wait(1.5);
            float mid = vitals.Water;
            double bar = mid / PlayerVitals.Max;
            await Shot(dir, "towncentre_drink");
            bool full = await WaitFor(() => !_authority.IsDrinkingAtTownCentre(NetConst.HostNetId), 12);
            double secs = (SimMsec() - t0) / 1000.0;
            await Frames(2);
            bool rose = mid > 31f && mid < 80f && bar > 0.3 && full && vitals.Water >= PlayerVitals.Max - 0.01f && secs >= 3;
            int stockAfter = store.Count(team, W), paid = 60 - stockAfter; // 70 points = 35 units
            bool fromStock = paid >= 34 && paid <= 36;
            GD.Print(Inv($"[auto] towncentre: no drink part in the window {shown}, started {started}, water 30 -> {mid:0.0} after 1.5 s (bar {bar:0.00}) -> {vitals.Water:0.0} in {secs:0.0} s, water stock 60 -> {stockAfter} ok={shown && started && rose && fromStock}"));

            // 5) Walking away stops drinking.
            vitals.Set(vitals.Food, 30f);
            await Frames(2);
            _session.Actions.Send(new TownDrinkCommand(tc.Id));
            await Wait(1.0);
            bool before = _authority.IsDrinkingAtTownCentre(NetConst.HostNetId);
            _world.TeleportPlayer(f.CenterX + 25, f.Z0 + f.D + 12);
            bool stopped = await WaitFor(() => !_authority.IsDrinkingAtTownCentre(NetConst.HostNetId), 3);
            float after = vitals.Water;
            await Wait(0.5);
            bool held = Math.Abs(vitals.Water - after) < 0.5f && after > 30f && after < 90f && !w.IsOpen;
            GD.Print(Inv($"[auto] towncentre: walking away stops drinking {stopped} (was drinking {before}), water {after:0.0}, window closed {!w.IsOpen} ok={before && stopped && held}"));

            // 5b) Empty water stock: "Trinken" is disabled and the authority refuses ("Kein Wasser im Lager").
            _world.TeleportPlayer(f.CenterX, f.Z0 + f.D + 1.2);
            await Wait(0.3);
            store.Take(team, W, store.Count(team, W));
            store.Raise(team);
            p.RaiseBuildingUsed(tc);
            await Frames(3);
            bool buttonOff = w.IsOpen && !w.DrinkShown; // 0.34: no button at all
            notices.Clear();
            _session.Actions.Send(new TownDrinkCommand(tc.Id));
            await Frames(2);
            bool emptyRefused = !_authority.IsDrinkingAtTownCentre(NetConst.HostNetId) && notices.Contains(VillageRules.TextNoWaterStock);
            await Shot(dir, "towncentre_nowater");
            GD.Print($"[auto] towncentre: empty water stock: no button {buttonOff}, authority refused {emptyRefused} ok={buttonOff && emptyRefused}");
            w.Close();
            _hud.Inventory.Close();

            // 5c) A well with a worker from the job board fills the water stock. 0.13: with "Nahrung" off (only
            // "Bauen" on) the well is still staffed (JobRules.WellMinPriority).
            var wellDef = BuildingDatabase.Get(VillageRules.Well);
            Building well = null;
            int water0 = store.Count(team, W);
            bool filled = false, employed = false;
            if (wellDef != null)
            {
                _authority.VillageDeposit(team, Wood, 20);
                _authority.VillageDeposit(team, "item.stone", 20);
                var menu = _hud.Build;
                menu.Open();
                menu.Select(wellDef.Id);
                await Frames(2);
                var spot = FreeCell(wellDef, (int)Math.Floor(p.WorldX) + 3, (int)Math.Floor(p.WorldZ) + 2)
                           ?? FreeCell(wellDef, (int)Math.Floor(p.WorldX) - 5, (int)Math.Floor(p.WorldZ) + 1);
                if (spot is { } sp) menu.PlaceAt(sp.X, sp.Z);
                await Frames(3);
                menu.Close();
                well = spot is { } s2 ? _session.Buildings.All.FirstOrDefault(b => b.Def == wellDef.Id && b.X == s2.X && b.Z == s2.Z) : null;
                if (well != null)
                {
                    if (well.Construction != null) _authority.AddBuildWork(well.Id, 999);
                    _session.Actions.Send(new DebugSpawnWorkersCommand(1, p.WorldX + 1.5, p.WorldZ + 1.5));
                    _session.Actions.Send(new JobPriorityCommand("food", 0));
                    _session.Actions.Send(new JobPriorityCommand("build", 1));
                    employed = await WaitFor(() => _authority.WorkersAt(well.Id) > 0, 40);
                    filled = await WaitFor(() => store.Count(team, W) >= water0 + 3, 20);
                    var wf = well.GetFootprint();
                    _world.TeleportPlayer(wf.CenterX + 2.5, wf.Z0 - 2.0);
                    _world.Rig.ZoomTo(9f, 40f);
                    _world.Rig.SnapToTarget();
                    await Wait(0.6);
                    await Shot(dir, "well");
                    _session.Actions.Send(new JobPriorityCommand("build", 0));
                }
            }
            string resBar = _hud.Resources.Text;
            GD.Print($"[auto] towncentre: well #{well?.Id} worker with Nahrung off {employed}, water stock {water0} -> {store.Count(team, W)}, bar '{resBar}' ok={well != null && employed && filled && resBar.Contains("Wasser")}");

            // 6) Hunger and thirst off: no drinking section, the authority refuses.
            _world.TeleportPlayer(f.CenterX, f.Z0 + f.D + 1.2);
            await Wait(0.3);
            _authority.NeedsEnabled = _session.NeedsEnabled = false;
            await Frames(2);
            p.RaiseBuildingUsed(tc);
            await Frames(3);
            bool hidden = w.IsOpen && !w.DrinkShown;
            notices.Clear();
            _session.Actions.Send(new TownDrinkCommand(tc.Id));
            await Frames(2);
            bool refused = !_authority.IsDrinkingAtTownCentre(NetConst.HostNetId) && notices.Contains(VillageRules.TextNeedsOff);
            await Shot(dir, "towncentre_needs_off");
            _authority.NeedsEnabled = _session.NeedsEnabled = needs0;
            GD.Print($"[auto] towncentre: needs off: section hidden {hidden}, authority refused {refused} ok={hidden && refused}");

            // 7) Small window: the town centre window and the inventory fit side by side on the screen.
            w.Close();
            _hud.Inventory.Close();
            window.Size = new Vector2I(1024, 600);
            await Wait(0.5);
            p.RaiseBuildingUsed(tc);
            await Wait(0.4);
            var view = GetViewport().GetVisibleRect();
            var wr = w.PanelRect;
            var ir = _hud.Inventory.PanelRect;
            bool fits = w.IsOpen && UiScale.Fits(wr, view) && (ir.Size.X <= 0 || (UiScale.Fits(ir, view) && !ir.Intersects(wr)));
            await Shot(dir, "towncentre_small");
            GD.Print(Inv($"[auto] towncentre: 1024x600 window {wr.Position.X:0},{wr.Position.Y:0} {wr.Size.X:0}x{wr.Size.Y:0}, inventory {ir.Position.X:0},{ir.Position.Y:0} {ir.Size.X:0}x{ir.Size.Y:0}, view {view.Size.X:0}x{view.Size.Y:0} ok={fits}"));
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _authority.NeedsEnabled = _session.NeedsEnabled = needs0;
            if (window.Size != oldSize)
            {
                window.Size = oldSize;
                await Wait(0.3);
            }
            VillageWindow.Find(_hud)?.Close();
            _hud.Inventory.Close();
        }
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// Multiplayer test step (roles "a" and "walk", key "towncentre"): grants 12 stone to the stockpile (debug
    /// command), walks to the town centre, takes 5 stone out through its window (the observer sees the stockpile
    /// change), then sets the own water to 40 (debug command) and drinks at the town centre: the water reported
    /// by the server rises over several seconds to full. Prints "[mp] towncentre: …" and "[mp] towncentre-final …".
    /// </summary>
    async Task MpTownCentre()
    {
        ulong start = SimMsec();
        var p = _world.Player;
        var inv = _session.Inventory;
        var store = _session.Village;
        var v = _session.Vitals;
        const int team = VillageRules.DefaultTeam;
        const string Stone = "item.stone";
        string result = "no town centre";
        bool ok = false;
        try
        {
            var tc = _session.Buildings.All.Where(b => b.Def == VillageRules.TownCenter && b.Construction == null)
                .OrderBy(b => b.GetFootprint().DistanceTo(p.WorldX, p.WorldZ)).FirstOrDefault();
            if (tc == null) return;
            int granted0 = store.Count(team, Stone);
            _session.Actions.Send(new DebugGrantCommand(Stone, 12));
            bool granted = await WaitFor(() => !InGame || store.Count(team, Stone) >= granted0 + 12, 8);
            if (!InGame) return;
            p.StartUsing(tc);
            await WaitFor(() => !InGame || VillageWindow.Find(_hud) is { IsOpen: true } vw && vw.BuildingId == tc.Id, 60);
            var w = VillageWindow.Find(_hud);
            if (!InGame || w == null || !w.IsOpen)
            {
                result = "town centre window did not open";
                return;
            }
            await Wait(0.3);

            // Withdraw 5 stone.
            int stock0 = store.Count(team, Stone), inv0 = inv.Count(Stone);
            bool pressed = w.PressTake(Stone, 5);
            bool took = await WaitFor(() => !InGame || (inv.Count(Stone) == inv0 + 5 && store.Count(team, Stone) == stock0 - 5), 6);
            if (!InGame) return;
            GD.Print(Inv($"[mp] towncentre withdraw: pressed {pressed}, stockpile item.stone={stock0} -> item.stone={store.Count(team, Stone)}, inventory {inv0} -> {inv.Count(Stone)} ok={pressed && took}"));

            // Drink: water from 40 up to full, reported by the server over several seconds, paid from the water stock.
            const string W = VillageRules.Water;
            if (store.Count(team, W) < 40)
            {
                int w0 = store.Count(team, W);
                _session.Actions.Send(new DebugGrantCommand(W, 40 - w0));
                await WaitFor(() => !InGame || store.Count(team, W) >= 40, 6);
            }
            int stockBefore = store.Count(team, W);
            _session.Actions.Send(new DebugVitalsCommand(v.Food, 40f));
            bool thirsty = await WaitFor(() => !InGame || v.Water < 45f, 6);
            if (!InGame) return;
            await Frames(3);
            bool drank;
            if (!VillageRules.TownCentreDrinkAllowed(_session.Buildings.All, team))
            {
                // 0.31: an earlier step left a finished well: the town centre refers to it (the well drink follows below).
                var (refused, buttonOff) = await MpTownCentreRefers(w, tc);
                drank = refused && buttonOff;
                GD.Print(Inv($"[mp] towncentre drink: a well exists: button disabled {buttonOff}, refused with the hint {refused}, water {v.Water:0.0}, stock village.water={stockBefore} -> village.water={store.Count(team, W)} ok={drank}"));
            }
            else
            {
            // 0.34: the window has no "Trinken" any more: the command still works (TownDrinkEvent tells when it runs).
            bool tcDrinking = false;
            void OnDrink(GameEvent e)
            {
                if (e is TownDrinkEvent d && d.BuildingId == tc.Id) tcDrinking = d.Active;
            }
            _session.Actions.EventReceived += OnDrink;
            bool drinkPressed = !w.DrinkShown;
            _session.Actions.Send(new TownDrinkCommand(tc.Id));
            bool started = await WaitFor(() => !InGame || tcDrinking, 5);
            ulong t0 = SimMsec();
            var seen = new List<float>();
            void OnVitals()
            {
                if (seen.Count == 0 || Math.Abs(seen[^1] - v.Water) > 0.01f) seen.Add(v.Water);
            }
            v.Changed += OnVitals;
            bool full = await WaitFor(() => !InGame || (!tcDrinking && v.Water >= PlayerVitals.Max - 0.6f), 15);
            v.Changed -= OnVitals;
            _session.Actions.EventReceived -= OnDrink;
            if (!InGame) return;
            double secs = (SimMsec() - t0) / 1000.0;
            int steps = seen.Count(x => x > 41f && x < PlayerVitals.Max - 1f);
            await WaitFor(() => !InGame || store.Count(team, W) <= stockBefore - 29, 3);
            int stockAfter = store.Count(team, W);
            bool paid = stockBefore - stockAfter is >= 29 and <= 31; // 60 points = 30 units
            drank = drinkPressed && started && full && secs >= 2.5 && steps >= 2 && paid;
            GD.Print(Inv($"[mp] towncentre drink: thirsty {thirsty}, started {started}, water 40 -> {v.Water:0.0} in {secs:0.0} s, {steps} steps in between ({string.Join(" ", seen.Select(x => x.ToString("0")))}), stock village.water={stockBefore} -> village.water={stockAfter} ok={drank}"));
            }
            w.Close();
            _hud.Inventory.Close();

            // A well with a worker from the job board ("Nahrung" on) fills the water stock.
            bool wellOk = await MpWell();
            // 0.31: the hero drinks at the well (free), the town centre then refers to the well.
            bool wellDrink = InGame && await MpWellDrink(tc);
            ok = granted && pressed && took && drank && wellOk && wellDrink;
            result = Inv($"town centre #{tc.Id}, withdrew 5 stone {took}, drank to full {drank}, well fills {wellOk}, drinks at the well {wellDrink} in {(SimMsec() - start) / 1000.0:0.0} s");
        }
        finally
        {
            if (InGame)
            {
                _session.Actions.Send(new JobPriorityCommand("food", 0));
                _session.Actions.Send(new JobPriorityCommand("build", 0));
                GD.Print($"[mp] towncentre: {result} ok={ok}");
                await Wait(1.0);
                // Withdrawal, drinking and the well changed the stockpile line the observers compare with (mp_test.ps1).
                if (InGame) GD.Print($"[mp] village-final {VillageText(_session.Village)}");
            }
        }
    }

    /// <summary>
    /// 0.31 MP: the hero walks to the finished well (left click = StartUsing) while thirsty and drinks there: the authority
    /// raises the water for free (TownDrinkCommand for the well), the figure shows "Trinkt am Brunnen". Back at the town
    /// centre its drink button is disabled and a drink command is refused with the hint to the well. Prints
    /// "[mp] towncentre welldrink: …".
    /// </summary>
    async Task<bool> MpWellDrink(Building tc)
    {
        var p = _world.Player;
        var v = _session.Vitals;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        const string W = VillageRules.Water;
        string result = "no finished well";
        bool ok = false;
        try
        {
            var well = _session.Buildings.All.Where(b => b.Def == VillageRules.Well && b.Construction == null)
                .OrderBy(b => b.GetFootprint().DistanceTo(p.WorldX, p.WorldZ)).FirstOrDefault();
            if (well == null) return false;
            _session.Actions.Send(new DebugVitalsCommand(v.Food, 30f));
            await WaitFor(() => !InGame || v.Water < 35f, 6);
            if (!InGame) return false;
            int stock0 = store.Count(team, W);
            float water0 = v.Water;
            p.StartUsing(well);
            bool started = await WaitFor(() => !InGame || p.WellDrinkId == well.Id, 30);
            // 0.36: the water comes in sips of a fixed rhythm, and the figure sips when it rises (guest view).
            // 0.38: measured in simulation ticks (GameEvent.Tick of the start and the sip events), never frame or wall time.
            bool gesture = false;
            double s0 = SimMsec() / 1000.0;
            while (InGame && SimMsec() / 1000.0 - s0 < 20 && !(p.WellDrinkId == 0 && v.Water >= PlayerVitals.Max - 0.6f))
            {
                await Frames(1);
                if (p.WellDrinkId == well.Id && p.IsWorking && p.WorkLabel == World.PlayerCharacter.TextWellDrinking) gesture = true;
            }
            bool full = !InGame || (p.WellDrinkId == 0 && v.Water >= PlayerVitals.Max - 0.6f);
            var (rhythm, coupled, sips) = WellSipsInTicks(p);
            if (!InGame) return false;
            int stock1 = store.Count(team, W);
            bool free = stock1 >= stock0; // the worker may still add water meanwhile
            p.StartUsing(tc);
            await WaitFor(() => !InGame || VillageWindow.Find(_hud) is { IsOpen: true } vw && vw.BuildingId == tc.Id, 60);
            var w = VillageWindow.Find(_hud);
            if (!InGame || w == null || !w.IsOpen)
            {
                result = "town centre window did not open";
                return false;
            }
            _session.Actions.Send(new DebugVitalsCommand(v.Food, 50f));
            await WaitFor(() => !InGame || v.Water < 55f, 6);
            var (refused, buttonOff) = await MpTownCentreRefers(w, tc);
            w.Close();
            ok = started && gesture && full && free && refused && buttonOff && rhythm && coupled;
            result = Inv($"well #{well.Id}: started {started}, gesture {gesture}, water {water0:0} -> full {full}, 0.36 sips at {sips} (rhythm {rhythm}, coupled {coupled}), free: village.water={stock0} -> village.water={stock1}; town centre: button disabled {buttonOff}, refused with the hint {refused}");
            return ok;
        }
        finally
        {
            if (InGame) GD.Print($"[mp] towncentre welldrink: {result} ok={ok}");
        }
    }

    /// <summary>
    /// 0.38: the sips of the last well drink in simulation ticks: the gaps between the sip events' ticks are the fixed
    /// rhythm (VillageRules.WellSipSeconds, TicksMatch), and the figure's gesture phase at each sip tick
    /// (PlayerCharacter.WellPhaseAtTick, counted from the start event's tick) is the sip (VillageRules.WellSipPhase,
    /// within two ticks). Deterministic: no frame or wall time.
    /// </summary>
    static (bool Rhythm, bool Coupled, string Text) WellSipsInTicks(World.PlayerCharacter p)
    {
        var ticks = p.WellSipTicks.ToList();
        long start = p.WellDrinkStartTick;
        bool rhythm = start >= 0 && ticks.Count >= 2;
        for (int i = 1; i < ticks.Count; i++) rhythm &= TicksMatch(ticks[i] - ticks[i - 1], VillageRules.WellSipSeconds);
        rhythm &= ticks.Count > 0 && TicksMatch(ticks[0] - start, VillageRules.WellSipPhase * VillageRules.WellSipSeconds, 2);
        var phases = ticks.Select(t => p.WellPhaseAtTick(t)).ToList();
        double slack = 2 * SimStep / VillageRules.WellSipSeconds + 1e-3;
        bool coupled = phases.Count > 0 && phases.All(ph => ph >= 0f && Math.Abs(ph - VillageRules.WellSipPhase) <= slack);
        var ic = System.Globalization.CultureInfo.InvariantCulture;
        string text = $"ticks {string.Join(" ", ticks.Select(t => (t - start).ToString(ic)))} after start #{start} (want {TicksOf(VillageRules.WellSipSeconds)} apart) / phases {string.Join(" ", phases.Select(x => x.ToString("0.00", ic)))}";
        return (rhythm, coupled, text);
    }

    /// <summary>0.31: with a finished well the town centre's drink button is disabled and the authority refuses its drink command with the hint to the well.</summary>
    async Task<(bool Refused, bool ButtonOff)> MpTownCentreRefers(VillageWindow w, Building tc)
    {
        bool hint = false;
        void OnNotice(GameEvent e)
        {
            if (e is NoticeEvent n && n.Text == VillageRules.TextUseWell) hint = true;
        }
        await Frames(3);
        bool buttonOff = !w.DrinkShown; // 0.34: no button at all
        float water0 = _session.Vitals.Water;
        _session.Actions.EventReceived += OnNotice;
        try
        {
            _session.Actions.Send(new TownDrinkCommand(tc.Id));
            await WaitFor(() => !InGame || hint, 5);
            await Wait(1.0);
        }
        finally
        {
            _session.Actions.EventReceived -= OnNotice;
        }
        return (hint && _session.Vitals.Water <= water0 + 0.5f, buttonOff);
    }

    /// <summary>MP: places a well (stockpile pays, debug grant), employs a worker through the job board ("Nahrung" off, "Bauen" on: wells are always staffed) and waits until the water stock rises. Prints "[mp] towncentre well: …".</summary>
    async Task<bool> MpWell()
    {
        var p = _world.Player;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        const string W = VillageRules.Water;
        var def = BuildingDatabase.Get(VillageRules.Well);
        string result = "no well data";
        bool ok = false;
        try
        {
            if (def == null) return false;
            foreach (var c in def.Cost)
                if (store.Count(team, c.Item) < c.Amount) _session.Actions.Send(new DebugGrantCommand(c.Item, c.Amount - store.Count(team, c.Item)));
            await WaitFor(() => !InGame || def.Cost.All(c => store.Count(team, c.Item) >= c.Amount), 6);
            var menu = _hud.Build;
            menu.Open();
            menu.Select(def.Id);
            await Frames(2);
            (int X, int Z)? spot = null;
            foreach (var (dx, dz) in new[] { (3, -4), (-6, 2), (3, 3), (-6, -6), (6, -3) })
            {
                spot = FreeCell(def, (int)Math.Floor(p.WorldX) + dx, (int)Math.Floor(p.WorldZ) + dz);
                if (spot != null) break;
            }
            string problem = spot is { } sp ? menu.PlaceAt(sp.X, sp.Z) : "no free spot";
            Building Found() => spot is { } s2 ? _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == s2.X && b.Z == s2.Z) : null;
            await WaitFor(() => !InGame || Found() != null, 5);
            menu.Close();
            var well = Found();
            if (well == null)
            {
                result = $"well not placed: {problem}";
                return false;
            }
            if (well.Construction != null)
            {
                p.StartUsing(well);
                await WaitFor(() => !InGame || _session.Buildings.Get(well.Id)?.Construction == null, VillageRules.BuildSeconds(def) + 30);
            }
            if (!InGame) return false;
            int water0 = store.Count(team, W);
            if (!_session.Units.All.Any(u => u.Team == team && u.Kind == UnitRules.Worker && u.Order == UnitOrder.Idle))
                _session.Actions.Send(new DebugSpawnWorkersCommand(1, p.WorldX + 1.5, p.WorldZ + 1.5));
            _session.Actions.Send(new JobPriorityCommand("food", 0)); // 0.13: the well is staffed with "Nahrung" off (JobRules.WellMinPriority)
            _session.Actions.Send(new JobPriorityCommand("build", 1));
            Unit Drawer() => _session.Units.All.FirstOrDefault(u => u.Order == UnitOrder.Work && u.Target == well.Id);
            bool employed = await WaitFor(() => !InGame || Drawer() != null, 40);
            bool filled = await WaitFor(() => !InGame || store.Count(team, W) >= water0 + 3, 50);
            if (!InGame) return false;
            ok = employed && filled;
            result = $"well #{well.Id} employed={employed} (worker #{Drawer()?.Id}), stock village.water={water0} -> village.water={store.Count(team, W)}";
            return ok;
        }
        finally
        {
            if (InGame) GD.Print($"[mp] towncentre well: {result} ok={ok}");
        }
    }
}
