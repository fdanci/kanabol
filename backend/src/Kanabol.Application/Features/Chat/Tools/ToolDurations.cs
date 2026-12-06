using System.Globalization;

namespace Kanabol.Application.Features.Chat.Tools;

/// <summary>
/// Durations and shares as a tool writes them for the model (SPEC section 21.8): in words, rounded as the Reports
/// page rounds them, so the answer quotes what the page shows and the model converts nothing. The reports give
/// whole seconds, and a model asked to turn 502,457 seconds into days makes mistakes a person can't see.
/// </summary>
public static class ToolDurations
{
    private const long MinutesInHour = 60;
    private const long MinutesInDay = 24 * MinutesInHour;

    /// <summary>Time gone by on the calendar: "5 zile 2 h" from a day up, "5 h 20 min" under a day, "35 min" under an hour. Null for nothing to measure.</summary>
    public static string? Elapsed(long? seconds)
    {
        if (seconds is not { } given)
        {
            return null;
        }

        var minutes = Minutes(given);
        if (minutes < MinutesInDay)
        {
            return HoursAndMinutes(minutes);
        }

        var days = minutes / MinutesInDay;
        var hours = minutes % MinutesInDay / MinutesInHour;
        return hours == 0 ? Days(days) : string.Create(CultureInfo.InvariantCulture, $"{Days(days)} {hours} h");
    }

    /// <summary>Time worked or estimated, in the hours of the work schedule, so never in days: "40 h", "2 h 30 min", "35 min".</summary>
    public static string Worked(long seconds) => HoursAndMinutes(Minutes(seconds));

    /// <summary>A share as a whole percent: "75 %". Null when there is nothing to take a share of.</summary>
    public static string? Share(double? share) =>
        share is { } given ? string.Create(CultureInfo.InvariantCulture, $"{Whole(given * 100)} %") : null;

    /// <summary>Worked against estimated, as a whole percent with its sign: "+42 %" over the estimate, "-21 %" under it. Null without an estimate.</summary>
    public static string? Deviation(long estimatedSeconds, long workedSeconds)
    {
        if (estimatedSeconds <= 0)
        {
            return null;
        }

        var percent = Whole((workedSeconds - estimatedSeconds) / (double)estimatedSeconds * 100);
        return string.Create(CultureInfo.InvariantCulture, $"{(percent > 0 ? "+" : "")}{percent} %");
    }

    /// <summary>
    /// Worked against estimated as a multiple, with one decimal and a Romanian comma: "de 1,4 ori estimarea", "de 0,8
    /// ori estimarea" under it (SPEC section 27.3).
    /// </summary>
    public static string Times(double ratio) =>
        string.Create(CultureInfo.InvariantCulture, $"de {Whole(ratio * 10) / 10d:0.0} ori estimarea").Replace('.', ',');

    private static string HoursAndMinutes(long minutes)
    {
        var hours = minutes / MinutesInHour;
        var rest = minutes % MinutesInHour;
        if (hours == 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{rest} min");
        }

        return rest == 0
            ? string.Create(CultureInfo.InvariantCulture, $"{hours} h")
            : string.Create(CultureInfo.InvariantCulture, $"{hours} h {rest} min");
    }

    /// <summary>"1 zi", "2 zile", "20 de zile": Romanian puts "de" after a number that ends in 00 or in 20 to 99.</summary>
    private static string Days(long days)
    {
        var ending = days % 100;
        var unit = days == 1 ? "zi" : days < 20 || ending is >= 1 and <= 19 ? "zile" : "de zile";
        return string.Create(CultureInfo.InvariantCulture, $"{days} {unit}");
    }

    private static long Minutes(long seconds) => Whole(seconds / 60d);

    /// <summary>Rounded as JavaScript's Math.round does, the page's rounding: a half goes up.</summary>
    private static long Whole(double value) => (long)Math.Floor(value + 0.5);
}
