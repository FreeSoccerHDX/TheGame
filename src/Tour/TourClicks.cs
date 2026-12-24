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

// Tour step "clicks": the mouse scheme with real clicks. Left looks, selects and opens (0.42: a far building: the hero walks there first); right
// commands the selected units, else the hero; the hover hint says what and for whom.
public partial class Main
{
    /// <summary>Screen point at the middle of a building's body.</summary>
    Vector2 BodyScreen(Building b)
    {
        var f = b.GetFootprint();
        float lo = Mathf.Max(_world.Player.GroundAt(f.CenterX, f.CenterZ), 0f), h = BuildingDatabase.Get(b.Def)?.Height ?? 1f;
        if (_world.Buildings.PickBoxOf(b.Id, out var min, out var max)) (lo, h) = (min.Y, Math.Min(max.Y - min.Y, h + 0.35f));
        return _world.Rig.Camera.UnprojectPosition(new Vector3((float)(f.CenterX - _world.OriginX), lo + h * 0.5f, (float)(f.CenterZ - _world.OriginZ)));
    }

    /// <summary>
    /// The middle of the building's body on the screen, or the next point on it where a click meets the building and no unit or
    /// pile; null = all covered. <paramref name="cover"/> names what covers the middle ("" = nothing).
    /// </summary>
    Vector2? FreeBodyPoint49(Building b, out string cover)
    {
        cover = "";
        var p = _world.Player;
        var f = b.GetFootprint();
        float lo = Mathf.Max(p.GroundAt(f.CenterX, f.CenterZ), 0f), h = BuildingDatabase.Get(b.Def)?.Height ?? 1f;
        if (_world.Buildings.PickBoxOf(b.Id, out var min, out var max)) (lo, h) = (min.Y, Math.Min(max.Y - min.Y, h + 0.35f));
        foreach (float up in new[] { 0.5f, 0.75f, 0.25f })
        foreach (var (dx, dz) in new[] { (0.0, 0.0), (-0.3, 0.0), (0.3, 0.0), (0.0, -0.3), (0.0, 0.3) })
        {
            var at = _world.Rig.Camera.UnprojectPosition(new Vector3((float)(f.CenterX + dx * f.W - _world.OriginX), lo + h * up, (float)(f.CenterZ + dz * f.D - _world.OriginZ)));
            string over = _world.Units.PickClicked(at) is { } u ? $"unit #{u.Id} {u.Kind} {u.Order}" : p.PickPile(at) is { } pile ? $"pile #{pile.Id}"
                : p.PickBuilding(at) is not { } hit ? "no building" : hit.Id != b.Id ? $"{hit.Def} #{hit.Id}" : null;
            if (over == null) return at;
            if (cover == "") cover = over;
        }
        return null;
    }

    /// <summary>The building's window at once (no walk, no reach); one without a window now is used by the hero.</summary>
    void UseBuildingNow(Building b)
    {
        if (_session == null || _state != State.Playing || b == null) return;
        var def = BuildingDatabase.Get(b.Def);
        if (PlayerCharacter.HasWindow(b, def)) OpenBuildingWindow(b, def);
        else OnBuildingUsed(b);
    }

    /// <summary>Opens a building's window like a player: a right click sends the hero there if he is too far away, a left click opens it.</summary>
    async Task<bool> OpenByClick(Building b)
    {
        var p = _world.Player;
        if (!CanOpenHere(b))
        {
            p.Command(BodyScreen(b), walkOnly: true);
            await WaitFor(() => CanOpenHere(b) || !p.HasTarget, 15);
        }
        p.ClearTarget();
        _world.Rig.SnapToTarget();
        await Frames(3);
        int before = p.BuildingUseCount;
        // 0.49 (MP step hut38): a worker or a pile before the wall takes the click (right so in the game): click beside it, as a player does.
        Vector2? free = null;
        string cover = "";
        await WaitFor(() => !InGame || (free = FreeBodyPoint49(b, out cover)) != null, 10);
        if (!InGame) return false;
        if (cover != "") GD.Print($"[click] {b.Def} #{b.Id}: {cover} covers its middle, {(free == null ? "no free point on it" : "clicked beside")}");
        _world.Units.LeftClick(free ?? BodyScreen(b));
        await Frames(2);
        return CanOpenHere(b) && p.BuildingUseCount == before && !p.HasTarget;
    }

