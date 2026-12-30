using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks;

// 0.52.1 tour step "fence52": the hero builds a long stepped fence. He walks about its length and changes the side at most once,
// round its near end; before, the spot he walked to could lie in the piece just finished, and he ran round the whole fence and back.
public partial class Main
{
    async Task TourFence52(string dir)
    {
        var p = _world.Player;
        double x0 = p.WorldX, z0 = p.WorldZ;
        var made = new List<long>();
        try
        {
            var spot = OpenSpot49(40) ?? (x0, z0);
            foreach (int side in new[] { 1, -1 })
            {
                int fx = (int)Math.Floor(spot.X) - 8, fz = (int)Math.Floor(spot.Z);
                var line = Enumerable.Range(0, 20).Select(i => (X: fx + i, Z: fz + i / 5)).ToList();
                _world.TeleportPlayer(fx - 1, fz + 0.5 + side * 2);
                await Wait(0.5);
                CancelAutoBuild();
                var ids = line.Select(c => _authority.Buildings.Add(new Building { Def = "building.wattle_fence", X = c.X, Z = c.Z, Team = VillageRules.LocalTeam, Construction = 0f }).Id).ToList();
                made.AddRange(ids);
                foreach (long id in ids) _autoQueue.Add(new AutoEntry { Site = id });
                double walked = 0, lx = p.WorldX, lz = p.WorldZ;
                int crossed = 0, now = side;
                bool done = await WaitFor(() =>
                {
                    walked += Dist(p.WorldX, p.WorldZ, lx, lz);
                    (lx, lz) = (p.WorldX, p.WorldZ);
                    int i = Math.Clamp((int)Math.Floor(lx) - fx, 0, line.Count - 1);
                    double off = lz - line[i].Z - 0.5;
                    if (Math.Abs(off) > 0.6 && Math.Sign(off) != now) (now, crossed) = (Math.Sign(off), crossed + 1);
                    return ids.All(id => _session.Buildings.Get(id) is { Construction: null });
                }, 120);
                await Shot(dir, side > 0 ? "fence52_south" : "fence52_north");
                GD.Print(FormattableString.Invariant($"[auto] fence52: side {side}: built {done} ({ids.Count(id => _session.Buildings.Get(id)?.Construction == null)} of {ids.Count}), walked {walked:0.0} m, changed the side {crossed} times ok={done && walked < 32 && crossed <= 1}"));
                CancelAutoBuild();
                StopHeroBuild();
                foreach (long id in ids) _authority.Buildings.Remove(id);
                await Wait(0.5);
            }
        }
        finally
        {
            CancelAutoBuild();
            foreach (long id in made) _authority.Buildings.Remove(id);
            _world.TeleportPlayer(x0, z0);
        }
    }
}
