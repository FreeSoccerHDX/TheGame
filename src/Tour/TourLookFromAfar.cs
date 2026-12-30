using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.52.1 (part of the step "start49"): "Zeig mir" while the hero is far from the town centre. The windows stay open and only
// show: a click on a priority or on "Erforschen" changes nothing. Next to the town centre the same window works.
public partial class Main
{
    /// <summary>"2 Soldaten ausbilden": the hero walks to a barracks out of reach, its window opens there and stays.</summary>
    async Task ShowSoldiers()
    {
        var p = _world.Player;
        double x0 = p.WorldX, z0 = p.WorldZ;
        var limit = RemoteView.NoReachLimit;
        var b = _authority.Buildings.Add(new Building { Def = MilitaryRules.Barracks, X = (int)x0 + 14, Z = (int)z0 - 12, Team = VillageRules.LocalTeam });
        bool walks = false, opened = false, stays = false;
        try
        {
            RemoteView.NoReachLimit = () => false;
            await WaitFor(() => OwnBuilding(MilitaryRules.Barracks) != null, 3);
            ShowTaskWay("defence");
            await Wait(0.5);
            walks = TroopWindow.Find(_hud)?.IsOpen != true;
            opened = await WaitFor(() => TroopWindow.Find(_hud)?.IsOpen == true, 25);
            await Wait(1.5);
            stays = TroopWindow.Find(_hud)?.IsOpen == true;
            TroopWindow.Find(_hud)?.Close();
        }
        finally
        {
            RemoteView.NoReachLimit = limit;
            _authority.Buildings.Remove(b.Id);
            _world.TeleportPlayer(x0, z0);
        }
        GD.Print($"[auto] start49: show me soldiers: walks first {walks}, barracks window opens {opened}, stays {stays} ok={walks && opened && stays}");
    }

    async Task LookFromAfar(string dir, Building centre)
    {
        await ShowSoldiers();
        var p = _world.Player;
        var f = centre.GetFootprint();
        double x0 = p.WorldX, z0 = p.WorldZ;
        int team = VillageRules.LocalTeam;
        var limit = RemoteView.NoReachLimit;
        var rules = _authority.Village.RulesOf(team)?.Clone();
        bool stays = false, look = false, kept = false, research = false, near = false, changed = false;
        try
        {
            RemoteView.NoReachLimit = () => false;
            ResearchWindow.IgnoreReach = false;
            VillageWindow.Find(_hud)?.Close();
            _world.TeleportPlayer(f.CenterX + 45, f.CenterZ);
            await Wait(0.5);
            ShowTaskWay("jobs");
            await Wait(1.2); // before: closed after a quarter of a second
            var w = VillageWindow.Find(_hud);
            stays = w is { IsOpen: true } && w.BuildingId == centre.Id;
            look = stays && w.LookOnly && w.FarText == RemoteView.TextFar;
            int Priority() => JobRules.Priority(_authority.Village.JobsOf(team), JobCategory.Wood);
            int before = Priority();
            if (stays) Click(w.Jobs.OptionRect(JobCategory.Wood, before == 1 ? 2 : 1).GetCenter());
            await Wait(0.5);
            kept = Priority() == before;
            await Shot(dir, "start49_ansehen");

            ShowTaskWay("age");
            await Wait(0.5);
            var r = ResearchWindow.Find(_hud);
            string age = TechDatabase.Ages[1].Id;
            research = r is { IsOpen: true, LookOnly: true } && r.ButtonOff(age);
            await Shot(dir, "start49_forschung_ansehen");
            r?.Close();

            ShowTaskWay("jobs");
            await Frames(3);
            _world.TeleportPlayer(f.CenterX, f.Z0 - 2);
            near = await WaitFor(() => w is { IsOpen: true, LookOnly: false, OutOfReach: false }, 3);
            if (near) Click(w.Jobs.OptionRect(JobCategory.Wood, before == 1 ? 2 : 1).GetCenter());
            changed = near && await WaitFor(() => Priority() != before, 3);
            if (near) Click(w.Jobs.OptionRect(JobCategory.Wood, before).GetCenter());
            await Wait(0.3);
            w?.Close();
        }
        finally
        {
            RemoteView.NoReachLimit = limit;
            ResearchWindow.IgnoreReach = AutomatedRun;
            if (rules != null) _authority.Village.SetRules(team, rules);
            _world.TeleportPlayer(x0, z0);
        }
        GD.Print($"[auto] start49: from afar: window stays {stays}, look only {look}, priority kept {kept}, research look only {research}; next to it {near}, priority changes {changed} ok={stays && look && kept && research && near && changed}");
    }
}
