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

namespace Gnomeworks;

// 0.39 demolish tool: tour step "demolish39" and the multiplayer group "marks39" (host role "mka", guest role "mkb",
// tools/mp_test.ps1).
public partial class Main
{
    bool _marksDone;

    /// <summary>
    /// Tour step "demolish39": Entf opens and closes the tool (not while a text field has the focus); clicks on two houses
    /// 18 m away: both start at once (0.49), the hero goes there and tears them down one after the other, a second click stops
    /// one, WASD ends only his part; a rectangle marks the trees and leaves the house in it alone, again = marks off, single clicks, "Alle
    /// Markierungen aufheben"; workers fell everything marked and bring the wood to the store with "Holz" switched off.
    /// Screenshots demolish39_*. Prints "[auto] demolish39: … ok=…".
    /// </summary>
    async Task TourDemolish39(string dir)
    {
        var p = _world?.Player;
        if (p == null || _authority == null || _session?.Village == null)
        {
            GD.Print("[auto] demolish39: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var menu = _hud.Build;
        var store = _session.Buildings;
        var rig = _world.Rig;
        var placed = new List<Building>();
        var spawned = new List<long>();
        bool timed0 = _authority.TimedDemolish;
        var window = GetWindow();
        var size0 = window.Size;
        try
        {
            menu.Close();
            _hud.Storage.Close();
            StationWindow.Find(_hud)?.Close();
            rig.SetFreeMode(false);
            _world.Units?.Select(null);
            CancelAutoBuild();
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            _authority.ClearEnemies();
            _session.Actions.Send(new MarkNodesCommand(MarkNodesCommand.Clear));

            Building Put(string def, int x, int z)
            {
                var b = new Building { Def = def, X = x, Z = z, Rotation = 0, Owner = "tour", Team = team };
                b = store.Add(b);
                _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
                placed.Add(b);
                return b;
            }
            Vector2 ScreenAt(double x, double z, float up) => rig.Camera.UnprojectPosition(new Vector3((float)(x - _world.OriginX), p.GroundAt(x, z) + up, (float)(z - _world.OriginZ)));
            Vector2 HouseScreen(Building b) => ScreenAt(b.GetFootprint().CenterX, b.GetFootprint().CenterZ, 1.0f);
            async Task Look(double x, double z, float zoom, float pitch)
            {
                _world.TeleportPlayer(x, z);
                rig.RotateTo(0f);
                rig.ZoomTo(zoom, pitch);
                rig.SnapToTarget();
                await Wait(0.6);
            }

            var houseDef = BuildingDatabase.Get(VillageRules.House);
            foreach (var c in houseDef.Cost) _authority.VillageDeposit(team, c.Item, c.Amount); // OpenGround also checks the price
            var spot = OpenGround(houseDef, p.WorldX + 30, p.WorldZ + 30, half: 18, maxR: 320, noUnits: true);
            if (spot is not { } s)
            {
                GD.Print("[auto] demolish39: no open ground ok=False");
                return;
            }
            int ox = (int)Math.Floor(s.X), oz = (int)Math.Floor(s.Z);
            await Look(ox + 4, oz, 34f, 58f); // the houses stand left of him: event and notice windows are on the right

            // 1) Entf opens the tool, Entf closes it; not while typing.
            PressKey(Key.Delete);
            await Frames(3);
            bool opened = menu.IsOpen && menu.Current == BuildMenu.Mode.Remove;
            string status = menu.StatusText, help = menu.MarkHelpText, count0 = menu.MarkCountText;
            await Shot(dir, "demolish39_tool");
            PressKey(Key.Delete);
            await Frames(3);
            bool closed = !menu.IsOpen && menu.Current == BuildMenu.Mode.None;
            var edit = new LineEdit { Text = "abc" };
            _hud.AddChild(edit);
            edit.GrabFocus();
            await Frames(2);
            PressKey(Key.Delete);
            await Frames(2);
            bool typing = !menu.IsOpen;
            edit.QueueFree();
            await Frames(2);
            string hint = Hud.HintText();
            GD.Print($"[auto] demolish39: Entf opens the tool {opened} ('{status}', '{count0}'), closes it {closed}, not while typing {typing}, key hint {hint.Contains("Entf")} "
                + $"ok={opened && closed && typing && status.Contains("Entf") && help.Contains("Strg") && hint.Contains("Entf")}");

            // 2) Two houses far from him: both start at once, the hero walks there by himself, one after the other.
            _authority.TimedDemolish = true;
            var h1 = Put(houseDef.Id, ox - 12, oz - 9);
            var h2 = Put(houseDef.Id, ox - 12, oz + 2);
            await Wait(0.5);
            double hx0 = p.WorldX, hz0 = p.WorldZ;
            PressKey(Key.Delete);
            await Frames(3);
            p.AimOverride = HouseScreen(h1);
            PointMouseAt(p.AimOverride.Value);
            await Wait(0.3);
            string hover = p.HoverDetail ?? "";
            Click(HouseScreen(h1));
            Click(HouseScreen(h2));
            bool two = store.Get(h1.Id)?.Demolish != null && store.Get(h2.Id)?.Demolish != null;
            await Wait(0.6); // not a double click
            Click(HouseScreen(h2)); // stops it …
            await Frames(2);
            bool one = store.Get(h1.Id)?.Demolish != null && store.Get(h2.Id) is { Demolish: null };
            await Wait(0.6);
            Click(HouseScreen(h2)); // … and again
            await Wait(0.4);
            string runs = p.HoverTitle ?? "";
            await Shot(dir, "demolish39_walk");
            p.AimOverride = null;
            PressKey(Key.Delete); // the orders stay when the tool is closed
            bool hammers = await WaitFor(() => p.IsBuilding && p.BuildSiteId == h1.Id, 25);
            double walked = Math.Sqrt((p.WorldX - hx0) * (p.WorldX - hx0) + (p.WorldZ - hz0) * (p.WorldZ - hz0));
            bool gone1 = await WaitFor(() => store.Get(h1.Id) == null, 90);
            bool gone2 = await WaitFor(() => store.Get(h2.Id) == null, 110);
            GD.Print(Inv($"[auto] demolish39: far houses: hover '{hover}', both started {two}, one stopped {one}, hover '{runs}'; hero walked {walked:0.0} m, hammers {hammers}, first gone {gone1}, then the second {gone2} ")
                + $"ok={two && one && walked > 5 && hammers && gone1 && gone2 && hover.Contains("zurück") && runs.Contains("wird abgerissen")}");

            // 3) WASD ends the hero's walk, the tear-down stays for the workers; a click stops it.
            await Look(ox + 8, oz, 34f, 58f);
            var h3 = Put(houseDef.Id, ox - 8, oz - 2);
            await Wait(0.5);
            PressKey(Key.Delete);
            await Frames(3);
            Click(HouseScreen(h3));
            bool walking = h3.Demolish != null && await WaitFor(() => p.HasTarget, 3);
            Input.ActionPress("move_right");
            await Wait(0.3);
            Input.ActionRelease("move_right");
            await Wait(0.3);
            bool ended = AutoBuildSites.Count == 0 && !p.HasTarget && store.Get(h3.Id)?.Demolish != null;
            menu.RemoveBuilding(store.Get(h3.Id));
            await Frames(2);
            bool stopped = store.Get(h3.Id) is { Demolish: null };
            GD.Print($"[auto] demolish39: WASD ends the hero's walk: walking {walking}, hero free and tear-down goes on {ended}, stopped by a click {stopped} ok={walking && ended && stopped}");
            _authority.TimedDemolish = timed0;

            // 4) A rectangle marks trees; the house in it stays.
            menu.Close();
            int planted = _authority.DebugPlantGrownTrees(ox, oz, 5, 12, 5);
            await Look(ox - 4, oz + 2, 36f, 62f);
            PressKey(Key.Delete);
            await Wait(0.4);
            var trees = _authority.Nodes.Near(ox, oz, 14).Where(n => n.Id.Kind == ResourceKind.Tree && !_authority.Changes.IsDepleted(n.Id)).ToList();
            Vector2 a = new(float.MaxValue, float.MaxValue), b = new(float.MinValue, float.MinValue);
            foreach (var v in trees.Select(t => ScreenAt(t.Facts.X, t.Facts.Z, 0.4f)).Append(HouseScreen(h3)))
            {
                a = a.Min(v);
                b = b.Max(v);
            }
            a -= new Vector2(25, 25);
            b += new Vector2(25, 25);
            async Task Rectangle(Vector2 from, Vector2 to, string shot = null)
            {
                var vp = GetViewport();
                Vector2 f = UiScale.ToWindow(from), t = UiScale.ToWindow(to);
                menu.PointerOverride = from;
                vp.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = f, GlobalPosition = f, ButtonMask = MouseButtonMask.Left });
                await Frames(1);
                menu.PointerOverride = to;
                vp.PushInput(new InputEventMouseMotion { Position = t, GlobalPosition = t, ButtonMask = MouseButtonMask.Left });
                await Wait(0.4);
                if (shot != null) await Shot(dir, shot);
                vp.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = t, GlobalPosition = t });
                await Wait(0.3);
                menu.PointerOverride = null;
            }
            await Rectangle(a, b, "demolish39_rect");
            bool marked = trees.Count >= 3 && trees.All(t => _markSet.Has(t.Id));
            int n1 = _markSet.Count;
            string count1 = menu.MarkCountText;
            bool houseStays = store.Get(h3.Id) is { Demolish: null };
            var view = _world.GetNodeOrNull<ClearMarkView>("ClearMarks");
            bool shown = await WaitFor(() => view?.ShownCount == _markSet.Count, 3);
            await Shot(dir, "demolish39_marked");
            window.Size = new Vector2I(1280, 720);
            await Wait(0.5);
            await Shot(dir, "demolish39_marked_720p");
            window.Size = size0;
            await Wait(0.5);
            await Rectangle(a, b);
            bool off = _markSet.Count == 0 && menu.MarkCountText == "Nichts markiert";
            await Rectangle(a, b);
            bool again = _markSet.Count == n1;
            GD.Print($"[auto] demolish39: rectangle over {trees.Count} trees ({planted} planted) and a house: marked {marked} ({n1}, '{count1}'), markers {view?.ShownCount} {shown}, house stays {houseStays}; again = marks off {off}, again = on {again} "
                + $"ok={marked && houseStays && shown && off && again && count1.StartsWith("Markiert: ")}");

