using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.13 construction flow in the game: a site the player places with a click in build mode is built by
// the hero right away – the figure walks there and hammers (PlayerBuilding.cs) until it is finished,
// then goes on with the next unfinished site of the same Shift series. 0.49: every click is a real, paid site at
// once, however far it is; a site on trees or rocks: he clears them first (Building.Clear). Walking (WASD), a click
// order, gathering or a new placement series only ends his own list: the sites stay for the workers and for him. The build menu only shows the buildings of ages the team
// has reached (with a hint that more come in the next age).
public partial class Main
{
    /// <summary>
    /// The hero's queue of the current series (0.13): sites placed by a click, buildings to upgrade or to tear down.
    /// </summary>
    sealed class AutoEntry
    {
        public long Site;
        /// <summary>0.34: an upgrade or tear-down was asked for: wait until this time (ms) for the authority to start it.</summary>
        public ulong Await;
    }

    readonly List<AutoEntry> _autoQueue = new();
    int _autoSeries = -1;
    long _autoWalking;
    /// <summary>0.49: the tree or rock on the ground of the next site the hero clears right now.</summary>
    ResourceId? _autoClearing;
    bool _constructionBound;
    PlayerCharacter _strikeFigure;

    /// <summary>Sites queued for the hero (tests).</summary>
    public IReadOnlyList<long> AutoBuildSites => _autoQueue.Where(e => e.Site != 0).Select(e => e.Site).ToList();
    /// <summary>0.49: the tree or rock the hero clears for the next site (null = none; tests).</summary>
    public ResourceId? AutoClearing => _autoClearing;
    /// <summary>With "Gedankenlenkung" sites and tear-downs farther away than this (m) are left to the workers.</summary>
    const double FarSite = 8;

    /// <summary>BindVillage: build menu events and the age filter of its cards.</summary>
    void BindConstruction()
    {
        CancelAutoBuild();
        _hud.Build.HiddenOf = LocalAgeHidden;
        _hud.Build.NextAgeOf = LocalNextAge; // 0.44: the next age greyed ("ab Dorf")
        if (_constructionBound) return;
        _constructionBound = true;
        _hud.Build.PlacedByClick += OnPlacedByClick;
        _hud.Build.DemolishRequested += QueueDemolished; // 0.34: the hero tears it down himself; 0.39: one after the other (MainDemolish.cs)
        UpgradeSection.UpgradeRequested += QueueHammer; // 0.34: the hero works on the upgrade like on a site
    }

    /// <summary>
    /// 0.34: an upgrade or a tear-down was asked for: like a new site, the hero walks there and hammers on it once the
    /// authority has started it (the queue waits a few seconds for that; a refusal or the instant tear-down of test runs
    /// simply drops it).
    /// </summary>
    void QueueHammer(long buildingId)
    {
        if (buildingId == 0 || _state != State.Playing || _session == null) return;
        StartSeries(-1000 - (int)(buildingId % 100000)); // a series of its own: the hero leaves what he did
        _autoQueue.RemoveAll(e => e.Site == buildingId);
        _autoQueue.Add(new AutoEntry { Site = buildingId, Await = Time.GetTicksMsec() + 4000 });
    }

    /// <summary>A building two or more ages after the team's (same filter as the tech gating): its card is hidden (0.44: the next age is greyed).</summary>
    bool LocalAgeHidden(BuildingDef def)
    {
        if (def == null || _session?.Tech == null) return false;
        if (TechTestGating && !VillageRules.TestVillageBuilding(def)) return false;
        return BuildMenuGroups.Hidden(def, TechRules.AgeIndex(_session.Tech.Of(VillageRules.LocalTeam)));
    }

    /// <summary>0.44: "ab Dorf" for a building of the age after the team's (greyed card), else null.</summary>
    string LocalNextAge(BuildingDef def)
    {
        if (def == null || _session?.Tech == null) return null;
        if (TechTestGating && !VillageRules.TestVillageBuilding(def)) return null;
        return BuildMenuGroups.NextAge(def, TechRules.AgeIndex(_session.Tech.Of(VillageRules.LocalTeam)));
    }

    void HookBuildStrike(PlayerCharacter p)
    {
        if (ReferenceEquals(_strikeFigure, p)) return;
        if (_strikeFigure != null && IsInstanceValid(_strikeFigure)) _strikeFigure.BuildStrike -= OnBuildStrike;
        _strikeFigure = p;
        p.BuildStrike += OnBuildStrike;
    }

    /// <summary>The hammer hit the site: one cycle of hero work goes to the authority.</summary>
    void OnBuildStrike(long siteId)
    {
        if (siteId != _heroSite || _session?.Actions == null || _state != State.Playing) return;
        _session.Actions.Send(new HeroBuildCommand(siteId));
        HeroBuildCycles++;
    }

    void OnPlacedByClick(Building b, int series)
    {
        if (b?.Construction == null || _state != State.Playing) return;
        if (LeftToWorkers(b)) return;
        StartSeries(series);
        if (!_autoQueue.Any(e => e.Site == b.Id)) _autoQueue.Add(new AutoEntry { Site = b.Id });
    }

    /// <summary>0.34 "Gedankenlenkung": a far site is left to the workers.</summary>
    bool LeftToWorkers(Building b) => LocalNoReachLimit && _world?.Player is { } hp && b.GetFootprint().DistanceTo(hp.WorldX, hp.WorldZ) > FarSite;

