using System;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.World;

/// <summary>
/// The hero works on a construction site (0.13): while <see cref="BeginBuildWork"/> is active the
/// figure stands still facing the site and swings a hammer (the same work-phase machinery as
/// gathering, so the swing goes out in the MoveState and other players see it). Every swing raises
/// <see cref="BuildStrike"/> at the hit (Main sends one HeroBuildCommand per hit), plays a
/// rate-limited hammer sound at the site and puffs a little dust. Walking (WASD), a new click target,
/// gathering, swimming, or the site being finished or gone ends the work.
/// </summary>
public partial class PlayerCharacter
{
    long _buildSite;
    bool _buildStruck;

    /// <summary>Site the hero is working on (0 = none).</summary>
    public long BuildSiteId => _buildSite;
    /// <summary>True while the hero hammers on a site.</summary>
    public bool IsBuilding => _buildSite != 0;
    /// <summary>Hits of the hammer so far (tests).</summary>
    public int BuildStrikeCount { get; private set; }

    /// <summary>Raised at the hit of every hammer swing with the site id.</summary>
    public event Action<long> BuildStrike;

    /// <summary>Starts hammering on a construction site next to the figure.</summary>
    public void BeginBuildWork(Building site)
    {
        if (site == null || (site.Construction == null && !DefenseRules.NeedsRepair(site) && site.Upgrade == null)) return; // 0.14: repairs too, 0.15: upgrades
        StopGathering();
        StopPickup();
        StopDrinking();
        if (HasTarget) ClearTarget();
        _buildSite = site.Id;
        _working = true;
        _phase = 0f;
        _buildStruck = false;
        var f = site.GetFootprint();
        double dx = f.CenterX - WorldX, dz = f.CenterZ - WorldZ;
        if (dx * dx + dz * dz > 1e-4) Facing = Mathf.Atan2((float)-dx, (float)-dz);
        ShowTool("hammer");
    }

    /// <summary>Stops hammering (nothing else changes).</summary>
    public void EndBuildWork()
    {
        if (_buildSite == 0) return;
        _buildSite = 0;
        if (_job == null) _working = false;
    }

    /// <summary>Per frame after the gathering job: true while the figure hammers (no walking).</summary>
    bool UpdateBuildWork(float dt, bool moveInput)
    {
        if (_buildSite == 0) return false;
        var b = _session?.Buildings.Get(_buildSite);
        if (!InputEnabled || moveInput || Swimming || _job != null || HasTarget || b == null || (b.Construction == null && !DefenseRules.NeedsRepair(b) && b.Upgrade == null) // 0.14: repairs too, 0.15: upgrades
            || b.GetFootprint().DistanceTo(WorldX, WorldZ) > GameAuthority.HeroBuildReach)
        {
            EndBuildWork();
            return false;
        }
        _working = true;
        ShowTool("hammer");
        WorkLabel = b.Construction == null ? (DefenseRules.NeedsRepair(b) ? DefenseRules.TextRepair : "Ausbauen") : "Bauen"; // 0.14, 0.15 upgrade
        float cycle = (float)VillageRules.HeroCycle;
        _phase += dt / cycle;
        if (!_buildStruck && _phase >= CharacterModel.StrikePhase)
        {
            _buildStruck = true;
            BuildStrikeCount++;
            var f = b.GetFootprint();
            // The hit lands at the edge of the footprint in front of the figure.
            double hx = Math.Clamp(WorldX, f.X0, f.X1), hz = Math.Clamp(WorldZ, f.Z0, f.Z1);
            var at = new Vector3((float)(hx - _view.OriginX), Elevation + 0.6f, (float)(hz - _view.OriginZ));
            WorkSounds.BuildHit(b.Id, at);
            SiteDust.Puff(_view, at);
            BuildStrike?.Invoke(b.Id);
        }
        if (_phase >= 1f)
        {
            _phase -= 1f;
            _buildStruck = false;
        }
        return true;
    }
}