            // 5) Single clicks and the button.
            var one1 = trees[0];
            var at = ScreenAt(one1.Facts.X, one1.Facts.Z, 0.7f);
            var picked = p.PickNode(at);
            Click(at);
            await Frames(3);
            bool clickOff = picked != null && !_markSet.Has(picked.Id) && _markSet.Count == n1 - 1;
            Click(at);
            await Frames(3);
            bool clickOn = _markSet.Count == n1;
            Click(menu.MarkClearRect.GetCenter());
            await Frames(3);
            bool cleared = _markSet.Count == 0;
            GD.Print($"[auto] demolish39: click on a marked tree: off {clickOff}, click: on {clickOn}, button: all off {cleared} ok={clickOff && clickOn && cleared}");

            // 6) A rock gets the pickaxe marker.
            var rock = _authority.Nodes.Near(ox, oz, 240).Where(n => n.Id.Kind != ResourceKind.Tree && !_authority.Changes.IsDepleted(n.Id))
                .OrderBy(n => (n.Facts.X - ox) * (n.Facts.X - ox) + (n.Facts.Z - oz) * (n.Facts.Z - oz)).Select(n => (n.Id, n.Facts.X, n.Facts.Z)).FirstOrDefault();
            bool rockMarked = false;
            if (rock.X != 0 || rock.Z != 0)
            {
                _session.Actions.Send(new MarkNodesCommand(MarkNodesCommand.Mark, new List<ResourceId> { rock.Id }));
                await Look(rock.X - 4, rock.Z + 4, 16f, 45f);
                rockMarked = _markSet.Has(rock.Id) && await WaitFor(() => view?.ShownCount == 1, 3);
                await Shot(dir, "demolish39_rock");
                _session.Actions.Send(new MarkNodesCommand(MarkNodesCommand.Clear));
                await Look(ox - 4, oz + 2, 36f, 62f);
            }
            GD.Print($"[auto] demolish39: rock {rock.Id} marked and shown {rockMarked} ok={rockMarked && _markSet.Count == 0}");

