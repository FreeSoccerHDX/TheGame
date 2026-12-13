using System;

namespace ModularSandbox.Game;

/// <summary>
/// Food, water and health of one player (roadmap stage 19): 0 = starving / parched / no health
/// left, <see cref="Max"/> = full. The authority changes it (decay over time, eating, drinking,
/// health loss while starving or parched, slow regeneration); clients mirror it from
/// VitalsEvent. Saved in the player file (PlayerState.Vitals). Godot-free.
/// </summary>
/// <remarks>
/// The properties clamp to 0..Max (non-finite values count as full), so values loaded from a
/// damaged or edited player file are always usable; a missing object (old saves) means full.
/// </remarks>
public sealed class PlayerVitals
{
    public const float Max = 100f;

    float _food = Max;
    float _water = Max;
    float _health = Max;

    public float Food
    {
        get => _food;
        set => _food = Sanitize(value);
    }

    public float Water
    {
        get => _water;
        set => _water = Sanitize(value);
    }

    /// <summary>Health ("Leben"); missing in player files before health existed = full.</summary>
    public float Health
    {
        get => _health;
        set => _health = Sanitize(value);
    }

    /// <summary>Raised by <see cref="Set(float, float, float)"/> when a value changed.</summary>
    public event Action Changed;

    /// <summary>Sets food and water and keeps the health (see <see cref="Set(float, float, float)"/>).</summary>
    public void Set(float food, float water) => Set(food, water, Health);

    /// <summary>Sets all three values (clamped to 0..Max, non-finite values keep the old one) and raises Changed if one differs.</summary>
    public void Set(float food, float water, float health)
    {
        float f = float.IsFinite(food) ? Math.Clamp(food, 0f, Max) : Food;
        float w = float.IsFinite(water) ? Math.Clamp(water, 0f, Max) : Water;
        float h = float.IsFinite(health) ? Math.Clamp(health, 0f, Max) : Health;
        if (f == Food && w == Water && h == Health) return;
        _food = f;
        _water = w;
        _health = h;
        Changed?.Invoke();
    }

    /// <summary>Lets both values fall for <paramref name="seconds"/> of play at the given rates (points per second).</summary>
    public void Decay(double seconds, float foodPerSecond, float waterPerSecond)
    {
        if (!(seconds > 0) || !double.IsFinite(seconds)) return;
        Set(Food - (float)(Math.Max(0f, foodPerSecond) * seconds), Water - (float)(Math.Max(0f, waterPerSecond) * seconds));
    }

    /// <summary>
    /// Health change for <paramref name="seconds"/> of play from the current food and water: loss
    /// while one of them is 0 (half rate) or both (full rate), down to Balancing.HealthMinimum (no
    /// death yet); regeneration while both are above Balancing.HealthRegenAbove.
    /// </summary>
    public void UpdateHealth(double seconds, Balancing b)
    {
        if (!(seconds > 0) || !double.IsFinite(seconds)) return;
        b ??= Balancing.Current;
        UpdateMeal(seconds); // 0.40: a meal helps for a short time
        int empty = (Food <= 0f ? 1 : 0) + (Water <= 0f ? 1 : 0);
        float h = Health;
        if (empty > 0)
        {
            if (h <= b.HealthMinimum) return;
            h = Math.Max(b.HealthMinimum, h - (float)(b.HealthLossPerSecond * 0.5 * empty * seconds));
        }
        else if (Food > b.HealthRegenAbove && Water > b.HealthRegenAbove && h < Max)
        {
            h += (float)(b.HealthRegenPerSecond * seconds);
        }
        else return;
        Set(Food, Water, h);
    }

    public PlayerVitals Clone() => new() { Food = Food, Water = Water, Health = Health, MealSeconds = MealSeconds, MealRegen = MealRegen };

    // ---------------------------------------------------------------- 0.40: the meal buff (MealBuff.cs)

    float _mealSeconds, _mealRegen;

    /// <summary>0.40: seconds the last meal still helps (0 = none; missing in older player files).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public float MealSeconds
    {
        get => _mealSeconds;
        set => _mealSeconds = float.IsFinite(value) ? Math.Clamp(value, 0f, MealRules.MaxSeconds) : 0f;
    }

    /// <summary>0.40: extra health per second while <see cref="MealSeconds"/> runs.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public float MealRegen
    {
        get => _mealRegen;
        set => _mealRegen = float.IsFinite(value) ? Math.Clamp(value, 0f, MealRules.MaxRegen) : 0f;
    }