    async Task TourClicks(string dir)
    {
        var p = _world?.Player;
        var units = _world?.Units;
        if (p == null || units == null || _authority == null)
        {
            GD.Print("[auto] clicks: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var rig = _world.Rig;
        var spawned = new List<long>();
        var placed = new List<long>();
        var chestDef = BuildingDatabase.Get("building.chest");
        double hx = p.WorldX, hz = p.WorldZ;
        var prios0 = JobRules.Keys.ToDictionary(k => k, k => JobRules.Priority(_session.Village.JobsOf(team), JobRules.Parse(k).Value));
        var enemies0 = _authority.EnemyMode;
        Vector2 At(double x, double z, float up) =>
            rig.Camera.UnprojectPosition(new Vector3((float)(x - _world.OriginX), Mathf.Max(p.GroundAt(x, z), 0f) + up, (float)(z - _world.OriginZ)));
        async Task<string> Hover(Vector2 at)
        {
            p.AimOverride = at;
            await Wait(0.4);
            string text = $"{p.HoverTitle} | {p.HoverDetail}";
            p.AimOverride = null;
            return text;
        }
        async Task Stand(double x, double z, float zoom = 18f)
        {
            p.ClearTarget();
            p.StopGathering();
            p.StopAttack();
            _world.TeleportPlayer(x, z);
            rig.RotateTo(0f);
            rig.ZoomTo(zoom, 58f);
            await Wait(0.9);
            rig.SnapToTarget();
            await Frames(3);
        }
        // Bare ground in view near the hero (nothing there that a click would mean).
        (double X, double Z) Bare(double dist)
        {
            for (int k = 0; k < 24; k++)
            {
                double a = k * Math.PI / 12, x = p.WorldX + Math.Cos(a) * dist, z = p.WorldZ + Math.Sin(a) * dist;
                var at = At(x, z, 0f);
                if (Math.Abs(p.GroundAt(x, z) - p.GroundAt(p.WorldX, p.WorldZ)) < 1f && !UnitView.HeroTarget(p, at) && !UnitView.HeroTarget(p, At(x, z, 0.6f)) && units.PickUnit(at) == null)
                    return (x, z);
            }
            return (p.WorldX + dist, p.WorldZ);
        }
        bool Still(double x, double z) => !p.HasTarget && !p.IsGathering && !p.IsWorking && Dist(x, z, p.WorldX, p.WorldZ) < 0.2;
        try
        {
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            _authority.EnemyMode = EnemyMode.Off;
            rig.SetFreeMode(false);
            units.Select(Array.Empty<long>());
            _hud.Storage.Close();
            CloseWindows49();
            foreach (var tool in new[] { "item.stone_axe", "item.stone_pickaxe" })
                if (_session.Inventory.Count(tool) == 0) _session.Inventory.Add(tool, 1);

            // 1) Tree: left shows its card and nobody moves, right fells it.
            var tree = FindNode(p.WorldX, p.WorldZ, n => n.IsTree && !_session.Changes.IsDepleted(n.Id)
                && !_session.Buildings.All.Any(b => b.GetFootprint().DistanceTo(n.X, n.Z) < 12), 160); // no building in front of it
            if (tree != null)
            {
                await Stand(tree.X - 4, tree.Z + 1, 14f);
                var at = At(tree.X, tree.Z, 1.0f);
                string hover = await Hover(at);
                double x = p.WorldX, z = p.WorldZ;
                Click(at);
                await Wait(0.5);
                string card = units.Card.Text;
                bool looks = Still(x, z) && p.InspectKey != null && card.Contains(tree.Def.Name);
                await Shot(dir, "clicks_tree_card");
                Click(at, MouseButton.Right);
                await Frames(3);
                bool fells = p.IsGathering;
                p.StopGathering();
                p.ClearTarget();
                PressKey(Key.Escape);
                await Frames(3);
                bool closed = units.Card.Text == "" && _state == State.Playing;
                GD.Print($"[auto] clicks: tree: hover '{hover}', left only shows '{card.Replace("\n", " / ")}' {looks}, right gathers {fells}, Esc closes the card {closed} ok={looks && fells && closed && hover.Contains("Rechtsklick: ") && hover.Contains("(Held)")}");
            }
            else GD.Print("[auto] clicks: no tree ok=False");

            // 2) Chest: left opens next to him, from afar (0.42) he walks there and it opens; right walks there without a window. A site: right builds.
            var open = OpenGround(BuildingDatabase.Get(VillageRules.Storehouse), hx + 20, hz + 20, 14, 160, noUnits: true);
            double ox = open?.X ?? hx, oz = open?.Z ?? hz;
            var chest = _authority.Buildings.Add(new Building { Def = chestDef.Id, X = (int)ox, Z = (int)oz, Team = team });
            placed.Add(chest.Id);
            await Stand(ox + 9, oz + 2, 24f);
            string farHint = await Hover(BodyScreen(chest));
            Click(BodyScreen(chest));
            bool farStays = await WaitFor(() => _hud.Storage.IsOpen && _hud.Storage.BuildingId == chest.Id, 15); // 0.42: walks there and opens it
            _hud.Storage.Close();
            CloseWindows49();
            await Stand(ox + 9, oz + 2, 24f);
            double cx = p.WorldX, cz = p.WorldZ;
            Click(BodyScreen(chest), MouseButton.Right);
            await WaitFor(() => !p.HasTarget && Dist(p.WorldX, p.WorldZ, cx, cz) > 3, 12);
            await Wait(0.5);
            bool walks = !_hud.Storage.IsOpen && chest.GetFootprint().DistanceTo(p.WorldX, p.WorldZ) < 1.5;
            rig.SnapToTarget();
            await Frames(3);
            Click(BodyScreen(chest));
            await Frames(4);
            bool opens = _hud.Storage.IsOpen && _hud.Storage.BuildingId == chest.Id;
            _hud.Storage.Close();
            CloseWindows49();
            GD.Print($"[auto] clicks: chest: hover '{farHint}', left from afar walks there and opens it {farStays}, right walks there without a window {walks}, left then opens it {opens} ok={farStays && walks && opens && farHint.Contains("Linksklick: ")}");

            var site = _authority.Buildings.Add(new Building { Def = chestDef.Id, X = (int)ox + 4, Z = (int)oz + 3, Team = team, Construction = 0f });
            placed.Add(site.Id);
            await Stand(ox + 1, oz + 6, 16f);
            string siteHint = await Hover(BodyScreen(site));
            double sx = p.WorldX, sz = p.WorldZ;
            Click(BodyScreen(site));
            await Wait(0.5);
            bool siteLooks = Still(sx, sz) && p.InspectKey == $"building:{site.Id}";
            Click(BodyScreen(site), MouseButton.Right);
            bool builds = await WaitFor(() => p.IsBuilding && p.BuildSiteId == site.Id || _session.Buildings.Get(site.Id)?.Construction == null, 10);
            StopHeroBuild();
            p.StopUsing();
            GD.Print($"[auto] clicks: site: hover '{siteHint}', left shows the card {siteLooks}, right builds {builds} ok={siteLooks && builds && siteHint.Contains("Mitbauen (Held)")}");

            // 3) Workers: click, double click (both on screen), right click commands them and not the hero, a click on him ends it.
            await Stand(ox + 2, oz + 9, 20f);
            spawned.Add(_authority.SpawnWorker(team, p.WorldX + 3, p.WorldZ + 1));
            spawned.Add(_authority.SpawnWorker(team, p.WorldX + 5, p.WorldZ - 1));
            await Wait(0.8);
            Vector2 OnUnit(long id) => _session.Units.Get(id) is { } u ? At(u.X, u.Z, 0.55f) : Vector2.Zero;
            Click(OnUnit(spawned[0]));
            await Frames(3);
            bool one = units.Selected.Count == 1 && units.Selected.Contains(spawned[0]);
            DoubleClick(OnUnit(spawned[0]));
            await Frames(3);
            bool both = spawned.All(units.Selected.Contains);
            units.Select(spawned);
            await Frames(2);
            var (gx, gz) = Bare(4.5);
            string groundWho = units.Commanded.Name;
            double wx = p.WorldX, wz = p.WorldZ;
            Click(At(gx, gz, 0f), MouseButton.Right);
            await Frames(3);
            bool ordered = units.LastRoute == RightClickRoute.Units && units.LastOrder?.Order == UnitOrder.Move && Still(wx, wz);
            Click(rig.Camera.UnprojectPosition(p.GlobalPosition + new Vector3(0, 0.9f, 0)));
            await Frames(3);
            bool heroAgain = units.Selected.Count == 0 && p.Who.Hero;
            GD.Print($"[auto] clicks: workers: click selects one {one}, double click all on screen {both}, right click commands '{groundWho}' and the hero stays {ordered} ({units.LastRoute} {units.LastOrder?.Order}), a click on the hero ends it {heroAgain} ok={one && both && ordered && heroAgain && groundWho == "2 Arbeiter"}");

            // 4) An enemy: left shows it, right attacks.
            await Stand(ox + 2, oz + 9, 18f);
            _session.Actions.Send(new DebugVitalsCommand(PlayerVitals.Max, PlayerVitals.Max, PlayerVitals.Max));
            var (fx, fz) = Bare(5.5);
            long foe = _authority.SpawnEnemy(CombatRules.Wolf, fx, fz, fx, fz);
            spawned.Add(foe);
            await WaitFor(() => _session.Units.Get(foe) != null, 3);
            await Wait(0.3);
            string foeHint = await Hover(OnUnit(foe));
            for (int i = 0; i < 5 && p.InspectKey != $"unit:{foe}"; i++)
            {
                Click(OnUnit(foe));
                await Frames(2);
            }
            bool foeLooks = p.InspectKey == $"unit:{foe}" && p.AttackTargetId == 0;
            for (int i = 0; i < 5 && p.AttackTargetId != foe; i++)
            {
                Click(OnUnit(foe), MouseButton.Right);
                await Frames(2);
            }
            bool attacks = p.AttackTargetId == foe;
            p.StopAttack();
            GD.Print($"[auto] clicks: enemy: hover '{foeHint}', left shows the card {foeLooks}, right attacks {attacks} ok={foeLooks && attacks}");

            // 5) Water: left does nothing, right lets the thirsty hero drink; without thirst it only means the way there.
            if (FindPlace(h => h is < -0.2f and > -0.8f) is { } far && FindWater(far.X, far.Z, 120) is { } water)
            {
                var (bx, bz) = Shore(water.X, water.Z, 20);
                // The first water seen from the shore, so that he stands on land beside it.
                double len = Dist(bx, bz, water.X, water.Z), ux = (water.X - bx) / Math.Max(len, 1), uz = (water.Z - bz) / Math.Max(len, 1);
                for (double d = 0; d < len; d += 0.5)
                    if (p.IsWater(bx + ux * d, bz + uz * d))
                    {
                        water = (bx + ux * (d + 1), bz + uz * (d + 1));
                        (bx, bz) = (bx + ux * (d - 5), bz + uz * (d - 5));
                        break;
                    }
                await Stand(bx, bz, 16f);
                await WaitUntil(() => _world.Terrain.IsSettled, 20);
                _session.Actions.Send(new DebugVitalsCommand(_session.Vitals.Food, 40f));
                await WaitFor(() => _session.Vitals.Water < 45f, 3);
                var onWater = rig.Camera.UnprojectPosition(new Vector3((float)(water.X - _world.OriginX), 0f, (float)(water.Z - _world.OriginZ)));
                string waterHint = await Hover(onWater);
                double dx = p.WorldX, dz = p.WorldZ;
                Click(onWater);
                await Wait(0.4);
                bool dry = Still(dx, dz) && !p.IsDrinking;
                float before = _session.Vitals.Water;
                int sips = p.DrinkCount;
                Click(onWater, MouseButton.Right);
                await Frames(2);
                bool goes = p.IsDrinking || p.DrinkCount > sips;
                bool drank = await WaitFor(() => _session.Vitals.Water > before + 5f, 15);
                GD.Print($"[auto] clicks: water: hover '{waterHint}', left does nothing {dry}, right: goes {goes}, drinks {drank} (sips {p.DrinkCount}, {Dist(p.WorldX, p.WorldZ, water.X, water.Z):0.0} m from it, water {before:0} -> {_session.Vitals.Water:0}, '{_hud.Feed.LastMessage}') ok={dry && goes && drank && waterHint.Contains("Trinken (Held)")}");
            }
            else GD.Print("[auto] clicks: no water on this map");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] clicks: failed {e.Message} ok=False");
        }
        finally
        {
            p.AimOverride = null;
            p.StopAttack();
            p.StopGathering();
            p.ClearTarget();
            p.StopInspecting();
            units.Select(Array.Empty<long>());
            foreach (long id in spawned) _authority.Units.Remove(id);
            foreach (long id in placed) _authority.Buildings.Remove(id);
            _authority.EnemyMode = enemies0;
            _authority.SetJobPriorities(team, prios0);
            _world.TeleportPlayer(hx, hz);
            rig.SnapToTarget();
            await Wait(0.3);
        }
    }

    void DoubleClick(Vector2 position)
    {
        Click(position);
        var vp = GetViewport();
        position = UiScale.ToWindow(position);
        foreach (bool down in new[] { true, false })
            vp.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, DoubleClick = down, Position = position, GlobalPosition = position });
    }
}
