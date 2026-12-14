using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using static System.FormattableString;

namespace Gnomeworks;

// Tour step "facing": workers look at what they work on (GameAuthority.Units.cs, UnitView.Smooth).
public partial class Main
{
    /// <summary>Degrees between where a unit's figure looks and the nearest point of a footprint, seen from the figure.</summary>
    double ShownOff(Unit u, Footprint f)
    {
        var (x, z) = _world.Units.ShownPosition(u.Id) ?? (u.X, u.Z);
        double want = Math.Atan2(-(f.CenterX - x), -(f.CenterZ - z));
        return Math.Abs(Mathf.RadToDeg(Mathf.AngleDifference(_world.Units.ShownFacing(u.Id), (float)want)));
    }

    async Task TourFacing(string dir)
    {
        var p = _world?.Player;
        if (p == null || _authority == null)
        {
            GD.Print("[auto] facing: setup ok=False");
            return;
        }
        double hx = p.WorldX, hz = p.WorldZ;
        const int team = VillageRules.DefaultTeam;
        var units = new List<long>();
        var sites = new List<long>();
        _authority.ClearEnemies();
        try
        {
            foreach (var item in new[] { "item.wood", "item.stone" }) _authority.VillageDeposit(team, item, 300);
            var house = BuildingDatabase.Get(VillageRules.House);
            var o = OpenGround(house, hx, hz, 10, 300, noUnits: true) ?? (hx, hz);
            int x = (int)o.Item1 - 2, z = (int)o.Item2 - 2;
            for (int i = 0; i < 6; i++) units.Add(_authority.SpawnWorker(team, x + 1 + i % 3, z + 1.2 + i / 3 * 1.2));
            _world.TeleportPlayer(x + 2, z + 9);
            _world.Rig.RotateTo(0f);
            _world.Rig.ZoomTo(16f, 55f);
            _world.Rig.SnapToTarget();
            await Wait(1);
            int n0 = _session.Buildings.All.Count;
            _session.Actions.Send(new PlaceBuildingCommand(house.Id, x, z, 0));
            await WaitFor(() => _session.Buildings.All.Count > n0, 3);
            var site = _session.Buildings.All.FirstOrDefault(b => b.Def == house.Id && b.X == x && b.Z == z);
            if (site == null) { GD.Print("[auto] facing: no site ok=False"); return; }
            sites.Add(site.Id);
            CancelAutoBuild();
            StopHeroBuild();
            _session.Actions.Send(new UnitOrderCommand(units, UnitOrder.Build, 0, 0, null, site.Id));
            var f = site.GetFootprint();
            double workers = 0;
            await Wait(1);
            for (int k = 0; k < 10; k++)
            {
                await Wait(0.1);
                foreach (long id in units)
                    if (_session.Units.Get(id) is { Activity: UnitActivity.Work } u) workers = Math.Max(workers, ShownOff(u, f));
            }
            await Shot(dir, "facing_workers");
            GD.Print(Inv($"[auto] facing: builders whose site was placed around them look {workers:0} degrees past it ok={workers < 12}"));

            // The hero: a site appears around him, he walks out of it and builds.
            double worst = 0;
            string where = "";
            for (int k = 0; k < 4; k++)
            {
                int sx = x + 14, sz = z + (k - 1) * 8;
                _world.TeleportPlayer(sx + (k % 2 == 0 ? 1.2 : 2.8), sz + (k < 2 ? 1.4 : 2.6));
                await Wait(0.3);
                var b = new Building { Def = house.Id, X = sx, Z = sz, Owner = Core.GameSettings.Current.PlayerId, Team = team, Construction = 0f };
                b = _session.Buildings.Add(b);
                sites.Add(b.Id);
                _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
                p.StartUsing(b);
                bool began = await WaitFor(() => p.IsBuilding, 6);
                await Wait(1);
                var bf = b.GetFootprint();
                double want = Math.Atan2(-(bf.CenterX - p.WorldX), -(bf.CenterZ - p.WorldZ));
                double off = began ? Math.Abs(Mathf.RadToDeg(Mathf.AngleDifference(p.Facing, (float)want))) : 999;
                worst = Math.Max(worst, off);
                where += Inv($" {off:0}");
                if (k == 0)
                {
                    _world.Rig.SnapToTarget();
                    await Shot(dir, "facing_hero");
                }
                StopHeroBuild();
            }
            GD.Print($"[auto] facing: the hero walks out of a site and looks at it, degrees past it:{where} ok={worst < 12}");
        }
        finally
        {
            foreach (long id in units) _authority.Units.Remove(id);
            foreach (long id in sites) _session.Buildings.Remove(id);
            _world.TeleportPlayer(hx, hz);
            await Frames(3);
        }
    }
}
