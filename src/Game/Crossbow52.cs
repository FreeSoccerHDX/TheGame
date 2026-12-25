using System;

namespace Gnomeworks.Game;

// 0.52 the hero's crossbow. It shares the slot, the arrows, the range check, the line of sight and the flight of the bow
// (GearRules.IsRanged), but it has to be spanned again after every shot. One cycle (ItemDef.AttackSeconds) runs through the
// phases of a swing: shot at StrikePhase, nose to the ground, string pulled up with both hands until it clicks, bolt on the track, aim from AimPhase, next shot. A spanned
// crossbow starts at AimPhase, so the first shot comes at once; a loose one goes on where it was left (Share), also after
// the player broke off or changed the weapon. It is spanned only while the hero stands. The authority checks the pace like
// every weapon's (CombatRules.MinHitInterval). Godot-free (CoreTests).

/// <summary>Phases and texts of spanning the hero's crossbow.</summary>
public static class CrossbowRules
{
    /// <summary>Phase of the shot (CharacterModel.StrikePhase) and phase from which it is ready and only aims.</summary>
    public const float ShotPhase = 0.55f, AimPhase = 0.42f;
    /// <summary>He pulls the string from PullFrom over the end of the cycle to PullTo (one more than the phase), there it clicks into the nut; then the bolt is put on. Look only.</summary>
    public const float PullFrom = 0.86f, PullTo = 1.06f, BoltOn = 1.285f;
    /// <summary>Part of a cycle that is spanning.</summary>
    public const float ReloadPart = 1f + AimPhase - ShotPhase;

    /// <summary>Least seconds between a blow with another weapon and a shot of a spanned crossbow.</summary>
    public const double AfterBlow = 0.5;

    public const string TextSpanning = "Armbrust spannen";
    public const string TextStand = "Armbrust nicht gespannt – zum Spannen kurz stehen bleiben";

    /// <summary>What is left of spanning at a phase: 1 = just shot, 0 = ready.</summary>
    public static float Share(float phase) =>
        phase >= AimPhase && phase < ShotPhase ? 0f : Math.Clamp((AimPhase + (phase >= ShotPhase ? 1f : 0f) - phase) / ReloadPart, 0f, 1f);

    /// <summary>The phase at which a crossbow with this much spanning left goes on.</summary>
    public static float PhaseAt(float share)
    {
        float p = AimPhase - Math.Clamp(share, 0f, 1f) * ReloadPart;
        return p < 0f ? p + 1f : p;
    }

    /// <summary>Phase counted from the shot on (0.55 … 1.55).</summary>
    static float Since(float phase) => phase < ShotPhase ? phase + 1f : phase;

    /// <summary>How far the string is drawn (0 = loose, 1 = on the nut): two heaves, the second one harder.</summary>
    public static float Drawn(float phase)
    {
        float u = Math.Clamp((Since(phase) - PullFrom) / (PullTo - PullFrom), 0f, 1f);
        if (u >= 1f) return 1f;
        float v = u < 0.45f ? u / 0.45f : (u - 0.45f) / 0.55f;
        v = v * v * (3f - 2f * v);
        return u < 0.45f ? 0.5f * v : 0.5f + 0.5f * v;
    }

    /// <summary>He pulls the string.</summary>
    public static bool Pulling(float phase) => Since(phase) is >= PullFrom and < PullTo;

    /// <summary>A bolt lies on the track.</summary>
    public static bool HasBolt(float phase) => Since(phase) >= BoltOn;

    /// <summary>How far the weapon is lowered for spanning (0 = at the shoulder, 1 = lowered).</summary>
    public static float Lowered(float phase)
    {
        float p = Since(phase);
        float u = p < 1.2f ? (p - ShotPhase - 0.03f) / 0.16f : (1f + AimPhase - p) / (1f + AimPhase - BoltOn);
        u = Math.Clamp(u, 0f, 1f);
        return u * u * (3f - 2f * u);
    }
}
