using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;

namespace ModularSandbox;

// Automated checks of the 0.15 research split (roadmap stage 37): every research building has its own
// page and queue, costs come from the stockpile first and then from the hero's inventory, the storage
// research raises the capacity (not the contents), ages take minutes. Single-player tour step
// "techtree" and the multiplayer step MpResearch (group "research", tools/mp_test.ps1).
public partial class Main
{
    const string TechStoragePits = "tech.storage_pits", TechLongbows = "tech.longbows", Barracks = "building.barracks", Laboratory = "building.laboratory";

    /// <summary>
    /// Tour step "techtree" (after workers, village, tech): a finished school and barracks stand on free
    /// ground; the town centre's page lists only its own techs and the age cards ("Dauer: 5:00 min");
    /// Vorratsgruben is paid with stockpile food and the hero's wood (cost line "Lager … + Held …", real
    /// click), finishes, and the capacity the resource bar shows rises by 20 % while the contents stay;
    /// the authority fills exactly up to that shown capacity. Tabs switch to the school, barracks and
    /// laboratory pages (screenshots), a click on the barracks opens its page, Langbögen queues in the
    /// barracks' own queue and is cancelled (refund). Prints "[auto] techtree: …".
    /// </summary>
    async Task TourResearchTree(string dir)
    {
        var p = _world?.Player;
        var tech = _session?.Tech;
        var store = _session?.Village;
        const int team = VillageRules.DefaultTeam;
        if (p == null || tech == null || store == null || _authority == null || TechDatabase.Get(TechStoragePits) == null)
        {
            GD.Print("[auto] techtree: setup ok=False (no player, research data or authority)");
            return;
        }
        var w = ResearchWindow.Ensure(_hud, _session);
        try
        {
            // 0) Dorf reached (the tech step does it; alone it is set here), a finished school and barracks on free ground.
            if (TechRules.AgeIndex(tech.Of(team)) < TechDatabase.AgeIndex("age.village"))
            {
                tech.Team(team).Age = "age.village";
                tech.Raise(team);
            }
            var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
            var bdef = BuildingDatabase.Get(Barracks);
            if (tc == null || bdef == null)
            {
                GD.Print("[auto] techtree: town centre and barracks ok=False");
                return;
            }
            var tf = tc.GetFootprint();
            Building barracks = null;
            if (OpenGround(bdef, tf.CenterX + 14, tf.CenterZ + 14, 7, 150, noUnits: true) is { } g)
            {
                int gx = (int)Math.Floor(g.X), gz = (int)Math.Floor(g.Z);
                barracks = _session.Buildings.Add(new Building { Def = Barracks, X = gx - 4, Z = gz - 1, Team = team, Owner = GameSettings.Current.PlayerId });
                if (!_session.Buildings.All.Any(b => b.Def == TechSchool && b.Construction == null && VillageRules.TeamOf(b) == team))
                    _session.Buildings.Add(new Building { Def = TechSchool, X = gx + 2, Z = gz - 1, Team = team, Owner = GameSettings.Current.PlayerId });
                _world.TeleportPlayer(gx + 0.5, gz + 5);
                _world.Rig.SnapToTarget();
                await Wait(0.8);
            }
            GD.Print($"[auto] techtree: age {TechRules.CurrentAge(tech.Of(team))?.Id}, barracks #{barracks?.Id}, school {_session.Buildings.All.Any(b => b.Def == TechSchool && b.Construction == null)} ok={barracks != null}");
            if (barracks == null) return;

            // 1) The town centre's page: only its techs, age cards with 5-minute advances.
            w.Open();
            await Frames(4);
            var shown = w.ShownTechs.ToList();
            bool onlyTown = shown.Count > 0 && shown.All(id => TechRules.BuildingOf(id) == VillageRules.TownCenter) && shown.Contains(TechStoragePits);
            var craftCard = w.CardTexts("age.craft");
            bool fiveMin = craftCard.Contains("Dauer: 5:00 min") || TechRules.AgeIndex(tech.Of(team)) >= TechDatabase.AgeIndex("age.craft");
            string tabs = string.Join(",", TechRules.ResearchBuildings().Where(b => w.TabRect(b).Size.X > 0));
            GD.Print($"[auto] techtree: town centre page techs {string.Join(",", shown)}, tabs {tabs}, Handwerk card 5 min {fiveMin} ok={onlyTown && fiveMin && tabs.Split(',').Length == 4}");

            // 2) Vorratsgruben: the stockpile has the food but no wood, the hero carries the wood.
            var cost = TechDatabase.Get(TechStoragePits).Cost;
            int needWood = cost.Where(c => c.Item == "item.wood").Sum(c => c.Amount);
            int needFood = cost.Where(c => c.Item == VillageRules.Food).Sum(c => c.Amount);
            if (store.Count(team, VillageRules.Food) < needFood) _authority.VillageDeposit(team, "item.apple", needFood / 12 + 2);
            int parked = store.Count(team, "item.wood");
            store.Take(team, "item.wood", parked); // given back right after the click
            _session.Actions.Send(new DebugHeroItemsCommand("item.wood", needWood + 20));
            await WaitFor(() => _session.Inventory.Count("item.wood") >= needWood, 5);
            int raw = StorageRules.Capacity(_session.Buildings.All, team, "item.wood");
            int cap0 = _hud.Resources.CapacityOf?.Invoke("item.wood") ?? -1;
            var banner = _hud.GetNodeOrNull<AgeAnnouncement>("AgeAnnouncement");
            await WaitFor(() => banner == null || !banner.Visible, 8); // the tech step's age announcement fades first
            await Frames(3);
            w.ShowEntry(TechStoragePits);
            await Frames(2);
            var lines = w.CardTexts(TechStoragePits);
            string woodLine = lines.FirstOrDefault(l => l.Contains("Holz")) ?? "";
            string tooltip = w.CardTooltip(TechStoragePits);
            await Shot(dir, "techtree_town");
            int inv0 = _session.Inventory.Count("item.wood"), food0 = store.Count(team, VillageRules.Food);
            Click(w.ButtonRect(TechStoragePits).GetCenter());
            await Frames(4);
            int inv1 = _session.Inventory.Count("item.wood");
            bool queued = tech.Of(team).Queue.Any(j => j.Id == TechStoragePits);
            store.Add(team, "item.wood", parked);
            bool heroPaid = queued && inv0 - inv1 > 0 && inv0 - inv1 <= needWood && store.Count(team, VillageRules.Food) <= food0 - needFood + 5;
            bool lineOk = woodLine.Contains("Held") && woodLine.Contains("Lager");
            bool tipOk = tooltip.Contains("Dorfzentrum und jedes Lager") && tooltip.Contains("→");
            GD.Print($"[auto] techtree: cost line '{woodLine}', tooltip '{tooltip.Replace('\n', '|')}', queued {queued}, hero paid {inv0 - inv1} wood ok={queued && heroPaid && lineOk && tipOk}");

            // 3) It finishes: the shown capacity rises by 20 %, the contents do not jump, the authority fills exactly to it.
            int count0 = store.Count(team, "item.resin");
            bool done = await WaitFor(() => tech.Of(team).Has(TechStoragePits), TechDatabase.Get(TechStoragePits).Seconds + 10);
            await Wait(1.2); // the resource bar re-reads capacities every second
            int cap1 = _hud.Resources.CapacityOf?.Invoke("item.wood") ?? -1;
            int expected = TechRules.ScaledCapacity(raw, tech.Modifier(team, TechRules.KeyStorage));
            int resinBefore = store.Count(team, "item.resin");
            int took = _authority.VillageDeposit(team, "item.resin", 1_000_000); // fill one key to the brim for a moment
            int resinFull = store.Count(team, "item.resin");
            store.Take(team, "item.resin", took); // back to what it was in the same frame (no worker sees a full store)
            bool capOk = done && cap1 == expected && cap1 > cap0 && resinFull == cap1 && resinBefore == count0;
            GD.Print($"[auto] techtree: {TechStoragePits} done {done}, shown capacity {cap0} -> {cap1} (buildings {raw}, expected {expected}), stock filled to {resinFull}, contents unchanged {resinBefore == count0} ok={capOk}");

            // 4) Tabs: school, barracks, laboratory (real clicks), each with its own techs.
            bool PageOk(string def) => w.Building == def && w.ShownTechs.Any() && w.ShownTechs.All(id => TechRules.BuildingOf(id) == def);
            Click(w.TabRect(TechSchool).GetCenter());
            await Frames(4);
            bool school = PageOk(TechSchool);
            await Shot(dir, "techtree_school");
            Click(w.TabRect(Barracks).GetCenter());
            await Frames(4);
            bool barracksPage = PageOk(Barracks);
            await Shot(dir, "techtree_barracks");
            Click(w.TabRect(Laboratory).GetCenter());
            await Frames(4);
            bool lab = PageOk(Laboratory) && w.ButtonText("tech.millwright") == "Erforschen";
            await Shot(dir, "techtree_laboratory");
            GD.Print($"[auto] techtree: tabs school {school}, barracks {barracksPage}, laboratory {lab} ok={school && barracksPage && lab}");
            w.Close();
            await Frames(2);

            // 5) A click on the barracks opens its page; Langbögen runs in the barracks' queue, cancel refunds.
            p.RaiseBuildingUsed(barracks);
            await Wait(0.4);
            var troops = TroopWindow.Find(_hud); // 0.30 military: the barracks opens the troop window, its "Forschung" button the page
            if (troops != null && troops.IsOpen) Click(troops.ResearchRect.GetCenter());
            await Frames(4);
            bool openedBarracks = w.IsOpen && w.Building == Barracks;
            _authority.VillageDeposit(team, "item.wood", 100);
            _authority.VillageDeposit(team, "item.stone", 40);
            await Frames(3);
            int stone0 = store.Count(team, "item.stone");
            if (openedBarracks) Click(w.ButtonRect(TechLongbows).GetCenter());
            await Frames(4);
            var job = tech.Of(team).Queue.FirstOrDefault(j => j.Id == TechLongbows);
            bool atBarracks = job != null && job.BuildingId == barracks.Id;
            await Wait(1.0);
            await Shot(dir, "techtree_barracks_queue");
            if (atBarracks) Click(w.ButtonRect(TechLongbows).GetCenter());
            await Frames(4);
            bool refunded = !tech.Of(team).Queue.Any(j => j.Id == TechLongbows) && store.Count(team, "item.stone") >= stone0;
            GD.Print($"[auto] techtree: barracks click opens its page {openedBarracks}, Langbögen queued at the barracks {atBarracks}, cancelled with refund {refunded} ok={openedBarracks && atBarracks && refunded}");
        }
        finally
        {
            w.Close();
        }
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// Multiplayer step (roles "a" and "walk", group "research", after MpTech): walks to the town centre,
    /// takes the stockpile's wood into the inventory (VillageWithdrawCommand), researches Vorratsgruben
    /// through the research window so the server takes the wood from the hero, waits for it and checks the
    /// capacity the resource bar shows (+20 %); then puts the wood back. Prints "[mp] research2: … ok=…".
    /// </summary>
    async Task MpResearch()
    {
        ulong start = Time.GetTicksMsec();
        var tech = _session.Tech;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        string result = "no research data";
        bool ok = false;
        try
        {
            if (TechDatabase.Get(TechStoragePits) == null) return;
            if (tech.Of(team).Has(TechStoragePits))
            {
                result = "already researched";
                return;
            }
            var cost = TechDatabase.Get(TechStoragePits).Cost;
            int needFood = cost.Where(c => c.Item == VillageRules.Food).Sum(c => c.Amount);
            int needWood = cost.Where(c => c.Item == "item.wood").Sum(c => c.Amount);
            int food0 = store.Count(team, VillageRules.Food);
            _session.Actions.Send(new DebugGrantCommand(VillageRules.Food, needFood));
            _session.Actions.Send(new DebugHeroItemsCommand("item.wood", needWood));
            await WaitFor(() => !InGame || (store.Count(team, VillageRules.Food) >= food0 + needFood && _session.Inventory.Count("item.wood") >= needWood), 8);
            if (!InGame) return;
            var p = _world.Player;
            var tc = _session.Buildings.All.Where(b => b.Def == VillageRules.TownCenter && b.Construction == null)
                .OrderBy(b => b.GetFootprint().DistanceTo(p.WorldX, p.WorldZ)).FirstOrDefault();
            var w = ResearchWindow.Find(_hud);
            if (tc == null || w == null)
            {
                result = "no town centre or research window";
                return;
            }
            p.StartUsing(tc);
            await WaitFor(() => !InGame || VillageWindow.Find(_hud) is { IsOpen: true } vw && vw.BuildingId == tc.Id, 60);
            if (!InGame) return;
            // The stockpile's wood goes into the inventory, so the hero must pay the research.
            int parked = 0;
            for (int i = 0; i < 4 && store.Count(team, "item.wood") > 0; i++)
            {
                int before = _session.Inventory.Count("item.wood");
                _session.Actions.Send(new VillageWithdrawCommand(tc.Id, "item.wood", store.Count(team, "item.wood")));
                await WaitFor(() => !InGame || _session.Inventory.Count("item.wood") > before, 5);
                parked += Math.Max(0, _session.Inventory.Count("item.wood") - before);
            }
            if (!InGame) return;
            int stockWood = store.Count(team, "item.wood"), inv0 = _session.Inventory.Count("item.wood");
            bool viaButton = VillageWindow.Find(_hud)?.PressResearch() == true;
            await Frames(3);
            bool pressed = viaButton && w.IsOpen && w.Building == VillageRules.TownCenter && w.Press(TechStoragePits);
            bool queued = await WaitFor(() => !InGame || tech.Of(team).Queue.Any(j => j.Id == TechStoragePits) || tech.Of(team).Has(TechStoragePits), 8);
            await Frames(3);
            int heroPaid = inv0 - _session.Inventory.Count("item.wood");
            bool researched = await WaitFor(() => !InGame || tech.Of(team).Has(TechStoragePits), TechDatabase.Get(TechStoragePits).Seconds + 20);
            if (!InGame) return;
            await Wait(1.2);
            int raw = StorageRules.Capacity(_session.Buildings.All, team, "item.wood");
            int shown = _hud.Resources.CapacityOf?.Invoke("item.wood") ?? -1;
            int expected = TechRules.ScaledCapacity(raw, tech.Modifier(team, TechRules.KeyStorage));
            w.Close();
            // Wood back into the stockpile.
            if (VillageWindow.Find(_hud) is not { IsOpen: true }) p.StartUsing(tc);
            await WaitFor(() => !InGame || VillageWindow.Find(_hud) is { IsOpen: true }, 30);
            _session.Actions.Send(new VillageDepositCommand(tc.Id, "item.wood"));
            await WaitFor(() => !InGame || _session.Inventory.Count("item.wood") == 0, 5);
            ok = pressed && queued && researched && heroPaid > 0 && heroPaid <= needWood && shown == expected && shown > raw;
            result = Inv($"stockpile wood {stockWood} (parked {parked}), hero paid {heroPaid} of {needWood} wood, researched {TechStoragePits} {researched}, capacity buildings {raw} shown {shown} expected {expected}, in {(Time.GetTicksMsec() - start) / 1000.0:0.0} s");
        }
        finally
        {
            if (InGame)
            {
                GD.Print($"[mp] research2: {result} ok={ok}");
                GD.Print($"[mp] tech-final {TechText(_session.Tech)}");
            }
        }
    }
}