    void StartSeries(int series)
    {
        if (series == _autoSeries) return;
        // A new placement: the hero leaves what he did and builds this one.
        CancelAutoBuild();
        StopHeroBuild();
        _world?.Player?.EndHeroWork();
        _autoSeries = series;
    }

    void CancelAutoBuild()
    {
        _autoQueue.Clear();
        var p = _world?.Player;
        if (_autoWalking != 0 && p != null && p.UseTarget?.Id == _autoWalking) p.StopUsing();
        _autoWalking = 0;
        if (_autoClearing is { } node && p?.GatherTarget?.Id == node) p.StopGathering();
        _autoClearing = null;
    }

    /// <summary>Every frame (TickVillage): walks the hero to the next own new site; arriving starts the work.</summary>
    void TickAutoBuild()
    {
        if (_autoQueue.Count == 0 && _autoWalking == 0) return;
        var p = _world?.Player;
        if (p == null || _session == null || _state != State.Playing)
        {
            CancelAutoBuild();
            return;
        }
        if (_heroSite != 0)
        {
            _autoWalking = 0; // arrived: the work runs
            return;
        }
        if (_autoWalking != 0)
        {
            if (p.UseTarget?.Id == _autoWalking) return; // still on the way
            // Arrived (the work would have started) or the walk was given up / replaced by an order.
            _autoWalking = 0;
            CancelAutoBuild();
            return;
        }
        if (_autoClearing is { } clearing)
        {
            if (p.GatherTarget?.Id == clearing) return; // at it
            _autoClearing = null;
            if (!(_session.Changes.TryGet(clearing, out var cs) && (cs.Status == NodeStatus.Depleted || ForestryRules.IsSapling(cs))))
            {
                CancelAutoBuild(); // the player gave another order or walked away
                return;
            }
        }
        AutoEntry head = null;
        Building next = null;
        while (_autoQueue.Count > 0)
        {
            head = _autoQueue[0];
            next = _session.Buildings.Get(head.Site);
            if (next != null && next.Construction != null) break;
            if (next != null && head.Await != 0 && (next.Upgrade != null || DemolishRules.Running(next))) break; // 0.34: upgrade or tear-down runs
            if (next != null && head.Await != 0 && Time.GetTicksMsec() < head.Await) return; // 0.34: not confirmed yet
            _autoQueue.RemoveAt(0);
            head = null;
            next = null;
        }
        if (head == null) return;
        if (p.IsGathering || p.PickupTarget != null || p.IsDrinking || p.IsHeroWorking || (p.UseTarget != null && p.UseTarget.Id != next.Id))
        {
            CancelAutoBuild(); // the player gave another order meanwhile
            return;
        }
        next = NearestLineSite(p, next);
        if (SiteRules.Waits(next))
        {
            ClearForNext(p, next); // 0.49
            return;
        }
        if (p.StartUsing(next)) _autoWalking = next.Id;
        else CancelAutoBuild();
    }

    /// <summary>Segments of a line (fence, wall, path) are built from the one nearest to the hero on, not in the order they were drawn. Moves the entry to the head.</summary>
    Building NearestLineSite(PlayerCharacter p, Building head)
    {
        var def = BuildingDatabase.Get(head.Def);
        if (!WayRules.IsLine(def) || PierRules.IsPier(def)) return head; // a pier grows from the shore
        int at = 0;
        double best = head.GetFootprint().DistanceTo(p.WorldX, p.WorldZ);
        for (int i = 1; i < _autoQueue.Count; i++)
        {
            var e = _autoQueue[i];
            if (_session.Buildings.Get(e.Site) is not { } b || b.Def != head.Def) continue;
            if (e.Await == 0 ? b.Construction == null : !DemolishRules.Running(b)) continue; // 0.49: a wall that is torn down too
            double d = b.GetFootprint().DistanceTo(p.WorldX, p.WorldZ);
            if (d >= best) continue;
            (best, at, head) = (d, i, b);
        }
        if (at > 0)
        {
            var e = _autoQueue[at];
            _autoQueue.RemoveAt(at);
            _autoQueue.Insert(0, e);
        }
        return head;
    }

    /// <summary>
    /// 0.49: the next site still has trees or rocks on its ground: the hero clears the nearest one. Without the tool for any
    /// of them the site is left to the workers.
    /// </summary>
    void ClearForNext(PlayerCharacter p, Building site)
    {
        ResourceNode best = null;
        double bestD = double.MaxValue;
        bool open = false;
        foreach (var c in site.Clear)
        {
            if (c.Node is not { } id || _world.Resources?.Get(id) is not { } node) continue;
            if (_session.Changes.TryGet(id, out var s) && (s.Status == NodeStatus.Depleted || ForestryRules.IsSapling(s))) continue;
            open = true;
            if (p.GatherProblem(node) != null) continue;
            double d = (node.X - p.WorldX) * (node.X - p.WorldX) + (node.Z - p.WorldZ) * (node.Z - p.WorldZ);
            if (d < bestD) (best, bestD) = (node, d);
        }
        if (!open) return; // all gone: the server frees the site in a moment
        if (best != null && p.StartGathering(best)) _autoClearing = best.Id;
        else _autoQueue.RemoveAll(e => e.Site == site.Id);
    }
}
