using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.15 toolmaking (GameAuthority.ToolMaking.cs): the single-player tour step "toolmaking", the multiplayer step
// and its observer log.
public partial class Main
{
    /// <summary>Places the Werkzeugmacher through the build menu on a free cell near (x, z) (the hero stands there); null if none fits.</summary>
    async Task<Building> PlaceToolmakerNear(double x, double z)
    {
        var def = BuildingDatabase.Get(ToolMakingRules.Toolmaker);
        var menu = _hud.Build;
        (int X, int Z)? spot = null;
        double best = double.MaxValue;
        var p = _world.Player;
        for (int dz = -7; dz <= 7; dz++)
        for (int dx = -7; dx <= 7; dx++)
        {
            int cx = (int)Math.Floor(x) + dx, cz = (int)Math.Floor(z) + dz;
            var f = Footprint.Of(def, cx, cz, 0);
            double d = Dist(f.CenterX, f.CenterZ, x, z);
            if (d >= best || f.DistanceTo(p.WorldX, p.WorldZ) < 1.5 || menu.CheckPlacement(def, cx, cz, 0) != null) continue;
            best = d;
            spot = (cx, cz);
        }
        if (spot is not { } sp) return null;
        menu.Open();
        menu.Select(def.Id);
        await Frames(2);
        menu.PlaceAt(sp.X, sp.Z);
        Building Found() => _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == sp.X && b.Z == sp.Z);
        await WaitFor(() => !InGame || Found() != null, 5);
        menu.Close();
        return Found();
    }

    /// <summary>
    /// Tour step "toolmaking" (after workers, village): the build menu offers the Werkzeugmacher in "Produktion"; it is
    /// placed next to a tree. A worker's stone axe breaks while no ready axe is in the stockpile: it takes 2 wood
    /// and 3 stone from the stockpile, carries them to the Werkzeugmacher, hammers a new stone axe there (panel:
    /// "Fertigt Steinaxt", slot "Axt: in Arbeit") and chops on. Then, without stone, the next broken axe is
    /// replaced by a wooden axe carved at the stockpile. Prints "[auto] toolmaking: … ok=…" lines.
    /// </summary>
    async Task TourToolmaking(string dir)
    {
        var units = _world?.Units;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
        if (units == null || _authority == null || tc == null)
        {
            GD.Print("[auto] toolmaking: setup ok=False (no units, authority or town centre)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var me = NetConst.HostNetId;
        var stock = _session.Village;
        _authority.DropOffOverride = null;
        _authority.DepositOverride = null;
        // No ready axe in the stockpile during this step (earlier steps store spare axes); put back at the end.
        var parked = new Dictionary<string, int>();
        foreach (var d in ItemDatabase.All.Where(d => d.ToolClass == "axe"))
            if (stock.Count(team, d.Id) > 0) parked[d.Id] = stock.Take(team, d.Id, stock.Count(team, d.Id));
        int stoneParked = 0, woodParked = 0;
        string made = null, material = null;
        void OnMade(Unit u, string item) => made = item;
        void OnMaterial(Unit u, string item) => material = item;
        _authority.UnitToolMade += OnMade;
        _authority.UnitToolMaterialTaken += OnMaterial;
        long id = 0;
        try
        {
            _authority.VillageDeposit(team, "item.wood", 100);
            _authority.VillageDeposit(team, "item.stone", 30);
            // 0.38 fix: earlier steps (hut38's woodcutters, the village gatherers) fill the wood store up to its cap; the
            // test worker then rests "Lager voll" with its first log and never wears the axe out (joblogic, intended).
            // Park the wood above (capacity - 150) for this step and give it back at the end.
            woodParked = Math.Max(0, stock.Count(team, "item.wood") + 150 - _authority.StorageCapacity(team, "item.wood"));
            woodParked = Math.Min(woodParked, Math.Max(0, stock.Count(team, "item.wood") - 20));
            if (woodParked > 0) woodParked = stock.Take(team, "item.wood", woodParked);
            var tf = tc.GetFootprint();
            var def = BuildingDatabase.Get(ToolMakingRules.Toolmaker);
            var open = OpenGround(def, tf.CenterX - 14, tf.CenterZ + 10, 6, 120, noUnits: true);
            double ox = open?.X ?? tf.CenterX - 14, oz = open?.Z ?? tf.CenterZ + 10;
            var tree = FindNode(ox, oz, n => n.IsTree && !_session.Changes.IsDepleted(n.Id) && n.Scale > 0.8f, 60)
                       ?? FindNode(ox, oz, n => n.IsTree && !_session.Changes.IsDepleted(n.Id), 120);
            if (tree == null)
            {
                GD.Print("[auto] toolmaking: no tree ok=False");
                return;
            }
            // 1) Build menu "Produktion" (0.39): the Werkzeugmacher; placed a few metres from the tree, finished at once.
            _world.TeleportPlayer(tree.X + 4, tree.Z + 6);
            _world.Rig.RotateTo(0f);
            _world.Rig.ZoomTo(16f, 50f);
            _world.Rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            var menu = _hud.Build;
            menu.Open();
            menu.ShowCategory("Produktion");
            await Frames(3);
            await Shot(dir, "toolmaking_menu");
            menu.Close();
            var ws = await PlaceToolmakerNear(tree.X + 4, tree.Z + 3);
            if (ws == null)
            {
                GD.Print("[auto] toolmaking: Werkzeugmacher not placed ok=False");
                return;
            }
            if (ws.Construction != null) _authority.AddBuildWork(ws.Id, 1000);
            await WaitFor(() => ws.Construction == null, 3);
            GD.Print(Inv($"[auto] toolmaking: Werkzeugmacher #{ws.Id} placed and built at {ws.X},{ws.Z} ok={ws.Construction == null}"));

            // 2) A worker with an almost worn-out axe: stone axe made at the Werkzeugmacher.
            var wf = ws.GetFootprint();
            id = _authority.SpawnWorker(team, tree.X + 0.5, tree.Z + 2.5);
            var u = _session.Units.Get(id);
            _authority.Handle(me, new DebugWearCommand(id, 0, TourStoneAxe, ToolWear.Max(TourStoneAxe) - 2));
            int wood0 = stock.Count(team, "item.wood"), stone0 = stock.Count(team, "item.stone");
            _session.Actions.Send(new UnitOrderCommand(new List<long> { id }, UnitOrder.Gather, tree.X, tree.Z, tree.Id));
            units.Select(new[] { id });
            var panel = units.Panel;
            bool sawStock = false, sawStation = false, crafting = false;
            bool atStation = await WaitFor(() =>
            {
                sawStock |= u.Making == TourStoneAxe && u.MakeStage == ToolMakingRules.StageStock;
                sawStation |= u.Making == TourStoneAxe && u.MakeStage == ToolMakingRules.StageStation;
                return u.Making == TourStoneAxe && u.MakeStage == ToolMakingRules.StageCraft;
            }, 120);
            _world.TeleportPlayer(wf.CenterX + 2.5, wf.Z0 - 3.5); // north of the shed, looking south into its open front
            _world.Rig.RotateTo(Mathf.Pi);
            _world.Rig.ZoomTo(9f, 45f);
            _world.Rig.SnapToTarget();
            await Wait(0.5);
            crafting = u.MakeStage == ToolMakingRules.StageCraft && u.Tool == "hammer";
            string craftPanel = panel.PanelText;
            bool panelOk = panel.InventoryVisible && panel.ToolSlots.Length == UnitRules.ToolSlots && panel.ToolSlots[0].Item == null
                           && panel.ToolSlots[0].Caption == "Axt: in Arbeit" && panel.ToolSlots[2].Item != null && craftPanel.Contains("Fertigt Steinaxt");
            await Shot(dir, "toolmaking_crafting");
            bool madeOk = await WaitFor(() => u.Tool0 == TourStoneAxe && !u.Fetching, 20);
            GD.Print(Inv($"[auto] toolmaking: worker #{id} material {material ?? "-"} (wood {wood0}->{stock.Count(team, "item.wood")}, stone {stone0}->{stock.Count(team, "item.stone")}), carried {sawStation}, hammering {crafting} at {wf.DistanceTo(u.X, u.Z):0.0} m, made {made ?? "-"}, panel '{craftPanel}' ok={sawStock && sawStation && atStation && crafting && panelOk && madeOk && made == TourStoneAxe && stock.Count(team, "item.stone") <= stone0 - 3}"));

            // 3) No stone in the stockpile: the next broken axe becomes a wooden axe, carved at the stockpile.
            stoneParked = stock.Take(team, "item.stone", stock.Count(team, "item.stone"));
            made = null;
            _authority.Handle(me, new DebugWearCommand(id, 0, TourStoneAxe, ToolWear.Max(TourStoneAxe) - 1));
            bool sawCarve = false;
            Building carvedAt = null;
            bool wood = await WaitFor(() =>
            {
                if (u.Making == "item.wood_axe" && u.MakeStage == ToolMakingRules.StageCraft && !sawCarve)
                {
                    sawCarve = true;
                    carvedAt = _session.Buildings.All.Where(b => _authority.IsDropOff(b)).OrderBy(b => b.GetFootprint().DistanceTo(u.X, u.Z)).FirstOrDefault();
                }
                return made != null;
            }, 120);
            double carveDist = carvedAt == null ? double.NaN : carvedAt.GetFootprint().DistanceTo(u.X, u.Z);
            await WaitFor(() => u.Wear0 > 0, 30);
            _world.TeleportPlayer(u.X + 1.5, u.Z + 4);
            _world.Rig.RotateTo(0f);
            _world.Rig.SnapToTarget();
            await Wait(0.5);
            await Shot(dir, "toolmaking_wood_axe");
            GD.Print(Inv($"[auto] toolmaking: without stone: carved {made ?? "-"} at the stockpile ({carvedAt?.Def ?? "-"}), back at work with wear {u.Wear0}, panel '{panel.PanelText}' ok={wood && sawCarve && made == "item.wood_axe" && u.Tool0 == "item.wood_axe" && panel.ToolSlots[0].Item == "item.wood_axe"}"));
            units.Select(null);
        }
        catch (Exception e)
        {
            GD.Print($"[auto] toolmaking: failed {e.Message} ok=False");
        }
        finally
        {
            _authority.UnitToolMade -= OnMade;
            _authority.UnitToolMaterialTaken -= OnMaterial;
            units?.Select(null);
            foreach (var (item, n) in parked) _authority.Handle(me, new DebugGrantCommand(item, n));
            if (stoneParked > 0) _authority.Handle(me, new DebugGrantCommand("item.stone", stoneParked));
            if (woodParked > 0) stock.Add(team, "item.wood", woodParked);
            if (id > 0 && _session.Units.Get(id) is { } w) _authority.OrderUnits(me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Idle, w.X, w.Z));
        }
    }

    /// <summary>
    /// Multiplayer step "toolmaking" (role a/walk): builds a Werkzeugmacher (site, built by a worker), then a worker
    /// whose pickaxe is about to break mines a rock; with no ready pickaxe in the stockpile it fetches 2 wood + 3 stone,
    /// carries them to the Werkzeugmacher and makes a stone pickaxe there — seen through the mirror.
    /// </summary>
    async Task MpToolmaking()
    {
        var p = _world.Player;
        var store = _session.Units;
        var stock = _session.Village;
        const int team = VillageRules.DefaultTeam;
        const string pick = "item.stone_pickaxe";
        string result = "no start";
        bool ok = false;
        long uid = 0;
        var parked = new List<(string Id, int N)>();
        try
        {
            // 0.49: ready pickaxes of earlier steps out of the store (back at the end), the cost before the search for a spot
            // (the build menu's check asks for it too).
            parked = ItemDatabase.All.Where(d => d.ToolClass == "pickaxe" && stock.Count(team, d.Id) > 0).Select(d => (d.Id, stock.Count(team, d.Id))).ToList();
            foreach (var (item, n) in parked) _session.Actions.Send(new DebugGrantCommand(item, -n));
            var def = BuildingDatabase.Get(ToolMakingRules.Toolmaker);
            foreach (var (item, need) in new[] { ("item.wood", 30), ("item.stone", 20) })
                if (stock.Count(team, item) < need)
                {
                    _session.Actions.Send(new DebugGrantCommand(item, need - stock.Count(team, item)));
                    await WaitFor(() => !InGame || stock.Count(team, item) >= need, 5);
                }
            await WaitFor(() => !InGame || parked.All(x => stock.Count(team, x.Id) == 0), 5);
            if (!InGame) return;
            // 0.37: earlier groups of the shard (pylon) can leave the hero where no rock is near: then a rock near the own
            // town centre (the later groups build next to the hero, so not too far from the stockpile), last a wider search.
            // 0.49: only a rock with room for the workshop beside it (a rock in the middle of the village had none).
            bool Rock(ResourceNode n) => !n.IsTree && !_session.Changes.IsDepleted(n.Id) && FarFreeCell(def, (int)Math.Floor(n.X) + 4, (int)Math.Floor(n.Z) - 1) != null;
            var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
            var tcf = tc?.GetFootprint();
            var rock = FindNode(p.WorldX, p.WorldZ, Rock, 90)
                       ?? (tcf is { } c0 ? FindNode(c0.CenterX, c0.CenterZ, Rock, 90) : null)
                       ?? FindNode(p.WorldX, p.WorldZ, Rock, 180);
            if (rock == null)
            {
                result = "no rock with room beside it within 180 m";
                return;
            }
            var ready = ItemDatabase.All.Where(d => d.ToolClass == "pickaxe" && stock.Count(team, d.Id) > 0).Select(d => d.Id).ToList();
            if (ready.Count > 0)
            {
                result = $"ready pickaxes in the stockpile ({string.Join(",", ready)})";
                return;
            }
            p.WalkTo(rock.X + 4, rock.Z + 4.5);
            await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, rock.X + 4, rock.Z + 4.5) < 1.5, Math.Max(25, Dist(p.WorldX, p.WorldZ, rock.X, rock.Z) / 3 + 10));
            if (!InGame) return;
            if (Dist(p.WorldX, p.WorldZ, rock.X + 4, rock.Z + 4.5) >= 6) await MpTeleportBack46(rock.X + 4, rock.Z + 4.5); // 0.49: walls and houses of earlier steps in the way
            if (!InGame) return;
            var ws = await PlaceToolmakerNear(rock.X + 4, rock.Z + 2);
            if (ws == null)
            {
                result = "Werkzeugmacher not placed";
                return;
            }
            var wf = ws.GetFootprint();
            var known = store.All.Select(x => x.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(1, wf.CenterX, wf.Z0 - 2.0));
            await WaitFor(() => !InGame || store.All.Any(x => !known.Contains(x.Id)), 10);
            var u = store.All.Where(x => !known.Contains(x.Id)).OrderBy(x => x.Id).FirstOrDefault();
            if (!InGame) return;
            if (u == null)
            {
                result = "no worker spawned";
                return;
            }
            uid = u.Id;
            long wsId = ws.Id;
            bool Built() => _session.Buildings.Get(wsId) is { Construction: null }; // the mirror may replace the object
            if (!Built()) _session.Actions.Send(new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Build, wf.CenterX, wf.CenterZ, null, wsId));
            bool built = await WaitFor(() => !InGame || Built(), 60);
            if (!InGame) return;
            _session.Actions.Send(new DebugWearCommand(u.Id, 1, pick, ToolWear.Max(pick) - 2));
            await WaitFor(() => !InGame || (u.Tool1 == pick && u.Wear1 == ToolWear.Max(pick) - 2), 10);
            int stone0 = stock.Count(team, "item.stone");
            _session.Actions.Send(new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Gather, rock.X, rock.Z, rock.Id));
            bool broke = false, fetch = false, carry = false, craft = false;
            // 0.46 (r46f): the stock stage can be shorter than a frame under load; every update of the mirror counts.
            long watched = u.Id;
            void OnUnit(Unit x)
            {
                if (x.Id == watched && x.Making == pick && x.MakeStage == ToolMakingRules.StageStock) fetch = true;
            }
            _session.Units.Changed += OnUnit;
            bool made = await WaitFor(() =>
            {
                broke |= u.Tool1 == null;
                fetch |= u.Making == pick && u.MakeStage == ToolMakingRules.StageStock;
                carry |= u.Making == pick && u.MakeStage == ToolMakingRules.StageStation;
                craft |= u.Making == pick && u.MakeStage == ToolMakingRules.StageCraft && wf.DistanceTo(u.X, u.Z) < UnitRules.BuildingReach + 0.6;
                return !InGame || (broke && u.Tool1 == pick && !u.Fetching);
            }, 150);
            _session.Units.Changed -= OnUnit;
            if (!InGame) return;
            ok = built && broke && fetch && carry && craft && made && u.Tool1 == pick && u.Wear1 < 10;
            result = Inv($"worker #{u.Id} workshop=#{ws.Id} built={built} broke={broke} fetch={fetch} carry={carry} craft={craft} tool1={u.Tool1 ?? "-"} wear1={u.Wear1} stone={stone0}->{stock.Count(team, "item.stone")}");
        }
        finally
        {
            if (InGame)
            {
                GD.Print($"[mp] toolmaking: {result} ok={ok}");
                if (uid > 0) _session.Actions.Send(new UnitOrderCommand(new List<long> { uid }, UnitOrder.Idle, p.WorldX, p.WorldZ));
                foreach (var (item, n) in parked) _session.Actions.Send(new DebugGrantCommand(item, n));
            }
        }
    }

    /// <summary>Observer side: logs the tool trips of every unit when they change ("[mp] unit-make~ #id making=… stage=… tool1=…").</summary>
    void MpWatchToolmaking()
    {
        var last = new Dictionary<long, string>();
        _session.Units.Changed += u =>
        {
            string t = $"making={u.Making ?? "-"} stage={u.MakeStage} tool1={u.Tool1 ?? "-"}";
            if (last.TryGetValue(u.Id, out var old) && old == t) return;
            bool first = old == null;
            last[u.Id] = t;
            if (!first || u.Making != null) GD.Print($"[mp] unit-make~ #{u.Id} {t}");
        };
    }
}
