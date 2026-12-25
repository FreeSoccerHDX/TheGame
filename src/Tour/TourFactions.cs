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

// 0.17 NPC factions and settlements (roadmap stage 42): the single-player tour step "factions" and the multiplayer step.
public partial class Main
{
    /// <summary>
    /// Tour step "factions": the settlements of the world (map layer "Siedlungen"); the hero is taken to the nearest one
    /// (debug teleport through the authority): its buildings, banner, sign and NPC figures, the visit (first contact,
    /// relation up) and the settlement window; a trade from the stockpile (relation up, goods in, stock down); S3 ticks;
    /// building inside the settlement is refused; the hostile clan raids the village with bandits (debug trigger) that
    /// walk to the town centre; then the hero goes home. Prints "[auto] factions: … ok=…".
    /// </summary>
    async Task TourFactions(string dir)
    {
        var p = _world?.Player;
        var sites = _world?.Generator?.Factions;
        var hud = _hud != null ? FactionHud.Ensure(_hud) : null;
        if (p == null || sites == null || _authority == null || _factionView == null || hud == null || _session?.Factions == null)
        {
            GD.Print("[auto] factions: setup ok=False (no player, settlements, authority, view or HUD)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var mode0 = _authority.EnemyMode;
        var rig = _world.Rig;
        var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
        try
        {
            var list = sites.Sites.Where(s => _session.Factions.Get(s.Id) is { Abandoned: false }).ToList();
            var site = list.OrderBy(s => Dist(s.X, s.Z, p.WorldX, p.WorldZ)).FirstOrDefault(s => s.Archetype != "raiders");
            var clan = list.FirstOrDefault(s => s.Archetype == "raiders");
            GD.Print(Inv($"[auto] factions: {sites.Sites.Count} settlements: {string.Join(", ", sites.Sites.Select(s => $"#{s.Id} '{s.Name}' {s.Archetype} ({s.X:0}, {s.Z:0})"))}, map layer {MapLayers.Get("factions")?.Label ?? "-"} ok={list.Count >= 3 && site != null && clan != null && MapLayers.Get("factions") != null}"));
            if (site == null) return;
            int id = site.Id;
            var s = _session.Factions.Get(id);

            // 1) The map with the settlements.
            var map = MapWindow.Find(_hud);
            if (map != null)
            {
                PressKey(Key.M);
                await Frames(3);
                map.SetLayer("factions", true);
                map.View.ZoomTo(4f);
                map.View.CenterOn(site.X, site.Z);
                await WaitUntil(() => map.Terrain != null && !map.Terrain.Busy, 20);
                await Shot(dir, "factions_map");
                bool mapOpen = map.IsOpen;
                PressKey(Key.M);
                await Frames(3);
                GD.Print($"[auto] factions: map open {mapOpen}, layer 'Siedlungen', closed {!map.IsOpen} ok={mapOpen && !map.IsOpen}");
            }

            // 2) Visit: the hero at the hall; buildings, NPC figures, sign; first contact; the window opens.
            double rel0 = FactionRules.Relation(s, team);
            bool contacted0 = s.Contacted.Contains(team);
            _session.Actions.Send(new DebugFactionCommand(id, "teleport"));
            var hall = site.Hall;
            bool at = await WaitFor(() => Dist(p.WorldX, p.WorldZ, hall.X, hall.Footprint.Z1 + 4) < 3, 5);
            rig.RotateTo(0f);
            rig.ZoomTo(30f, 45f);
            rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 25);
            bool shown = await WaitFor(() => _factionView.BuildingsShown(id) >= 4 && _factionView.FiguresShown > 0, 5);
            bool visited = await WaitFor(() => _session.Factions.Get(id).Contacted.Contains(team), 3);
            bool window = await WaitFor(() => hud.OpenFaction == id, 3);
            s = _session.Factions.Get(id);
            double rel1 = FactionRules.Relation(s, team);
            await Shot(dir, "factions_window");
            GD.Print(Inv($"[auto] factions: at #{id} '{site.Name}' {at}, buildings {_factionView.BuildingsShown(id)}, figures {_factionView.FiguresShown}, visited {visited}, relation {rel0:0.0} -> {rel1:0.0}, window {window} '{hud.RelationText}', offers {hud.OfferCount} ok={at && shown && visited && window && hud.OfferCount > 0 && (contacted0 || rel1 > rel0)}"));
            hud.Close();
            await Frames(2);
            bool prompt = await WaitFor(() => hud.PromptShown == FactionRules.TextTrade, 3);
            await Shot(dir, "factions_settlement");
            GD.Print($"[auto] factions: settlement view, sign '{_factionView.LabelOf(id).Replace("\n", " / ")}', prompt '{hud.PromptShown}' ok={prompt && _factionView.LabelOf(id).Contains(site.Name)}");

            // 3) Trade: the prompt opens the window, an offer is paid from the stockpile.
            var a = FactionDatabase.Archetype(site.Archetype);
            var o = a.Offers[0];
            _session.Actions.Send(new DebugGrantCommand(o.Give, o.GiveCount * 3));
            _session.Actions.Send(new DebugFactionCommand(id, "tick", 1)); // stock back up
            await Wait(0.3);
            int give0 = _session.Village.Count(team, o.Give), get0 = _session.Village.Count(team, o.Get);
            s = _session.Factions.Get(id);
            int trades0 = s.Trades, stock0 = s.Stock[0];
            double r0 = FactionRules.Relation(s, team);
            hud.Open(id);
            await Frames(3);
            bool enabled = hud.OfferEnabled(0);
            hud.Trade(0);
            bool traded = await WaitFor(() => _session.Factions.Get(id).Trades == trades0 + 1, 3);
            await Wait(0.6);
            s = _session.Factions.Get(id);
            int give1 = _session.Village.Count(team, o.Give), get1 = _session.Village.Count(team, o.Get);
            double r1 = FactionRules.Relation(s, team);
            await Shot(dir, "factions_trade");
            GD.Print(Inv($"[auto] factions: trade offer 0 enabled {enabled}, trades {trades0} -> {s.Trades}, {o.Give} {give0} -> {give1}, {o.Get} {get0} -> {get1}, stock {stock0} -> {s.Stock[0]}, relation {r0:0.0} -> {r1:0.0} ok={enabled && traded && give1 == give0 - o.GiveCount && get1 > get0 && s.Stock[0] == stock0 - 1 && r1 > r0}"));
            hud.Close();

            // 3b) 0.51: the guild has the most offers (gears and steel for gold): the window still fits the screen.
            if (_world.Generator.Factions.Sites.FirstOrDefault(x => x.Archetype == "traders") is { } guild)
            {
                var offers = FactionDatabase.Archetype(guild.Archetype).Offers;
                _session.Actions.Send(new DebugGrantCommand("item.gold_nugget", 30));
                await Wait(0.3);
                hud.Open(guild.Id);
                await Frames(3);
                var (box, screen) = (hud.PanelRect, GetViewport().GetVisibleRect());
                bool fits = box.HasArea() && screen.Encloses(box);
                await Shot(dir, "factions_guild");
                GD.Print($"[auto] factions: guild window {box.Size} with {offers.Count} offers fits the screen {screen.Size} ok={fits && offers.Any(x => x.Get == "item.steel")}");
                hud.Close();
            }

            // 4) Building inside the settlement is refused.
            int n0 = _session.Buildings.All.Count;
            _session.Actions.Send(new PlaceBuildingCommand(VillageRules.Storehouse, (int)site.X + 4, (int)site.Z + 4, 0));
            await Wait(0.3);
            GD.Print($"[auto] factions: build inside the settlement refused {_session.Buildings.All.Count == n0} ok={_session.Buildings.All.Count == n0}");
            await TourFactionPreview(dir, site);

            // 5) S3 ticks: income, growth, strength (values only).
            long ticks0 = s.Ticks;
            int level0 = s.Level;
            _session.Actions.Send(new DebugFactionCommand(id, "tick", 80));
            await Wait(0.3);
            s = _session.Factions.Get(id);
            await WaitFor(() => _factionView.BuildingsShown(id) >= 4, 3);
            GD.Print(Inv($"[auto] factions: S3 ticks {ticks0} -> {s.Ticks}, level {FactionRules.LevelName(level0)} -> {FactionRules.LevelName(s.Level)}, resources {s.Resources:0}, strength {s.Strength:0}, goal '{FactionRules.GoalText(s.Goal)}' ok={s.Ticks == ticks0 + 80 && (s.Level > level0 || level0 == FactionDatabase.Data.Levels.Count - 1)}"));
            await Wait(0.5);
            await Shot(dir, "factions_grown");

            // 6) The hostile clan raids the village (debug trigger; automatic raids are off in scripted runs).
            if (clan != null && tc != null)
            {
                _authority.EnemyMode = EnemyMode.Normal;
                var cs = _session.Factions.Get(clan.Id);
                bool hostile = FactionRules.Stance(cs, team) == FactionStance.Hostile;
                _session.Actions.Send(new DebugFactionCommand(-1, "teleport"));
                await WaitFor(() => Dist(p.WorldX, p.WorldZ, tc.GetFootprint().CenterX, tc.GetFootprint().Z1 + 5) < 4, 5);
                _session.Actions.Send(new DebugFactionCommand(clan.Id, "raid"));
                var raiders = _authority.FactionRaiders.ToList();
                var tf = tc.GetFootprint();
                double d0 = raiders.Count > 0 ? raiders.Average(u => Dist(u.X, u.Z, tf.CenterX, tf.CenterZ)) : 0;
                await Wait(8);
                var now = _authority.FactionRaiders.ToList();
                double d1 = now.Count > 0 ? now.Average(u => Dist(u.X, u.Z, tf.CenterX, tf.CenterZ)) : 0;
                rig.ZoomTo(40f, 50f);
                rig.SnapToTarget();
                await Shot(dir, "factions_raid");
                int raids = _session.Factions.Get(clan.Id).Raids;
                GD.Print(Inv($"[auto] factions: clan '{clan.Name}' hostile {hostile}, raid {raids}, bandits {raiders.Count} at {d0:0} m -> {d1:0} m from the town centre ok={hostile && raiders.Count >= 1 && d1 < d0 - 3}"));
                _session.Actions.Send(new DebugFactionCommand(-1, "clear-raiders"));
                await Wait(0.3);
            }
        }
        catch (Exception e)
        {
            GD.Print($"[auto] factions: failed {e.Message} ok=False");
        }
        finally
        {
            hud.Close();
            _session.Actions.Send(new DebugFactionCommand(-1, "clear-raiders"));
            _session.Actions.Send(new DebugFactionCommand(-1, "teleport"));
            await Wait(0.3);
            rig.SnapToTarget();
            _authority.EnemyMode = mode0;
        }
        GD.Print("[auto] factions: done");
    }

    /// <summary>
    /// 0.18 part of the tour step "factions": the build preview inside the settlement is red with the settlement's reason,
    /// and no NPC figure stands inside a house. Prints "[auto] factions: preview … ok=…".
    /// </summary>
    async Task TourFactionPreview(string dir, SettlementSite site)
    {
        var menu = _hud.Build;
        var view = _world.Buildings;
        var chest = BuildingDatabase.Get("building.chest");
        var p = _world.Player;
        if (menu == null || view == null || chest == null || p == null)
        {
            GD.Print("[auto] factions: preview setup ok=False (no build menu or chest)");
            return;
        }
        try
        {
            menu.Open();
            menu.Select(chest.Id);
            int x = (int)Math.Floor(p.WorldX) + 2, z = (int)Math.Floor(p.WorldZ) - 1;
            menu.PointerOverride = CellScreen(chest, x, z, menu.BuildRotation);
            await Wait(0.3);
            await Frames(2);
            string problem = menu.Problem;
            bool red = view.GhostVisible && !view.GhostOkShown;
            await Shot(dir, "factions_preview");
            int inside = _factionView.FiguresInBuildings;
            GD.Print($"[auto] factions: preview in '{site.Name}' at ({x}, {z}) problem '{problem}', red {red}, NPC figures inside houses {inside} of {_factionView.FiguresShown} ok={problem != null && problem.StartsWith(FactionRules.TextNoBuild) && problem.Contains(site.Name) && red && inside == 0}");
        }
        finally
        {
            menu.PointerOverride = null;
            menu.Close();
            await Frames(2);
        }
    }

    /// <summary>
    /// Multiplayer step "factions" (roles a and walk): the hero is taken to the nearest peaceful settlement (debug teleport
    /// through the authority), the visit is registered, one offer is traded from the team's stockpile (the server checks
    /// it; relation and stock change for everybody), then the hero goes home. Prints "[mp] factions: …" lines; every role
    /// logs "[mp] faction= / faction~" lines (MpWatchFactions).
    /// </summary>
    async Task MpFactions()
    {
        var p = _world.Player;
        var sites = _world.Generator?.Factions;
        var hud = FactionHud.Ensure(_hud);
        if (sites == null || _session.Factions == null)
        {
            GD.Print("[mp] factions: at settlement ok=False (no settlements)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var site = sites.Sites.Where(s => _session.Factions.Get(s.Id) is { Abandoned: false } && s.Archetype != "raiders")
            .OrderBy(s => Dist(s.X, s.Z, p.WorldX, p.WorldZ)).FirstOrDefault();
        if (site == null)
        {
            GD.Print("[mp] factions: at settlement ok=False (no peaceful settlement)");
            return;
        }
        int id = site.Id;
        _session.Actions.Send(new DebugFactionCommand(id, "teleport"));
        var hall = site.Hall;
        bool at = await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, hall.X, hall.Footprint.Z1 + 4) < 3, 8);
        if (!InGame) return;
        bool visited = await WaitFor(() => !InGame || _session.Factions.Get(id)?.Contacted.Contains(team) == true, 6);
        if (!InGame) return;
        await Wait(1.0);
        GD.Print(Inv($"[mp] factions: at settlement #{id} '{site.Name}' ({site.X:0}, {site.Z:0}) at={at} visited={visited} window={hud.OpenFaction == id} ok={at && visited}"));
        if (!at) return;

        var o = FactionDatabase.Archetype(site.Archetype).Offers[0];
        // 0.49 (20261223_081858): the stock is read from the server's stock messages. The trade sends one with both goods in
        // it; what workers deliver meanwhile comes in messages of its own. The start values count only once the grant and the
        // day of the settlement have arrived (before, a grant that came late hid the price: wood 15 -> 25).
        int giveNow = _session.Village.Count(team, o.Give), getNow = _session.Village.Count(team, o.Get);
        bool granted = false, swapped = false;
        string swap = "none";
        void OnStock(GameEvent e)
        {
            if (e is not VillageEvent v || v.Team != team || v.Items == null) return;
            bool hasGive = v.Items.TryGetValue(o.Give, out int gv), hasGet = v.Items.TryGetValue(o.Get, out int tv);
            if (hasGive && gv > giveNow) granted = true;
            if (hasGive && hasGet && gv == giveNow - o.GiveCount && tv > getNow)
            {
                swapped = true;
                swap = $"{o.Give} {giveNow}->{gv} {o.Get} {getNow}->{tv}";
            }
            if (hasGive) giveNow = gv;
            if (hasGet) getNow = tv;
        }
        _session.Actions.EventReceived += OnStock;
        try
        {
            await MpFactionTrade(hud, site, o, team, () => granted && giveNow >= o.GiveCount, () => swapped, () => swap);
        }
        finally
        {
            Unwatch(OnStock);
        }
        if (!InGame) return;

        _session.Actions.Send(new DebugFactionCommand(-1, "teleport"));
        var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
        bool home = tc == null || await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, tc.GetFootprint().CenterX, tc.GetFootprint().Z1 + 5) < 4, 8);
        if (!InGame) return;
        await Wait(1.0);
        GD.Print(Inv($"[mp] factions: home={home} at ({p.WorldX:0}, {p.WorldZ:0}) level={p.Level} ok={home && p.Level == 0}"));
    }

    /// <summary>The trade of MpFactions: grant and settlement stock first, then one offer through the window.</summary>
    async Task MpFactionTrade(FactionHud hud, SettlementSite site, FactionOffer o, int team, Func<bool> granted, Func<bool> swapped, Func<string> swap)
    {
        int id = site.Id;
        long ticks0 = _session.Factions.Get(id)?.Ticks ?? 0;
        _session.Actions.Send(new DebugGrantCommand(o.Give, o.GiveCount * 2));
        _session.Actions.Send(new DebugFactionCommand(id, "tick", 1)); // stock back up
        bool ready = await WaitFor(() => !InGame || granted() && (_session.Factions.Get(id)?.Ticks ?? 0) > ticks0, 10);
        if (!InGame) return;
        var s = _session.Factions.Get(id);
        int trades0 = s.Trades;
        double r0 = FactionRules.Relation(s, team);
        hud.Open(id);
        await Frames(2);
        hud.Trade(0);
        bool traded = await WaitFor(() => !InGame || _session.Factions.Get(id)?.Trades == trades0 + 1 && swapped(), 8);
        if (!InGame) return;
        s = _session.Factions.Get(id);
        double r1 = FactionRules.Relation(s, team);
        hud.Close();
        GD.Print(Inv($"[mp] factions: trade #{id} trades={s.Trades} relation={r1:0.0} (was {r0:0.0}) goods arrived={ready} paid by the trade: {swap()} ok={ready && traded && r1 > r0}"));
    }

    /// <summary>Every multiplayer role: the factions with the snapshot ("[mp] faction= …") and changes ("[mp] faction~ …").</summary>
    void MpWatchFactions()
    {
        var store = _session?.Factions;
        var sites = _world?.Generator?.Factions;
        if (store == null || sites == null) return;
        string Text(FactionState s)
        {
            var site = sites.Get(s.Id);
            return Inv($"#{s.Id} '{site?.Name}' {s.Archetype} at ({site?.X ?? 0:0}, {site?.Z ?? 0:0}) level={s.Level} trades={s.Trades} relation={FactionRules.Relation(s, VillageRules.DefaultTeam):0.0} contacted={s.Contacted.Count} abandoned={s.Abandoned}");
        }
        GD.Print($"[mp] factions= {store.Count} states, {sites.Sites.Count} settlements");
        foreach (var s in store.All) GD.Print($"[mp] faction= {Text(s)}");
        var last = new Dictionary<int, string>();
        store.Changed += s =>
        {
            if (s == null) return;
            string t = Text(s);
            if (last.TryGetValue(s.Id, out var old) && old == t) return;
            last[s.Id] = t;
            GD.Print($"[mp] faction~ {t}");
        };
    }
}
