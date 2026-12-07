namespace ModularSandbox.Game;

/// <summary>
/// Walking over and jumping onto buildings (0.10). Godot-free. A building's top is its walk-over
/// height (<see cref="BuildingDef.StepHeight"/>) or else its full Height; the figure passes a building
/// whose top is at most <see cref="StepUp"/> above its feet and then stands on that top.
/// </summary>
public static class WalkRules
{
    /// <summary>
    /// 0.35: steepest walkable ground as rise per metre (tan 40° ≈ 0.84) for heroes, workers, troops and enemies
    /// (movement and path search). The generator draws everything steeper as bare rock (WorldGenerator.RockSlope).
    /// Before 0.35: 1.1 (48°).
    /// </summary>
    public const float MaxGrade = 0.84f;
    /// <summary>Largest rise (m) the figure steps up without jumping.</summary>
    public const float StepUp = 0.35f;
    /// <summary>Peak height (m) of a jump.</summary>
    public const float JumpHeight = 1.0f;
    /// <summary>Gravity of jumps and falls (m/s²).</summary>
    public const float Gravity = 22f;
    /// <summary>A drop larger than this (m) under the feet is a fall instead of a smoothed step down.</summary>
    public const float FallDrop = 0.45f;

    /// <summary>Height of the surface on top of a building (relative to its base).</summary>
    public static float TopOf(BuildingDef def) => def == null ? 0f : def.StepHeight > 0f ? def.StepHeight : def.Height;

    /// <summary>True if feet <paramref name="feetAbove"/> m above the base pass a building with this top.</summary>
    public static bool Passes(float top, float feetAbove) => top <= feetAbove + StepUp;
}
