using System;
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

    /// <summary>0.52.1: age index of a team (set by Main); the town centre has a model for every age.</summary>
    public Func<int, int> AgeOf;

    int LookOf(Building b, BuildingDef def) => LevelLooks.Of(b, def, b == null ? 0 : AgeOf?.Invoke(b.Team) ?? 0);

    /// <summary>0.52.1: a team reached another age: its town centres change their look.</summary>
    public void RefreshAge(int team)
    {
        if (_store == null) return;
        foreach (var b in _store.All)
            if (b.Team == team && NodeOf(b.Id) is { } node && StoreRules.IsTownCentre(BuildingDatabase.Get(b.Def))) UpdateSiteModel(b, node);
    }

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
                if (ModelStore.Copyable(m)) StaticBatch.BakeCopied(m);
                else StaticBatch.Bake(m);
                return m;
            });
            house.SetMeta(HouseTierMeta, tier);
            return house;
        }
        int look = b?.Construction == null ? LookOf(b, def) : 0; // 0.52.1
        bool leveled = look > 0 && !DrillRules.IsDrill(def) && !WonderRules.Is(def);
        if (leveled && !MineRules.IsMine(def) && !ModelStore.NeedsOwn(def))
        {
            var copyOfLevel = CopyOf($"level:{def.Id}:{look}", () =>
            {
                var m = CreateModel(def, look);
                if (ModelStore.Copyable(m)) StaticBatch.BakeCopied(m);
                else StaticBatch.Bake(m);
                return m;
            });
            copyOfLevel.SetMeta(HouseTierMeta, look);
            return copyOfLevel;
        }
        if (b != null && b.Construction == null && !leveled && ModelStore.Copy(def) is { } copy) return copy; // 0.49 (ModelStore49.cs)
        bool drill = (DrillRules.IsDrill(def) || WonderRules.Is(def)) && b != null; // 0.46: a look per level too; not a copy: its moving parts are a script
        var model = b?.Construction != null ? VillageModels.Site(def, VillageRules.Progress(b, def)) : CreateModel(def, look);
        // 0.48: buildings of one type share the baked meshes. Mines are fitted to their cliff, a mod may swap a model: these keep their own.
        bool same = def != null && b?.Construction == null && !MineRules.IsMine(def);
        StaticBatch.Bake(model, same ? $"{def.Id}:{look}" : null); // 0.31: the plain parts as one mesh per look (StaticBatch.cs)
        if (drill || look > 0) model.SetMeta(HouseTierMeta, look);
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
            && (isSite || (int)model.GetMeta(HouseTierMeta, 0) == LookOf(b, def))) return; // 0.45: a new house level
        if (model != null)
        {
            node.RemoveChild(model);
            model.QueueFree();
        }
        node.AddChild(CreateModelFor(b, def));
    }
}
