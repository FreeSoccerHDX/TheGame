using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// Research and ages in the game flow (0.12, roadmap stage 37): sets up the authority's research part
// when a world opens (state from entities/tech.json, which buildings the age/tech requirements gate),
// creates the research window (T, "Forschung" in the town centre window), greys locked buildings in the
// build menu, shows the current age in the resource bar and announces a new age.
public partial class Main
{
    TechStore _techWatched;
    string _shownAge;
    HashSet<string> _shownResearched = new();

    /// <summary>0.15: age advances run this much faster in the tours and MP tests (GameAuthority.AgeTimeScale).</summary>
    const double TestAgeTimeScale = 12.0;

    /// <summary>Tours and MP tests gate only the "Dorf" buildings (the older checks place workbenches, furnaces, …).</summary>
    bool TechTestGating => !_tourRealGating && (_args.Has("bench-perf40") || _args.Has("bench-city") || _args.Has("bench-firstuse") || _args.Has("bench-buildclick") || _args.Has("shots") || _args.Has("mp-test") || _args.Has("village-sites-only"));
    /// <summary>0.45: a tour step wants the gating of a real game for every building.</summary>
    bool _tourRealGating;

    /// <summary>Authority side (single player, host, dedicated server; called by InitVillage): research state and gating.</summary>
    void InitTech(GameAuthority authority, WorldSession session, bool testGating)
    {
        session.Tech ??= new TechStore();
        authority.Tech = session.Tech;
        authority.TechGating = testGating ? def => VillageRules.TestVillageBuilding(def) : _ => true; // 0.36: barracks moved to "Verteidigung", tests keep gating it
        authority.AgeTimeScale = testGating ? TestAgeTimeScale : 1.0; // 0.15: 5-minute ages take 25 s in the tours and MP tests
        authority.ResearchRefused -= OnResearchRefused; // 0.31: wrong research building (server log, tools/mp_test.ps1)
        authority.ResearchRefused += OnResearchRefused;
        InitResearchPerks(authority); // 0.34 (MainResearchPerks.cs)
        GD.Print($"[tech] {TechText(session.Tech)}; {TechDatabase.All.Count} techs, {TechDatabase.Ages.Count} ages; gating "
            + (testGating ? "village buildings only (test)" : "all buildings"));
    }

    static void OnResearchRefused(int netId, string id, string reason) => GD.Print($"[tech] #{netId} refused research {id}: {reason}");

    /// <summary>"team=1 age=age.village researched=tech.baskets queue=0 school=open" (logs, tools/mp_test.ps1).</summary>
    static string TechText(TechStore store, int team = VillageRules.DefaultTeam)
    {
        var t = store?.Of(team) ?? new TechTeamData();
        string school = TechRules.BuildingLock(BuildingDatabase.Get("building.school"), t) == null ? "open" : "locked";
        return $"team={team} age={TechRules.CurrentAge(t)?.Id ?? "-"} researched={(t.Researched.Count == 0 ? "-" : string.Join(",", t.Researched))} queue={t.Queue.Count} school={school} storage={store?.Modifier(team, StoreRules.KeyLevels) ?? 0:0}"; // 0.15: storage bonus (MpResearch); 0.36: unlocked store levels
    }

    /// <summary>The lock of a building for the local team as the build menu shows it (same filter as the authority's TechGating).</summary>
    string LocalBuildingLock(BuildingDef def)
    {
        if (def == null || _session?.Tech == null) return null;
        if (TechTestGating && !VillageRules.TestVillageBuilding(def)) return null;
        return TechRules.BuildingLock(def, _session.Tech.Of(VillageRules.LocalTeam));
    }

    /// <summary>A game started (BindVillage): research window, build menu locks, age display follow the session.</summary>
    void BindTech()
    {
        var w = ResearchWindow.Ensure(_hud, _session);
        w.Close();
        ResearchWindow.IgnoreReach = AutomatedRun;
        w.CanToggle = () => _state == State.Playing && _session != null && !_overlay.IsOpen;
        _hud.Build.LockOf = LocalBuildingLock;
        _hud.Build.AuthorityGround = _authority?.GroundAt == null ? null : _authority.GridGround;
        _hud.Build.AuthorityNodes = _authority?.Nodes; // 0.40: the preview warms the node cache the placement then uses
        BindResearchPerks(); // 0.34 Wetterkunde, Gedankenlenkung (MainResearchPerks.cs)
        // 0.15: a running age advance big below the resource bar (drawn below the bar's "Mehr" list).
        var banner = AgeProgressBanner.Ensure(_hud, _session, () => _hud.Resources.PanelRect);
        _hud.MoveChild(banner, _hud.Resources.GetIndex());
        if (_techWatched != null) _techWatched.Changed -= OnTechChanged;
        _techWatched = _session?.Tech;
        if (_techWatched != null) _techWatched.Changed += OnTechChanged;
        if (_world?.Buildings is { } view)
        {
            view.AgeOf = team => TechRules.AgeIndex(_session?.Tech?.Of(team));
            foreach (int team in (_session?.Buildings?.All.Select(b => b.Team).Distinct() ?? []).ToList()) view.RefreshAge(team);
        }
        var t = _session?.Tech?.Of(VillageRules.LocalTeam);
        _shownAge = TechRules.CurrentAge(t)?.Id;
        _shownResearched = new HashSet<string>(t?.Researched ?? new List<string>());
        UpdateAgeDisplay();
    }

    void UpdateAgeDisplay()
    {
        var t = _session?.Tech?.Of(VillageRules.LocalTeam);
        var age = TechRules.CurrentAge(t);
        var next = TechRules.NextAge(t);
        _hud.Resources.SetAge(age?.Name ?? "", age == null ? null
            : $"Zeitalter: {age.Name}" + (next != null ? $"\nNächstes: {next.Name} (Forschung im Dorfzentrum)" : ""));
    }

    void OnTechChanged(int team)
    {
        _world?.Buildings?.RefreshAge(team); // 0.52.1: a town centre for every age
        if (team != VillageRules.LocalTeam || _session?.Tech == null) return;
        var t = _session.Tech.Of(team);
        var age = TechRules.CurrentAge(t);
        bool up = false;
        if (age != null && age.Id != _shownAge)
        {
            up = TechDatabase.AgeIndex(age.Id) > TechDatabase.AgeIndex(_shownAge);
            _shownAge = age.Id;
            if (up)
            {
                AgeAnnouncement.ShowAge(_hud, age);
                AudioManager.Play(Sfx.AgeFanfare); // 0.49
                GD.Print($"[tech] new age {age.Id}: {TechText(_session.Tech)}");
            }
        }
        bool news = false;
        foreach (var id in t.Researched.Where(id => !_shownResearched.Contains(id)).ToList())
        {
            _shownResearched.Add(id);
            _hud.Feed.Message($"Erforscht: {TechRules.NameOf(id)}");
            news = true;
        }
        if (news && !up) AudioManager.Play(Sfx.ResearchDone); // 0.49: once, and not into the fanfare
        UpdateAgeDisplay();
    }
}
