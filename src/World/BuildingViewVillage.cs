using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// Construction sites in the building view (0.11): a building with Construction set shows the
// scaffold of VillageModels.Site, whose body grows with the progress; when the site is finished the
// scaffold is replaced by the building's real model.
public partial class BuildingView
{
    static readonly string[] ModelNames = { "Model", "Fallback", VillageModels.SiteName };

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
        var model = b?.Construction != null ? VillageModels.Site(def, VillageRules.Progress(b, def)) : CreateModel(def);
        StaticBatch.Bake(model); // 0.31: the plain parts as one mesh per look (StaticBatch.cs)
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
        if (model != null && isSite == (b.Construction != null)) return;
        if (model != null)
        {
            node.RemoveChild(model);
            model.QueueFree();
        }
        node.AddChild(CreateModelFor(b, def));
    }
}
