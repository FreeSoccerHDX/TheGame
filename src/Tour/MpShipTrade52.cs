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

// 0.52 trading ships over the network (tools/mp_test.ps1, key "shiptrade52"), dedicated server, three players:
//   sta  Silke: harbour, ship, visits a settlement, starts the trip with the buttons of the window
//   stb  Hauke, same clan: sees hold and trip, ends the trip and unloads
//   stc  Fremde, own clan: sees the ship, but neither hold nor trip; her orders to it are refused
// Every step prints a line "[mp] shiptrade: … ok=…".
public partial class Main
{
    bool _shipTradeDone;

    async Task MpShipTrade52(string role, IPlayerDirectory dir)
    {
        try
        {
            if (role == "sta") await MpTradeOwner(dir);
            else if (role == "stb") await MpTradeMate();
            else await MpTradeStranger(dir);
        }
        finally
        {
            _shipTradeDone = true;
        }
    }

    Boat MpTrader() => _session?.Boats?.All.Where(b => b.Kind == BoatRules.Large).OrderBy(b => b.Id).FirstOrDefault();

    async Task MpTradeOwner(IPlayerDirectory dir)
    {
        var p = _world.Player;
        var actions = _session.Actions;
        int team = VillageRules.LocalTeam;
        var def = BuildingDatabase.Get(HarbourRules.Harbour);
        if (ShoreCell(def, ShoreNeeds.Harbour, p.WorldX, p.WorldZ) is not { } shore)
        {
            GD.Print("[mp] shiptrade: no shore ok=False");
            return;
        }
        actions.Send(new DebugInterestCommand("teleport", shore.Spot.ShoreX, shore.Spot.ShoreZ));
        await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, shore.Spot.ShoreX, shore.Spot.ShoreZ) < 6, 10);
        actions.Send(new BoatCommand("debug-building", X: shore.X, Z: shore.Z, Kind: def.Id, Index: shore.Rotation));
        actions.Send(new BoatCommand("debug-spawn", X: shore.Spot.LaunchX, Z: shore.Spot.LaunchZ, Kind: BoatRules.Large));
        await WaitFor(() => !InGame || MpTrader() != null, 10);
        if (!InGame || MpTrader() is not { } ship)
        {
            GD.Print("[mp] shiptrade: no ship ok=False");
            return;
        }
        long id = ship.Id;
        var window = ShipTradeWindow.Ensure(_hud);
        window.Open(id);
        bool found = await WaitFor(() => !InGame || !window.Searching, 90);
        await Wait(0.5);
        int site = window.Site;
        GD.Print($"[mp] shiptrade: ways found {found}, settlement {site} '{window.InfoText.Replace('\n', ' ')}' {window.NoneText} ok={found && site >= 0}");
        if (!InGame || site < 0) return;

        // Her hero visits it: from now on her clan trades there. Then everything a trip needs.
        actions.Send(new DebugFactionCommand(site, "teleport"));
        bool met = await WaitFor(() => !InGame || _session.Factions.Get(site)?.Contacted?.Contains(team) == true, 20);
        actions.Send(new DebugFactionCommand(site, "relation", 10));
        await Wait(1);
        if (!InGame) return;
        var o = FactionDatabase.Archetype(_session.Factions.Get(site).Archetype).Offers[0];
        actions.Send(new DebugInterestCommand("teleport", shore.Spot.ShoreX, shore.Spot.ShoreZ));
        await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, shore.Spot.ShoreX, shore.Spot.ShoreZ) < 6, 10);
        actions.Send(new DebugGrantCommand(o.Give, o.GiveCount * 4));
        await Wait(1);
        var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && b.Team == team);
        if (tc != null) actions.Send(new VillageDepositCommand(tc.Id, o.Give, Count: o.GiveCount * 4));
        await Wait(1);
        int have = _session.Village.Count(team, o.Give);
        window.Open(id);
        await Wait(1);
        await MpMeet49("shiptrade start", dir);
        window.GoButton(0)?.EmitSignal(Godot.BaseButton.SignalName.Pressed);
        bool trip = await WaitFor(() => !InGame || MpTrader()?.Trip != null, 8);
        bool loaded = await WaitFor(() => !InGame || MpTrader()?.Hold?.Count > 0, 40);
        GD.Print($"[mp] shiptrade: visited {met}, {have} {o.Give} in the store, trip {trip}, loaded {loaded} '{(MpTrader() is { } b ? ShipPanel.TradeText(b, _ => "Siedlung") : "")}' ok={met && trip && loaded}");
        bool ended = await WaitFor(() => !InGame || MpTrader() is { Trip: null, Hold: null }, 200);
        await Wait(1);
        if (!InGame) return;
        GD.Print($"[mp] shiptrade: clan mate ended and unloaded {ended}, store {_session.Village.Count(team, o.Give)} ok={ended && _session.Village.Count(team, o.Give) == have}");
        // Once around: the trade at the settlement and the goods in the store.
        int get0 = _session.Village.Count(team, o.Get);
        actions.Send(new ShipTradeCommand("start", id, site, 0, 1));
        foreach (var until in new Func<Boat, bool>[] { s => s.Trip?.Stage == TripStage.Out, s => s.Trip?.Stage == TripStage.Trading, s => s.Trip?.Back == true, s => s.Trip == null })
        {
            await WaitFor(() => !InGame || MpTrader() is { } s && until(s), 5);
            for (int i = 0; i < 5 && InGame && MpTrader() is { } s && !until(s); i++)
            {
                actions.Send(new BoatCommand("debug-trip", id));
                await WaitFor(() => !InGame || MpTrader() is { } t && until(t), 4);
            }
        }
        await Wait(1);
        if (!InGame) return;
        int got = _session.Village.Count(team, o.Get) - get0;
        GD.Print($"[mp] shiptrade: back with {got} {o.Get} ok={got >= o.GetCount && MpTrader() is { Trip: null, Hold: null }}");
        await Wait(3);
    }

    async Task MpTradeMate()
    {
        bool sees = await WaitFor(() => !InGame || MpTrader() is { Trip: not null, Hold.Count: > 0 }, 260);
        if (!InGame || MpTrader() is not { } ship || !sees)
        {
            GD.Print("[mp] shiptrade: mate sees no trip ok=False");
            return;
        }
        long id = ship.Id;
        GD.Print($"[mp] shiptrade: mate sees '{ShipPanel.TradeText(ship, _ => "Siedlung")}' ok={ship.Team == VillageRules.LocalTeam}");
        await Wait(8); // the stranger looks and tries in the meantime
        _session.Actions.Send(new ShipTradeCommand("end", id));
        bool ended = await WaitFor(() => !InGame || MpTrader() is { Trip: null }, 8);
        bool aboard = MpTrader()?.Hold?.Count > 0;
        _session.Actions.Send(new ShipTradeCommand("unload", id));
        await Wait(1.5);
        _session.Actions.Send(new BoatCommand("debug-trip", id));
        bool empty = await WaitFor(() => !InGame || MpTrader() is { Trip: null, Hold: null }, 60);
        GD.Print($"[mp] shiptrade: mate ends the trip {ended}, goods aboard {aboard}, unloaded {empty} ok={ended && aboard && empty}");
        await Wait(2);
    }

    async Task MpTradeStranger(IPlayerDirectory dir)
    {
        _session.Actions.Send(new DiplomacyCommand("found", Name: "Fremde Händler"));
        bool own = await WaitFor(() => !InGame || VillageRules.LocalTeam != VillageRules.DefaultTeam, 15);
        await WaitFor(() => !InGame || MpTrader() != null, 200);
        if (!InGame || MpTrader() is not { } ship)
        {
            GD.Print("[mp] shiptrade: stranger sees no ship ok=False");
            return;
        }
        // Near it, so that she gets every update of the ship.
        _session.Actions.Send(new DebugInterestCommand("teleport", ship.X, ship.Z));
        bool met = await MpMeet49("shiptrade start", dir); // Silke starts the trip now
        bool leaked = false, answered = false;
        void OnEvent(GameEvent e) => answered |= e is ShipReachEvent;
        _session.Actions.EventReceived += OnEvent;
        int notices = 0;
        double until = Godot.Time.GetTicksMsec() / 1000.0 + 25;
        bool moved = false;
        while (InGame && Godot.Time.GetTicksMsec() / 1000.0 < until)
        {
            if (MpTrader() is { } b)
            {
                leaked |= b.Trip != null || b.Hold != null;
                moved |= b.Order == BoatOrder.Sail;
                foreach (string op in new[] { "reach", "start", "end", "unload" }) _session.Actions.Send(new ShipTradeCommand(op, b.Id, 0, 0, 1));
                notices++;
            }
            await Wait(1);
        }
        if (InGame) _session.Actions.EventReceived -= OnEvent;
        GD.Print($"[mp] shiptrade: stranger, own clan {own}, sees the ship of clan {ship.Team}, sailing {moved}, hold or trip told {leaked}, ways told {answered} after {notices} tries ok={met && moved && own && ship.Team != VillageRules.LocalTeam && !leaked && !answered && notices > 5}");
    }
}
