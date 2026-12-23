using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Rules of hunger and thirst (roadmap stage 19, concept 7.3). Owner: vitals agent.
//
// Food and water of every player fall over play time (Balancing.FoodEmptyMinutes /
// WaterEmptyMinutes); health falls while food or water is 0 (down to Balancing.HealthMinimum, no
// death yet) and regenerates while both are well above half (PlayerVitals.UpdateHealth). The owner hears about it through throttled VitalsEvents: at most one per
// VitalsMinInterval while values change noticeably, at least one per VitalsMaxSilence while they
// change at all, and one at once after eating or drinking. Crossing the low threshold or 0 sends a
// warning (NoticeEvent) once per crossing; reaching the health floor warns once („Du bist geschwächt“)
// until health has recovered above the low threshold. Movement effects (no sprint, slower) are applied by the
// moving character from its own (mirrored) values; the server's speed check only bounds the maximum.
public sealed partial class GameAuthority
{
    /// <summary>Fewer seconds than this between two throttled VitalsEvents only after eating or drinking.</summary>
    public const double VitalsMinInterval = 1.0;
    /// <summary>A changed value is reported after at most this many seconds (clients see decay within ~4 s).</summary>
    public const double VitalsMaxSilence = 4.0;
    /// <summary>A change of at least this many points is reported after <see cref="VitalsMinInterval"/>.</summary>
    public const float VitalsSendDelta = 0.5f;
    /// <summary>Extra drinking reach (metres) beyond Balancing.DrinkReach, for movement latency.</summary>
    public const double DrinkSlack = ReachSlack;
    /// <summary>The clicked point must lie at least this far below the water level to count as water.</summary>
    public const float DrinkMinDepth = 0.05f;
    /// <summary>A level warning is re-armed when the value is this many points above the threshold again.</summary>
    const float LevelHysteresis = 1f;

    /// <summary>Per-player bookkeeping of the vitals rules (throttling, warning state).</summary>
    sealed class VitalsTrack
    {
        public float SentFood, SentWater, SentHealth;
        public double SentAt;
        public VitalsLevel FoodLevel, WaterLevel;
        public bool Weakened;
    }

    readonly Dictionary<int, VitalsTrack> _vitalsTrack = new();
    double _vitalsClock;

    /// <summary>True if (x, z) is water a player can drink from (terrain below the water level).</summary>
    public bool IsDrinkableWater(double x, double z) =>
        GroundAt != null && double.IsFinite(x) && double.IsFinite(z) && GroundAt(x, z) < WaterLevel - DrinkMinDepth;

    /// <summary>A player entered (p.Vitals is set).</summary>
    void PlayerAddedVitals(int netId, Player p)
    {
        var b = Balancing.Current;
        // No event now: the joining client gets its values with the welcome (or shares the object).
        _vitalsTrack[netId] = new VitalsTrack
        {
            SentFood = p.Vitals.Food,
            SentWater = p.Vitals.Water,
            SentHealth = p.Vitals.Health,
            SentAt = _vitalsClock,
            Weakened = VitalsRules.IsWeakened(p.Vitals, b),
            FoodLevel = VitalsRules.Level(p.Vitals.Food, b),
            WaterLevel = VitalsRules.Level(p.Vitals.Water, b),
        };
    }

    /// <summary>A player left (called before the entry is removed).</summary>
    void PlayerRemovedVitals(int netId, Player p) => _vitalsTrack.Remove(netId);

