using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;
using static System.FormattableString;

namespace Gnomeworks;

// 0.45 (agent F): tour steps "brickworks45" (Ziegelei), "weaving45" (Weberei), "shoptools45" (hammers in workshops) and the
// multiplayer group "brickworks45" (tools/mp_test.ps1). Code: src/Game/Crafts45.cs, src/Net/GameAuthority.ShopTools45.cs.
public partial class Main
{
    /// <summary>Shared frame of the three steps: goods, priorities off, buildings and workers removed at the end.</summary>
    async Task CraftStep45(string key, Func<List<Building>, List<long>, Task> body)
    {
        const int team = VillageRules.DefaultTeam;
        if (_world?.Player == null || _session?.Village == null || _authority == null)
        {
            GD.Print($"[auto] {key}: setup ok=False");
            return;
        }
        var placed = new List<Building>();
        var spawned = new List<long>();
        if (_hud.Storage.IsOpen) _hud.Storage.Close();
        _authority.ClearEnemies();
        _authority.DropOffOverride = null; // the workers step leaves its chest test hooks set (goods would not reach the store)
        _authority.DepositOverride = null;
        _authority.SetJobPriorities(team, JobRules.OffPriorities);
        try
        {
            await body(placed, spawned);
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] {key} failed: {e}");
            GD.Print($"[auto] {key}: exception ok=False");
        }
        finally
        {
            if (_hud.Storage.IsOpen) _hud.Storage.Close();
            CloseWindows49();
            _authority?.SetJobPriorities(team, JobRules.OffPriorities);
            foreach (long id in spawned) _authority?.RemoveUnit(id);
            foreach (var b in placed)
                if (_session?.Buildings.Get(b.Id) is { } live) _hud.Build.RemoveBuilding(live);
            await Frames(3);
        }
    }

    void Stock45(params (string Item, int Want)[] goods)
    {
        foreach (var (item, want) in goods)
        {
            int have = _session.Village.Count(VillageRules.DefaultTeam, item);
            if (have < want) _authority.Handle(NetConst.HostNetId, new DebugGrantCommand(item, want - have));
            else if (have > want && want == 0) _session.Village.Take(VillageRules.DefaultTeam, item, have);
        }
    }

    async Task<Building> BuildHere45(string id, double dx, double dz, List<Building> placed)
    {
        var d = BuildingDatabase.Get(id);
        var p = _world.Player;
        CloseWindows49();
        var o = OpenGround(d, p.WorldX + dx, p.WorldZ + dz, 7, 240, noUnits: true) ?? OpenGround(d, p.WorldX + dx, p.WorldZ + dz, 5, 260);
        return o is { } at ? await Place38(id, (int)Math.Floor(at.X) - 2, (int)Math.Floor(at.Z) - 2, placed) : null;
    }

    Dictionary<string, int> CraftPriorities45() => JobRules.OffPriorities.ToDictionary(kv => kv.Key, kv => kv.Key is "craft" or "transport" ? JobRules.MaxPriority : 0);

    void SpawnAt45(Building b, int n, List<long> spawned)
    {
        var f = b.GetFootprint();
        for (int i = 0; i < n; i++) spawned.Add(_authority.SpawnWorker(VillageRules.DefaultTeam, f.CenterX + i, f.Z0 - 2));
    }

    Unit WorkerOf45(long building) => _authority.Units.All.FirstOrDefault(u => u.Order == UnitOrder.Work && u.Target == building);

    WorkplaceSection Workplace45() => _hud.Storage.FindChildren("*", "", true, false).OfType<WorkplaceSection>().FirstOrDefault(x => x.Visible);

    async Task CloseUp45(Building b, string dir, string shot, float distance = 13f, float pitch = 28f)
    {
        CloseWindows49();
        await LookAtFront38(b, distance, pitch);
        await Wait(0.8);
        await Shot(dir, shot);
    }

    /// <summary>Tour step "brickworks45": the Ziegelei at rest and burning, its window with the fuels, bricks in the store, the wiki page.</summary>
    Task TourBrickworks45(string dir) => CraftStep45("brickworks45", async (placed, spawned) =>
    {
        const int team = VillageRules.DefaultTeam;
        _session.Actions.Send(new DebugTroopsCommand("unlock", "tech.masonry"));
        Stock45((CraftRules45.Stone, 120), (SmeltRules.Wood, 150), (SmeltRules.Coal, 15), (CraftRules45.Brick, 0));
        var b = await BuildHere45(CraftRules45.Brickworks, -22, 16, placed);
        if (b == null)
        {
            GD.Print("[auto] brickworks45: not placed ok=False");
            return;
        }
        long id = b.Id;
        await CloseUp45(b, dir, "brickworks45_rest");
        await Place38(VillageRules.Storehouse, b.X + 8, b.Z - 4, placed);
        int made = 0, carried = 0;
        void OnMade(Building x, string item, int n) { if (x.Id == id) made += n; }
        void OnCarry(Unit u, Building x, string item, int n, bool o) { if (o && item == CraftRules45.Brick) carried += n; }
        _authority.Smelted += OnMade;
        _authority.GoodsCarried += OnCarry;
        try
        {
            Building B() => _session.Buildings.Get(id);
            _authority.InsertInto(B(), CraftRules45.Brick, TransportRules.OutputCap(B(), BuildingDatabase.Get(b.Def)) - 3); // nearly full: carriers come soon
            _authority.SetJobPriorities(team, CraftPriorities45());
            SpawnAt45(B(), 4, spawned);
            bool inside = await WaitFor(() => WorkerOf45(id) is { Activity: UnitActivity.Inside } && B().Food?.Working == true && B().BurnItem != null, 120);
            string fuel = B().BurnItem;
            await CloseUp45(B(), dir, "brickworks45_working");
            bool made2 = await WaitFor(() => made >= 2 && _session.Village.Count(team, CraftRules45.Brick) >= 2, 150);
            GD.Print($"[auto] brickworks45: workers inside {inside}, fire with {fuel ?? "-"}, {made} bricks made, {carried} in the store ({_session.Village.Count(team, CraftRules45.Brick)}) ok={inside && made2 && fuel == SmeltRules.Coal}");
            await Click38(B());
            await Wait(0.4);
            if (_hud.Storage.BuildingId != id) UseBuildingNow(B());
            await Wait(0.5);
            bool fuels = FuelSection.Last is { FuelsShown: true, Visible: true } s && s.BuildingId == id;
            string status = Workplace45()?.StatusText ?? "";
            await Shot(dir, "brickworks45_window");
            GD.Print($"[auto] brickworks45: window with fuels {fuels}, status '{status}' ok={fuels && status.Length > 0}");
            _hud.Storage.Close();
            await Wiki45(dir, "brickworks45_wiki", CraftRules45.Brickworks, "Ziegelei");
        }
        finally
        {
            _authority.Smelted -= OnMade;
            _authority.GoodsCarried -= OnCarry;
        }
    });

    /// <summary>Hero at the front of the building, then its window (a window closes when the hero is moved away).</summary>
    async Task<bool> OpenNear45(long id)
    {
        await LookAtFront38(_session.Buildings.Get(id), 13f, 28f);
        var f = _session.Buildings.Get(id).GetFootprint();
        _world.TeleportPlayer(f.X0 + 0.5, f.Z0 - 1.5);
        await Wait(0.8);
        UseBuildingNow(_session.Buildings.Get(id));
        await Wait(0.6);
        return _hud.Storage.IsOpen && _hud.Storage.BuildingId == id;
    }

    async Task Wiki45(string dir, string shot, string entry, string title)
    {
        string key = shot[..shot.IndexOf('_')];
        var wiki = _hud.GetNodeOrNull<WikiWindow>("Wiki");
        wiki?.Open(entry);
        await Wait(0.6);
        await Shot(dir, shot);
        GD.Print($"[auto] {key}: wiki '{title}' open {wiki?.IsOpen == true} ok={wiki?.IsOpen == true}");
        wiki?.Close();
        await Wait(0.2);
    }

    /// <summary>Tour step "weaving45": the Weberei, its loom moves while the weaver works, cloth in the store, the window without fuels.</summary>
    Task TourWeaving45(string dir) => CraftStep45("weaving45", async (placed, spawned) =>
    {
        const int team = VillageRules.DefaultTeam;
        Stock45((CraftRules45.Wool, 60), (CraftRules45.Stone, 80), (SmeltRules.Wood, 100), ("item.planks", 60), (CraftRules45.Cloth, 0));
        var b = await BuildHere45(CraftRules45.Weaving, 18, 18, placed);
        if (b == null)
        {
            GD.Print("[auto] weaving45: not placed ok=False");
            return;
        }
        long id = b.Id;
        Building B() => _session.Buildings.Get(id);
        double Loom() => CraftModels45.LoomTime(_world.Buildings.NodeOf(id)?.GetNodeOrNull<Node3D>("Model"));
        await CloseUp45(b, dir, "weaving45_rest", 11f);
        double rest = Loom();
        await Place38(VillageRules.Storehouse, b.X + 8, b.Z - 4, placed);
        int made = 0;
        void OnMade(Building x, string item, int n) { if (x.Id == id && item == CraftRules45.Cloth) made += n; }
        _authority.Smelted += OnMade;
        try
        {
            _authority.InsertInto(B(), CraftRules45.Cloth, TransportRules.OutputCap(B(), BuildingDatabase.Get(b.Def)) - 1);
            _authority.SetJobPriorities(team, CraftPriorities45());
            SpawnAt45(B(), 3, spawned);
            bool inside = await WaitFor(() => WorkerOf45(id) is { Activity: UnitActivity.Inside } && B().Food?.Working == true, 120);
            await CloseUp45(B(), dir, "weaving45_working", 9f, 22f);
            bool stored = await WaitFor(() => made >= 1 && _session.Village.Count(team, CraftRules45.Cloth) > 0, 150);
            double moved = Loom() - rest;
            GD.Print(Invariant($"[auto] weaving45: weaver inside {inside}, loom moved {moved:0.0} s (at rest {rest:0.0}), {made} cloth made, {_session.Village.Count(team, CraftRules45.Cloth)} in the store ok={inside && stored && rest == 0 && moved > 1}"));
            _hud.Storage.Open(id);
            await Wait(0.6);
            bool noFuel = FuelSection.Last is not { Visible: true } s || s.BuildingId != id;
            string status = Workplace45()?.StatusText ?? "";
            await Shot(dir, "weaving45_window");
            GD.Print($"[auto] weaving45: window without fuels {noFuel}, status '{status}' ok={noFuel && status.Length > 0}");
        }
        finally
        {
            _authority.Smelted -= OnMade;
        }
    });

    /// <summary>
    /// Tour step "shoptools45": a sawyer orders a hammer, the Werkzeugmacher forges an iron one (bars in the store), the sawyer
    /// fetches it, saws faster and its window and the worker panel show the tool. Prints "[auto] shoptools45: … ok=…".
    /// </summary>
    Task TourShopTools45(string dir) => CraftStep45("shoptools45", async (placed, spawned) =>
    {
        const int team = VillageRules.DefaultTeam;
        foreach (var t in new[] { "tech.tool_care", ShopToolRules.Tech, "tech.metallurgy", ShopToolRules.IronTech }) _session.Actions.Send(new DebugTroopsCommand("unlock", t));
        Stock45((CraftRules45.Stone, 120), (SmeltRules.Wood, 180), (IronRules.Bar, 14), (ShopToolRules.StoneHammer, 0), (ShopToolRules.IronHammer, 0), ("item.planks", 0));
        var saw = await BuildHere45(SawmillRules.Sawmill, -18, -18, placed);
        var shop = saw == null ? null : await BuildHere45(ToolMakingRules.Toolmaker, -10, -8, placed);
        if (saw == null || shop == null)
        {
            GD.Print("[auto] shoptools45: not placed ok=False");
            return;
        }
        await Place38(VillageRules.Storehouse, saw.X + 8, saw.Z - 4, placed);
        long id = saw.Id;
        var forged = new List<string>();
        string ordered = null, taken = null;
        long sawyer = 0;
        void OnForge(Building x, string item) => forged.Add(item);
        void OnOrder(Unit u, string cls) { if (cls == ShopToolRules.Class) ordered ??= cls; }
        void OnTaken(Unit u, string item) { if (ShopToolRules.IsShopTool(item)) (taken, sawyer) = (item, u.Id); }
        _authority.ToolForged += OnForge;
        _authority.ToolOrderedBy += OnOrder;
        _authority.UnitToolTaken += OnTaken;
        try
        {
            _authority.SetJobPriorities(team, CraftPriorities45());
            SpawnAt45(saw, 2, spawned);
            SpawnAt45(shop, 3, spawned);
            bool got = await WaitFor(() => taken != null, 240);
            bool back = await WaitFor(() => _session.Units.Get(sawyer) is { Activity: UnitActivity.Inside } u && u.Target == id, 90);
            GD.Print($"[auto] shoptools45: ordered {ordered ?? "-"}, forged {string.Join(", ", forged)}, #{sawyer} took {taken ?? "-"} {got}, works inside again {back} ok={got && back && ordered != null && taken == ShopToolRules.IronHammer}");
            var w = _session.Units.Get(sawyer);
            int wear0 = w?.Wear3 ?? 0;
            bool shown = await OpenNear45(id);
            string workers = Workplace45()?.WorkersText ?? "";
            await Shot(dir, "shoptools45_window");
            _hud.Storage.Close();
            // Work for him: with full planks or without wood the sawyers wait for the carriers, whom the workers of earlier steps
            // keep busy, and an idle hammer does not wear.
            if (_session.Buildings.Get(id) is { } at)
            {
                EmptyIntoStore(at);
                _authority.InsertInto(at, SmeltRules.Wood, 20);
            }
            bool wears = await WaitFor(() => (_session.Units.Get(sawyer)?.Wear3 ?? 0) > wear0, 40);
            string doing = wears || _session.Units.Get(sawyer) is not { } idle ? "" : $" ({UnitRules.JobText(idle)}, {idle.Activity}, wood {GameAuthority.StoredCount(_session.Buildings.Get(id), SmeltRules.Wood)}, planks {GameAuthority.StoredCount(_session.Buildings.Get(id), "item.planks")}, {_session.Clock.ToSync().Hours:0.0} h)";
            GD.Print($"[auto] shoptools45: window '{workers.Replace("\n", " / ")}', the hammer wears {wears}{doing} ok={wears && workers.Contains("Werkzeug: ")}");
            shown &= await OpenNear45(shop.Id);
            await Shot(dir, "shoptools45_toolmaker");
            GD.Print($"[auto] shoptools45: both windows open {shown} ok={shown}");
            _hud.Storage.Close();
            // The worker panel shows the hammer in its own slot only for who has one.
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            _world.Units.Select(new[] { sawyer });
            await Wait(0.2);
            _session.Actions.Send(new UnitOrderCommand(new List<long> { sawyer }, UnitOrder.Idle, 0, 0));
            await Wait(1.0);
            string panel = _world.Units.Panel.PanelText;
            await Shot(dir, "shoptools45_panel");
            GD.Print($"[auto] shoptools45: panel '{panel}' ok={panel.Contains("Eisenhammer")}");
            _world.Units.Select(Array.Empty<long>());
            await Wiki45(dir, "shoptools45_wiki", "wiki.tools", "Werkzeug");
        }
        finally
        {
            _authority.ToolForged -= OnForge;
            _authority.ToolOrderedBy -= OnOrder;
            _authority.UnitToolTaken -= OnTaken;
        }
    });

    /// <summary>
    /// Multiplayer step "brickworks45" (role "a"): a Ziegelei (debug building), the client moves the sticks to the top; workers
    /// burn bricks for the stockpile and one takes the hammer out of the stock. MpWatchSmelt39 logs the settings at the others.
    /// Prints "[mp] brickworks45: … ok=…".
    /// </summary>
    Task MpBrickworks45() => MpInRoom49("brickworks45", 14, MpBrickworks45Here);

    async Task MpBrickworks45Here()
    {
        try
        {
            var p = _world.Player;
            var def = BuildingDatabase.Get(CraftRules45.Brickworks);
            async Task<Building> Put(string defId, int x, int z)
            {
                // 0.47 (r47c): with room around: right at the front of another storehouse it shut the workers off from their hammer.
                if (Spot38(BuildingDatabase.Get(defId), x, z, 2, 3) is not { } s) return null;
                _session.Actions.Send(new DebugTroopsCommand("building", defId, s.X, s.Z));
                Building At() => _session.Buildings.All.FirstOrDefault(b => b.Def == defId && b.X == s.X && b.Z == s.Z);
                await WaitFor(() => !InGame || At() != null, 8);
                return At();
            }
            _session.Actions.Send(new DebugTroopsCommand("daytime"));
            foreach (var job in new[] { "transport", "build", "wood", "stone", "food" }) _session.Actions.Send(new JobPriorityCommand(job, 0));
            _session.Actions.Send(new JobPriorityCommand("craft", JobRules.MaxPriority));
            var kiln = await Put(def.Id, (int)Math.Floor(p.WorldX) + 8, (int)Math.Floor(p.WorldZ) + 6);
            if (kiln == null || !InGame)
            {
                GD.Print("[mp] brickworks45: no Ziegelei ok=False");
                return;
            }
            var f = kiln.GetFootprint();
            await Put(VillageRules.Storehouse, (int)f.X0 - 8, (int)f.Z0); // a store close by: short trips
            long id = kiln.Id;
            int team = VillageRules.TeamOf(kiln);
            Building B() => _session.Buildings.Get(id);
            _session.Actions.Send(new BuildingSettingsCommand(id, Fuel: SmeltRules.Sticks, FuelMove: -3));
            bool set = await WaitFor(() => !InGame || B() is { } b && Fuels39(b) == "sticks,coal,charcoal,wood", 8);
            _session.Actions.Send(new DebugGrantCommand(CraftRules45.Brick, -20)); // room in the store
            _session.Actions.Send(new DebugGrantCommand(CraftRules45.Stone, 30));
            _session.Actions.Send(new DebugGrantCommand(SmeltRules.Sticks, 20));
            // 0.49: enough for every workshop: the only one went to the smelter of an earlier step (mine, smelt39), whose worker stood nearer.
            const int hammers = 8;
            _session.Actions.Send(new DebugGrantCommand(ShopToolRules.StoneHammer, hammers));
            await Wait(1);
            int had = _session.Village.Count(team, CraftRules45.Brick);
            _session.Actions.Send(new DebugSpawnWorkersCommand(3, f.CenterX, f.Z0 - 3));
            int looks = 0;
            string burnt = null;
            bool inside = false, hammer = false;
            bool made = await WaitFor(() =>
            {
                var men = _session.Units.All.Where(u => u.Order == UnitOrder.Work && u.Target == id).ToList();
                // The free one carries (the store may be too far for the village's own carriers).
                if (++looks % 300 == 0 && men.Count > 0 && !_session.Units.All.Any(u => u.Order == UnitOrder.Carry && u.PorterAt == id)) _session.Actions.Send(new TransportCommand(TransportCommand.Send, id));
                burnt ??= B()?.BurnItem;
                inside |= men.Any(u => u.Activity == UnitActivity.Inside) && B()?.Food?.Working == true;
                hammer |= men.Any(u => u.ToolIn(ShopToolRules.Slot) == ShopToolRules.StoneHammer);
                return !InGame || inside && hammer && _session.Village.Count(team, CraftRules45.Brick) > had;
            }, 400);
            if (!InGame) return;
            if (!made || !hammer) PrintUnits47("brickworks45", _session.Units.All.Where(u => u.Order == UnitOrder.Work).Select(u => u.Id).ToArray());
            GD.Print(Invariant($"[mp] brickworks45: kiln #{id}: fuel order back {set}, burns inside {inside} with {burnt ?? "-"}, hammer in the hand {hammer}, bricks {had} -> {_session.Village.Count(team, CraftRules45.Brick)} ok={set && inside && hammer && burnt == SmeltRules.Sticks && made}"));
            _session.Actions.Send(new JobPriorityCommand("craft", 0));
            _session.Actions.Send(new DebugGrantCommand(ShopToolRules.StoneHammer, -hammers)); // the unused ones
        }
        catch (Exception e)
        {
            GD.Print($"[mp] brickworks45: failed {e.Message} ok=False");
        }
    }
}
