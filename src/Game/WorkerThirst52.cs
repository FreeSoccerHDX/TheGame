namespace Gnomeworks.Game;

/// <summary>
/// 0.52.1: workers drink from the water stock of their village, a little and wherever they are; without water they get slow,
/// never ill. One well with a worker (30 water a minute) is enough for 30 workers. Counts only with the world's hunger/thirst switch.
/// </summary>
public static class WorkerThirstRules
{
    /// <summary>A worker drinks one water this often (play seconds).</summary>
    public const double DrinkEvery = 60;
    /// <summary>Without water he is thirsty from here on (play seconds since the last drink).</summary>
    public const double ThirstyAfter = 300;
    /// <summary>While the store is dry he looks again this often.</summary>
    public const double RetrySeconds = 5;
    /// <summary>Speed share of a thirsty worker.</summary>
    public const double ThirstySpeed = 0.75;
    /// <summary>The village is told again this often at most.</summary>
    public const double TellEvery = 300;

    public const string TextThirsty = "Kein Wasser im Dorflager: Arbeiter sind durstig und arbeiten langsamer. Ein Brunnen mit Arbeiter hilft.";
}
