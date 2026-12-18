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
// then goes on with the next unfinished site of the same Shift series. Walking (WASD), a click order,
// gathering or a new placement series ends it. The build menu only shows the buildings of ages the team
// has reached (with a hint that more come in the next age).
public partial class Main
{
    /// <summary>
    /// The hero's queue of the current series (0.13): sites placed by a click (Site) and placements beyond the reach
    /// that wait until he walks there (Place; SentAt = the placement went out, the site is not confirmed yet).
    /// </summary>
    sealed class AutoEntry
    {
        public long Site;
        public PendingPlacement Place;
        public bool Walking;
        /// <summary>0.40: the hero stood on the spot himself and walks out of it.</summary>
        public bool Aside;
        public double WalkX, WalkZ;
        public ulong SentAt;
        /// <summary>0.34: an upgrade or tear-down was asked for: wait until this time (ms) for the authority to start it.</summary>
        public ulong Await;
        /// <summary>0.39: a building to tear down beyond the reach: the hero walks there first (MainDemolish.cs).</summary>
        public long Raze;
    }

    readonly List<AutoEntry> _autoQueue = new();
    int _autoSeries = -1;
    long _autoWalking;
    bool _constructionBound;
    PlayerCharacter _strikeFigure;

    /// <summary>Sites queued for the hero (tests).</summary>
    public IReadOnlyList<long> AutoBuildSites => _autoQueue.Where(e => e.Site != 0).Select(e => e.Site).ToList();
    /// <summary>Placements waiting until the hero has walked there (0.13, tests).</summary>
    public IReadOnlyList<PendingPlacement> PendingPlacements => _autoQueue.Where(e => e.Place != null).Select(e => e.Place).ToList();
    /// <summary>Deferred placements sent after the hero arrived (tests).</summary>
    public int DeferredPlaced { get; private set; }

    /// <summary>BindVillage: build menu events and the age filter of its cards.</summary>
    void BindConstruction()
    {
        CancelAutoBuild();
        _hud.Build.HiddenOf = LocalAgeHidden;
        _hud.Build.NextAgeOf = LocalNextAge; // 0.44: the next age greyed ("ab Dorf")
        if (_constructionBound) return;
        _constructionBound = true;
        _hud.Build.PlacedByClick += OnPlacedByClick;
        _hud.Build.StepAside = HeroStepsAside; // 0.40: a wall line over the hero (MainStepAside.cs)
        _hud.Build.PlacementDeferred += OnPlacementDeferred; // 0.13: beyond the reach: walk there first
        _hud.Build.DemolishRequested += QueueDemolished; // 0.34: the hero tears it down himself; 0.39: one after the other (MainDemolish.cs)
        _hud.Build.DemolishDeferred += OnDemolishDeferred; // 0.39: beyond the reach: he walks there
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
        if (LocalNoReachLimit && _world?.Player is { } hp && !BuildRules.InReach(b.GetFootprint(), hp.WorldX, hp.WorldZ)) return; // 0.34 "Gedankenlenkung": a far site is left to the workers
        StartSeries(series);
        // A deferred placement of this series became this site: it keeps its place in the queue.
        var waiting = _autoQueue.FirstOrDefault(e => e.Place != null && e.Place.Def == b.Def && e.Place.X == b.X && e.Place.Z == b.Z);
        if (waiting != null)
        {
            waiting.Place = null;
            waiting.Site = b.Id;
            return;
        }
        if (!_autoQueue.Any(e => e.Site == b.Id)) _autoQueue.Add(new AutoEntry { Site = b.Id });
    }

