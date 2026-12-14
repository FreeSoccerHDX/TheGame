using System;
using Godot;

namespace Gnomeworks.World;

/// <summary>
/// A sun or moon whose shadows rest. The shadow map's texel grid turns with the light, so a direction that changes all the
/// time makes every shadow edge crawl back and forth by a texel. Here the direction stands still and moves on in small
/// steps: a second light with the next direction fades in while the first one fades out (the sum of both stays the same),
/// then they change places. The resting one draws no casters, but keeps its place in the shadow atlas, because the number
/// of lights decides the resolution of each.
/// </summary>
public sealed class SteppedLight
{
    /// <summary>How far (m) the tip of a shadow of <see cref="CasterHeight"/> may lie from its true place before the next step starts.</summary>
    public const float StepMetres = 0.12f, CasterHeight = 5f;
    /// <summary>Seconds one direction blends into the next.</summary>
    public const float BlendSeconds = 1.5f;
    const uint AllLayers = 0xFFFFF;

    DirectionalLight3D _shown, _next;
    Vector2 _shownAt, _nextAt; // pitch, yaw in degrees
    float _blend = -1f;        // 0..1 while blending, else -1
    bool _started;

    public SteppedLight(DirectionalLight3D first, DirectionalLight3D second)
    {
        (_shown, _next) = (first, second);
        Rest(_next);
    }

    /// <summary>Energy of both lights together.</summary>
    public float Energy { get; private set; }
    public bool Visible => _shown.Visible;
    public bool Blending => _blend >= 0f;
    /// <summary>Directions shown so far (tests).</summary>
    public int Steps { get; private set; }

    /// <summary>Both lights, for settings that hold for each.</summary>
    public (DirectionalLight3D A, DirectionalLight3D B) Lights => (_shown, _next);

    /// <summary>Moves on towards the direction (degrees); <paramref name="snap"/> = the time jumped: there at once.</summary>
    public void Update(float pitch, float yaw, Color color, float energy, float dt, bool snap)
    {
        var want = new Vector2(pitch, yaw);
        if (snap || !_started)
        {
            _started = true;
            _blend = -1f;
            Turn(_shown, _shownAt = want);
            Rest(_next);
            Steps++;
        }
        else if (_blend >= 0f)
        {
            _blend += dt / BlendSeconds;
            if (_blend >= 1f)
            {
                (_shown, _next) = (_next, _shown);
                _shownAt = _nextAt;
                _blend = -1f;
                Rest(_next);
            }
        }
        if (_blend < 0f && (Tip(want) - Tip(_shownAt)).LengthSquared() > StepMetres * StepMetres)
        {
            _blend = 0f;
            Turn(_next, _nextAt = want);
            _next.LightCullMask = AllLayers;
            _next.ShadowCasterMask = AllLayers;
            Steps++;
        }
        Energy = energy;
        bool visible = energy > 0.002f;
        float part = Mathf.Max(_blend, 0f);
        Light(_shown, color, energy * (1f - part), visible);
        Light(_next, color, energy * part, visible);
    }

    static void Light(DirectionalLight3D l, Color color, float energy, bool visible)
    {
        l.LightColor = color;
        l.LightEnergy = energy;
        if (l.Visible != visible) l.Visible = visible;
    }

    static void Turn(DirectionalLight3D l, Vector2 at) => l.RotationDegrees = new Vector3(at.X, at.Y, 0f);

    static void Rest(DirectionalLight3D l)
    {
        l.LightEnergy = 0f;
        l.LightCullMask = 0;
        l.ShadowCasterMask = 0;
    }

    /// <summary>Where the shadow of the top of a caster of <see cref="CasterHeight"/> falls.</summary>
    static Vector2 Tip(Vector2 at)
    {
        float length = CasterHeight / Mathf.Max(0.02f, Mathf.Tan(Mathf.DegToRad(Mathf.Abs(at.X)))), yaw = Mathf.DegToRad(at.Y);
        return new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw)) * length;
    }
}
