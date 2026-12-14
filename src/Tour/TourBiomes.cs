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

// Biomes: tour step "biomes" and multiplayer group "biomes".
public partial class Main
{
    /// <summary>The nearest spot to the start whose surroundings (± half) are one biome on gentle, dry land.</summary>
    (double X, double Z)? BiomeSpot(Biome b, double half)
    {
        var gen = _world.Generator;
        var (sx, sz) = gen.FindSpawn();
        for (double r = 0; r <= 12000; r += 60)
        {
            int n = Math.Max(1, (int)(r / 12));
            for (int k = 0; k < n; k++)
            {
                double x = sx + Math.Cos(k * Math.Tau / n) * r, z = sz + Math.Sin(k * Math.Tau / n) * r;
                if (!gen.InBounds(x - half, z - half) || !gen.InBounds(x + half, z + half) || gen.Biomes.At(x, z) != b) continue;
                bool ok = true;
                for (int i = 0; i < 25 && ok; i++)
                {
                    double px = x + (i % 5 - 2) * half / 2, pz = z + (i / 5 - 2) * half / 2;
                    float h = gen.Height(px, pz);
                    ok = gen.Biomes.At(px, pz) == b && h > 3.5f && h < 70f && gen.SlopeAt(px, pz, 2) < 0.06f && !gen.InCave(px, pz) && !gen.InSettlement(px, pz);
                }
                if (ok) return (x, z);
            }
        }
        return null;
    }

    /// <summary>Steps about seasons, weather and fields need temperate ground: jumps to the start if the hero stands elsewhere.</summary>
    async Task ToMildGround()
    {
        var p = _world.Player;
        if (_world.Generator.Biomes.At(p.WorldX, p.WorldZ) == Biome.Grassland) return;
        var (x, z) = _world.Generator.FindSpawn();
        _world.TeleportPlayer(x, z);
        await Wait(0.5);
        await WaitUntil(() => _world.Terrain.IsSettled, 30);
    }

    /// <summary>The highest walkable dunes near a desert spot.</summary>
    (double X, double Z)? DuneSpot(double cx, double cz)
    {
        var gen = _world.Generator;
        (double X, double Z)? best = null;
        double most = 2;
        for (double x = cx - 900; x <= cx + 900; x += 60)
            for (double z = cz - 900; z <= cz + 900; z += 60)
            {
                if (gen.Biomes.At(x, z) != Biome.Desert || gen.InCave(x, z) || gen.InSettlement(x, z)) continue;
                double relief = 0, steep = 0;
                for (int i = -14; i <= 14 && steep < 0.06; i++) // across the crests
                    for (int j = -2; j <= 2; j++)
                    {
                        double px = x + i * 3 - j * 6, pz = z + i * 1.4 + j * 13;
                        if (j == 0) relief += Math.Abs(gen.Height(px, pz) - gen.Height(px + 3, pz + 1.4));
                        steep = Math.Max(steep, gen.SlopeAt(px, pz, 1.5));
                    }
                if (steep < 0.06 && relief > most) (most, best) = (relief, (x, z));
            }
        return best;
    }

    /// <summary>The nearest larger sheet of ice to the start.</summary>
    (double X, double Z)? IceSpot()
    {
        var gen = _world.Generator;
        var (sx, sz) = gen.FindSpawn();
        for (double r = 0; r <= 12000; r += 50)
            for (int k = 0; k < Math.Max(1, (int)(r / 25)); k++)
            {
                double a = k * Math.Tau / Math.Max(1, (int)(r / 25)), x = sx + Math.Cos(a) * r, z = sz + Math.Sin(a) * r;
                if (gen.InBounds(x, z) && WorldGenerator.IsIce(gen.Height(x, z)) && new[] { (18, 0), (-18, 0), (0, 18), (0, -18) }.All(o => WorldGenerator.IsIce(gen.Height(x + o.Item1, z + o.Item2)))) return (x, z);
            }
        return null;
    }