    /// <summary>0.40: starts, replaces or (0, 0) ends the meal buff.</summary>
    public void SetMeal(float seconds, float regen)
    {
        MealSeconds = seconds;
        MealRegen = MealSeconds > 0f ? regen : 0f;
    }

    /// <summary>0.40: the meal works now: time left, nobody starving or parched, not defeated.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool MealWorks => MealSeconds > 0f && MealRegen > 0f && Food > 0f && Water > 0f && Health > 0f;

    /// <summary>0.40: the meal's share of UpdateHealth: adds its health and lets its time run out.</summary>
    void UpdateMeal(double seconds)
    {
        if (MealSeconds <= 0f) return;
        float share = (float)Math.Min(seconds, MealSeconds);
        if (MealWorks && Health < Max) Set(Food, Water, Health + MealRegen * share);
        SetMeal(MealSeconds - share, MealRegen);
    }

    static float Sanitize(float value) => float.IsFinite(value) ? Math.Clamp(value, 0f, Max) : Max;
}

/// <summary>How hungry or thirsty one value is (warnings, colours, movement effects).</summary>
public enum VitalsLevel
{
    /// <summary>At or above the low threshold.</summary>
    Ok = 0,
    /// <summary>Below Balancing.VitalsLowThreshold: no sprinting, a warning.</summary>
    Low = 1,
    /// <summary>At 0: slower walking (Balancing.StarvingSpeedFactor).</summary>
    Empty = 2,
}

/// <summary>Effects of food and water shared by the authority (warnings) and the moving character (speed). Godot-free.</summary>
public static class VitalsRules
{
    /// <summary>A value below this margin under Max counts as "not full" (eating or drinking is allowed).</summary>
    public const float FullMargin = 0.5f;

    public static VitalsLevel Level(float value, Balancing b)
    {
        if (value <= 0f) return VitalsLevel.Empty;
        return value < (b ?? Balancing.Current).VitalsLowThreshold ? VitalsLevel.Low : VitalsLevel.Ok;
    }

    /// <summary>True when one more item or sip would still help (value below Max − FullMargin).</summary>
    public static bool HasRoom(float value) => value < PlayerVitals.Max - FullMargin;

    /// <summary>Sprinting needs food, water and health at or above the low threshold.</summary>
    public static bool CanSprint(PlayerVitals v, Balancing b) =>
        v == null || (Level(v.Food, b) == VitalsLevel.Ok && Level(v.Water, b) == VitalsLevel.Ok && Level(v.Health, b) == VitalsLevel.Ok);

    /// <summary>Health at the floor (Balancing.HealthMinimum): the player is weakened.</summary>
    public static bool IsWeakened(PlayerVitals v, Balancing b) =>
        v != null && v.Health <= (b ?? Balancing.Current).HealthMinimum + 1e-3f;

    /// <summary>Movement speed multiplier: Balancing.StarvingSpeedFactor while food or water is at 0, else 1.</summary>
    public static float SpeedFactor(PlayerVitals v, Balancing b)
    {
        if (v == null || (v.Food > 0f && v.Water > 0f)) return 1f;
        return (b ?? Balancing.Current).StarvingSpeedFactor;
    }

    /// <summary>
    /// Whether eating <paramref name="def"/> would help: it must have a food or water value and
    /// the matching value must not be full. Returns null if allowed, else a German reason.
    /// </summary>
    public static string ConsumeRefusal(ItemDef def, PlayerVitals v)
    {
        if (def == null || !def.IsConsumable) return TextNotEdible;
        if (v == null) return null;
        bool helps = (def.Food > 0f && HasRoom(v.Food)) || (def.Water > 0f && HasRoom(v.Water));
        if (helps) return null;
        return def.Food > 0f ? TextFull : TextNotThirsty;
    }

    public const string TextNotEdible = "Das kann man nicht essen";
    public const string TextFull = "Du bist satt";
    public const string TextNotThirsty = "Du hast keinen Durst";
    public const string TextNoWater = "Dort ist kein Wasser";
    public const string TextHungry = "Du hast Hunger";
    public const string TextThirsty = "Du hast Durst";
    public const string TextStarving = "Du verhungerst – iss etwas!";
    public const string TextParched = "Du verdurstest – trink etwas!";
    public const string TextWeakened = "Du bist geschwächt – iss und trink etwas";
}
