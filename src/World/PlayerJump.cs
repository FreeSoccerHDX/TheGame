using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// Jumping, falling and walking over low buildings (0.10). A jump (action "jump", Space) lifts the
/// feet about <see cref="WalkRules.JumpHeight"/> with gravity; not while swimming or in the air (no
/// double jump). Buildings whose top is within <see cref="WalkRules.StepUp"/> of the feet do not block
/// (<see cref="ObstacleField.FeetAbove"/>): low ones (a stepHeight, none shipped since 0.12) are always walked
/// over, taller ones only while the jump lifts the feet high enough; the figure then stands on their
/// top and falls when it walks off. On platforms and stairs the level rules keep deciding where the
/// figure may go (0.40: a jump with the movement keys goes over their edge, PlayerLevels.cs; falling never hurts). Elevation is synced as before; the airborne
/// flag of <see cref="Net.MoveState"/> drives the jump pose of remote figures.
/// </summary>
public partial class PlayerCharacter
{
    /// <summary>True while jumping or falling.</summary>
    public bool Airborne { get; private set; }
    /// <summary>Jumps started (tests).</summary>
    public int JumpCount { get; private set; }
    /// <summary>Landings after a jump or fall (tests).</summary>
    public int LandCount { get; private set; }
    /// <summary>Highest feet height above the take-off point in the current or last jump (tests).</summary>
    public float LastJumpRise { get; private set; }

    float _vy;
    float _jumpBase;
    /// <summary>Building top (m above ground) the figure stood on last frame (0 = ground).</summary>
    float _top;

    /// <summary>Starts a jump; false while swimming, already in the air or before the world is set up.</summary>
    public bool Jump()
    {
        if (_gen == null || Airborne || Swimming) return false;
        Airborne = true;
        _vy = Mathf.Sqrt(2f * WalkRules.Gravity * WalkRules.JumpHeight);
        _jumpBase = Elevation;
        LastJumpRise = 0f;
        JumpCount++;
        return true;
    }

    void ResetAir()
    {
        Airborne = false;
        _leapt = false;
        _vy = 0f;
        _top = 0f;
        if (_obstacles != null) _obstacles.FeetAbove = 0f;
    }

    /// <summary>Feet height above the base of the buildings around, for the obstacle field (before moving).</summary>
    void UpdateFeetAbove()
    {
        if (_obstacles == null) return;
        _obstacles.FeetAbove = OnStructure || Swimming ? 0f : Mathf.Max(0f, Elevation - GroundAt(WorldX, WorldZ));
    }

    /// <summary>One step of the flight over <paramref name="support"/>; returns the new feet height and lands.</summary>
    float AirStep(float support, float dt)
    {
        float y = Elevation + _vy * dt - 0.5f * WalkRules.Gravity * dt * dt;
        _vy -= WalkRules.Gravity * dt;
        LastJumpRise = Mathf.Max(LastJumpRise, y - _jumpBase);
        if (y <= support)
        {
            y = support;
            if (_vy <= 0f)
            {
                Airborne = false;
                _leapt = false;
                _vy = 0f;
                LandCount++;
            }
        }
        _yOffset = 0f;
        return y;
    }

    /// <summary>
    /// Ground rule with building tops: the surface under the figure is the ground plus the top of a
    /// passed building. Returns true if handled here (in the air, or starting to fall off a top).
    /// </summary>
    bool UpdateAirOnGround(float ground, float dt)
    {
        // 0.40: falling beside a wall he jumped from: a deck under him catches him (also without a movement key held).
        if (_leapt && _vy <= 0f && TryStep(LevelStore, WorldX, WorldZ, Elevation) && UpdateLevelElevation(dt)) return true;
        float top = Swimming ? 0f : _obstacles.TopAt(WorldX, WorldZ);
        if (Airborne)
        {
            float support = ground + top;
            // Deep water: the flight ends at the swimming height (the swim rule takes over).
            if (WaterLevel - ground > SwimEnterDepth) support = Mathf.Max(ground, WaterLevel - CharacterModel.ChestHeight + 0.06f);
            Elevation = AirStep(support, dt);
            _top = top;
            return true;
        }
        if (_top - top > WalkRules.FallDrop && Elevation - (ground + top) > WalkRules.FallDrop)
        {
            // Walked off a building top: fall.
            Airborne = true;
            _vy = 0f;
            _jumpBase = Elevation;
            _top = top;
            Elevation = AirStep(ground + top, dt);
            return true;
        }
        // Small steps onto and off low buildings: keep the shown height and ease to the new one.
        if (top != _top) _yOffset += _top - top;
        _top = top;
        return false;
    }
}