    /// <summary>0.13: a click beyond the reach: queued, the hero walks there and places it on arrival.</summary>
    void OnPlacementDeferred(PendingPlacement pp)
    {
        if (pp == null || _state != State.Playing) return;
        StartSeries(pp.Series);
        _autoQueue.Add(new AutoEntry { Place = pp });
        ShowPendingGhosts();
    }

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
        bool hadPending = _autoQueue.Any(e => e.Place != null);
        var walk = _autoQueue.FirstOrDefault(e => (e.Place != null || e.Raze != 0) && e.Walking);
        _autoQueue.Clear();
        var p = _world?.Player;
        if (_autoWalking != 0 && p != null && p.UseTarget?.Id == _autoWalking) p.StopUsing();
        if (walk != null && p != null && p.HasTarget && Near(p.TargetX, p.TargetZ, walk.WalkX, walk.WalkZ)) p.ClearTarget();
        _autoWalking = 0;
        if (hadPending) ShowPendingGhosts();
    }

    /// <summary>Esc while playing (0.13): ends the walk to a deferred placement and the hero's queue; true = there was one.</summary>
    bool CancelHeroOrders()
    {
        if (!_autoQueue.Any(e => e.Place != null || e.Raze != 0)) return false;
        bool raze = _autoQueue.Any(e => e.Raze != 0); // 0.39
        CancelAutoBuild();
        _hud.Feed.Message(raze ? "Abriss abgebrochen" : "Bauauftrag abgebrochen");
        return true;
    }

    static bool Near(double ax, double az, double bx, double bz) => (ax - bx) * (ax - bx) + (az - bz) * (az - bz) < 0.5 * 0.5;

    void ShowPendingGhosts() =>
        _world?.Buildings?.ShowPending(_autoQueue.Where(e => e.Place != null && e.SentAt == 0).Select(e => e.Place).ToList());

    /// <summary>Every frame (TickVillage): walks the hero to the next own new site (or deferred placement); arriving starts the work.</summary>
    void TickAutoBuild()
    {
        if (_autoQueue.Count == 0 && _autoWalking == 0) return;
        var p = _world?.Player;
        if (p == null || _session == null || _state != State.Playing)
        {
            CancelAutoBuild();
            return;
        }
        if (_autoQueue.Any(e => e.Place != null && e.SentAt == 0)) ShowPendingGhosts(); // follow the world origin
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
        AutoEntry head = null;
        Building next = null;
        while (_autoQueue.Count > 0)
        {
            head = _autoQueue[0];
            if (head.Place != null || head.Raze != 0) break;
            next = _session.Buildings.Get(head.Site);
            if (next != null && next.Construction != null) break;
            if (next != null && head.Await != 0 && (next.Upgrade != null || DemolishRules.Running(next))) break; // 0.34: upgrade or tear-down runs
            if (next != null && head.Await != 0 && Time.GetTicksMsec() < head.Await) return; // 0.34: not confirmed yet
            _autoQueue.RemoveAt(0);
            head = null;
            next = null;
        }
        if (head == null) return;
        if (head.Raze != 0)
        {
            TickDemolishWalk(p, head); // 0.39
            return;
        }
        if (head.Place != null)
        {
            TickDeferred(p, head);
            return;
        }
        if (p.IsGathering || p.PickupTarget != null || p.IsDrinking || p.IsHeroWorking || (p.UseTarget != null && p.UseTarget.Id != next.Id))
        {
            CancelAutoBuild(); // the player gave another order meanwhile
            return;
        }
        next = NearestLineSite(p, next);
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
            if (e.Place != null || e.Raze != 0) break; // what comes after it keeps its turn
            if (e.Await != 0 || _session.Buildings.Get(e.Site) is not { Construction: not null } b || b.Def != head.Def) continue;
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

    /// <summary>The head of the queue is a placement beyond the reach: walk there, then place it (costs and spot checked again).</summary>
    void TickDeferred(PlayerCharacter p, AutoEntry e)
    {
        var pp = e.Place;
        var def = BuildingDatabase.Get(pp.Def);
        if (e.SentAt != 0)
        {
            // Sent: the confirmation turns it into a site (OnPlacedByClick); a refusal came as a notice.
            if (Time.GetTicksMsec() - e.SentAt > 6000)
            {
                _autoQueue.Remove(e);
                ShowPendingGhosts();
            }
            return;
        }
        if (def == null || p.IsGathering || p.PickupTarget != null || p.IsDrinking || p.IsHeroWorking || p.IsBuilding || p.UseTarget != null)
        {
            CancelAutoBuild(); // another order meanwhile
            return;
        }
        var f = pp.Footprint;
        bool inside = p.StandsIn(def, f, pp.Level) || e.Aside && p.HasTarget && f.DistanceTo(p.WorldX, p.WorldZ) < StandRules.Clear; // 0.40: he walks out first
        if (PlacementWalk.Arrived(f, p.WorldX, p.WorldZ) && !inside)
        {
            if (p.HasTarget) p.ClearTarget();
            string problem = _hud.Build.PlaceDeferred(pp);
            if (problem != null)
            {
                _hud.Feed.Message($"{def.Name}: {problem}", true);
                _autoQueue.Remove(e);
            }
            else
            {
                e.SentAt = Math.Max(1, Time.GetTicksMsec());
                DeferredPlaced++;
            }
            ShowPendingGhosts();
            return;
        }
        if (!e.Walking)
        {
            (e.WalkX, e.WalkZ) = PlacementWalk.ApproachPoint(f, p.WorldX, p.WorldZ);
            if (inside && p.SpotBeside(new[] { f }) is { } spot) (e.WalkX, e.WalkZ, e.Aside) = (spot.X, spot.Z, true); // 0.40
            p.WalkTo(e.WalkX, e.WalkZ, -1, true);
            e.Walking = true;
            return;
        }
        // On the way: WASD, a click elsewhere or a walk that found no way ends the queue.
        if (!p.HasTarget || !Near(p.TargetX, p.TargetZ, e.WalkX, e.WalkZ)) CancelAutoBuild();
    }
}
