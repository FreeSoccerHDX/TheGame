using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>
/// Building sizes in data/buildings.json (houses and stores 2×, former 2×2 village buildings 3×3, bigger ones ~1.5× of the
/// small footprints; fields, walls, gates, fences, towers, ramps unchanged), balance from the small footprint, models scaled uniformly.
/// </summary>
public static class BuildingSizes37Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("sizes37: data – houses and Lager 4×4, former 2×2 village buildings 3×3, big ones ~1.5×; fields, walls, gates, fences, towers, ramps unchanged; health and site crews from the small footprint; models scale uniformly", Data);
    }

    static void LoadData() => BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));

    static void Data()
    {
        LoadData();
        (int, int) Size(string id) => (BuildingDatabase.Get(id).SizeX, BuildingDatabase.Get(id).SizeZ);
        Assert.Equal(0, BuildingDatabase.Warnings.Count, "warnings: " + string.Join("; ", BuildingDatabase.Warnings));
        Assert.Equal((4, 4), Size(VillageRules.House), "house 2× (4×4)");
        Assert.Equal((4, 4), Size(VillageRules.Storehouse), "Lager 2× (4×4)");
        Assert.Equal((6, 6), Size(VillageRules.TownCenter), "town centre 1.5× (6×6)");
        foreach (var (id, old) in ModelSizes.Small)
        {
            var def = BuildingDatabase.Get(id);
            Assert.True(def != null, $"{id} exists");
            double fx = def.SizeX / (double)old.X, fz = def.SizeZ / (double)old.Z;
            if (id == PortalRules.Portal) Assert.Equal((6, 3), (def.SizeX, def.SizeZ), "portal: twice as wide, as deep as before");
            else if (id == MineRules.Mine) Assert.Equal((5, 4), (def.SizeX, def.SizeZ), "mine 5×4: wider along the rock wall only (a 6×6 mine rarely fit a wall, MineRules.CliffFit)");
            else Assert.True(fx >= 1.3 && fx <= 2.0 && fz >= 1.3 && fz <= 2.0, $"{id}: {old.X}×{old.Z} -> {def.SizeX}×{def.SizeZ} grows 1.3..2×");
            if (old == (2, 2) && id != ForestryRules.WoodcutterHut && id != VillageRules.House && id != VillageRules.Storehouse) Assert.Equal((3, 3), (def.SizeX, def.SizeZ), $"{id}: former 2×2 -> 3×3");
            Assert.True(def.SizeX <= BuildRules.MaxSize && def.SizeZ <= BuildRules.MaxSize, $"{id} within MaxSize");
            // Balance: hit points and the construction crew from the 0.36 footprint.
            if (!(def.Health > 0)) Assert.Near(DefenseRules.BaseHealth + DefenseRules.HealthPerCell * old.X * old.Z, DefenseRules.MaxHealth(def), 1e-3, $"{id}: health as in 0.36");
            Assert.Equal(Math.Clamp((old.X * old.Z + 2) / 3, 2, 6), JobRules.SiteWorkers(def), $"{id}: site crew as in 0.36");
            // The model scales uniformly to the new footprint (house and Lager are drawn for 4×4).
            float s = ModelSizes.ModelScale(def, def.Model ?? def.Id);
            bool redrawn = id is HousingRules.Longhouse or HousingRules.StoneHouse || id == VillageRules.House || id == VillageRules.Storehouse || id == ForestryRules.WoodcutterHut || id == WarAcademyRules.WarAcademy || id == PortalRules.Portal;
            Assert.Near(redrawn ? 1.0 : Math.Min(fx, fz), s, 1e-4, $"{id}: model scale");
            Assert.True(def.Height >= 2f, $"{id}: height grew with it ({def.Height})");
        }
        // Unchanged: fields, pastures, walls, gates, fences, towers, ramps, platforms, stairs, player stations, decoration.
        var same = new Dictionary<string, (int, int)>
        {
            [FoodRules.Field] = (4, 4), ["building.pasture"] = (8, 8), ["building.palisade"] = (1, 1), ["building.wattle_fence"] = (1, 1),
            ["building.stone_wall"] = (1, 1), ["building.gate"] = (3, 1), ["building.stone_gate"] = (3, 1), ["building.watchtower"] = (2, 2),
            ["building.stone_tower"] = (2, 2), ["building.ramp"] = (2, 2), ["building.platform"] = (2, 2), ["building.stairs"] = (1, 4),
            ["building.workbench"] = (2, 1), ["building.chest"] = (1, 1), ["building.furnace"] = (2, 2), ["building.water_wheel"] = (2, 2),
            ["building.deco_fountain"] = (2, 2),
        };
        foreach (var (id, size) in same) Assert.Equal(size, Size(id), $"{id} unchanged");
        foreach (var id in same.Keys) Assert.Near(1.0, ModelSizes.ModelScale(BuildingDatabase.Get(id), id), 1e-6, $"{id}: model not scaled");
        // A mod building using the house model at 2×2 gets the model at half size.
        Assert.Near(0.5, ModelSizes.ModelScale(new BuildingDef { Id = "mod.hut", SizeX = 2, SizeZ = 2 }, "house"), 1e-6, "mod 2×2 with the house model");
    }}
