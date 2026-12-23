using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.49: the pictures of README.md (docs/bilder), staged in the running tour world without UI: tools/build_readme_pictures.ps1
// runs "--tour-only=workers,village,delivery49 --readme-pictures".
public partial class Main
{
    async Task ReadmePictures49(string dir)
    {
        const int team = VillageRules.DefaultTeam;
        var me = NetConst.HostNetId;
        var p = _world.Player;
        var rig = _world.Rig;
        var clock = _session.Clock;
        await SetLayout38((new Vector2I(1600, 900), 0, ""));
        _menu.Visible = false;
        _hud.Visible = false;
        double homeX = p.WorldX, homeZ = p.WorldZ;
        async Task Picture(string name)
        {
            await WaitUntil(() => _world.Terrain.IsSettled, 60);
            _hud.Visible = false;
            _menu.Visible = false;
            await Frames(3);
            GetViewport().GetTexture().GetImage().SaveJpg(Path.Combine(dir, name + ".jpg"), 0.86f);
            GD.Print($"[auto] readme: {name}.jpg saved ok=True");
        }
        void Look(double x, double z, float yaw, float pitch, float distance) =>
            rig.SetView(new Vector3((float)(x - _world.OriginX), (float)Math.Max(0, _world.Generator.Height(x, z)), (float)(z - _world.OriginZ)), yaw, pitch, distance);

        // 1) A village with soldiers against bandits, then the same village in winter.
        var (vx, vz) = MenuVillage49.FindSite(_world.Generator, p.WorldX + 220, p.WorldZ);
        _world.TeleportPlayer(vx, vz + 27);
        await Wait(2);
        await WaitUntil(() => _world.Terrain.IsSettled, 60);
        var village = MenuVillage49.Build(_world, vx, vz, MenuVillage49.Village);
        var mode0 = _authority.EnemyMode;
        _authority.EnemyMode = EnemyMode.Normal;
        // The fight stands on the open shore: no tree covers it.
        var beach = ShoreCell(BuildingDatabase.Get(FoodRules.Fisher), ShoreNeeds.Harbour, homeX, homeZ);
        double fx = beach?.Spot.ShoreX ?? vx, fz = beach?.Spot.ShoreZ ?? vz + 33;
        var (landX, landZ) = beach is { } b0 ? LevelRules.Front(b0.Rotation) : (0, 0);
        (fx, fz) = (fx - landX * 14, fz - landZ * 14);
        _world.TeleportPlayer(fx - landX * 34, fz - landZ * 34); // out of the enemies' sight
        await Wait(2);
        await WaitUntil(() => _world.Terrain.IsSettled, 60);
        foreach (var (kind, dx, dz) in new[] { (MilitaryRules.Warrior, -2.0, 1.0), (MilitaryRules.Spearman, 2.0, 1.0), (MilitaryRules.Archer, 0.0, -3.0) })
            _authority.Handle(me, new DebugTroopsCommand("spawn", kind, fx + dx, fz + dz, 4));
        _authority.Handle(me, new DebugSpawnEnemyCommand(CombatRules.Bandit, fx + 1, fz + 9, 5));
        _authority.Handle(me, new DebugSpawnEnemyCommand(CombatRules.Wolf, fx - 5, fz + 9, 3));
        rig.SetFreeMode(true);
        Look(fx - 1, fz + 3, 0.5f, 26f, 14f);
        for (int i = 1; i <= 4; i++)
        {
            await Wait(1.3);
            _authority.VitalsOf(me)?.Set(100, 100, 100);
            await Picture("kampf" + i);
        }
        _authority.ClearEnemies();
        _authority.ClearTroops(team);
        _world.TeleportPlayer(vx, vz + 27);
        rig.SetFreeMode(true);
        _session.Actions.Send(new DebugSeasonCommand("hours", Hours: (SeasonRules.Winter * clock.SeasonDays + (clock.SeasonDays + 1) / 2 - 1) * 24.0 + 10.0));
        _session.Actions.Send(new DebugSeasonCommand("weather", Weather: WeatherKind.Snow));
        clock.Frozen = true;
        _dayNight?.Refresh();
        _seasonLook?.Refresh();
        await WaitFor(() => Dist(p.WorldX, p.WorldZ, vx, vz + 27) < 3, 8); // the free camera stays near the hero
        rig.SetFreeMode(true);
        Look(vx, vz, 0.6f, 32f, 38f);
        await Wait(6);
        _seasonLook?.Refresh();
        await Wait(2);
        await Picture("winter");
        village.QueueFree();
        _session.Actions.Send(new DebugSeasonCommand("hours", Hours: 24 + 10));
        _session.Actions.Send(new DebugSeasonCommand("weather", Weather: WeatherKind.Clear));
        _dayNight?.Refresh();
        _seasonLook?.Refresh();

        // 2) A ship on the coast.
        if (beach is { } shore)
        {
            _world.TeleportPlayer(shore.Spot.ShoreX, shore.Spot.ShoreZ);
            var (sx, sz) = LevelRules.Front(shore.Rotation);
            if (WaterRules.NearestOpen(_authority.Water, shore.Spot.LaunchX + sx * 16, shore.Spot.LaunchZ + sz * 16, 0.8f, 25) is { } at)
            {
                var boat = _authority.SpawnBoat(BoatRules.Large, team, WaterMap.At(at.X), WaterMap.At(at.Z), BoatMotion.HeadingTo(-sz, sx), rowers: 9);
                await Wait(2);
                _authority.SailTo(boat.Id, boat.X - sz * 60 + sx * 20, boat.Z + sx * 60 + sz * 20);
                await Wait(4);
                rig.SetFreeMode(true);
                Look(boat.X, boat.Z, Mathf.Atan2(sx, sz) + 0.7f, 22f, 17f);
                await Wait(0.4);
                await Picture("schiff");
            }
        }

        // 3) A cave with its monsters, first person as always underground.
        rig.SetFreeMode(false);
        var site = _world.Generator.Caves.Open.OrderBy(s => Dist(s.EntranceX, s.EntranceZ, p.WorldX, p.WorldZ)).FirstOrDefault();
        if (site != null)
        {
            _session.Actions.Send(new DebugCaveCommand(site.Id, "reset"));
            _session.Actions.Send(new DebugCaveCommand(site.Id, "teleport"));
            await Wait(2);
            await WaitUntil(() => _world.Terrain.IsSettled, 30);
            _session.Actions.Send(new CaveCommand(site.Id, CaveAction.Enter));
            await WaitFor(() => site.Contains(p.WorldX, p.WorldZ), 8);
            await Wait(2);
            var foes = _authority.CaveUnits(site.Id).ToList();
            int n = 0;
            foreach (var foe in foes.OrderBy(u => u.Id == _authority.CaveBoss(site.Id)?.Id ? 0 : 1).Take(6))
            {
                foreach (var (dx, dz) in new[] { (0.0, 7.0), (7.0, 0.0), (-7.0, 0.0), (0.0, -7.0), (0.0, 4.5), (4.5, 0.0) })
                    if (site.FloorAt(foe.X + dx, foe.Z + dz) && site.FloorAt(foe.X + dx / 2, foe.Z + dz / 2))
                    {
                        _world.TeleportPlayer(foe.X + dx, foe.Z + dz);
                        rig.RotateTo(Mathf.Atan2((float)dx, (float)dz));
                        break;
                    }
                rig.SnapToTarget();
                await Wait(1.1);
                _authority.VitalsOf(me)?.Set(100, 100, 100);
                await Picture("hoehle" + ++n);
            }
        }
        _world.TeleportPlayer(homeX, homeZ);
        rig.SnapToTarget();
        _authority.EnemyMode = mode0;
        _hud.Visible = true;
    }
}
