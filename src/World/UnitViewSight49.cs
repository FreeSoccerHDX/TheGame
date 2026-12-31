using Godot;

namespace Gnomeworks.World;

// 0.49: figures of the crowd outside the picture are not posed and not drawn (close to a town of 1 500 gnomes the camera sees
// a few dozen, but all were turned, uploaded and drawn into every shadow map). Those just outside stay: their shadows fall into it.
public partial class UnitView
{
    /// <summary>How far (m) outside the picture a figure is still drawn: the length of its shadow in the evening; without a shadow its own size.</summary>
    const float SightMargin = 14f, SightMarginFar = 3f;

    Transform3D _toCamera;
    float _tanX, _tanY, _slackX, _slackY;
    bool _cull;

    /// <summary>Figures left out in the last frame because the camera looks elsewhere.</summary>
    public int OutOfSight { get; private set; }

    void BeginSight(Camera3D cam)
    {
        OutOfSight = 0;
        _cull = cam != null && GetViewport()?.GetCamera3D() == cam && cam.Projection == Camera3D.ProjectionType.Perspective
            && cam.KeepAspect == Camera3D.KeepAspectEnum.Height && cam.HOffset == 0f && cam.VOffset == 0f;
        if (!_cull) return;
        var size = GetViewport().GetVisibleRect().Size;
        _toCamera = cam.GetCameraTransform().AffineInverse();
        _tanY = Mathf.Tan(Mathf.DegToRad(cam.Fov) * 0.5f);
        _tanX = _tanY * size.X / Mathf.Max(1f, size.Y);
        _slackX = Mathf.Sqrt(1f + _tanX * _tanX);
        _slackY = Mathf.Sqrt(1f + _tanY * _tanY);
    }

    bool InSight(in Vector3 pos, float margin)
    {
        if (Sees(pos, margin)) return true;
        OutOfSight++;
        return false;
    }

    /// <summary>Is a figure at pos within the picture, or less than margin (m) outside of it?</summary>
    bool Sees(in Vector3 pos, float margin)
    {
        if (!_cull) return true;
        var p = _toCamera * pos;
        float ahead = -p.Z;
        if (ahead > -margin && Mathf.Abs(p.X) <= ahead * _tanX + margin * _slackX && Mathf.Abs(p.Y) <= ahead * _tanY + margin * _slackY) return true;
        return false;
    }
}
