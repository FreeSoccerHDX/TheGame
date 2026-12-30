using System;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.49 "Zeig mir": a click on a task of the list (or its button) brings the player to the place where it is done – the build
// menu with the building chosen, the town centre on the right tab, the research with the card, or the camera on the building.
public partial class Main
{
    /// <summary>What the last "Zeig mir" did (tests).</summary>
    internal string LastTaskWay { get; private set; } = "";

    void ShowTaskWay(string id)
    {
        if (_state != State.Playing || _session == null || OnboardDatabase.Tasks.FirstOrDefault(t => t.Id == id) is not { } task) return;
        AudioManager.Play(Sfx.UiClick);
        LastTaskWay = TaskWay(task);
        GD.Print($"[onboard] show {id}: {LastTaskWay}");
    }

    string TaskWay(OnboardTaskDef task)
    {
        switch (task.Kind)
        {
            case OnboardRules.Workers: return ShowTownCentre(VillageWindow.TabVillage);
            case OnboardRules.Jobs: return ShowTownCentre(VillageWindow.TabWork);
            case OnboardRules.Stock when task.After == null && !task.Backpack && task.FromAge == 0: return ShowTownCentre(VillageWindow.TabStock);
            case OnboardRules.Stock: return ShowProducer(task);
            case OnboardRules.Gather: return ShowFreeWorker() ?? ShowTownCentre(VillageWindow.TabVillage);
            case OnboardRules.Build: return ShowBuildCard(task.Keys.FirstOrDefault());
            case OnboardRules.Work: return ShowWorkplace(task.Keys.FirstOrDefault());
            case OnboardRules.Level: return ShowResearch(TechRules.WorkerTech(task.Amount)?.Id);
            case OnboardRules.Tech: return ShowResearch(task.Keys.FirstOrDefault(k => _session.Tech?.Of(VillageRules.LocalTeam)?.Has(k) != true));
            case OnboardRules.Age: return ShowResearch(TechDatabase.Ages.Count > task.Amount ? TechDatabase.Ages[task.Amount].Id : null);
            case OnboardRules.Soldiers: return OpenOwn("building.barracks") ?? ShowBuildCard("building.barracks");
            case OnboardRules.Wonder: return OpenOwn(WonderRules.Wonder) ?? ShowBuildCard(WonderRules.Wonder);
            default: return "";
        }
    }

    Building OwnBuilding(string def, bool finished = true) =>
        _session.Buildings?.All.Where(b => b.Def == def && b.Team == VillageRules.LocalTeam && (!finished || b.Construction == null))
            .OrderBy(b => _world?.Player is { } p ? b.GetFootprint().DistanceTo(p.WorldX, p.WorldZ) : 0).FirstOrDefault();

    /// <summary>The window of the own building: at once next to it, else the hero walks there and it opens on arrival; null = there is none.</summary>
    string OpenOwn(string def)
    {
        if (OwnBuilding(def) is not { } b) return null;
        CloseForWay();
        var building = BuildingDatabase.Get(def);
        if (building != null && !InOpenReach(b, building) && !MayUseRemotely(b)) _hud.Feed.Message($"Dein Held geht zum Gebäude: {building.Name}", false);
        if (!OpenClickedBuilding(b)) HeroAtBuilding(b, BuildingDatabase.Get(def)); // 0.52.1: before, the window opened from afar and closed at once
        return "open " + def;
    }

    string ShowTownCentre(string tab)
    {
        if (OwnBuilding(VillageRules.TownCenter) is not { } b) return ShowBuildCard(VillageRules.TownCenter);
        GameSettings.Current.TownCentreTab = tab; // the window opens on it
        if (VillageWindow.Find(_hud) is { IsOpen: true } w && w.BuildingId == b.Id) w.ShowTab(tab);
        else
        {
            CloseForWay();
            OpenVillage(b.Id, look: true); // 0.52.1: from afar only a look, it can be changed as soon as the hero stands there
        }
        return "town centre " + tab;
    }

    string ShowBuildCard(string def)
    {
        if (def == null || _hud.Build == null) return "";
        CloseForWay();
        if (!_hud.Build.IsOpen) _hud.Build.Open();
        _hud.Build.Select(def);
        return "build " + def;
    }

    string ShowResearch(string id)
    {
        if (id == null) return "";
        string at = TechDatabase.Get(id)?.Building ?? VillageRules.TownCenter;
        if (OwnBuilding(at) is not { } b) return ShowBuildCard(at);
        CloseForWay();
        var w = ResearchWindow.Ensure(_hud, _session);
        w.OpenFor(at, b.Id);
        w.ShowEntry(id);
        return $"research {id} in {at}";
    }

    /// <summary>A worker without work is selected and the camera looks at him; null = no worker there.</summary>
    string ShowFreeWorker()
    {
        if (_world?.Units == null || _world.Player is not { } p) return null;
        double Far(Unit u) => Math.Abs(u.X - p.WorldX) + Math.Abs(u.Z - p.WorldZ);
        var u = _session.Units.All.Where(u => u.Team == VillageRules.LocalTeam && !MilitaryRules.IsSoldier(u))
            .OrderBy(u => u.Order == UnitOrder.Idle ? 0 : 1).ThenBy(Far).FirstOrDefault();
        if (u == null) return null;
        CloseForWay();
        _world.Units.Select(new[] { u.Id });
        JumpToWarning(new WarningEntry { X = u.X, Z = u.Z, Unit = u.Id });
        return "worker";
    }

    /// <summary>The camera shows the workplace, a free worker is selected for the right click on it.</summary>
    string ShowWorkplace(string def)
    {
        if (OwnBuilding(def) is not { } b) return ShowBuildCard(def);
        ShowFreeWorker();
        var f = b.GetFootprint();
        JumpToWarning(new WarningEntry { X = f.CenterX, Z = f.CenterZ });
        return "workplace " + def;
    }

    /// <summary>Goods to make: the window of the building that makes them, or its card in the build menu; wood: the forest is everywhere, a worker helps.</summary>
    string ShowProducer(OnboardTaskDef task)
    {
        string maker = task.Keys.FirstOrDefault() switch
        {
            VillageRules.Food => FoodRules.Gatherer,
            "item.iron_bar" => "building.smelter",
            "item.gear" => "building.mechanics_workshop",
            "item.steel" => "building.blast_furnace",
            _ => null,
        };
        if (maker == null) return ShowFreeWorker() ?? ShowTownCentre(VillageWindow.TabVillage);
        return OpenOwn(maker) ?? ShowBuildCard(maker);
    }

    void CloseForWay()
    {
        VillageWindow.Find(_hud)?.Close();
        ResearchWindow.Find(_hud)?.Close();
        _hud.Storage.Close();
        _hud.Crafting.Close();
        if (_hud.Inventory.IsOpen) _hud.Inventory.Close();
    }
}