    /// <summary>
    /// Tour step "biomes": visits every biome (pictures from the strategy camera and from high up, in summer), its plants and the
    /// text about entering it, walks on the ice, the build hints of forester, field and well in the desert, the refused sapling,
    /// the map with its legend. Ends at the start place.
    /// </summary>
    async Task TourBiomes(string dir)
    {
        var p = _world?.Player;
        if (p == null || _authority == null || _session?.Clock == null)
        {
            GD.Print("[auto] biomes: setup ok=False");
            return;
        }
        var gen = _world.Generator;
        var rig = _world.Rig;
        var menu = _hud.Build;
        var clock = _session.Clock;
        double homeX = p.WorldX, homeZ = p.WorldZ, hours = clock.TotalHours;
        bool frozen = clock.Frozen;
        async Task Settle()
        {
            await Wait(1.0);
            await WaitUntil(() => _world.Terrain.IsSettled, 40);
            await Wait(0.6);
        }
        try
        {
            menu.Close();
            rig.SetFreeMode(false);
            _session.Actions.Send(new DebugSeasonCommand("hours", Hours: clock.SeasonDays * 24.0 * 1.4 + 11.0)); // a summer day, 11 o'clock
            _session.Actions.Send(new DebugSeasonCommand("weather", Weather: WeatherKind.Clear));
            clock.Frozen = true;
            _dayNight?.Refresh();
            _seasonLook?.Refresh();
            foreach (var b in BiomeRules.All)
            {
                if (BiomeSpot(b, 90) is not { } spot)
                {
                    GD.Print($"[auto] biomes: no {b} found ok=False");
                    continue;
                }
                _biomeText = "";
                _world.TeleportPlayer(spot.X, spot.Z);
                rig.RotateTo(0.6f);
                rig.ZoomTo(42f, 50f);
                rig.SnapToTarget();
                await Settle();
                await WaitUntil(() => _biomeText != "", 4);
                var near = _world.Resources.Near(spot.X, spot.Z, 60);
                var kinds = near.Where(n => n.IsTree).GroupBy(n => n.Tree.Kind).ToDictionary(g => g.Key, g => g.Count());
                int rocks = near.Count(n => !n.IsTree);
                await Shot(dir, "biome_" + b.ToString().ToLowerInvariant());
                rig.ZoomTo(16f, 38f);
                rig.SnapToTarget();
                await Wait(0.6);
                await Shot(dir, "biome_" + b.ToString().ToLowerInvariant() + "_nah");
                rig.ZoomTo(230f, 48f);
                rig.SnapToTarget();
                await Settle();
                await Shot(dir, "biome_" + b.ToString().ToLowerInvariant() + "_weit");
                bool plants = b switch
                {
                    Biome.Jungle => kinds.GetValueOrDefault(TreeKind.Jungle) > 50 && kinds.GetValueOrDefault(TreeKind.JungleBush) > 20,
                    Biome.Savanna => kinds.Keys.All(k => k is TreeKind.Umbrella or TreeKind.DryShrub) && kinds.Count > 0,
                    Biome.Desert => kinds.Keys.All(k => k is TreeKind.Cactus or TreeKind.DryShrub),
                    Biome.Snow => kinds.Keys.All(k => k == TreeKind.SnowConifer) && kinds.Count > 0,
                    Biome.Forest => kinds.Values.Sum() > 150,
                    _ => kinds.Values.Sum() < 200,
                };
                bool text = _biomeText == "" || _biomeText.StartsWith(BiomeRules.Name(b), StringComparison.Ordinal);
                GD.Print(FormattableString.Invariant($"[auto] biomes: {b} at ({spot.X:0}, {spot.Z:0}): {string.Join(", ", kinds.Select(k => $"{k.Key} {k.Value}"))}, rocks {rocks}, text '{_biomeText}' ok={plants && text}"));

                if (b != Biome.Desert) continue;
                if (DuneSpot(spot.X, spot.Z) is { } dune)
                {
                    _world.TeleportPlayer(dune.X, dune.Z);
                    rig.ZoomTo(75f, 40f);
                    rig.SnapToTarget();
                    await Settle();
                    await Shot(dir, "biome_duenen");
                }
                // Warnings at the mouse in the desert, a refused sapling.
                var hints = new List<string>();
                menu.Open();
                foreach (string id in new[] { FoodRules.Forester, FoodRules.Field, VillageRules.Well })
                {
                    rig.ZoomTo(34f, 55f);
                    rig.SnapToTarget();
                    menu.Select(id);
                    var def = BuildingDatabase.Get(id);
                    menu.PointerOverride = CellScreen(def, (int)Math.Floor(p.WorldX) + 3, (int)Math.Floor(p.WorldZ) - 3, 0);
                    await Wait(0.5);
                    hints.Add(menu.CursorHintText.Replace("\n", " / "));
                    if (id == FoodRules.Forester) await Shot(dir, "biome_hinweis");
                }
                menu.PointerOverride = null;
                menu.Close();
                _session.Inventory.Add(ForestryRules.SaplingBroadleaf, 1);
                int slot = Enumerable.Range(0, _session.Inventory.SlotCount).First(i => _session.Inventory[i].Item == ForestryRules.SaplingBroadleaf);
                int before = _session.Inventory.Count(ForestryRules.SaplingBroadleaf);
                _session.Actions.Send(new PlantSaplingCommand(slot, p.WorldX + 2, p.WorldZ));
                await Wait(0.4);
                bool refused = _session.Inventory.Count(ForestryRules.SaplingBroadleaf) == before;
                _session.Inventory.Remove(ForestryRules.SaplingBroadleaf, 1);
                bool hintOk = hints[0].Contains("hier wachsen keine Bäume") && hints[1].Contains("Getreide") && hints[2].Contains("10 %");
                GD.Print($"[auto] biomes: desert hints '{string.Join("' | '", hints)}', sapling refused {refused} ok={hintOk && refused}");
            }

            if (IceSpot() is { } ice)
            {
                _world.TeleportPlayer(ice.X, ice.Z);
                rig.ZoomTo(60f, 48f);
                rig.SnapToTarget();
                await Settle();
                double x0 = p.WorldX, z0 = p.WorldZ;
                Input.ActionPress("move_forward");
                await Wait(1.0);
                await Shot(dir, "biome_eis");
                Input.ActionRelease("move_forward");
                double moved = Dist(x0, z0, p.WorldX, p.WorldZ);
                GD.Print(FormattableString.Invariant($"[auto] biomes: ice at ({ice.X:0}, {ice.Z:0}): walked {moved:0.0} m, swimming {p.Swimming} ok={moved > 1.5 && !p.Swimming}"));
            }
            else GD.Print("[auto] biomes: no ice found ok=False");

            _world.TeleportPlayer(homeX, homeZ);
            await Settle();
            if (MapWindow.Find(_hud) is { } map)
            {
                map.Open();
                await Wait(2.5);
                var legend = map.FindChild("BiomeLegend", true, false) as Control;
                bool shown = legend?.IsVisibleInTree() == true && legend.GetChildCount() == BiomeRules.Count + 1;
                await Shot(dir, "biome_karte");
                map.Close();
                GD.Print($"[auto] biomes: map legend {shown} ok={shown}");
            }
        }
        finally
        {
            menu.PointerOverride = null;
            menu.Close();
            if (Dist(p.WorldX, p.WorldZ, homeX, homeZ) > 1) _world.TeleportPlayer(homeX, homeZ);
            clock.Frozen = frozen;
            _session.Actions.Send(new DebugSeasonCommand("hours", Hours: hours));
            _session.Actions.Send(new DebugSeasonCommand("weather"));
            _dayNight?.Refresh();
            _seasonLook?.Refresh();
            rig.ZoomTo(30f, 50f);
            await Settle();
        }
    }

