using System.Collections.Generic;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

// 0.45 the stones of the Katapult: they fly in a high arc to the authority's aim point in the same time as its damage
// (StoneThrowEvent.Flight; CatapultRules.ArcHeight) and raise dust where they land.
public partial class BuildingView
{
    sealed class FlyingStone
    {
        public MeshInstance3D Node;
        public Vector3 From, To, Spin;
        public float T, Duration, Arc;
    }

    readonly List<FlyingStone> _stones = new();
    static StandardMaterial3D _stoneBallMat;

    /// <summary>Stones of catapults seen flying and landed (tests), and where the last one landed.</summary>
    public int StonesSeen { get; private set; }
    public int StonesLanded { get; private set; }
    public int StonesFlying => _stones.Count;

    Vector3 OnGround(double x, double z, float above) =>
        new((float)(x - _view.OriginX), Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, x, z), -0.5f) + above, (float)(z - _view.OriginZ));

    void ThrowStone(StoneThrowEvent e)
    {
        StonesSeen++;
        _stoneBallMat ??= new StandardMaterial3D { AlbedoColor = new Color(0.56f, 0.55f, 0.53f), Roughness = 0.95f };
        Vector3 from = OnGround(e.FromX, e.FromZ, 2.2f), to = OnGround(e.ToX, e.ToZ, 0.5f);
        var node = new MeshInstance3D
        {
            Name = "Stone",
            Mesh = new SphereMesh { Radius = 0.21f, Height = 0.4f, RadialSegments = 8, Rings = 4 },
            MaterialOverride = _stoneBallMat,
            Position = from,
        };
        AddChild(node);
        double far = new Vector2(to.X - from.X, to.Z - from.Z).Length();
        _stones.Add(new FlyingStone { Node = node, From = from, To = to, Duration = Mathf.Max(0.1f, (float)e.Flight), Arc = (float)CatapultRules.ArcHeight(far), Spin = new Vector3(5f, 1.5f, 0f) });
        AudioManager.PlayAt(Sfx.CombatSwing, from, 2f);
        AudioManager.PlayAt(Sfx.WallHit, from, -10f); // the arm strikes the beam
    }

    void AnimateStones(float dt)
    {
        for (int i = _stones.Count - 1; i >= 0; i--)
        {
            var s = _stones[i];
            if (!IsInstanceValid(s.Node))
            {
                _stones.RemoveAt(i);
                continue;
            }
            s.T += dt;
            float t = Mathf.Clamp(s.T / s.Duration, 0f, 1f);
            s.Node.Position = s.From.Lerp(s.To, t) + new Vector3(0f, 4f * s.Arc * t * (1f - t), 0f);
            s.Node.Rotation += s.Spin * dt;
            if (t < 1f) continue;
            StonesLanded++;
            SiteDust.Puff(_view, s.To);
            SiteDust.Puff(_view, s.To + new Vector3(0.35f, 0.2f, -0.2f));
            AudioManager.PlayAt(Sfx.RockCrumble, s.To, 0f);
            s.Node.QueueFree();
            _stones.RemoveAt(i);
        }
    }
}
