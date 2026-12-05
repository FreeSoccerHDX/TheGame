using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.World;

namespace ModularSandbox;

// Automated tour (--shots): 0.16 grounding of buildings (contact shadows, moon shadows, SSAO, tight
// shadow biases). Needs the village steps first (town centre with buildings around it).
public partial class Main
{
    /// <summary>
    /// Strategy camera over the town centre at 10:00 and 23:30, each once with the 0.15 look (no contact
    /// shadows, no moon shadows, no SSAO) and once with the new one: screenshots grounding_*_before/after
    /// and the frame rate of each. Checks that placed buildings have a contact shadow and the build
    /// preview has none. Restores 10:00 with clear sky.
    /// </summary>
    async Task TourGrounding(string dir)
    {
        var view = _world?.Buildings;
        var p = _world?.Player;
        var tc = _session?.Buildings.All.Where(b => b.Def == VillageRules.TownCenter && b.Construction == null)
            .OrderBy(b => p == null ? 0 : b.GetFootprint().DistanceTo(p.WorldX, p.WorldZ)).FirstOrDefault();
        if (view == null || p == null || tc == null || _dayNight == null)
        {
            GD.Print("[auto] grounding: no town centre ok=False");
            return;
        }
        var f = tc.GetFootprint();
        int shadows = _session.Buildings.All.Count(b => view.HasGroundShadow(b.Id));
        GD.Print(Inv($"[auto] grounding: town centre #{tc.Id} contact shadow {view.HasGroundShadow(tc.Id)}, {shadows} of {view.Count} buildings ok={view.HasGroundShadow(tc.Id)}"));

        var def = BuildingDatabase.Get(VillageRules.TownCenter);
        view.ShowGhost(def, f.X0, f.Z1 + 8, 0, true);
        await Frames(2);
        bool ghostShadow = view.GhostHasGroundShadow;
        view.HideGhost();
        GD.Print($"[auto] grounding: build preview without contact shadow ok={!ghostShadow}");

        _world.TeleportPlayer(f.CenterX + 2.5, f.Z1 + 3.5);
        _world.Rig.ZoomTo(95f, 52f);
        _world.Rig.SnapToTarget();
        await Wait(1.5);

        async Task<double> Look(string name, double hour, bool legacy)
        {
            _dayNight.LegacyLook = legacy;
            BuildingView.GroundShadowStrength = legacy ? 0f : BuildingView.GroundShadowAlpha;
            SetTourTime(hour);
            await Wait(0.8);
            ulong f0 = Engine.GetProcessFrames(), t0 = Time.GetTicksUsec();
            await Wait(2.0);
            double fps = (Engine.GetProcessFrames() - f0) / ((Time.GetTicksUsec() - t0) / 1e6);
            GD.Print(Inv($"[auto] grounding {name}: {fps:0.0} FPS ({(legacy ? "0.15 look" : "0.16 look")})"));
            await Shot(dir, "grounding_" + name);
            return fps;
        }

        double dayBefore = await Look("day_before", 10.0, true);
        double dayAfter = await Look("day_after", 10.0, false);
        double nightBefore = await Look("night_before", 23.5, true);
        double nightAfter = await Look("night_after", 23.5, false);
        bool moonShadow = _dayNight.GetNodeOrNull<DirectionalLight3D>("Moon") is { Visible: true, ShadowEnabled: true };
        var env = GetNodeOrNull<WorldEnvironment>("Environment")?.Environment;
        GD.Print(Inv($"[auto] grounding: night moon casts shadows {moonShadow}, SSAO {env?.SsaoEnabled} ok={moonShadow && env?.SsaoEnabled == true}"));
        GD.Print(Inv($"[auto] grounding: FPS day {dayBefore:0} -> {dayAfter:0}, night {nightBefore:0} -> {nightAfter:0}"));

        // Closer strategy view (contact shadows at the walls).
        _world.Rig.ZoomTo(50f, 50f);
        _world.Rig.SnapToTarget();
        await Look("mid_day_before", 10.0, true);
        await Look("mid_day_after", 10.0, false);
        await Look("mid_night_before", 23.5, true);
        await Look("mid_night_after", 23.5, false);
        _dayNight.LegacyLook = false;
        BuildingView.GroundShadowStrength = BuildingView.GroundShadowAlpha;
        SetTourTime(10.0);
        _world.Rig.ZoomTo(30f, 50f);
    }
}
