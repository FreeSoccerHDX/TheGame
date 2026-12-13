using System;

namespace ModularSandbox.Game;

/// <summary>
/// Foundations of ground-level buildings on sloped terrain (0.10). Godot-free: the view derives
/// everything from the terrain and the building data, so every client shows the same.
///
/// The terrain is a triangulation of the 1 m height grid, so its highest and lowest points under a
/// footprint lie on the grid points inside it (corners included). A ground-level building stands
/// with its floor on the highest of them (never below the water surface), so nothing sinks into the
/// slope; a plinth fills the gap from the floor down to <see cref="Sink"/> below the lowest one.
/// The placement rule BuildRules.MaxSlope (0.8 m) keeps the plinth below about one metre.
/// </summary>
public static class Foundations
{
    /// <summary>How far (m) a foundation reaches below the lowest ground point (hides seams).</summary>
    public const float Sink = 0.15f;

    /// <summary>Look of a foundation.</summary>
    public enum Style { Stone, Wood, Small }

    /// <summary>
    /// True if a building of this type on this level gets a foundation: ordinary buildings on level 0
    /// (platforms carry their own posts, stairs follow the slope); <paramref name="inWater"/> = the
    /// building stands in water on purpose (water wheel) and keeps its centre height.
    /// </summary>
    public static bool Has(BuildingDef def, int level, bool inWater = false) =>
        def != null && level == 0 && !inWater && !LevelRules.IsPlatform(def) && !LevelRules.IsConnector(def) && !WayRules.IsStrip(def); // 0.37: paths lie on the ground

    /// <summary>Lowest and highest ground on the grid points of a footprint (corners included); non-finite samples are skipped.</summary>
    public static (float Lo, float Hi) GroundSpan(Footprint f, Func<double, double, float> groundAt)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        for (int gz = f.Z0; gz <= f.Z1; gz++)
        for (int gx = f.X0; gx <= f.X1; gx++)
        {
            float h = groundAt(gx, gz);
            if (!float.IsFinite(h)) continue;
            lo = Math.Min(lo, h);
            hi = Math.Max(hi, h);
        }
        if (lo > hi) return (0f, 0f);
        return (lo, hi);
    }

    /// <summary>Floor height of a ground-level building: the highest ground point of its footprint, at least the water surface (0).</summary>
    public static float Floor(Footprint f, Func<double, double, float> groundAt) => Math.Max(GroundSpan(f, groundAt).Hi, 0f);

    /// <summary>Floor height and bottom of the foundation (Sink below the lowest ground point); Depth = Floor − Bottom.</summary>
    public static (float Floor, float Bottom) Extent(Footprint f, Func<double, double, float> groundAt)
    {
        var (lo, hi) = GroundSpan(f, groundAt);
        return (Math.Max(hi, 0f), lo - Sink);
    }

    /// <summary>
    /// Look by the building: small low 1×1 buildings get a compact solid
    /// base, buildings mostly made of stone a stone plinth, everything else wooden posts with a skirt.
    /// </summary>
    public static Style StyleOf(BuildingDef def)
    {
        if (def == null) return Style.Wood;
        if (def.SizeX * def.SizeZ == 1 && def.Height < 0.8f) return Style.Small;
        int stone = 0, other = 0, wood = 0;
        // 0.39: wood prices doubled; it counts half, so a well or the Kriegsakademie keeps its stone plinth.
        foreach (var c in def.Cost)
        {
            if (c.Item == "item.stone") stone += c.Amount;
            else if (c.Item == "item.wood") wood += c.Amount;
            else other += c.Amount;
        }
        return stone > other + wood / 2f ? Style.Stone : Style.Wood;
    }
}
