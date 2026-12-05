namespace ModularSandbox.Game;

// 0.18 world option "Ereignisse" (world_config.json "events"): how often random world events are rolled
// (GameAuthority.EventIntensity scales data/events.json BaseChance). Worlds before 0.18 have no value = Normal.
// The scripted test runs keep random events off regardless (Main.InitWorldEvents).

/// <summary>Keys, German labels and chance factors of the world option "Ereignisse".</summary>
public static class EventIntensities
{
    public const string Off = "off", Rare = "rare", Normal = "normal", Often = "often";

    /// <summary>The options in the order of the "Neue Welt" dialog.</summary>
    public static readonly string[] All = { Off, Rare, Normal, Often };

    /// <summary>German label: "Aus", "Selten", "Normal", "Häufig".</summary>
    public static string Label(string key) => Key(key) switch
    {
        Off => "Aus",
        Rare => "Selten",
        Often => "Häufig",
        _ => "Normal",
    };

    /// <summary>The key of a saved value (also German labels); missing or unknown = Normal.</summary>
    public static string Key(string text) => text?.Trim().ToLowerInvariant() switch
    {
        "off" or "aus" or "0" => Off,
        "rare" or "selten" => Rare,
        "often" or "häufig" or "haeufig" or "frequent" => Often,
        _ => Normal,
    };

    /// <summary>Factor on the chance of random events (GameAuthority.EventIntensity).</summary>
    public static double Value(string text) => Key(text) switch
    {
        Off => 0.0,
        Rare => 0.5,
        Often => 2.0,
        _ => 1.0,
    };
}
