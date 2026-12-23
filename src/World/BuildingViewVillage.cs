using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// Construction sites in the building view (0.11): a building with Construction set shows the
// scaffold of VillageModels.Site, whose body grows with the progress; when the site is finished the
// scaffold is replaced by the building's real model.
public partial class BuildingView
{
    static readonly string[] ModelNames = { "Model", "Fallback", VillageModels.SiteName };

    const string HouseTierMeta = "houseTier";

    /// <summary>The site scaffold for a construction site, otherwise the building's model.</summary>
    Node3D CreateModelFor(Building b, BuildingDef def)
    {
        if (b?.Construction != null && (RampRules.IsRamp(def) || WayRules.IsLevelSite(def))) // 0.37: levelling sites too
            return RampView.SiteModel(def, VillageRules.Progress(b, def)); // 0.31: a ramp's dig site (RampView.cs), grows with progress
        if (b?.Construction != null && PierRules.IsPier(def)) return HarbourModels.PierSite(); // 0.40
        if (b?.Construction != null && def != null) // 0.40: every site of a type is a copy of one baked scaffold (building it took 2-6 ms each)
        {
            var site = CopyOf("site:" + def.Id, () => SitePrototype(def));
            VillageModels.SetProgress(site, VillageRules.Progress(b, def));
            return site;
        }
        if (HousingRules.HasLevels(def)) // 0.45: a look per level, copies of one baked model
        {
            int tier = UpgradeRules.Tier(b);
            var house = CopyOf($"house:{def.Id}:{tier}", () =>
            {
                var m = CreateModel(def, tier);
                StaticBatch.Bake(m);
                return m;
            });
            house.SetMeta(HouseTierMeta, tier);
            return house;
        }
        if (b != null && b.Construction == null && ModelStore.Copy(def) is { } copy) return copy; // 0.49 (ModelStore49.cs)
        bool drill = (DrillRules.IsDrill(def) || WonderRules.Is(def)) && b != null; // 0.46: a look per level too; not a copy: its moving parts are a script
        var model = b?.Construction != null ? VillageModels.Site(def, VillageRules.Progress(b, def)) : CreateModel(def, drill ? UpgradeRules.Tier(b) : 0);
        // 0.48: buildings of one type share the baked meshes. Mines are fitted to their cliff, a mod may swap a model: these keep their own.
        bool same = def != null && b?.Construction == null && !MineRules.IsMine(def);
        StaticBatch.Bake(model, same ? $"{def.Id}:{(drill ? UpgradeRules.Tier(b) : 0)}" : null); // 0.31: the plain parts as one mesh per look (StaticBatch.cs)
        if (drill) model.SetMeta(HouseTierMeta, UpgradeRules.Tier(b));
        return model;
    }

    void UpdateSiteModel(Building b, Node3D node)
    {
        Node3D model = null;
        foreach (var name in ModelNames)
            if (node.GetNodeOrNull<Node3D>(name) is { } m && !m.IsQueuedForDeletion())
            {
                model = m;
                break;
            }
        bool isSite = model?.Name == VillageModels.SiteName;
        var def = BuildingDatabase.Get(b.Def);
        if (isSite && b.Construction != null)
        {
            VillageModels.SetProgress(model, VillageRules.Progress(b, def));
            return;
        }
        if (model != null && isSite == (b.Construction != null)
            && (isSite || !HousingRules.HasLevels(def) && !DrillRules.IsDrill(def) && !WonderRules.Is(def) || (int)model.GetMeta(HouseTierMeta, 0) == UpgradeRules.Tier(b))) return; // 0.45: a new house level
        if (model != null)
        {
            node.RemoveChild(model);
            model.QueueFree();
        }
        node.AddChild(CreateModelFor(b, def));
    }
}
