using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.49 room for the steps of tools/mp_test.ps1: all steps of role "a" share one world and stood one after the other around the
// same start place. After a few of them the village was full ("no room", "buildings missing") or the hero stood at a coast.
// A step that builds goes to free ground of its own first and comes back at its end.
public partial class Main
{
    /// <summary>
    /// Centre of free ground for an MP step around (x, z), searched in rings from <paramref name="minR"/> up to <paramref name="maxR"/> m: within
    /// ±<paramref name="half"/> m no building, no water, no cave mouth, no settlement and no big height difference, and a
    /// storehouse fits on at least 3 of 4 grid points (trees and rocks take the rest). Null = none.
    /// Heights and nodes come from the seed, so ground the client never saw counts too.
    /// </summary>
    async Task<(double X, double Z)?> MpFindRoom49(double x, double z, int half, double maxR, double minR = 0)
    {
        var gen = _world.Generator;
        var lookup = new ResourceFieldLookup(_world.Resources);
        var probe = BuildingDatabase.Get(VillageRules.Storehouse);
        for (double r = minR; r <= maxR && InGame; r += 8)
        {
            int n = r == 0 ? 1 : Math.Max(8, (int)(2 * Math.PI * r / 8));
            for (int i = 0; i < n; i++)
            {
                double a = 2 * Math.PI * i / n;
                int cx = (int)Math.Floor(x + r * Math.Cos(a)), cz = (int)Math.Floor(z + r * Math.Sin(a));
                if (RoomAt(cx, cz)) return (cx + 0.5, cz + 0.5);
            }
            await Frames(1);
        }
        return null;

        bool RoomAt(int cx, int cz)
        {
            if (!gen.InBounds(cx - half - 8, cz - half - 8) || !gen.InBounds(cx + half + 8, cz + half + 8)) return false;
            float lo = float.MaxValue, hi = float.MinValue;
            for (int dz = -half; dz <= half; dz += 4)
            for (int dx = -half; dx <= half; dx += 4)
            {
                float h = gen.Height(cx + dx, cz + dz);
                if (h <= GameAuthority.WaterLevel + BuildRules.LandMargin) return false;
                lo = Math.Min(lo, h);
                hi = Math.Max(hi, h);
            }
            if (hi - lo > 6) return false;
            var area = new Footprint(cx - half, cz - half, 2 * half, 2 * half);
            if (_session.Buildings.All.Any(b => b.GetFootprint().Overlaps(area))) return false;
            if (gen.Caves != null && gen.Caves.BlocksMouth(area.X0, area.Z0, area.X1, area.Z1)) return false;
            if (gen.Factions?.Touching(area, _ => true) != null) return false;
            int points = 0, free = 0;
            for (int dz = -half; dz <= half - probe.SizeZ; dz += 4)
            for (int dx = -half; dx <= half - probe.SizeX; dx += 4)
            {
                points++;
                if (GameAuthority.PlacementProblem(probe, cx + dx, cz + dz, 0, (gx, gz) => gen.Height(gx, gz), lookup, _session.Changes, _session.Buildings) == null) free++;
            }
            return free * 4 >= points * 3;
        }
    }

    /// <summary>
    /// The hero goes to free ground for this step (the server teleports, <see cref="MpFindRoom49"/>). Returns where he stood, for
    /// <see cref="MpTeleportBack46"/> at the step's end. Prints "[mp] room: …"; without room he stays and the step says what is missing.
    /// </summary>
    async Task<(double X, double Z)> MpGoToRoom49(string step, int half = 14, double maxR = 320, double minR = 0)
    {
        var p = _world.Player;
        var home = (X: p.WorldX, Z: p.WorldZ);
        var found = await MpFindRoom49(home.X, home.Z, half, maxR, minR);
        if (!InGame) return home;
        if (found is not { } at)
        {
            GD.Print(Inv($"[mp] room: {step}: no free ground of ±{half} m within {maxR:0} m of ({home.X:0}, {home.Z:0})"));
            return home;
        }
        _session.Actions.Send(new DebugInterestCommand("teleport", at.X, at.Z));
        bool there = await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, at.X, at.Z) < 4, 10);
        await Wait(1.5); // terrain, nodes and units of the new place
        if (InGame) GD.Print(Inv($"[mp] room: {step}: hero from ({home.X:0}, {home.Z:0}) to ({at.X:0}, {at.Z:0}), arrived {there}"));
        return home;
    }

    /// <summary>Runs an MP step on free ground of its own (<see cref="MpGoToRoom49"/>) and brings the hero back, however the step ends.</summary>
    async Task MpInRoom49(string step, int half, Func<Task> body, double minR = 0)
    {
        var home = await MpGoToRoom49(step, half, minR: minR);
        try
        {
            if (InGame) await body();
        }
        finally
        {
            await MpTeleportBack46(home.X, home.Z);
        }
    }
}
