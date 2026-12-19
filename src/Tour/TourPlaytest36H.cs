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

// 0.36 playtest package H: worker intelligence as village research (helpers for the intelligence and workerlevels steps),
// research costs, the early scout raid, the rich harvest, event signals and the store history. Tour step "playtest36h",
// multiplayer step MpPlaytest36H (group "playtesth", tools/mp_test.ps1).
public partial class Main
{
    const string TechWorkersRepeat = "tech.workers_repeat", TechWorkersChoice = "tech.workers_choice",
        TechWorkersPlanning = "tech.workers_planning", TechWorkersCoordination = "tech.workers_coordination";

    /// <summary>0.36: the local team has exactly the worker techs up to <paramref name="upTo"/> (DebugTechCommand); true when the mirror shows it.</summary>
    async Task<bool> SetWorkerTechs(int upTo)
    {
        var techs = TechDatabase.All.Where(d => d.WorkerLevel > 0).ToList();
        int team = VillageRules.LocalTeam;
        // Jobs of these techs in a queue would finish later: cancel them first.
        foreach (var d in techs)
            if (_session.Tech.Of(team)?.Queue?.Any(j => j.Id == d.Id) == true) _session.Actions.Send(new CancelResearchCommand(d.Id));
        foreach (var d in techs) _session.Actions.Send(new DebugTechCommand(d.Id, d.WorkerLevel <= upTo));
        return await WaitFor(() => !InGame || techs.All(d => (_session.Tech.Of(team)?.Has(d.Id) == true) == (d.WorkerLevel <= upTo)), 6);
    }

    /// <summary>0.36: the labels of a worker tech's card in the town centre's research window (opened and closed here).</summary>
    async Task<List<string>> WorkerTechCard(string id)
    {
        var w = ResearchWindow.Ensure(_hud, _session);
        w.Open();
        await Frames(3);
        w.ShowEntry(id);
        await Frames(3);
        var lines = w.CardTexts(id);
        w.Close();
        await Frames(2);
        return lines;
    }

    /// <summary>
    /// 0.36: researches a worker tech in the town centre by a real click on its card (age and cost granted, the time skipped
    /// with DebugTroopsCommand "research"); returns whether it got researched and the card's labels afterwards.
    /// </summary>
    async Task<(bool Done, string Card)> ResearchWorkerTechByClick(string id, string dir, string shot)
    {
        int team = VillageRules.LocalTeam;
        var def = TechDatabase.Get(id);
        if (def == null) return (false, "");
        string age0 = _session.Tech.Of(team)?.Age;
        if (TechDatabase.AgeIndex(def.Age) > TechRules.AgeIndex(_session.Tech.Of(team)))
            _session.Actions.Send(new DebugTroopsCommand("age", def.Age));
        foreach (var c in def.Cost)
        {
            int have = _session.Village.Count(team, c.Item);
            if (have < c.Amount) _session.Actions.Send(new DebugGrantCommand(c.Item == VillageRules.Food ? "item.bread" : c.Item, c.Item == VillageRules.Food ? c.Amount / 30 + 2 : c.Amount - have + 2));
        }
        await WaitFor(() => !InGame || (TechDatabase.AgeIndex(def.Age) <= TechRules.AgeIndex(_session.Tech.Of(team)) && def.Cost.All(c => _session.Village.Count(team, c.Item) >= c.Amount)), 5);
        var w = ResearchWindow.Ensure(_hud, _session);
        w.Open();
        await Frames(3);
        w.ShowEntry(id);
        await Frames(3);
        var rect = w.ButtonRect(id);
        if (rect.Size.X > 0) Click(rect.GetCenter());
        bool queued = await WaitFor(() => !InGame || _session.Tech.Of(team)?.Queue?.Any(j => j.Id == id) == true || _session.Tech.Of(team)?.Has(id) == true, 4);
        for (int i = 0; i < 6 && queued && _session.Tech.Of(team)?.Has(id) != true; i++)
        {
            _session.Actions.Send(new DebugTroopsCommand("research", Value: 30));
            await Wait(0.4);
        }
        bool done = await WaitFor(() => !InGame || _session.Tech.Of(team)?.Has(id) == true, 6);
        await Frames(4);
        w.ShowEntry(id);
        await Frames(3);
        string card = string.Join(" ", w.CardTexts(id));
        if (dir != null && shot != null) await Shot(dir, shot);
        w.Close();
        await Frames(2);
        if (_authority != null && _session.Tech.Of(team) is { } t && t.Age != age0) // single player: later steps keep their age
        {
            _authority.Tech.Team(team).Age = age0;
            _authority.Tech.Raise(team);
        }
        if (!done) GD.Print($"[auto] worker research: {id} rect {rect} queued {queued} card '{card}'");
        return (done, card);
    }

