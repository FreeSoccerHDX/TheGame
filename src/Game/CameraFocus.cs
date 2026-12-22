using System;

namespace Gnomeworks.Game;

// 0.37 (playtest: "Alles was von der Kamera sichtbar ist ... da sollte man Bewegungen von Entities sehen können"):
// the camera's ground point (free camera included) counts as a second "player point" of every player.
//
// - Simulation (GameAuthority.NearAnyPlayer, the one near test): a point within radius − NearMargin of a player's
//   camera point is near, like a point within radius of the hero (units 200 m hero / 150 m camera; hysteresis 230 / 180).
//   Very far zoom-out (rig distance above MaxZoomDistance) sends no camera point: that view stays coarse.
// - Network (guests): units within UnitInterestRadius of the camera point are sent like those around the hero, every
//   sync (5 a second); the regions around the camera point join the interest area.
// - Anti map-spying: the server accepts a camera point only within MaxFromHero of the own hero, within OwnBuildingRadius
//   of a building of the own team, or within OwnUnitRadius of a unit of the own team (the client's free camera stays
//   within CameraRig.FreeRadius = 190 m of the hero; looking at an own building's work area or an own selected unit may
//   go farther). Any other point is pulled back towards the hero onto the MaxFromHero circle. A point accepted only for
//   the hero is dropped again when the hero walks away from it without a new camera report.
// - Clients report the camera point at most SendInterval apart when it moved MinMove, sooner (BurstInterval) after a
//   big jump (BurstMove).
// Godot-free (compiled into tools/CoreTests).

/// <summary>Constants and pure rules of the camera points (0.37).</summary>
public static class CameraFocusRules
{
    /// <summary>Above this rig distance (zoomed far out) the camera point starts no exact simulation; 0.47.1: guests still get the units and regions around it.</summary>
    public const double MaxZoomDistance = 160;
    /// <summary>A camera point covers the near test's radius minus this (units: 200 → 150 m, hysteresis 230 → 180 m).</summary>
    public const double NearMargin = 50;
    /// <summary>Guests receive units (state and positions, 5 a second) within this distance of their camera point.</summary>
    public const double UnitInterestRadius = 160;
    /// <summary>Regions within this distance of the camera point join a guest's interest area; they leave beyond it plus RegionLeaveSlack.</summary>
    public const double RegionRadius = 160, RegionLeaveSlack = 128;
    /// <summary>Anti map-spying: a camera point farther than this from the own hero needs own buildings or units nearby.</summary>
    public const double MaxFromHero = 230;
    /// <summary>A camera point within this distance of a building of the own team is accepted anywhere.</summary>
    public const double OwnBuildingRadius = 160;
    /// <summary>A camera point within this distance of a unit of the own team is accepted anywhere.</summary>
    public const double OwnUnitRadius = 60;
    /// <summary>Client: seconds between two camera reports, the least movement (m) worth a report.</summary>
    public const double SendInterval = 0.5, MinMove = 4;
    /// <summary>0.47.1: the least movement (m) worth a report while zoomed far out.</summary>
    public const double MinMoveFar = 25;
    /// <summary>Client: after a jump of at least BurstMove metres the next report may come after BurstInterval seconds.</summary>
    public const double BurstMove = 40, BurstInterval = 0.2;

    /// <summary>Why a camera point was accepted.</summary>
    public enum Anchor { None, Hero, Building, Unit, Clamped }

    /// <summary>Radius around a camera point for a near test of <paramref name="radius"/> around heroes (0 = none).</summary>
    public static double NearRadius(double radius) => Math.Max(0, radius - NearMargin);

    /// <summary>True when the camera is zoomed out too far for a camera point.</summary>
    public static bool TooFar(double rigDistance) => !(rigDistance <= MaxZoomDistance);

    /// <summary>
    /// The anti-spying rule: where the server puts a reported camera point (<paramref name="cx"/>, <paramref name="cz"/>) of a
    /// player whose hero stands at (<paramref name="hx"/>, <paramref name="hz"/>). <paramref name="ownBuildingNear"/> and
    /// <paramref name="ownUnitNear"/> answer whether an own building / unit is within the given radius of a point (null = none).
    /// </summary>
    public static (double X, double Z, Anchor How) Limit(double hx, double hz, double cx, double cz,
        Func<double, double, double, bool> ownBuildingNear = null, Func<double, double, double, bool> ownUnitNear = null)
    {
        if (!double.IsFinite(cx) || !double.IsFinite(cz) || !double.IsFinite(hx) || !double.IsFinite(hz)) return (hx, hz, Anchor.None);
        double dx = cx - hx, dz = cz - hz, d = Math.Sqrt(dx * dx + dz * dz);
        if (d <= MaxFromHero) return (cx, cz, Anchor.Hero);
        if (ownBuildingNear != null && ownBuildingNear(cx, cz, OwnBuildingRadius)) return (cx, cz, Anchor.Building);
        if (ownUnitNear != null && ownUnitNear(cx, cz, OwnUnitRadius)) return (cx, cz, Anchor.Unit);
        return (hx + dx / d * MaxFromHero, hz + dz / d * MaxFromHero, Anchor.Clamped);
    }

    /// <summary>Client: is a camera report due? (time since the last one, distance moved since then, zoom state changed)</summary>
    public static bool ReportDue(double sinceLast, double moved, bool farChanged) =>
        farChanged ? sinceLast >= BurstInterval
        : moved >= BurstMove ? sinceLast >= BurstInterval
        : moved >= MinMove && sinceLast >= SendInterval;
}
