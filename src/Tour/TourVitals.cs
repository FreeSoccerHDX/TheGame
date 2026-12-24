using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks;

// Automated checks of hunger and thirst (roadmap stage 19). Owner: vitals agent.
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots), runs after TourCrafting: the food/water display, the
    /// effects of low values (no sprint, slower at 0), eating by a real right click on an inventory
    /// slot and drinking by a real click on water. Values are set through the authority for the
    /// setup only. Puts the player back where it stood, with sensible values, for the save check.
    /// </summary>
    async Task TourVitals(string dir)
    {
        var p = _world?.Player;
        var v = _authority?.VitalsOf(NetConst.HostNetId);
        if (p == null || v == null)
        {
            GD.Print("[auto] vitals: no player or no authority ok=False");
            return;
        }
        var rig = _world.Rig;
        var inv = _session.Inventory;
        double x0 = p.WorldX, z0 = p.WorldZ;
        GD.Print(Inv($"[auto] vitals start: food {v.Food:0.00} water {v.Water:0.00}, same object as the session's {ReferenceEquals(v, _session.Vitals)}, display '{_hud.Vitals.Describe()}'"));

        // 1) Display: some hunger and thirst, one of them low (warning colour and feed message).
        var flat = FindFlat(p.WorldX, p.WorldZ) ?? (p.WorldX, p.WorldZ);
        _world.TeleportPlayer(flat.X, flat.Z);
        rig.ZoomTo(16f, 50f);
        rig.SnapToTarget();
        v.Set(72f, 21f);
        await Wait(1.2);
        await Shot(dir, "21f_hunger_durst");
        GD.Print($"[auto] vitals display: '{_hud.Vitals.Describe()}', visible {_hud.Vitals.Visible}, can sprint {p.CanSprint} (expected False, water 21 < 25) ok={_hud.Vitals.Visible && !p.CanSprint}");

        // 2) Effects: sprint speed with full values, with low food (no sprint), walking at 0 vs. full.
        float sprintFull = await MeasureSpeed(p, v, 100f, 100f, sprint: true, "move_forward");
        float sprintLow = await MeasureSpeed(p, v, 20f, 100f, sprint: true, "move_back");
        float walkFull = await MeasureSpeed(p, v, 100f, 100f, sprint: false, "move_forward");
        float walkEmpty = await MeasureSpeed(p, v, 0f, 60f, sprint: false, "move_back");
        bool noSprint = sprintLow < sprintFull * 0.7f && sprintLow < PlayerCharacter.WalkSpeed * 1.1f;
        float ratio = walkFull > 0.1f ? walkEmpty / walkFull : 0f;
        bool slower = Math.Abs(ratio - Balancing.Current.StarvingSpeedFactor) < 0.08f;
        GD.Print(Inv($"[auto] vitals sprint blocked when low: {noSprint} (sprint full {sprintFull:0.00} m/s, food 20 {sprintLow:0.00} m/s) ok={noSprint}"));
        GD.Print(Inv($"[auto] vitals slower at 0: {slower} (walk full {walkFull:0.00} m/s, food 0 {walkEmpty:0.00} m/s, ratio {ratio:0.00}, expected {Balancing.Current.StarvingSpeedFactor:0.00}) ok={slower}"));

        // 2b) Health: falls at 0 food and water, stops at the floor with a warning, regenerates when well fed.
        v.Set(0f, 0f, 60f);
        await Wait(2.0);
        float lost = 60f - v.Health;
        bool healthFalls = lost > 0.15f && lost < 0.6f; // 10 per minute ≈ 0.33 in 2 s
        v.Set(0f, 0f, 1.2f);
        await Wait(2.0);
        bool floor = Math.Abs(v.Health - Balancing.Current.HealthMinimum) < 1e-3f && VitalsRules.IsWeakened(v, Balancing.Current);
        await Shot(dir, "21f2_leben_geschwaecht");
        // 0.49: away from the town centre, which heals its heroes much faster (HealAtHome49): this is the ordinary regeneration.
        var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter);
        for (double off = 0; tc != null && off <= 400 && tc.GetFootprint().DistanceTo(p.WorldX, p.WorldZ) <= GameAuthority.HomeHealRadius + 5; off += 50)
            if (FindFlat(x0 + 50 + off, z0) is { } away) _world.TeleportPlayer(away.X, away.Z);
        await Wait(1.0); // the check for the town centre runs twice a second
        v.Set(90f, 90f, 50f);
        await Wait(2.0);
        float gained = v.Health - 50f;
        bool regen = gained > 0.1f && gained < 0.4f; // +1 per 10 s
        GD.Print(Inv($"[auto] vitals health: falls at 0 food/water {healthFalls} (−{lost:0.00} in 2 s), stops at 1 {floor}, regenerates {regen} (+{gained:0.00} in 2 s), display '{_hud.Vitals.Describe()}' ok={healthFalls && floor && regen}"));
        v.Set(100f, 100f, 100f);

        // 3) Eat: right click on a food slot in the inventory window.
        int slot = FoodSlot(inv);
        if (slot < 0)
        {
            _authority.InventoryOf(NetConst.HostNetId)?.Add("item.apple", 2); // test setup: the start kit food was used up
            slot = FoodSlot(inv);
        }
        v.Set(40f, 50f);
        await Wait(0.2);
        if (slot >= 0)
        {
            string item = inv[slot].Item;
            int count0 = inv.Count(item);
            float food0 = v.Food;
            _hud.Inventory.Open(inv);
            await Wait(0.3);
            _hud.Inventory.ShowTooltipFor(slot);
            await Wait(0.2);
            await Shot(dir, "21g_essen_tooltip");
            var rect = _hud.Inventory.SlotControl(slot).GetGlobalRect();
            Click(rect.GetCenter(), MouseButton.Right);
            await Wait(0.4);
            bool ate = v.Food > food0 + 1f && inv.Count(item) == count0 - 1;
            GD.Print(Inv($"[auto] vitals eat by right click on slot {slot} ({item}): food {food0:0.00} -> {v.Food:0.00}, count {count0} -> {inv.Count(item)}: ok={ate}"));
            // Full: a second item is refused (not eaten).
            v.Set(100f, v.Water);
            if (inv.Count(item) == 0) inv.Add(item, 1); // 0.49: the last one was eaten: another one for this check
            int count1 = inv.Count(item);
            int again = FoodSlot(inv);
            Click(_hud.Inventory.SlotControl(again).GetGlobalRect().GetCenter(), MouseButton.Right);
            await Wait(0.3);
            GD.Print($"[auto] vitals eat when full refused: ok={inv.Count(item) == count1}");
            CloseWindows49();
        }
        else GD.Print("[auto] vitals: no food in the inventory ok=False");

        // 4) Drink: stand a few metres from the nearest water, hover it and click it.
        var water = FindWater(x0, z0, 400) ?? FindWater(p.WorldX, p.WorldZ, 1500);
        if (water is { } w)
        {
            var (sx, sz) = Shore(w.X, w.Z, 7.0);
            _world.TeleportPlayer(sx, sz);
            rig.ZoomTo(18f, 55f);
            rig.SnapToTarget();
            v.Set(60f, 30f);
            await Wait(1.5);
            await WaitUntil(() => _world.Terrain.IsSettled, 10);
            var screen = rig.Camera.UnprojectPosition(new Vector3((float)(w.X - _world.OriginX), 0f, (float)(w.Z - _world.OriginZ)));
            p.AimOverride = screen;
            _hud.Interaction.PointerOverride = screen;
            await Wait(0.3);
            bool hover = p.HoverWater && _hud.Interaction.HoverVisible;
            GD.Print($"[auto] vitals water hover: {hover} '{p.HoverTitle}' – '{p.HoverDetail}' ok={hover}");
            await Shot(dir, "21h_trinken_hover");
            float water0 = v.Water;
            double before = Dist(p.WorldX, p.WorldZ, w.X, w.Z);
            int sips = p.DrinkCount;
            Click(screen, MouseButton.Right);
            await Frames(2);
            bool walking = p.IsDrinking;
            await WaitUntil(() => !p.IsDrinking, 12);
            await Wait(0.4);
            p.AimOverride = null;
            _hud.Interaction.PointerOverride = null;
            bool drank = v.Water > water0 + 1f && p.DrinkCount == sips + 1;
            GD.Print(Inv($"[auto] vitals drink by click on water at ({w.X:0.0}, {w.Z:0.0}): walked {walking}, {before:0.0} -> {Dist(p.WorldX, p.WorldZ, w.X, w.Z):0.0} m, water {water0:0.00} -> {v.Water:0.00}: ok={drank}"));
            await Shot(dir, "21i_getrunken");

            // Not thirsty: the click only means the way there.
            v.Set(v.Food, 100f);
            p.Command(screen);
            GD.Print($"[auto] vitals drink when not thirsty refused: ok={!p.IsDrinking}");
            p.ClearTarget();
        }
        else GD.Print("[auto] vitals: no water within 1500 m ok=False");

        // Back to where the tour left the player, with ordinary values for the save/load check.
        v.Set(83f, 77f, 100f);
        _world.TeleportPlayer(x0, z0);
        rig.SnapToTarget();
        await Wait(0.5);
        GD.Print(Inv($"[auto] vitals end: food {v.Food:0.00} water {v.Water:0.00} health {v.Health:0.00}, display '{_hud.Vitals.Describe()}'"));
    }

    /// <summary>
    /// Multiplayer test step (tools/mp_test.ps1) of a client: of the dedicated server (role "a") and
    /// of a host (role "walk"); runs after MpCrafting. About 50 s at most: decay seen from the
    /// server's events; then the walk to the nearest water (within 150 m, the same path as a click
    /// on it) starts, and on the way one start-kit food item is eaten through the inventory
    /// window's command; finally the sip is checked.
    /// </summary>
    async Task MpVitals()
    {
        ulong start = SimMsec();
        // 0.13: 50 s (was 40): with the flatter terrain the host world's nearest pond lies ~117 m away (was 90 m).
        double Budget() => 50.0 - (SimMsec() - start) / 1000.0;
        var p = _world.Player;
        var v = _session.Vitals;
        var home = (X: p.WorldX, Z: p.WorldZ);

        // Decay: both values must fall through VitalsEvents of the server.
        float a = v.Food, c = v.Water;
        ulong t0 = SimMsec();
        await WaitFor(() => !InGame || (v.Food < a && v.Water < c), 12);
        if (!InGame) return;
        GD.Print(Inv($"[mp] vitals decay: food {a:0.00} -> {v.Food:0.00}, water {c:0.00} -> {v.Water:0.00} in {(SimMsec() - t0) / 1000.0:0.0} s"));
        GD.Print(Inv($"[mp] vitals health={v.Health:0.00}"));

        bool jumped = false;
        // Drink, part 1: walk to the nearest water (a sip needs a little thirst: wait for it first).
        var water = FindWater(p.WorldX, p.WorldZ, 150);
        // 0.49: Anna's start place has no water within 150 m, so only Dora ever drank (and nobody when the host's game failed):
        // the server puts the hero on the shore of the nearest water, the last 12 m he walks.
        if (water == null || Dist(p.WorldX, p.WorldZ, water.Value.X, water.Value.Z) / 3.0 > Budget() - 6)
        {
            water ??= FindWater(p.WorldX, p.WorldZ, 3000, 12);
            if (water is { } far)
            {
                var shore = Shore(far.X, far.Z, 12);
                _session.Actions.Send(new DebugInterestCommand("teleport", shore.X, shore.Z));
                await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, shore.X, shore.Z) < 4, 10);
                await Wait(1.5); // terrain of the new place
                if (!InGame) return;
                jumped = true;
                water = FindWater(p.WorldX, p.WorldZ, 60);
            }
        }
        string skipped = null;
        bool started = false;
        float water0 = v.Water;
        (double X, double Z) target = default;
        if (water is not { } w) skipped = "no water within 3000 m";
        else
        {
            target = w;
            double dist = Dist(p.WorldX, p.WorldZ, w.X, w.Z);
            if (dist / 3.0 > Budget() - 6) skipped = Inv($"water {dist:0} m away, {Budget():0} s left");
            else
            {
                // 0.13: water lasts 80 min now, so waiting for natural thirst takes too long: make the figure a little thirsty (debug command).
                if (!VitalsRules.HasRoom(v.Water)) _session.Actions.Send(new DebugVitalsCommand(v.Food, 90f));
                await WaitFor(() => !InGame || VitalsRules.HasRoom(v.Water), 10);
                if (!InGame) return;
                water0 = v.Water;
                GD.Print(Inv($"[mp] drink target ({w.X:0.0}, {w.Z:0.0}), {dist:0.0} m away"));
                started = p.StartDrinking(w.X, w.Z);
            }
        }

        // Eat one food item of the start kit on the way (the authority refuses while still full: wait for a little hunger).
        await WaitFor(() => !InGame || VitalsRules.HasRoom(v.Food), Math.Max(0, Math.Min(20, Budget() - 12)));
        if (!InGame) return;
        int slot = FoodSlot(_session.Inventory);
        if (slot < 0) GD.Print("[mp] eat: item=- food 0.00 -> 0.00 ok=False (no food in the inventory)");
        else
        {
            string item = _session.Inventory[slot].Item;
            int count0 = _session.Inventory.Count(item);
            float food0 = v.Food;
            _hud.Inventory.Bind(_session.Inventory); // the window shows the session's inventory once opened; bind it without opening
            bool sent = _hud.Inventory.ConsumeSlot(slot);
            await WaitFor(() => !InGame || _session.Inventory.Count(item) < count0, 5);
            await WaitFor(() => !InGame || v.Food > food0, 1);
            if (!InGame) return;
            // Near full the rise is small (capped at 100): any rise together with the used item counts.
            bool ok = sent && v.Food > food0 && _session.Inventory.Count(item) == count0 - 1;
            GD.Print(Inv($"[mp] eat: item={item} food {food0:0.00} -> {v.Food:0.00} ok={ok}"));
        }

        // Drink, part 2: wait for the sip.
        if (skipped != null)
        {
            GD.Print($"[mp] drink: no drink ({skipped}) ok=False");
            return;
        }
        await WaitFor(() => !InGame || !p.IsDrinking, Math.Max(1, Budget() - 3));
        if (!InGame) return;
        if (p.IsDrinking) p.StopDrinking();
        await WaitFor(() => !InGame || v.Water > water0 + 0.05f, 3);
        if (!InGame) return;
        bool drank = started && p.DrinkCount > 0 && v.Water > water0 + 0.05f; // near full the sip is capped at 100: any rise counts
        GD.Print(Inv($"[mp] drink: water {water0:0.00} -> {v.Water:0.00} ok={drank} ({Dist(p.WorldX, p.WorldZ, target.X, target.Z):0.0} m from the point, sips {p.DrinkCount})"));
        // 0.13: back to where the step began; the later steps need trees and free building land,
        // which the shore of the (now larger) pond lacks.
        if (jumped)
        {
            await MpTeleportBack46(home.X, home.Z);
            return;
        }
        p.WalkTo(home.X, home.Z);
        await WaitFor(() => !InGame || !p.HasTarget, 45);
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>First inventory slot holding something to eat, or -1.</summary>
    static int FoodSlot(Inventory inv)
    {
        for (int i = 0; i < inv.SlotCount; i++)
        {
            var s = inv[i];
            if (!s.IsEmpty && ItemDatabase.Get(s.Item)?.Food > 0f) return i;
        }
        return -1;
    }

    /// <summary>Walks (or sprints) for a moment with the given food and water and returns the speed over ground.</summary>
    async Task<float> MeasureSpeed(PlayerCharacter p, PlayerVitals v, float food, float water, bool sprint, string action)
    {
        v.Set(food, water);
        await Wait(0.1);
        Input.ActionPress(action);
        if (sprint) Input.ActionPress("move_sprint");
        await Wait(0.8);
        float sum = 0f;
        for (int i = 0; i < 6; i++)
        {
            await Wait(0.05);
            sum += p.GroundSpeed;
        }
        Input.ActionRelease("move_sprint");
        Input.ActionRelease(action);
        await Wait(0.5);
        return sum / 6f;
    }

    /// <summary>Nearest dry, nearly flat point (±0.8 m over 12 m) around (x, z) within 600 m, or null.</summary>
    (double X, double Z)? FindFlat(double x, double z)
    {
        var gen = _world.Generator;
        for (double r = 0; r <= 600; r += 8)
        {
            int n = Math.Max(1, (int)(Math.PI * 2 * r / 8));
            for (int i = 0; i < n; i++)
            {
                double a = i * Math.PI * 2 / n, px = x + Math.Cos(a) * r, pz = z + Math.Sin(a) * r;
                if (!gen.InBounds(px, pz)) continue;
                float h = gen.Height(px, pz);
                if (h < 2f) continue;
                bool flat = true;
                for (int k = 0; k < 8 && flat; k++)
                {
                    double b = k * Math.PI / 4;
                    flat = Math.Abs(gen.Height(px + Math.Cos(b) * 12, pz + Math.Sin(b) * 12) - h) < 0.8f;
                }
                if (flat && _world.Resources.Near(px, pz, 14).Count == 0) return (px, pz);
            }
        }
        return null;
    }

    /// <summary>Nearest point with water at least 0.3 m deep around (x, z) within <paramref name="radius"/> metres (steps of 3 m), or null.</summary>
    (double X, double Z)? FindWater(double x, double z, double radius, double step = 3)
    {
        var gen = _world.Generator;
        for (double r = 0; r <= radius; r += step)
        {
            int n = Math.Max(1, (int)(Math.PI * 2 * r / step));
            for (int i = 0; i < n; i++)
            {
                double a = i * Math.PI * 2 / n, px = x + Math.Cos(a) * r, pz = z + Math.Sin(a) * r;
                if (gen.InBounds(px, pz) && gen.Height(px, pz) < -0.3f) return (px, pz);
            }
        }
        return null;
    }

    /// <summary>A dry point about <paramref name="distance"/> metres from the water point (searched around it).</summary>
    (double X, double Z) Shore(double wx, double wz, double distance)
    {
        var gen = _world.Generator;
        for (double d = distance; d <= distance * 4; d += 2)
        {
            for (int k = 0; k < 16; k++)
            {
                double a = k * Math.PI / 8, px = wx + Math.Cos(a) * d, pz = wz + Math.Sin(a) * d;
                if (gen.InBounds(px, pz) && gen.Height(px, pz) > 0.3f) return (px, pz);
            }
        }
        return (wx, wz);
    }
}
