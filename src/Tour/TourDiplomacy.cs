using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.19 player factions and diplomacy (stage 49): the multiplayer group "diplomacy" (roles "dipa" and "dipb" on their own
// dedicated server, tools/mp_test.ps1) and the tour step "diplomacy" (window with a scripted second player).
public partial class Main
{
    bool _dipDone;

    /// <summary>
    /// MP group "diplomacy": both players found a faction each and see separate stocks; dipa proposes an alliance, dipb
    /// accepts, both see it; dipa offers wood for stone, dipb accepts, both stocks change; dipa declares war and tries to
    /// hit dipb's worker and town centre: refused while the server has PvP off.
    /// </summary>
    async Task MpDiplomacy(string role, IPlayerDirectory dir)
    {
        bool a = role == "dipa";
        var notices = new List<string>();
        void OnEvent(GameEvent e)
        {
            if (e is not NoticeEvent n) return;
            notices.Add(n.Text);
            GD.Print($"[mp] diplomacy notice: {n.Text}");
        }
        _session.Actions.EventReceived += OnEvent;
        try
        {
            await WaitFor(() => dir.Players.Count >= 2 || !InGame, 60);
            if (!InGame) return;
            var teams = _session.Teams;
            var village = _session.Village;
            var p = _world.Player;
            string myName = a ? "Nordbund" : "Südmark";
            _session.Actions.Send(new DiplomacyCommand("found", Name: myName));
            await WaitFor(() => !InGame || VillageRules.LocalTeam != VillageRules.DefaultTeam, 15);
            await WaitFor(() => !InGame || teams.Teams.Count >= 2, 30);
            if (!InGame) return;
            int mine = VillageRules.LocalTeam;
            int other = teams.Teams.Select(t => t.Id).FirstOrDefault(t => t != mine);
            var otherPlayer = dir.Players.FirstOrDefault(pl => pl.NetId != dir.LocalNetId);
            string ownItem = a ? "item.wood" : "item.stone", otherItem = a ? "item.stone" : "item.wood";
            _session.Actions.Send(new DebugGrantCommand(ownItem, a ? 50 : 40));
            await WaitFor(() => !InGame || (village.Count(mine, ownItem) >= (a ? 50 : 40) && village.Count(other, otherItem) >= (a ? 40 : 50)), 20);
            if (!InGame) return;
            bool tc = _session.Buildings.All.Any(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == mine);
            bool tcOther = _session.Buildings.All.Any(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == other);
            bool separate = mine != other && village.Count(mine, otherItem) == 0 && village.Count(other, ownItem) == 0
                && village.Count(mine, ownItem) >= 40 && village.Count(other, otherItem) >= 40;
            bool shown = _hud.Resources != null && VillageRules.LocalTeam == mine;
            GD.Print(Inv($"[mp] diplomacy: teams own={mine} '{teams.NameOf(mine)}' other={other} '{teams.NameOf(other)}' towncentres={tc}/{tcOther} own {ownItem}={village.Count(mine, ownItem)} {otherItem}={village.Count(mine, otherItem)} | other {ownItem}={village.Count(other, ownItem)} {otherItem}={village.Count(other, otherItem)} separate={separate} hud={shown} ok={mine >= 2 && other >= 2 && tc && tcOther && separate && shown && teams.NameOf(mine) == myName}"));

            // Alliance: dipa proposes, dipb accepts.
            if (a) _session.Actions.Send(new DiplomacyCommand("alliance", other));
            else
            {
                bool proposed = await WaitFor(() => !InGame || teams.RelationOf(mine, other)?.ProposedBy == other, 30);
                GD.Print($"[mp] diplomacy: proposal from team {other} seen={proposed}");
                _session.Actions.Send(new DiplomacyCommand("accept", other));
            }
            bool allied = await WaitFor(() => !InGame || teams.Stance(mine, other) == DiplomacyStance.Alliance, 30);
            if (!InGame) return;
            GD.Print($"[mp] diplomacy: alliance {(a ? "proposed" : "accepted")} stance={DiplomacyRules.StanceKey(teams.Stance(mine, other))} ({DiplomacyRules.StanceText(teams.Stance(mine, other))}) ok={allied}");

            // Trade: dipa gives 10 wood for 5 stone, dipb accepts. 0.31: from the heroes' inventories, never the stockpile.
            var inv = _session.Inventory;
            _session.Actions.Send(new DebugHeroItemsCommand(ownItem, a ? 12 : 7));
            await WaitFor(() => !InGame || inv.Count(ownItem) >= (a ? 12 : 7), 20);
            int wood0 = inv.Count("item.wood"), stone0 = inv.Count("item.stone");
            int stockWood0 = village.Count(mine, "item.wood"), stockStone0 = village.Count(mine, "item.stone");
            if (a && otherPlayer != null)
                _session.Actions.Send(new TradeCommand("offer", To: otherPlayer.NetId, Give: new List<ItemStack> { new("item.wood", 10) }, Want: new List<ItemStack> { new("item.stone", 5) }));
            if (!a)
            {
                bool offered = await WaitFor(() => !InGame || teams.Data.Trades.Any(t => t.ToNet == dir.LocalNetId), 30);
                var o = teams.Data.Trades.FirstOrDefault(t => t.ToNet == dir.LocalNetId);
                GD.Print($"[mp] diplomacy: offer seen={offered} {(o == null ? "-" : DiplomacyRules.LinesText(o.Give) + " für " + DiplomacyRules.LinesText(o.Want))}");
                if (o != null) _session.Actions.Send(new TradeCommand("accept", o.Id));
            }
            int dw = a ? -10 : 10, ds = a ? 5 : -5;
            bool traded = await WaitFor(() => !InGame || (inv.Count("item.wood") == wood0 + dw && inv.Count("item.stone") == stone0 + ds), 30);
            await Wait(0.5);
            if (!InGame) return;
            bool stockSame = village.Count(mine, "item.wood") == stockWood0 && village.Count(mine, "item.stone") == stockStone0;
            GD.Print(Inv($"[mp] diplomacy: trade hero inventory wood {wood0}->{inv.Count("item.wood")} stone {stone0}->{inv.Count("item.stone")} stockpile unchanged={stockSame} (wood {stockWood0}->{village.Count(mine, "item.wood")}) open={teams.Data.Trades.Count} ok={traded && stockSame && teams.Data.Trades.Count == 0}"));

            // 0.31: goods that are gone fail the trade. dipa offers 1 wood it carries, then drops it from the inventory; dipb's accept fails.
            if (a && otherPlayer != null)
            {
                await Wait(1.0);
                _session.Actions.Send(new DebugHeroItemsCommand("item.wood", 1));
                await WaitFor(() => !InGame || inv.Count("item.wood") >= 3, 10);
                _session.Actions.Send(new TradeCommand("offer", To: otherPlayer.NetId, Give: new List<ItemStack> { new("item.wood", 3) }, Want: new List<ItemStack> { new("item.stone", 1) }));
                await WaitFor(() => !InGame || teams.Data.Trades.Any(t => t.FromNet == dir.LocalNetId), 20);
                _session.Actions.Send(new DebugHeroItemsCommand("item.wood", -inv.Count("item.wood")));
            }
            else if (!a)
            {
                await WaitFor(() => !InGame || teams.Data.Trades.Any(t => t.ToNet == dir.LocalNetId), 30);
                await Wait(2.0); // dipa empties its inventory meanwhile
                var o = teams.Data.Trades.FirstOrDefault(t => t.ToNet == dir.LocalNetId);
                if (o != null) _session.Actions.Send(new TradeCommand("accept", o.Id));
            }
            bool failed = await WaitFor(() => !InGame || notices.Any(n => n.StartsWith(TradeGoods.TextGoneFailed)), 30);
            await WaitFor(() => !InGame || teams.Data.Trades.Count == 0, 10);
            if (!InGame) return;
            GD.Print(Inv($"[mp] diplomacy: gone goods fail the trade notice={failed} stone={inv.Count("item.stone")} open={teams.Data.Trades.Count} ok={failed && teams.Data.Trades.Count == 0 && inv.Count("item.stone") == stone0 + ds}"));

            // PvP is off on this server: war is possible, damage is not.
            if (!a)
            {
                _session.Actions.Send(new DebugSpawnWorkersCommand(1, p.WorldX + 2, p.WorldZ + 1));
                bool war = await WaitFor(() => !InGame || teams.Stance(mine, other) == DiplomacyStance.War, 40);
                await WaitFor(() => !InGame || _session.Units.All.Any(u => u.Team == mine), 20);
                await Wait(8);
                if (!InGame) return;
                long wid = _session.Units.All.Where(u => u.Team == mine).Select(u => u.Id).DefaultIfEmpty(0).Max();
                var w = _session.Units.Get(wid);
                var ownTc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == mine);
                GD.Print(Inv($"[mp] diplomacy: war seen={war} pvp={teams.Pvp} own worker #{wid} damage={w?.Damage ?? -1:0.0} town centre damage={ownTc?.Damage ?? -1:0.0} ok={war && !teams.Pvp && w != null && w.Damage == 0 && ownTc?.Damage == 0}"));
            }
            else
            {
                _session.Actions.Send(new DiplomacyCommand("war", other));
                bool war = await WaitFor(() => !InGame || teams.Stance(mine, other) == DiplomacyStance.War, 20);
                bool unit = await WaitFor(() => !InGame || _session.Units.All.Any(u => u.Team == other), 25);
                if (!InGame) return;
                var target = _session.Units.All.Where(u => u.Team == other).OrderBy(u => Dist(u.X, u.Z, p.WorldX, p.WorldZ)).FirstOrDefault();
                var tcB = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == other);
                int before = notices.Count(n => n == DiplomacyRules.TextPvpOff);
                if (target != null) _session.Actions.Send(new HitEnemyCommand(target.Id));
                if (tcB != null) _session.Actions.Send(new HitBuildingCommand(tcB.Id));
                bool refused = await WaitFor(() => !InGame || notices.Count(n => n == DiplomacyRules.TextPvpOff) >= before + 2, 10);
                await Wait(1);
                if (!InGame) return;
                GD.Print(Inv($"[mp] diplomacy: pvp={teams.Pvp} war={war} unit={unit} hit on worker #{target?.Id ?? 0} and town centre #{tcB?.Id ?? 0} refused={refused} worker damage={target?.Damage ?? -1:0.0} ok={war && unit && refused && !teams.Pvp && target?.Damage == 0}"));
            }
            // Window text (the player sees it): own faction, the other with its stance.
            var win = DiplomacyWindow.Find(_hud);
            win?.Open();
            await Frames(3);
            string text = win?.ShownText ?? "";
            win?.Close();
            GD.Print($"[mp] diplomacy: window own='{teams.NameOf(mine)}' other='{teams.NameOf(other)}' stance shown={text.Contains("Krieg")} ok={text.Contains(teams.NameOf(mine)) && text.Contains(teams.NameOf(other))}");
            await Wait(a ? 2 : 6); // dipb stays until dipa has its answers
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            _dipDone = true;
        }
    }
}

