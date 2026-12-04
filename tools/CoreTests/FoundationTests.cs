using System;
using System.IO;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>Foundations on slopes (0.10): floor on the highest ground point, plinth below the lowest, style by building.</summary>
public static class FoundationTests
{
    public static void Register(Action<string, Action> add)
    {
        add("foundations: floor on the highest ground point, bottom below the lowest, water clamps the floor", Heights);
        add("foundations: only ordinary level-0 buildings, style by material, depth bounded by the slope rule", RulesAndStyle);
    }

    static void Heights()
    {
        // Plane rising 0.3 m per metre along +X (and 0.1 along +Z).
        Func<double, double, float> ramp = (x, z) => (float)(0.3 * x + 0.1 * z);
        var f = Footprint.Of(2, 2, 10, 4, 0); // grid points x 10..12, z 4..6
        var (lo, hi) = Foundations.GroundSpan(f, ramp);
        Assert.Near(3.4, lo, 1e-4, "lowest ground (corner 10,4)");
        Assert.Near(4.2, hi, 1e-4, "highest ground (corner 12,6)");
        Assert.Near(4.2, Foundations.Floor(f, ramp), 1e-4, "floor on the highest point");
        var (floor, bottom) = Foundations.Extent(f, ramp);
        Assert.Near(4.2, floor, 1e-4, "extent floor");
        Assert.Near(3.4 - Foundations.Sink, bottom, 1e-4, "bottom below the lowest point");
        // A dip in the middle of a footprint is found too (grid points inside, not only corners).
        Func<double, double, float> dip = (x, z) => x == 11 && z == 5 ? 1f : 2f;
        Assert.Near(1.0, Foundations.GroundSpan(f, dip).Lo, 1e-4, "inner grid point");
        // Below the water surface the floor stays at 0, the foundation reaches the real ground.
        Func<double, double, float> sea = (x, z) => -1f;
        Assert.Near(0.0, Foundations.Floor(f, sea), 1e-4, "floor at the water surface");
        Assert.Near(-1.0 - Foundations.Sink, Foundations.Extent(f, sea).Bottom, 1e-4, "bottom under water");
    }

    static void RulesAndStyle()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        BuildingDef D(string id) => BuildingDatabase.Get(id);
        Assert.True(Foundations.Has(D("building.chest"), 0), "chest on 0");
        Assert.False(Foundations.Has(D("building.chest"), 1), "chest on a platform");
        Assert.False(Foundations.Has(D("building.platform"), 1), "platform has posts");
        Assert.False(Foundations.Has(D("building.stairs"), 0), "stairs");
        var wheel = D(PowerRules.WaterWheel);
        Assert.False(Foundations.Has(wheel, 0, PowerRules.NeedsWater(wheel)), "water wheel");
        Assert.Equal(Foundations.Style.Stone, Foundations.StyleOf(D("building.furnace")), "furnace");
        Assert.Equal(Foundations.Style.Wood, Foundations.StyleOf(D("building.workbench")), "workbench");
        Assert.Equal(Foundations.Style.Wood, Foundations.StyleOf(D("building.chest")), "chest");
        Assert.Equal(Foundations.Style.Small, Foundations.StyleOf(D("building.conveyor")), "belt");
        Assert.Equal(Foundations.Style.Small, Foundations.StyleOf(D("building.inserter")), "inserter");

        // The slope rule bounds the plinth: allowed spots need at most MaxSlope + Sink.
        var furnace = D("building.furnace");
        Func<double, double, float> gentle = (x, z) => (float)(5 + 0.35 * x);
        Assert.Equal(null, GameAuthority.PlacementProblem(furnace, 0, 0, 0, gentle, null, null, null), "0.7 m over 2 m allowed");
        var (fl, bot) = Foundations.Extent(Footprint.Of(furnace, 0, 0, 0), gentle);
        Assert.True(fl - bot <= BuildRules.MaxSlope + Foundations.Sink + 1e-4, $"depth {fl - bot} bounded");
        Func<double, double, float> steep = (x, z) => (float)(5 + 0.5 * x);
        Assert.Equal(BuildRules.TextTooSteep, GameAuthority.PlacementProblem(furnace, 0, 0, 0, steep, null, null, null), "1 m over 2 m refused");
    }
}