    /// <summary>
    /// Multiplayer group "biomes" (player a): plants a sapling in the savanna (the server answers with an umbrella tree at a
    /// quarter of the speed) and tries it in the desert (refused with the reason). Ends where it started.
    /// </summary>
    async Task MpBiomes()
    {
        if (BiomeSpot(Biome.Desert, 30) == null || BiomeSpot(Biome.Savanna, 30) == null)
        {
            GD.Print("[mp] biomes: skipped, this world has no desert or savanna"); // the group has a server of its own
            return;
        }
        var a = _session.Actions;
        var p = _world.Player;
        double hx = p.WorldX, hz = p.WorldZ;
        string notice = null;
        void OnEvent(GameEvent e)
        {
            if (e is NoticeEvent { Warning: true } n) notice = n.Text;
        }
        a.EventReceived += OnEvent;
        int Saplings() => _session.Inventory.Count(ForestryRules.SaplingBroadleaf);
        async Task<bool> Plant(Biome b)
        {
            if (BiomeSpot(b, 30) is not { } spot) return false;
            a.Send(new DebugInterestCommand("teleport", spot.X, spot.Z));
            await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, spot.X, spot.Z) < 5, 10);
            await Wait(1);
            if (!InGame) return false;
            int slot = Enumerable.Range(0, _session.Inventory.SlotCount).FirstOrDefault(i => _session.Inventory[i].Item == ForestryRules.SaplingBroadleaf, -1);
            if (slot < 0) return false;
            notice = null;
            a.Send(new PlantSaplingCommand(slot, p.WorldX + 2, p.WorldZ));
            return true;
        }
        try
        {
            a.Send(new DebugForestCommand(0, ForestryRules.SaplingBroadleaf, 2));
            await WaitFor(() => !InGame || Saplings() >= 2, 8);
            if (!InGame) return;
            int before = Saplings();
            TreePlant Mine() => _session.Changes.Find((id, s) => s.Plant is { Grown: false } q && Dist(q.X, q.Z, p.WorldX, p.WorldZ) < 6).Select(kv => kv.Value.Plant).FirstOrDefault();
            bool sent = await Plant(Biome.Savanna);
            await WaitFor(() => !InGame || Mine() != null, 8);
            if (!InGame) return;
            var plant = Mine();
            GD.Print(FormattableString.Invariant($"[mp] biomes: savanna plant {plant?.Kind} growth {plant?.Growth} saplings {before}->{Saplings()} ok={sent && plant?.Kind == TreeKind.Umbrella && plant.Growth == BiomeRules.TreeGrowth(Biome.Savanna, false)}"));
            before = Saplings();
            sent = await Plant(Biome.Desert);
            await WaitFor(() => !InGame || notice != null, 8);
            if (!InGame) return;
            GD.Print($"[mp] biomes: desert refused '{notice}' saplings {before}->{Saplings()} ok={sent && notice == BiomeRules.TextNoTrees && Saplings() == before}");
        }
        finally
        {
            a.EventReceived -= OnEvent;
            if (InGame)
            {
                a.Send(new DebugInterestCommand("teleport", hx, hz));
                await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, hx, hz) < 5, 10);
            }
        }
    }
}
