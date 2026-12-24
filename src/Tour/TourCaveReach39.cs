using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;
using static System.FormattableString;

namespace Gnomeworks;

public partial class Main
{
    /// <summary>
    /// 0.39, part of the step "cavefp": in a cave a click never walks. A pile and the exit out of reach answer "Geh näher
    /// heran" and the hero stays; within reach the same click picks up and leaves. Returns with the hero in the cave.
    /// </summary>
    async Task TourCaveReach(CaveSite site, PlayerCharacter p)
    {
        var rig = _world.Rig;
        var caves = _world.Generator.Caves;
        var centre = GetViewport().GetVisibleRect().Size * 0.5f;
        int hints = 0;
        void Notice(string text, bool warning)
        {
            if (text == PlayerCharacter.TextCaveCloser) hints++;
        }
        void Aim(double x, double z, float height)
        {
            double dx = x - p.WorldX, dz = z - p.WorldZ, d = Math.Max(0.5, Math.Sqrt(dx * dx + dz * dz));
            rig.Look(Mathf.Wrap(Mathf.Atan2((float)-dx, (float)-dz) - rig.Yaw, -Mathf.Pi, Mathf.Pi), Mathf.RadToDeg(Mathf.Atan2(height - CameraRig.EyeHeight, (float)d)) - rig.LookPitch);
        }
        // Where the hero can stand d metres from (x, z) with a free line.
        (double X, double Z)? Stand(double x, double z, double d)
        {
            for (int i = 0; i < 24; i++)
            {
                double a = i * Math.PI / 12, sx = x + Math.Cos(a) * d, sz = z + Math.Sin(a) * d;
                bool free = true;
                for (double t = 0.8; t <= d && free; t += 0.4) free = site.FloorAt(x + Math.Cos(a) * t, z + Math.Sin(a) * t) && !caves.WallAt(x + Math.Cos(a) * t, z + Math.Sin(a) * t, 0.5);
                if (free) return (sx, sz);
            }
            return null;
        }
        async Task Look(double x, double z, float height)
        {
            rig.SnapToTarget();
            for (int i = 0; i < 4; i++)
            {
                Aim(x, z, height);
                await Frames(3);
            }
        }
        // Fights would move him: no monsters near the exit during this part.
        var mode = _authority.EnemyMode;
        _authority.EnemyMode = EnemyMode.Off;
        p.Notice += Notice;
        p.AimOverride = centre;
        try
        {
            var (ex, ez) = site.ExitPos;
            var near = Stand(ex, ez, 2.6);
            var far = Stand(ex, ez, 6.5) ?? Stand(ex, ez, 5.0);
            if (near == null || far == null)
            {
                GD.Print("[auto] cavefp: reach: no room at the exit ok=False");
                return;
            }
            MakeRoomInBag(1); // for the flint: with a bag full of earlier steps' things he cannot pick it up
            // 1) The exit from far: hint, no walk, still inside.
            _world.TeleportPlayer(far.Value.X, far.Value.Z);
            await Frames(3);
            await Look(ex, ez, 2f);
            await Wait(3.4); // the hint repeats every 3 s at most
            await Look(ex, ez, 2f);
            hints = 0;
            double x0 = p.WorldX, z0 = p.WorldZ;
            Click(centre);
            await Wait(0.5);
            string exitNote = Invariant($"hints {hints}, target {p.HasTarget}, moved {Dist(p.WorldX, p.WorldZ, x0, z0):0.00} m, in cave {p.InCave}");
            bool exitFar = hints == 1 && !p.HasTarget && Dist(p.WorldX, p.WorldZ, x0, z0) < 0.1 && p.InCave;
            // 2) A pile from far: hint, stays; within reach it is taken from where he stands.
            var pile = _authority.Piles.Drop(far.Value.X + (ex - far.Value.X) * 0.55, far.Value.Z + (ez - far.Value.Z) * 0.55, new[] { new ItemStack("item.flint", 2) });
            _authority.Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
            await WaitFor(() => _session.Piles.Get(pile.Id) != null, 3);
            await Wait(3.4); // the hint repeats every 3 s at most
            int have0 = _session.Inventory.Count("item.flint"), hints1 = hints;
            p.StartPickup(_session.Piles.Get(pile.Id));
            await Wait(0.4);
            bool pileFar = hints == hints1 + 1 && !p.HasTarget && _session.Piles.Get(pile.Id) != null && Dist(p.WorldX, p.WorldZ, x0, z0) < 0.1;
            double back = 1.7 / Math.Max(0.1, Dist(pile.X, pile.Z, far.Value.X, far.Value.Z));
            _world.TeleportPlayer(pile.X + (far.Value.X - pile.X) * back, pile.Z + (far.Value.Z - pile.Z) * back);
            await Frames(3);
            double dist = Dist(p.WorldX, p.WorldZ, pile.X, pile.Z), x1 = p.WorldX, z1 = p.WorldZ;
            if (_session.Piles.Get(pile.Id) is { } here) p.StartPickup(here);
            bool taken = await WaitFor(() => _session.Piles.Get(pile.Id) == null && _session.Inventory.Count("item.flint") == have0 + 2, 3);
            bool stood = Dist(p.WorldX, p.WorldZ, x1, z1) < 0.1;
            // 3) The exit within reach: the click leaves the cave.
            _world.TeleportPlayer(near.Value.X, near.Value.Z);
            await Frames(3);
            await Look(ex, ez, 2f);
            Click(centre);
            bool left = await WaitFor(() => !p.InCave, 4);
            GD.Print(Invariant($"[auto] cavefp: reach: exit at {Dist(far.Value.X, far.Value.Z, ex, ez):0.0} m only a hint {exitFar} ({exitNote}), pile far only a hint {pileFar}, pile at {dist:0.0} m taken {taken} (flint {have0} -> {_session.Inventory.Count("item.flint")}) without a step {stood}, exit in reach leaves {left} ok={exitFar && pileFar && taken && stood && left}"));
            if (left)
            {
                await Wait(0.7);
                _session.Actions.Send(new CaveCommand(site.Id, CaveAction.Enter));
                await WaitFor(() => p.InCave && _caveFirstPerson.Active, 5);
                await Wait(0.4);
            }
        }
        finally
        {
            p.Notice -= Notice;
            p.AimOverride = null;
            _authority.EnemyMode = mode;
        }
    }
}