    // ---------------------------------------------------------------- tour step "playtest36h"

    /// <summary>
    /// Tour step "playtest36h": (1) research costs: a Handwerk card ("Lagerbuch") lists planks and more stone than wood;
    /// (2) the worker ladder in the town centre: "Arbeiter: Selbstständig" open, "Koordination" needs it first;
    /// (3) an early raid of the hostile clan is one weak scout (notice "Späher"), a debug full raid still sends warriors;
    /// (4) "Reiche Ernte" adds a food of the stockpile as whole items, the event signals (soft / important) play;
    /// (5) store history: locked without "Lagerbuch"; with it the town centre's "Lager-Verlauf" shows the wood curve
    /// (5 min, then 60 min by click). Prints "[auto] playtest36h: … ok=…". Restores techs, enemies and windows.
    /// </summary>
    async Task TourPlaytest36H(string dir)
    {
        var p = _world?.Player;
        var store = _session?.Village;
        int team = VillageRules.LocalTeam;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        if (p == null || store == null || _authority == null || tc == null || TechDatabase.Get(StockHistoryRules.Tech) == null)
        {
            GD.Print("[auto] playtest36h: setup ok=False (no player, village, authority, town centre or techs)");
            return;
        }
        var notices = new List<string>();
        void OnNotice(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
        }
        _session.Actions.EventReceived += OnNotice;
        bool hadHistory = _session.Tech.Of(team)?.Has(StockHistoryRules.Tech) == true;
        var mode0 = _authority.EnemyMode;
        VillageWindow window = null;
        try
        {
            await SetPerkForTest(StockHistoryRules.Tech, false);
            await SetWorkerTechs(0);
            var tf = tc.GetFootprint();
            _session.Actions.Send(new DebugTroopsCommand("age", TechDatabase.Get(TechWorkersCoordination).Age)); // both cards have a tab

            // 1) + 2) research cards.
            var rw = ResearchWindow.Ensure(_hud, _session);
            rw.Open();
            await Frames(3);
            rw.ShowEntry(StockHistoryRules.Tech);
            await Frames(3);
            var lines = rw.CardTexts(StockHistoryRules.Tech);
            await Shot(dir, "playtest36h_costs");
            rw.ShowEntry(TechWorkersCoordination);
            await Frames(3);
            string coord = string.Join(" ", rw.CardTexts(TechWorkersCoordination));
            string coordTip = rw.CardTooltip(TechWorkersCoordination);
            rw.ShowEntry(TechWorkersPlanning);
            await Frames(3);
            await Shot(dir, "playtest36h_workers");
            rw.Close();
            var hist = TechDatabase.Get(StockHistoryRules.Tech);
            bool planks = lines.Any(l => l.Contains("Bretter"));
            bool moreStone = hist.Cost.Where(c => c.Item == "item.stone").Sum(c => c.Amount) > hist.Cost.Where(c => c.Item == "item.wood").Sum(c => c.Amount);
            // The age comes first on the card (Handwerk); the fixed order is in the tooltip and the rule.
            bool ladder = coordTip.Contains("Feste Reihenfolge: braucht zuerst „Arbeiter: Selbstständig“")
                          && TechRules.WorkerTechProblem(TechDatabase.Get(TechWorkersCoordination), _session.Tech.Of(team)) == "Benötigt: Arbeiter: Selbstständig";
            GD.Print($"[auto] playtest36h: Lagerbuch card '{string.Join(" / ", lines)}', planks {planks}, more stone {moreStone}; Koordination '{coord}' tooltip '{coordTip.Replace("\n", " / ")}' ok={planks && moreStone && ladder}");

            // 3) The hostile clan's early raid: one scout.
            var sites = _world?.Generator?.Factions;
            var clan = sites?.Sites.FirstOrDefault(x => x.Archetype == "raiders" && _session.Factions.Get(x.Id) is { Abandoned: false });
            bool scoutOk = false;
            if (clan != null)
            {
                _authority.EnemyMode = EnemyMode.Normal;
                _authority.ClearRaiders();
                _session.Actions.Send(new DebugFactionCommand(clan.Id, "relation", -80));
                await Wait(0.3);
                int n0 = notices.Count;
                _session.Actions.Send(new DebugFactionCommand(clan.Id, "scout"));
                await WaitFor(() => _authority.FactionRaiders.Any(), 3);
                var raiders = _authority.FactionRaiders.ToList();
                bool scoutNotice = await WaitFor(() => notices.Skip(n0).Any(n => n.Contains("Späher")), 3);
                bool one = raiders.Count == 1 && raiders[0].Kind == WarbandRules.BanditScout;
                var r0 = raiders.FirstOrDefault();
                if (r0 != null)
                {
                    _world.TeleportPlayer(r0.X + 3, r0.Z + 3);
                    _world.Rig.ZoomTo(18f, 50f);
                    _world.Rig.SnapToTarget();
                    await Wait(0.8);
                    await Shot(dir, "playtest36h_scout");
                }
                _authority.ClearRaiders();
                _session.Actions.Send(new DebugFactionCommand(clan.Id, "raid"));
                await WaitFor(() => _authority.FactionRaiders.Any(), 3);
                int full = _authority.FactionRaiders.Count();
                _authority.ClearRaiders();
                scoutOk = one && scoutNotice && full >= 1;
                GD.Print($"[auto] playtest36h: early raid {raiders.Count} unit(s) {string.Join(",", raiders.Select(u => u.Kind))}, notice {scoutNotice}, debug full raid {full} fighters ok={scoutOk}");
            }
            else GD.Print("[auto] playtest36h: no hostile clan ok=False");
            _world.TeleportPlayer(tf.CenterX, tf.Z0 + tf.D + 1.5);
            await Wait(0.4);

            // 4) Reiche Ernte and the event signals.
            _authority.EnemyMode = EnemyMode.Off;
            if (store.Count(team, "item.fish") <= 0) _authority.VillageDeposit(team, "item.fish", 2);
            if (_authority.StorageFree(team, "item.fish") < 30) store.Take(team, "item.fish", 30);
            int sounds0 = EventSounds.Count;
            var entry = _authority.FireEvent("event.good_harvest", 0, team);
            await Wait(0.5);
            string fx = string.Join(", ", entry?.Effects ?? new List<string>());
            var harvestItems = EventDatabase.Get("event.good_harvest")?.Effects.FirstOrDefault()?.Items ?? new List<string>();
            bool named = entry != null && harvestItems.Any(i => fx.Contains(ItemDatabase.NameOf(i))) && !fx.Contains("Nahrung") && entry.Text.Contains(fx.TrimStart('+').Split(' ')[0]);
            bool soft = EventSounds.Skip(sounds0).Any(x => x.Id == entry?.Id && !x.Important);
            var scoutEntry = _authority.FireEvent("event.bandit_lone_scout", 0, team);
            await Wait(0.5);
            bool loud = EventSounds.Skip(sounds0).Any(x => x.Id == scoutEntry?.Id && x.Important);
            await Shot(dir, "playtest36h_harvest");
            GD.Print($"[auto] playtest36h: Reiche Ernte '{entry?.Text}' effects '{fx}', signals soft {soft} important {loud} ok={named && soft && loud}");
            _authority.ClearEnemies();

            // 5) Store history.
            _world.TeleportPlayer(tf.CenterX, tf.Z0 + tf.D + 1.2);
            await Wait(0.3);
            UseBuildingNow(tc);
            await Frames(3);
            window = VillageWindow.Find(_hud);
            window?.ShowTab(VillageWindow.TabStock); // 0.39: the button sits next to "Dorflager", greyed until researched
            await Frames(3);
            if (window != null) Click(window.HistoryButtonRect.GetCenter());
            await Frames(4);
            var hp = window?.History;
            bool lockedShown = hp != null && !hp.IsOpen && window.HistoryButtonRect.Size.X > 0 && !window.HistoryEnabled && window.HistoryTooltip == StockHistoryRules.TextLocked;
            int n1 = notices.Count;
            _session.Actions.Send(new StockHistoryCommand("item.wood", 5));
            bool refused = await WaitFor(() => notices.Skip(n1).Any(n => n == StockHistoryRules.TextLocked), 3);
            await SetPerkForTest(StockHistoryRules.Tech, true);
            await WaitFor(() => window?.HistoryEnabled == true, 3);
            if (window != null) Click(window.HistoryButtonRect.GetCenter());
            await Frames(4);
            lockedShown &= hp?.IsOpen == true; // researched: the same button opens it
            int free = _authority.StorageFree(team, "item.wood");
            if (free < 60) store.Take(team, "item.wood", 60 - free);
            for (int i = 0; i < 4; i++)
            {
                _authority.VillageDeposit(team, "item.wood", 12);
                _authority.TakeStockSample();
            }
            int wood = store.Count(team, "item.wood");
            hp?.Show("item.wood", 5);
            bool got = hp != null && await WaitFor(() => hp.Values.Count >= 4 && hp.Values[^1] == wood, 4);
            await Frames(4);
            await Shot(dir, "playtest36h_history");
            var r60 = hp?.ButtonRect("Window_60") ?? new Rect2();
            if (r60.Size.X > 0) Click(r60.GetCenter());
            bool w60 = hp != null && await WaitFor(() => hp.Minutes == 60 && hp.Values.Count >= 4, 4);
            string summary = hp?.SummaryText ?? "";
            bool rising = got && hp.Values[^1] > hp.Values[^4];
            GD.Print($"[auto] playtest36h: history locked shown {lockedShown}, refused {refused}, wood curve {string.Join(",", hp?.Values ?? new List<int>())} rising {rising}, 60 min by click {w60}, summary '{summary}' ok={lockedShown && refused && got && rising && w60 && summary.StartsWith("Holz:")}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] playtest36h: failed {e.Message} ok=False");
        }
        finally
        {
            _session.Actions.EventReceived -= OnNotice;
            window?.Close();
            _hud.Inventory.Close();
            _authority.ClearRaiders();
            _authority.ClearEnemies();
            _authority.EnemyMode = mode0;
            await SetPerkForTest(StockHistoryRules.Tech, hadHistory);
        }
    }

