using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// Automated checks of roadmap stage 5 (event bus, test entity, data mods) in the single-player tour.
public partial class Main
{
    /// <summary>
    /// Tour step after TourStations: the example mod's item, recipe, building and icons are loaded;
    /// the event bus counted the tree felled earlier and counts a stone slab crafted now and a stone
    /// bench (mod building) built next to the spawn signpost; the signpost is in the store and shown;
    /// a save writes entities/entities.json and world_state/stats.json. Prints "[auto] mods: …" lines
    /// and takes the screenshot "mods_signpost".
    /// </summary>
    async Task TourMods(string dir)
    {
        var p = _world.Player;
        var inv = _session.Inventory;
        var stats = _session.Stats;
        try
        {
            // ---- data from the example mod
            var slab = ItemDatabase.Get("item.ornate_slab");
            var recipe = RecipeDatabase.Get("recipe.ornate_slab");
            var bench = BuildingDatabase.Get("building.ornate_bench");
            bool icons = slab != null && bench != null && System.IO.Path.IsPathRooted(slab.Icon) && File.Exists(slab.Icon) && File.Exists(bench.Icon);
            bool loaded = ModLoader.Mods.Any(m => m.Id == "example") && slab != null && recipe != null && bench != null && icons;
            GD.Print($"[auto] mods: loaded ok={loaded} ({ModLoader.Summary}; {ModRules.ListText(ModRegistry.Active)}; item {slab?.Name}, recipe {recipe?.Id}, building {bench?.Name}, icons {icons}, warnings {ModLoader.Warnings.Count})");
            GD.Print($"[auto] mods: menu line only with own mods ok={ModsUi.MenuLabel is { Visible: false, Text: "" }} '{ModsUi.MenuLabel?.Text}'");

            // ---- event bus: the tree felled by GatherTest, a craft and a building now
            long trees = stats?.TreesFelled ?? 0;
            long crafted0 = stats?.ItemsCrafted ?? 0, built0 = stats?.BuildingsBuilt ?? 0;
            int busCrafted = 0;
            using var sub = GameEvents.Bus.Subscribe<ItemsCrafted>(e => { if (e.RecipeId == "recipe.ornate_slab") busCrafted++; });
            inv.Add("item.stone", 4);
            if (recipe != null)
            {
                _session.Actions.Send(new CraftCommand(recipe.Id, 2));
                await WaitUntil(() => _session.Crafting.Count == 0, recipe.HandcraftSeconds * 2 + 5);
            }
            bool craftOk = busCrafted == 2 && stats != null && stats.ItemsCrafted == crafted0 + 2 && inv.Count("item.ornate_slab") >= 2;
            bool felled = trees >= 1 || (TourOnly().Count > 0 && !TourOnly().Contains("intro")); // only the introduction (GatherTest) fells one
            GD.Print($"[auto] mods: event bus ok={felled && craftOk} (trees felled {trees}, slabs crafted {busCrafted} via bus, stats crafted {crafted0} -> {stats?.ItemsCrafted}, slabs {inv.Count("item.ornate_slab")})");

            // ---- the signpost at the spawn; a stone bench (mod building) next to it
            var sign = _session.Entities.All.FirstOrDefault(e => e.Type == "entity.signpost");
            var view = _world.GetNodeOrNull<EntityView>("Entities");
            bool signOk = sign != null && view != null && view.Count == _session.Entities.All.Count && EntityDatabase.Get(sign.Type)?.Name == "Wegweiser";
            int benches0 = _session.Buildings.All.Count(b => b.Def == "building.ornate_bench");
            string placedAt = "nowhere";
            if (sign != null)
            {
                _world.TeleportPlayer(sign.X - 2.5, sign.Z + 3.0);
                await Frames(4);
                int sx = (int)Math.Floor(sign.X), sz = (int)Math.Floor(sign.Z);
                foreach (var (dx, dz) in new[] { (1, 0), (1, 2), (-3, 0), (-3, 2), (1, -2), (-1, 3) })
                {
                    if (bench == null || inv.Count("item.ornate_slab") < 2) break;
                    _session.Actions.Send(new PlaceBuildingCommand(bench.Id, sx + dx, sz + dz, 0));
                    await Frames(2);
                    if (_session.Buildings.All.Count(b => b.Def == bench.Id) > benches0)
                    {
                        placedAt = $"({sx + dx}, {sz + dz})";
                        break;
                    }
                }
                _world.Rig.ZoomTo(11f, 40f);
                await Wait(0.6);
                await Shot(dir, "mods_signpost");
            }
            bool built = stats != null && stats.BuildingsBuilt == built0 + 1 && placedAt != "nowhere";
            GD.Print($"[auto] mods: signpost ok={signOk} (entity #{sign?.Id} '{sign?.DisplayLabel()}' at ({sign?.X:0.0}, {sign?.Z:0.0}), shown {view?.Count})");
            GD.Print($"[auto] mods: mod building ok={built} (stone bench at {placedAt}, stats built {built0} -> {stats?.BuildingsBuilt}; {stats?.Summary()})");

            // ---- saved with the world
            SaveNow(quiet: true);
            await WaitSaved(); // 0.20: written in the background
            string statsFile = System.IO.Path.Combine(WorldExtras.StatsFolder(_save), WorldStats.FileName);
            string entFile = System.IO.Path.Combine(SaveSystem.EntitiesFolder(_save), EntityStore.FileName);
            var reread = WorldStats.Load(WorldExtras.StatsFolder(_save));
            var ents = new EntityStore();
            ents.Load(SaveSystem.EntitiesFolder(_save));
            bool saved = File.Exists(statsFile) && File.Exists(entFile) && reread.TreesFelled == stats?.TreesFelled && reread.ItemsCrafted == stats?.ItemsCrafted
                         && ents.All.Any(e => e.Type == "entity.signpost");
            GD.Print($"[auto] mods: saved ok={saved} (stats.json trees {reread.TreesFelled} crafted {reread.ItemsCrafted} built {reread.BuildingsBuilt}, entities.json {ents.All.Count} entities)");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] mods: failed ok=False ({e.GetType().Name}: {e.Message})");
        }
    }
}