public partial class Main
{
    /// <summary>
    /// Tour step "diplomacy": a scripted second player (net id 77, far from the village) founds "Testbund", offers an
    /// alliance and a trade to the local player (who stays in team 1); the window shows both with German buttons
    /// (screenshot), the local player accepts both through the window's commands, the stock changes; ownership and PvP
    /// refusals are checked against the scripted player's town centre. The scripted player leaves at the end.
    /// </summary>
    async Task TourDiplomacy(string dir)
    {
        const int Bot = 77;
        var p = _world?.Player;
        if (p == null || _authority == null || _session?.Teams == null)
        {
            GD.Print("[auto] diplomacy: setup ok=False");
            return;
        }
        var teams = _session.Teams;
        var village = _session.Village;
        var notices = new List<string>();
        void OnEvent(GameEvent e) { if (e is NoticeEvent n) notices.Add(n.Text); }
        _session.Actions.EventReceived += OnEvent;
        var win = DiplomacyWindow.Ensure(_hud, _session);
        var players0 = win.Players;
        // 0.49: room in the hero's bag: the trade needs his 6 wood and a place for the 8 stone (a full bag refused it).
        var bag = MakeBagRoom49(_session.Inventory, 4);
        int bt = 0;
        try
        {
            double bx = p.WorldX + 150, bz = p.WorldZ + 150;
            _authority.AddPlayer(Bot, new Inventory(24), bx, bz); // 0.31: trades use what the hero carries
            _authority.SetPlayerId(Bot, "tour-diplomacy-bot");
            win.Players = () => new List<PlayerInfo>
            {
                new(NetConst.HostNetId, GameSettings.Current.PlayerId, "Du", 0),
                new(Bot, "tour-diplomacy-bot", "Berta", 3),
            };
            _authority.Handle(Bot, new DiplomacyCommand("found", Name: "Testbund"));
            bt = _authority.TeamOf(Bot);
            var btc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == bt);
            bool own1 = VillageRules.LocalTeam == VillageRules.DefaultTeam;
            GD.Print($"[auto] diplomacy: scripted player founded team {bt} '{teams.NameOf(bt)}' town centre {(btc == null ? "-" : $"#{btc.Id}")}, local team stays {VillageRules.LocalTeam} ok={bt >= 2 && btc != null && own1}");

            // Ownership and PvP (off in the tour, like on a default server).
            notices.Clear();
            if (btc != null) _session.Actions.Send(new RemoveBuildingCommand(btc.Id));
            if (btc != null) _session.Actions.Send(new HitBuildingCommand(btc.Id));
            await Frames(2);
            bool still = btc != null && _session.Buildings.Get(btc.Id) != null;
            GD.Print($"[auto] diplomacy: other faction's town centre: tear down refused={notices.Contains(DiplomacyRules.TextNotYours)}, attack refused={notices.Contains(DiplomacyRules.TextPvpOff)}, still there={still} ok={still && notices.Contains(DiplomacyRules.TextNotYours) && notices.Contains(DiplomacyRules.TextPvpOff)}");

            // The bot proposes an alliance and a trade (its stone for the village's wood).
            _authority.Handle(Bot, new DebugGrantCommand("item.stone", 30));
            _authority.InventoryOf(Bot)?.Add("item.stone", 8);
            _session.Actions.Send(new DebugGrantCommand("item.wood", 20));
            _session.Actions.Send(new DebugHeroItemsCommand("item.wood", 6));
            _authority.Handle(Bot, new DiplomacyCommand("alliance", VillageRules.DefaultTeam));
            _authority.Handle(Bot, new TradeCommand("offer", To: NetConst.HostNetId, Give: new List<ItemStack> { new("item.stone", 8) }, Want: new List<ItemStack> { new("item.wood", 6) }));
            win.Open();
            await Frames(4);
            string text = win.ShownText;
            bool buttons = text.Contains("[Bündnis annehmen]") && text.Contains("[Annehmen]") && text.Contains("Testbund") && text.Contains("Berta bietet") && text.Contains("Dabei: ");
            await Shot(dir, "diplomacy_window");
            GD.Print($"[auto] diplomacy: window shows the proposal and the offer with German buttons ok={buttons}");

            var heroInv = _session.Inventory;
            int wood0 = heroInv.Count("item.wood"), stone0 = heroInv.Count("item.stone"), stock0 = village.Count(1, "item.wood");
            _session.Actions.Send(new DiplomacyCommand("accept", bt));
            var o = teams.Data.Trades.FirstOrDefault(t => t.ToNet == NetConst.HostNetId);
            if (o != null) _session.Actions.Send(new TradeCommand("accept", o.Id));
            await Frames(3);
            bool allied = teams.Stance(1, bt) == DiplomacyStance.Alliance;
            bool traded = heroInv.Count("item.wood") == wood0 - 6 && heroInv.Count("item.stone") == stone0 + 8 && village.Count(1, "item.wood") == stock0; // 0.31: hero inventory, not the stockpile
            await Frames(2);
            string after = win.ShownText;
            await Shot(dir, "diplomacy_allied");
            GD.Print(Inv($"[auto] diplomacy: alliance {DiplomacyRules.StanceKey(teams.Stance(1, bt))}, trade (hero inventory) wood {wood0}->{heroInv.Count("item.wood")} stone {stone0}->{heroInv.Count("item.stone")} stock wood {stock0}->{village.Count(1, "item.wood")}, ally stock shown={after.Contains("Lager:")} ok={allied && traded && after.Contains("verbündet") && after.Contains("Lager:")}"));
            win.Close();
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            win.Close();
            win.Players = players0;
            _authority.RemovePlayer(Bot);
            // 0.49: nothing of the scripted clan stays: bandits near its town centre would raid that one (and pause, nobody is online).
            if (bt >= 2 && bt != VillageRules.LocalTeam) RemoveTourWalls(_session.Buildings.All.Where(b => VillageRules.TeamOf(b) == bt).Select(b => b.Id).ToList());
            GiveBack49(_session.Inventory, bag);
        }
    }
}
