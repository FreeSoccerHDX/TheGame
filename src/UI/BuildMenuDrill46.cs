using System;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

// 0.46: the preview of the Bohrturm says what lies at the spot and how fast it comes up, or why it may not stand there
// (DrillRules.Site, the same rules as the authority's GameAuthority.DrillSiteAt; the explored area comes with OreSeenEvent).
public partial class BuildMenu
{
    (BuildingDef Def, int X, int Z, int Rot, int Seen, int Gold, int Ground, long Build, bool Survey, bool GoldTech) _drillKey;
    DrillSite _drillSite;

    double DrillModifier(string key) => _session?.Tech?.Modifier(VillageRules.LocalTeam, key) ?? 0;

    DrillSite DrillSiteOf(BuildingDef def, int x, int z, int rotation)
    {
        bool survey = DrillModifier(DrillRules.KeySurvey) > 0, goldTech = DrillModifier(DrillRules.KeyGold) > 0;
        var (ground, build) = Cache.Revision;
        var key = (def, x, z, rotation, OreMapWatch45.Seen.Count, OreMapWatch45.Known.Count, ground, build, survey, goldTech);
        if (key == _drillKey) return _drillSite; // asked several times a frame
        var f = Footprint.Of(def, x, z, rotation);
        _drillSite = DrillRules.Site(_session.Changes?.Seed ?? 0, f, Cache.Ground, OreMapWatch45.IsSeen(f.CenterX, f.CenterZ), OreMapWatch45.Known, survey, goldTech);
        _drillKey = key;
        return _drillSite;
    }

    /// <summary>Why a drill may not stand there (null = it may, or it is no drill).</summary>
    string DrillProblem(BuildingDef def, int x, int z, int rotation) => DrillRules.IsDrill(def) && Cache != null ? DrillSiteOf(def, x, z, rotation).Problem : null;

    /// <summary>"Eisenerz (reich) · etwa 2,4 je Minute" for the selected drill at the current cell; null = another building or no place for it.</summary>
    public string DrillHere()
    {
        if (!_hasCell || !DrillRules.IsDrill(_selected) || Cache == null || _session == null) return null;
        var site = DrillSiteOf(_selected, _cellX, _cellZ, _rotation);
        if (site.Problem != null) return null;
        double rate = DrillRules.PerMinute(_selected.Mine, site.Kind, site.Richness) * _selected.WorkerSlots
            * TechRules.Factor(DrillModifier(DrillRules.KeySpeed)) * TechRules.Factor(DrillModifier(TechRules.KeyGather) + DrillModifier(TechRules.KeyGather + ".rock"));
        return DrillRules.SiteText(site.Kind, site.Richness, rate);
    }
}
