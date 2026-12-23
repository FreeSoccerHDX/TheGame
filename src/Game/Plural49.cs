namespace Gnomeworks.Game;

/// <summary>
/// 0.49: the one place that chooses between singular and plural. Both variants are whole sentences or whole
/// phrases ("{0} Ladung liegt bereit" / "{0} Ladungen liegen bereit"), never word endings: another language has
/// other endings and other word orders. "{0}" is the number in German spelling, "{1}", "{2}" … are further values.
/// </summary>
public static class Plural
{
    /// <summary>The number as the player reads it ("1.250").</summary>
    public static string Number(long n) => n.ToString("N0", GermanFormat.Culture);

    /// <summary>The variant that belongs to <paramref name="n"/>, filled in.</summary>
    public static string Text(long n, string one, string many) => string.Format(GermanFormat.Culture, n is 1 or -1 ? one : many, Number(n));

    /// <summary>Same with further values for "{1}", "{2}" …</summary>
    public static string Text(long n, string one, string many, params object[] more)
    {
        var args = new object[more.Length + 1];
        args[0] = Number(n);
        more.CopyTo(args, 1);
        return string.Format(GermanFormat.Culture, n is 1 or -1 ? one : many, args);
    }

    public static string Workers(int n) => Text(n, "{0} Arbeiter", "{0} Arbeiter");
    public static string Soldiers(int n) => Text(n, "{0} Soldat", "{0} Soldaten");
    public static string SkillPoints(int n) => Text(n, "{0} Skillpunkt", "{0} Skillpunkte");
}
