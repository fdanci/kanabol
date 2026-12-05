using System.Globalization;
using System.Text.Json;

namespace Kanabol.Application.Features.Chat.Tools;

/// <summary>
/// The period a tool's arguments give (SPEC sections 20.3 and 21.2): whole days, written as yyyy-MM-dd in "from"
/// and "to", both included and both optional. The days are those of the work schedule's time zone, so the period
/// starts at midnight there and ends at the midnight after its last day: [Start, End). A day in which the clock
/// changes is 23 or 25 hours long, and still one day.
/// </summary>
public sealed record ToolPeriod(DateOnly? From, DateOnly? To)
{
    public const string DayFormat = "yyyy-MM-dd";

    /// <summary>False, with what is wrong in the words the model reads, for a day written another way or a period that ends before it starts.</summary>
    public static bool TryRead(JsonElement root, out ToolPeriod period, out string problem)
    {
        period = new ToolPeriod(null, null);
        problem = "";
        if (!TryReadDay(root, "from", out var from) || !TryReadDay(root, "to", out var to))
        {
            problem = "from și to sunt zile scrise ca AAAA-LL-ZZ.";
            return false;
        }

        if (from is not null && to is not null && to < from)
        {
            problem = "Perioada se termină înainte să înceapă: to e înaintea lui from.";
            return false;
        }

        period = new ToolPeriod(from, to);
        return true;
    }

    /// <summary>
    /// The period with both its days, for a tool that can't run without them (SPEC section 21.2). With neither, the
    /// last days of that count, today included, as the Reports page opens. With From alone, up to today, or that
    /// one day when it is still to come. With To alone, the days of that count which end on it.
    /// </summary>
    public ToolPeriod Whole(DateOnly today, int days) => (From, To) switch
    {
        (not null, not null) => this,
        (null, null) => new ToolPeriod(today.AddDays(1 - days), today),
        ({ } from, null) => new ToolPeriod(from, from > today ? from : today),
        (null, { } to) => new ToolPeriod(to.AddDays(1 - days), to),
    };

    /// <summary>The midnight From starts at, on the zone's clock. Null without From.</summary>
    public DateTimeOffset? Start(TimeZoneInfo zone) => From is { } day ? StartOf(day, zone) : null;

    /// <summary>The midnight after To, which is no longer in the period. Null without To.</summary>
    public DateTimeOffset? End(TimeZoneInfo zone) => To is { } day ? StartOf(day.AddDays(1), zone) : null;

    /// <summary>The day an instant falls on in the zone, as the model reads it.</summary>
    public static string Day(DateTimeOffset instant, TimeZoneInfo zone) => Written(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime));

    public static string Written(DateOnly day) => day.ToString(DayFormat, CultureInfo.InvariantCulture);

    /// <summary>Midnight of the day, with the offset the zone has then; the cost calculator cuts its periods so too.</summary>
    public static DateTimeOffset StartOf(DateOnly day, TimeZoneInfo zone)
    {
        var midnight = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(midnight, zone.GetUtcOffset(midnight));
    }

    private static bool TryReadDay(JsonElement root, string name, out DateOnly? day)
    {
        day = null;
        if (ToolJson.Text(root, name) is not { } written)
        {
            return true;
        }

        if (!DateOnly.TryParseExact(written, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var read))
        {
            return false;
        }

        day = read;
        return true;
    }
}
