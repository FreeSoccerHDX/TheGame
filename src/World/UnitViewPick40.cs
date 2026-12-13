using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.40 (playtest: "to attack the cave troll you have to aim at its legs"). The old pick tested one circle of about
// 0.7 m around a point 0.55 m above the feet. Now the ray through the crosshair or the mouse is tested against the
// figure itself: enemies, riders and rams with the parts of their model (EnemyModelPick.cs), workers and soldiers with
// a capsule of their height. The old circle stays as a second chance for small figures seen from far above.
public partial class UnitView
{
    /// <summary>Radius of the pick capsule of workers and soldiers (m).</summary>
    const float FigurePickRadius = 0.3f;

    /// <summary>The unit whose visible body lies under a screen point (the nearest to the camera), or null.</summary>
    public Unit PickBody(Vector2 screen)
    {
        var cam = _view.Rig?.Camera;
        if (cam == null) return null;
        var from = cam.ProjectRayOrigin(screen);
        var dir = cam.ProjectRayNormal(screen);
        Unit best = null;
        float bestT = float.MaxValue;
        foreach (var s in _shown.Values)
        {
            if (!s.Visible) continue;
            bool modelled = _enemyModels.TryGetValue(s.Unit.Id, out var m) && m.Visible;
            float height = modelled ? m.Height : WorkerModel.Height;
            // Broad test: the sphere around the figure, wide enough for outstretched arms and long bodies.
            var to = s.Pos + new Vector3(0f, height * 0.5f, 0f) - from;
            float along = to.Dot(dir), reach = height * 0.75f + 1.2f;
            if (along < -reach || along - reach > bestT || (to - dir * along).LengthSquared() > reach * reach) continue;
            float t = modelled ? m.RayHit(from, dir) : UnitPick.RayFigure(from, dir, s.Pos, height, FigurePickRadius);
            if (t < 0f || t >= bestT) continue;
            bestT = t;
            best = s.Unit;
        }
        return best;
    }
}