    // ---------------------------------------------------------------- multiplayer step

    /// <summary>
    /// Multiplayer step (role "a", group "playtesth"): the store history is refused without "Lagerbuch"; with it
    /// (DebugTechCommand) she asks for the wood curve and gets a series whose last value is her team's stock (only she gets
    /// it); "Arbeiter: Wiederholen" shows as given in the level-2 world through her tech mirror (worker level 2). Then an early raid
    /// of the hostile clan sends one scout that her mirror sees. Prints "[mp] playtest36h: … ok=…".
    /// </summary>
    async Task MpPlaytest36H()
    {
        string result = "not run";
        bool ok = false;
        int team = VillageRules.LocalTeam;
        var notices = new List<string>();
        var series = new List<StockHistoryEvent>();
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent n) notices.Add(n.Text);
            if (e is StockHistoryEvent h) series.Add(h);
        }
        _session.Actions.EventReceived += OnEvent;
        bool had = _session.Tech.Of(team)?.Has(StockHistoryRules.Tech) == true;
        try
        {
            if (!InGame) return;
            await SetPerkForTest(StockHistoryRules.Tech, false);
            _session.Actions.Send(new StockHistoryCommand("item.wood", 5));
            bool refused = await WaitFor(() => !InGame || notices.Any(n => n == StockHistoryRules.TextLocked), 5);
            await SetPerkForTest(StockHistoryRules.Tech, true);
            _session.Actions.Send(new DebugGrantCommand("item.wood", 5));
            await Wait(StockHistoryRules.SampleSeconds * 2 + 2); // two samples on the server
            if (!InGame) return;
            int wood = _session.Village.Count(team, "item.wood");
            _session.Actions.Send(new StockHistoryCommand("item.wood", 10));
            bool got = await WaitFor(() => !InGame || series.Any(h => h.Item == "item.wood" && h.Minutes == 10 && h.Values.Count >= 2), 6);
            var last = series.LastOrDefault();
            bool match = last != null && Math.Abs(last.Values[^1] - wood) <= 15 && last.Team == team;
            var tech = _session.Tech.Of(team);
            bool ladder = TechRules.WorkerLevelOf(tech) == IntelligenceRules.BoardLevel && TechRules.GivenWorkerLevel(TechDatabase.Get(TechWorkersRepeat), tech);
            // The hostile clan's early raid: one scout (the server logs "scout=True").
            var clan = _world?.Generator?.Factions?.Sites.FirstOrDefault(x => x.Archetype == "raiders");
            bool scout = false;
            if (clan != null)
            {
                _session.Actions.Send(new DebugFactionCommand(clan.Id, "relation", -80));
                await Wait(0.5);
                var before = _session.Units.All.Where(u => u.Kind == WarbandRules.BanditScout).Select(u => u.Id).ToHashSet();
                _session.Actions.Send(new DebugFactionCommand(clan.Id, "scout"));
                bool seen = await WaitFor(() => !InGame || _session.Units.All.Any(u => u.Kind == WarbandRules.BanditScout && !before.Contains(u.Id)), 6);
                bool told = await WaitFor(() => !InGame || notices.Any(n => n.Contains("Späher")), 4);
                scout = seen && told;
                if (!told) GD.Print($"[mp] playtest36h: scout seen {seen}, notices '{string.Join(" | ", notices)}'");
                _session.Actions.Send(new DebugFactionCommand(-1, "clear-raiders"));
                await Wait(0.5);
            }
            ok = refused && got && match && ladder && scout;
            result = $"netid=#{_session.Actions.LocalNetId} history refused {refused}, series {string.Join(",", last?.Values ?? new List<int>())} (stock {wood}) got {got} match {match}, Gewohnheit given {ladder}, scout {scout}";
        }
        finally
        {
            _session.Actions.EventReceived -= OnEvent;
            if (InGame) await SetPerkForTest(StockHistoryRules.Tech, had);
            if (InGame) GD.Print($"[mp] playtest36h: {result} ok={ok}");
        }
    }
}