            // 7) Workers fell everything marked and carry the wood to the store, although "Holz" is off.
            var lager = Put(VillageRules.Storehouse, ox - 14, oz - 12);
            await Rectangle(a, b);
            int toDo = _markSet.Count, done0 = _authority.MarksDone;
            menu.Close();
            for (int i = 0; i < 5; i++) spawned.Add(_authority.SpawnWorker(team, ox - 5 + i * 1.5, oz - 4));
            _authority.SetJobPriorities(team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = JobRules.MaxPriority, ["transport"] = 0 });
            bool working = await WaitFor(() => _session.Units.All.Count(u => u.Clearing && u.Order == UnitOrder.Gather) >= 2, 15);
            string job = _session.Units.All.Where(u => u.Clearing).Select(UnitRules.JobText).FirstOrDefault() ?? "";
            await Wait(4);
            await Shot(dir, "demolish39_workers");
            int wood0 = _session.Village.Count(team, "item.wood");
            bool felled = await WaitFor(() => _markSet.Count == 0, 400);
            bool allGone = trees.All(t => _authority.Changes.IsDepleted(t.Id));
            bool free = await WaitFor(() => !_session.Units.All.Any(u => u.Clearing), 60);
            int wood1 = _session.Village.Count(team, "item.wood");
            int full = StorageRules.Capacity(store.All, team, "item.wood");
            await Shot(dir, "demolish39_cleared");
            GD.Print($"[auto] demolish39: workers clear {toDo} marked trees ('{job}') {working}: felled {felled} {allGone}, done {_authority.MarksDone - done0}, nobody left on it {free}, wood {wood0} -> {wood1} of {full} "
                + $"ok={toDo >= 3 && working && felled && allGone && free && (wood1 > wood0 || wood1 >= full) && job.StartsWith("Räumt Markiertes")}");
            placed.Add(lager);
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] demolish39 failed: {e}");
            GD.Print("[auto] demolish39: exception ok=False");
        }
        finally
        {
            Input.ActionRelease("move_right");
            window.Size = size0;
            menu.PointerOverride = null;
            p.AimOverride = null;
            menu.Close();
            CancelAutoBuild();
            _authority.TimedDemolish = timed0;
            _session.Actions.Send(new MarkNodesCommand(MarkNodesCommand.Clear));
            foreach (var id in spawned) _authority.RemoveUnit(id);
            foreach (var b in placed.Distinct())
                if (store.Get(b.Id) != null)
                {
                    store.Remove(b.Id);
                    _authority.Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
                }
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            await Frames(3);
        }
    }

    /// <summary>
    /// MP group "marks39": Hilda hosts (mka), Gerd joins (mkb). Gerd marks three trees near him with the demolish tool's
    /// command; Hilda sees the same marks and spawns workers that fell them; the marks vanish for both. Hilda then marks two
    /// trees, Gerd sees them and takes one back; the other one stays (the host's world is saved with it). A building of the
    /// clan far from Gerd: his click starts the tear-down at once, his hero goes there and does it.
    /// </summary>
    async Task MpMarks39(string role, IPlayerDirectory dir)
    {
        bool host = role == "mka";
        try
        {
            var p = _world.Player;
            List<ResourceId> Trees(int skip, int count) => _world.Resources.Near(p.WorldX, p.WorldZ, 60)
                .Where(n => n.IsTree && !_session.Changes.IsDepleted(n.Id) && !_markSet.Has(n.Id))
                .OrderBy(n => (n.X - p.WorldX) * (n.X - p.WorldX) + (n.Z - p.WorldZ) * (n.Z - p.WorldZ)).ThenBy(n => n.Id.GX).Skip(skip).Take(count).Select(n => n.Id).ToList();
            await WaitFor(() => !InGame || dir.Players.Count >= 2, 100);
            if (!InGame) return;
            await Wait(2);
            if (host)
            {
                bool three = await WaitFor(() => !InGame || _markSet.Count == 3, 60);
                var ids = _markSet.Ids.ToList();
                GD.Print($"[mp] marks39: host sees the guest's marks {ids.Count} ({string.Join(" ", ids)}) ok={three}");
                if (!InGame || ids.Count == 0) return;
                _authority.SetJobPriorities(VillageRules.LocalTeam, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = JobRules.MaxPriority, ["transport"] = 0 });
                for (int i = 0; i < 6; i++) _authority.SpawnWorker(VillageRules.LocalTeam, p.WorldX + 1 + i * 0.8, p.WorldZ + 1);
                bool felled = await WaitFor(() => !InGame || _markSet.Count == 0, 260);
                bool gone = ids.All(id => _session.Changes.IsDepleted(id));
                GD.Print($"[mp] marks39: host: workers felled all {ids.Count} {felled} {gone} ok={felled && gone}");
                foreach (var u in _session.Units.All.Where(u => u.Kind == UnitRules.Worker).ToList()) _authority.RemoveUnit(u.Id);
                await Wait(3);
                _session.Actions.Send(new MarkNodesCommand(MarkNodesCommand.Mark, Trees(0, 2)));
                bool left1 = await WaitFor(() => !InGame || _markSet.Count == 2, 5) && await WaitFor(() => !InGame || _markSet.Count == 1, 60);
                GD.Print($"[mp] marks39: host marked two, the guest took one back {left1} ok={left1}");

                // A campfire of the clan 22 m from the host's hero for the guest's far click.
                var def = BuildingDatabase.Get("building.campfire");
                foreach (var c in def.Cost) _authority.VillageDeposit(VillageRules.LocalTeam, c.Item, c.Amount); // OpenGround also checks the price
                var spot = OpenGround(def, p.WorldX + 22, p.WorldZ, half: 1, maxR: 150, noUnits: true);
                if (spot is { } s)
                {
                    var b = _session.Buildings.Add(new Building { Def = def.Id, X = (int)Math.Floor(s.X), Z = (int)Math.Floor(s.Z), Owner = "tour", Team = VillageRules.LocalTeam });
                    _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
                    bool torn = await WaitFor(() => !InGame || _session.Buildings.Get(b.Id) == null, 90);
                    GD.Print($"[mp] marks39: host: campfire #{b.Id} torn down by the guest {torn} ok={torn}");
                }
                else GD.Print("[mp] marks39: host: campfire no spot ok=False");
                await MpSites49(true); // 0.49: TourBuild49.cs
                await Wait(2);
                SaveNow();
                await Wait(3);
            }
            else
            {
                var mine = Trees(0, 3);
                _session.Actions.Send(new MarkNodesCommand(MarkNodesCommand.Mark, mine));
                bool own = await WaitFor(() => !InGame || _markSet.Count == 3, 10);
                GD.Print($"[mp] marks39: guest marked {mine.Count} trees ({string.Join(" ", mine)}) seen here {_markSet.Count} ok={own && mine.Count == 3}");
                bool worker = await WaitFor(() => !InGame || _session.Units.All.Any(u => u.Clearing), 60);
                bool felled = await WaitFor(() => !InGame || _markSet.Count == 0, 260);
                GD.Print($"[mp] marks39: guest: workers at the marks {worker}, all felled and unmarked {felled} ok={worker && felled && mine.All(id => _session.Changes.IsDepleted(id))}");
                bool two = await WaitFor(() => !InGame || _markSet.Count == 2, 40);
                var first = _markSet.Ids.FirstOrDefault();
                await Wait(1);
                _session.Actions.Send(new MarkNodesCommand(MarkNodesCommand.Unmark, new List<ResourceId> { first }));
                bool left1 = await WaitFor(() => !InGame || _markSet.Count == 1, 10);
                GD.Print($"[mp] marks39: guest sees the host's two marks {two}, took one back {left1} ok={two && left1}");

                bool there = await WaitFor(() => !InGame || _session.Buildings.All.Any(b => b.Def == "building.campfire" && b.Owner == "tour"), 60);
                var fire = _session.Buildings.All.FirstOrDefault(b => b.Def == "building.campfire" && b.Owner == "tour");
                bool queued = false, torn = false;
                if (fire != null && InGame)
                {
                    var f = fire.GetFootprint();
                    _world.TeleportPlayer(f.CenterX - 14, f.CenterZ);
                    await Wait(2);
                    PressKey(Key.Delete);
                    await Frames(3);
                    queued = _hud.Build.RemoveBuilding(fire);
                    torn = await WaitFor(() => !InGame || _session.Buildings.Get(fire.Id) == null, 60);
                    _hud.Build.Close();
                }
                GD.Print($"[mp] marks39: guest: far campfire {there}: tear-down sent from afar {queued}, torn down {torn} ok={there && queued && torn}");
                await MpSites49(false); // 0.49: TourBuild49.cs
            }
        }
        catch (Exception e)
        {
            GD.Print($"[mp] marks39: {role} failed {e.Message} ok=False");
        }
        finally
        {
            _marksDone = true;
        }
    }
}
