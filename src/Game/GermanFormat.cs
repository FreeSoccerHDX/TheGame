using System.Globalization;
using System.Runtime.CompilerServices;

namespace Gnomeworks.Game;

/// <summary>
/// 0.42: German number and date formats without the system's culture data. The game runs with
/// <c>InvariantGlobalization</c> (no ICU on Linux, smaller runtime), where <c>CultureInfo.GetCultureInfo("de-DE")</c>
/// does not exist: this culture is the invariant one with German separators, names and patterns. It is also the
/// current culture of every thread, so plain <c>$"{x:0.0}"</c> shows "1,5" on every PC, as on a German Windows before.
/// Machine data (saves, JSON, network, logs that are parsed) use <see cref="CultureInfo.InvariantCulture"/> explicitly.
/// Sorting with this culture is ordinal (umlauts after Z).
/// </summary>
public static class GermanFormat
{
    public static readonly CultureInfo Culture = Create();

    static CultureInfo Create()
    {
        var c = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        var n = c.NumberFormat;
        n.NumberDecimalSeparator = n.CurrencyDecimalSeparator = n.PercentDecimalSeparator = ",";
        n.NumberGroupSeparator = n.CurrencyGroupSeparator = n.PercentGroupSeparator = ".";
        n.PercentPositivePattern = 0; // "50 %"
        n.PercentNegativePattern = 0; // "-50 %"
        n.CurrencySymbol = "€";
        n.CurrencyPositivePattern = 3; // "5 €"
        n.CurrencyNegativePattern = 8; // "-5 €"
        n.NaNSymbol = "n. def.";
        var d = c.DateTimeFormat;
        d.DateSeparator = ".";
        d.TimeSeparator = ":";
        d.ShortDatePattern = "dd.MM.yyyy";
        d.LongDatePattern = "dddd, d. MMMM yyyy";
        d.ShortTimePattern = "HH:mm";
        d.LongTimePattern = "HH:mm:ss";
        d.FullDateTimePattern = "dddd, d. MMMM yyyy HH:mm:ss";
        d.MonthDayPattern = "d. MMMM";
        d.YearMonthPattern = "MMMM yyyy";
        d.AMDesignator = d.PMDesignator = "";
        d.FirstDayOfWeek = System.DayOfWeek.Monday;
        d.CalendarWeekRule = CalendarWeekRule.FirstFourDayWeek;
        d.DayNames = new[] { "Sonntag", "Montag", "Dienstag", "Mittwoch", "Donnerstag", "Freitag", "Samstag" };
        d.AbbreviatedDayNames = new[] { "So", "Mo", "Di", "Mi", "Do", "Fr", "Sa" };
        d.ShortestDayNames = d.AbbreviatedDayNames;
        var months = new[] { "Januar", "Februar", "März", "April", "Mai", "Juni", "Juli", "August", "September", "Oktober", "November", "Dezember", "" };
        var shortMonths = new[] { "Jan", "Feb", "Mär", "Apr", "Mai", "Jun", "Jul", "Aug", "Sep", "Okt", "Nov", "Dez", "" };
        d.MonthNames = d.MonthGenitiveNames = months;
        d.AbbreviatedMonthNames = d.AbbreviatedMonthGenitiveNames = shortMonths;
        return CultureInfo.ReadOnly(c);
    }

    /// <summary>Makes <see cref="Culture"/> the culture of this and every new thread. Runs when the assembly loads.</summary>
    [ModuleInitializer]
    public static void UseEverywhere()
    {
        CultureInfo.DefaultThreadCurrentCulture = Culture;
        CultureInfo.DefaultThreadCurrentUICulture = Culture;
        CultureInfo.CurrentCulture = Culture;
        CultureInfo.CurrentUICulture = Culture;
    }
}
