using System;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.42 (agent A) tour step "world42": the wolf's tail sits in its rump and wags without shaking when the speed jitters
// (network speed); the mine tunnel's floor and rails start at the ground in front of the mouth (the yard sloping down
// used to leave the rails inside higher than outside). Prints "[auto] world42: … ok=…", screenshot world42_wolf.
public partial class Main
{
    async Task TourWorld42(string dir)
    {
        var p = _world?.Player;
        if (p == null)
        {
            GD.Print("[auto] world42: no player ok=False");
            return;
        }
        // 1) The wolf's tail: root inside the body capsule (radius 0.2, half length 0.475 along z), tip behind and below it.
        var wolf = new WolfModel();
        _world.AddChild(wolf);
        try
        {
            wolf.GlobalPosition = p.GlobalPosition + new Vector3(1.6f, 0f, 0f);
            wolf.Rotation = new Vector3(0f, Mathf.Pi * 0.5f, 0f);
            await Frames(1);
            var root = wolf.TailNode.Position;
            double along = Math.Max(0, Math.Abs(root.Z) - 0.275), axis = Math.Sqrt(root.X * root.X + root.Y * root.Y + along * along);
            var tip = wolf.TailNode.Transform * new Vector3(0f, -0.276f, 0.368f); // the far end of the capsule in the pivot frame
            bool anchored = axis < 0.2 && tip.Y < root.Y && tip.Z > root.Z;
            // A long-running wolf (big Time) with a jittering speed: before 0.42 Sin(Time × speed) jumped by radians per frame.
            const float dt = 1f / 60f;
            for (int i = 0; i < 36000; i++) wolf.Animate(dt, 0.5f, false, 1.3f);
            float worst = 0f, last = wolf.TailNode.Rotation.Y;
            for (int i = 0; i < 240; i++)
            {
                wolf.Animate(dt, i % 2 == 0 ? 0.35f : 0.65f, false, 1.3f);
                float y = wolf.TailNode.Rotation.Y;
                worst = Math.Max(worst, Math.Abs(y - last));
                last = y;
            }
            bool calm = worst < 0.08f;
            GD.Print(Inv($"[auto] world42: wolf tail root {root.X:0.00}/{root.Y:0.00}/{root.Z:0.00} in the body ({axis:0.00} m from the axis), tip {tip.Y:0.00}/{tip.Z:0.00} behind and below; largest wag step per frame with a jittering speed {worst:0.000} rad ok={anchored && calm}"));
            _world.Rig.RotateTo(0f);
            _world.Rig.ZoomTo(5f, 20f);
            _world.Rig.SnapToTarget();
            await Wait(0.5);
            await Shot(dir, "world42_wolf");
        }
        finally
        {
            wolf.QueueFree();
        }

        // 2) The mine tunnel: the yard in front of the mouth 0.5 m lower than the base: floor, walls and rails go down to it.
        var spec = new MineExterior.Spec { W = 5f, D = 4f, T = (x, z) => z < MineExterior.FaceZ ? -0.5f : 0f, Stage = 3 };
        spec.Body.Add((-2.5f, -2f, 2.5f, 2f));
        var set = MineExterior.Build(spec, "Probe");
        float floor = MineExterior.MouthFloor(spec);
        var tunnel = set.GetNodeOrNull<MeshInstance3D>("Tunnel");
        float bottom = tunnel?.Mesh?.GetAabb().Position.Y ?? 99f;
        set.Free();
        bool fits = Math.Abs(floor + 0.5f) < 0.01f && Math.Abs(bottom - floor) < 0.05f;
        GD.Print(Inv($"[auto] world42: mine tunnel floor {floor:0.00} m at a yard 0.5 m below the base, tunnel mesh from {bottom:0.00} m ok={fits}"));
    }
}
