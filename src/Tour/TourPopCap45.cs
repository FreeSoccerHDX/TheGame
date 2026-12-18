using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.45 (agent P) tour step "popcap45": population limit per age (src/Game/Population45.cs). The test modes keep housing
// only; the step turns the limit on, builds houses above the age cap and checks the town centre window's line
// ("Bevölkerung 12 / 40 (Zeitalter)"), then the world option ("Welt"). Prints "[auto] popcap45: … ok=…".
public partial class Main
{
    async Task TourPopCap45(string dir)
    {
        var tc = NearestOwnTownCentre();
        if (tc == null || _authority == null || _session?.Buildings == null)
        {
            GD.Print($"[auto] popcap45: setup (town centre {tc != null}) ok=False");
            return;
        }
        int team = VillageRules.TeamOf(tc);
        int age = TechRules.AgeIndex(_session.Tech?.Of(team));
        int ageCap = AgeRules.PopulationCap(age);
        var placed = new List<long>();
        try
        {
            var tf = tc.GetFootprint();
            int gx = (int)Math.Floor(tf.CenterX), gz = (int)Math.Floor((double)tf.Z0);
            string owner = Gnomeworks.Core.GameSettings.Current.PlayerId;
            for (int i = 0; VillageRules.Capacity(_session.Buildings.All, team) <= ageCap + 5 && i < 80; i++)
                placed.Add(_session.Buildings.Add(new Building { Def = "building.house", X = gx + 70 + (i % 10) * 5, Z = gz + 60 + (i / 10) * 5, Team = team, Owner = owner }).Id);
            int housing = VillageRules.Capacity(_session.Buildings.All, team);
            _authority.SetPopulationCap45(true, PopulationRules.DefaultWorldLimit);

            _world.TeleportPlayer(tf.CenterX, tf.Z0 + tf.D + 1.2);
            await Wait(0.3);
            UseBuildingNow(tc);
            await WaitFor(() => VillageWindow.Find(_hud) is { IsOpen: true }, 5);
            var w = VillageWindow.Find(_hud);
            w?.ShowTab(VillageWindow.TabVillage);
            int workers() => _session.Village.Population(team).Workers;
            string want() => $"Bevölkerung {workers()} / {ageCap} (Zeitalter)";
            bool agesOk = await WaitFor(() => w?.PopulationCapText45 == want(), 10);
            bool sent = _session.Village.Population(team).Capacity == ageCap;
            await Shot(dir, "popcap45_age");
            GD.Print($"[auto] popcap45: housing {housing}, age cap {ageCap}: '{w?.PopulationCapText45}' limit {_session.Village.Population(team).Capacity} ok={agesOk && sent && housing > ageCap}");

            int world = Math.Max(PopulationRules.MinWorldLimit, Math.Min(ageCap - 5, workers() + 2));
            _authority.SetPopulationCap45(true, world);
            string wantWorld = $"Bevölkerung {workers()} / {world} (Welt)";
            bool worldOk = await WaitFor(() => w?.PopulationCapText45 == wantWorld, 10);
            GD.Print($"[auto] popcap45: world option {world}: '{w?.PopulationCapText45}' ok={worldOk}");
        }
        finally
        {
            foreach (long id in placed) _authority.Buildings.Remove(id);
            _authority.SetPopulationCap45(false, PopulationRules.DefaultWorldLimit);
            VillageWindow.Find(_hud)?.Close();
            _hud.Inventory.Close();
        }
    }
}
