using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

// 0.47 (package A) "Vogelschau": research frees the free camera (CameraRig.FreeMode, key cam_free) from the hero.
//
// - Without the research the free camera stays within CameraRig.FreeRadius (190 m) of the hero (0.13).
// - With it the camera flies over the clan's land: within the hero circle or within TerritoryRadius of any building
//   of the own team (construction sites, walls and paths included). A point outside is put on the nearest border of
//   that area (the nearest point of the nearest shape), so holding a direction slides along the border; a map click
//   into another part of the land jumps there. The hero stands still; cam_free or cam_to_hero bring the camera back.
// - Loading follows the camera (MainWideCamera47.cs): the camera point (CameraFocusRules, 0.37) is reported as before;
//   the server accepts points within CameraFocusRules.OwnBuildingRadius (160 m) of an own building, so a point the
//   client allows (150 m) is never pulled back, and a guest gets the regions and units around it, nothing of land
//   that is not its clan's (foreign buildings anchor nothing).
// Godot-free (compiled into tools/CoreTests).

/// <summary>Rules of the wide free camera ("Vogelschau", 0.47).</summary>
public static class WideCameraRules
{
    /// <summary>The research (Dorfzentrum, Gildenzeit).</summary>
    public const string Tech = "tech.aerial_view";
    /// <summary>The camera may look this far (m) around every building of the own team (below the server's 160 m).</summary>
    public const double TerritoryRadius = 150;

    /// <summary>Effect line of the research card.</summary>
    public const string TextPerk = "Die freie Kamera fliegt über das ganze Clan-Gebiet (150 m um jedes eigene Gebäude), nicht nur 190 m um den Helden";
    /// <summary>Hint in the free camera's badge while the research is there.</summary>
    public const string TextBadge = "Vogelschau: über dem ganzen Clan-Gebiet";

    /// <summary>A building's footprint (world metres) that holds land for the camera.</summary>
    public readonly record struct Anchor(double X0, double Z0, double X1, double Z1)
    {
        public double CenterX => (X0 + X1) * 0.5;
        public double CenterZ => (Z0 + Z1) * 0.5;
        /// <summary>Half the longer side (m).</summary>
        public double HalfSize => Math.Max(X1 - X0, Z1 - Z0) * 0.5;
    }

    /// <summary>True when the team flies the free camera over its land.</summary>
    public static bool Has(TechTeamData t) => t?.Has(Tech) == true;

    /// <summary>Fills <paramref name="into"/> with the footprints of the team's buildings (cleared first).</summary>
    public static void CollectAnchors(IEnumerable<Building> buildings, int team, List<Anchor> into)
    {
        into.Clear();
        if (buildings == null) return;
        foreach (var b in buildings)
        {
            if (b == null || b.Team != team) continue;
            var f = b.GetFootprint();
            into.Add(new Anchor(f.X0, f.Z0, f.X1, f.Z1));
        }
    }

    /// <summary>Distance (m) from (x, z) to an anchor's rectangle (0 inside) and the nearest point of the rectangle.</summary>
    static double DistanceTo(in Anchor a, double x, double z, out double nx, out double nz)
    {
        nx = Math.Clamp(x, a.X0, a.X1);
        nz = Math.Clamp(z, a.Z0, a.Z1);
        double dx = x - nx, dz = z - nz;
        return Math.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>True when (x, z) lies in the camera's area: within <paramref name="heroRadius"/> of the hero or
    /// within <paramref name="radius"/> of an anchor.</summary>
    public static bool Inside(double x, double z, double hx, double hz, double heroRadius, IReadOnlyList<Anchor> anchors, double radius = TerritoryRadius)
    {
        double dx = x - hx, dz = z - hz;
        if (dx * dx + dz * dz <= heroRadius * heroRadius) return true;
        if (anchors == null) return false;
        for (int i = 0; i < anchors.Count; i++)
            if (DistanceTo(anchors[i], x, z, out _, out _) <= radius) return true;
        return false;
    }

    /// <summary>
    /// The camera point for a wanted point (<paramref name="x"/>, <paramref name="z"/>): itself when it lies in the area
    /// (<see cref="Inside"/>), else the nearest point on the border of the area (hero circle or a rounded rectangle
    /// <paramref name="radius"/> around an anchor). <c>Inside</c> tells which case it was.
    /// </summary>
    public static (double X, double Z, bool Inside) Clamp(double x, double z, double hx, double hz, double heroRadius,
        IReadOnlyList<Anchor> anchors, double radius = TerritoryRadius)
    {
        if (!double.IsFinite(x) || !double.IsFinite(z)) return (hx, hz, false);
        if (Inside(x, z, hx, hz, heroRadius, anchors, radius)) return (x, z, true);
        // The hero circle.
        double dx = x - hx, dz = z - hz, d = Math.Sqrt(dx * dx + dz * dz);
        double best = d - heroRadius;
        double bx = d > 1e-9 ? hx + dx / d * heroRadius : hx, bz = d > 1e-9 ? hz + dz / d * heroRadius : hz;
        if (anchors != null)
            for (int i = 0; i < anchors.Count; i++)
            {
                double da = DistanceTo(anchors[i], x, z, out double nx, out double nz);
                if (da - radius >= best || da < 1e-9) continue;
                best = da - radius;
                double k = radius / da;
                bx = nx + (x - nx) * k;
                bz = nz + (z - nz) * k;
            }
        return (bx, bz, false);
    }
}