    /// <summary>ConsumeSlotCommand / DrinkCommand; true if the command was one of them.</summary>
    bool HandleVitals(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case ConsumeSlotCommand c:
                Consume(netId, p, c.Slot);
                return true;
            case DrinkCommand d:
                Drink(netId, p, d.X, d.Z);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Lets food and water of every player decay (see <see cref="Tick"/>).</summary>
    void TickVitals(double dt)
    {
        _vitalsClock += dt;
        var b = Balancing.Current;
        float food = b.FoodPerSecond * (float)SeasonHunger, water = b.WaterPerSecond; // 0.19: the hero gets hungry faster in winter
        foreach (var (netId, p) in _players)
        {
            if (NeedsEnabled && HeroAboard(netId)) { } // 0.40: provisions aboard: hunger and thirst pause on a ship
            else if (NeedsEnabled) p.Vitals.Decay(dt, food, water);
            else if (p.Vitals.Food < PlayerVitals.Max || p.Vitals.Water < PlayerVitals.Max) p.Vitals.Set(PlayerVitals.Max, PlayerVitals.Max); // 0.11: needs off
            bool meal = p.Vitals.MealSeconds > 0f;
            p.Vitals.UpdateHealth(dt, b);
            HealAtHome49(netId, p, dt, b); // 0.49: faster at the town centre (GameAuthority.HeroDeath49.cs)
            if (!_vitalsTrack.TryGetValue(netId, out var track)) continue;
            CheckLevels(netId, p, track, b);
            SendVitals(netId, p, track, force: meal && p.Vitals.MealSeconds <= 0f); // 0.40: the end of a meal is told at once
        }
    }

    // ---------------------------------------------------------------- eating and drinking

    void Consume(int netId, Player p, int slot)
    {
        var stack = p.Inventory[slot];
        if (stack.IsEmpty)
        {
            SyncInventory(netId, p); // the sender's view of the inventory is out of date
            return;
        }
        var def = ItemDatabase.Get(stack.Item);
        string refusal = VitalsRules.ConsumeRefusal(def, p.Vitals);
        if (refusal != null)
        {
            Sink?.Send(netId, new NoticeEvent(refusal, true));
            return;
        }
        if (!p.Inventory.TakeOne(slot)) return;
        p.Vitals.Set(p.Vitals.Food + def.Food, p.Vitals.Water + def.Water);
        MealRules.Eat(p.Vitals, def); // 0.40: health recovers faster for a short time
        SyncInventory(netId, p);
        AfterIntake(netId, p);
    }

    void Drink(int netId, Player p, double x, double z)
    {
        if (!double.IsFinite(x) || !double.IsFinite(z)) return;
        var b = Balancing.Current;
        if (!IsDrinkableWater(x, z))
        {
            Sink?.Send(netId, new NoticeEvent(VitalsRules.TextNoWater, true));
            return;
        }
        if (Distance(p, x, z) > PlayerRadius + b.DrinkReach + DrinkSlack)
        {
            Sink?.Send(netId, new NoticeEvent(TextTooFar, true));
            return;
        }
        if (!VitalsRules.HasRoom(p.Vitals.Water))
        {
            Sink?.Send(netId, new NoticeEvent(VitalsRules.TextNotThirsty, true));
            return;
        }
        p.Vitals.Set(p.Vitals.Food, p.Vitals.Water + b.DrinkAmount);
        AfterIntake(netId, p);
    }

    /// <summary>After eating or drinking: re-arm the warnings that no longer apply and report the values at once.</summary>
    void AfterIntake(int netId, Player p)
    {
        if (!_vitalsTrack.TryGetValue(netId, out var track))
        {
            Sink?.Send(netId, new VitalsEvent(p.Vitals.Food, p.Vitals.Water, p.Vitals.Health));
            return;
        }
        CheckLevels(netId, p, track, Balancing.Current);
        SendVitals(netId, p, track, force: true);
    }

    // ---------------------------------------------------------------- warnings and events

    /// <summary>Warns once when a value falls into a worse level; a better level is taken silently (with hysteresis).</summary>
    void CheckLevels(int netId, Player p, VitalsTrack track, Balancing b)
    {
        track.FoodLevel = Step(netId, p.Vitals.Food, track.FoodLevel, b, VitalsRules.TextHungry, VitalsRules.TextStarving);
        track.WaterLevel = Step(netId, p.Vitals.Water, track.WaterLevel, b, VitalsRules.TextThirsty, VitalsRules.TextParched);
        if (!track.Weakened && VitalsRules.IsWeakened(p.Vitals, b) && !HeroIsDown(netId)) // 0.14: not while lying defeated
        {
            track.Weakened = true;
            Sink?.Send(netId, new NoticeEvent(VitalsRules.TextWeakened, true));
        }
        else if (track.Weakened && p.Vitals.Health >= b.VitalsLowThreshold + LevelHysteresis)
        {
            track.Weakened = false;
        }
    }

    VitalsLevel Step(int netId, float value, VitalsLevel old, Balancing b, string lowText, string emptyText)
    {
        var now = VitalsRules.Level(value, b);
        if (now > old)
        {
            Sink?.Send(netId, new NoticeEvent(now == VitalsLevel.Empty ? emptyText : lowText, true));
            Events?.Publish(new VitalsLow(netId, lowText == VitalsRules.TextThirsty ? "water" : "food", now == VitalsLevel.Empty));
            return now;
        }
        if (now == old) return old;
        // Better again: Empty → Low as soon as above 0, Low → Ok only a little above the threshold.
        if (now == VitalsLevel.Ok && value < b.VitalsLowThreshold + LevelHysteresis) return VitalsLevel.Low;
        return now;
    }

    /// <summary>Sends a VitalsEvent if forced or if the throttling rules allow it and something changed.</summary>
    void SendVitals(int netId, Player p, VitalsTrack track, bool force)
    {
        float food = p.Vitals.Food, water = p.Vitals.Water, health = p.Vitals.Health;
        float delta = Math.Max(Math.Max(Math.Abs(food - track.SentFood), Math.Abs(water - track.SentWater)), Math.Abs(health - track.SentHealth));
        if (!force)
        {
            if (delta <= 0f) return;
            double since = _vitalsClock - track.SentAt;
            bool due = since >= VitalsMaxSilence || (since >= VitalsMinInterval && delta >= VitalsSendDelta);
            if (!due) return;
        }
        track.SentFood = food;
        track.SentWater = water;
        track.SentHealth = health;
        track.SentAt = _vitalsClock;
        Sink?.Send(netId, new VitalsEvent(food, water, health, p.Vitals.MealSeconds, p.Vitals.MealRegen));
    }
}
