namespace Kanabol.Application.Features.Chat.Tools;

/// <summary>
/// The percentiles of the estimate (SPEC section 27.3), interpolated between the two ranks around them, so the
/// median of an even count is the mean of the two in the middle, as the reports' median is (section 5.1.1).
/// </summary>
public static class Percentiles
{
    /// <summary>The value at share (0 to 1) of the values, which needn't be sorted. There has to be at least one.</summary>
    public static double Of(IReadOnlyCollection<double> values, double share)
    {
        ArgumentOutOfRangeException.ThrowIfZero(values.Count);
        ArgumentOutOfRangeException.ThrowIfLessThan(share, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(share, 1);

        var sorted = values.Order().ToArray();
        var rank = share * (sorted.Length - 1);
        var below = (int)Math.Floor(rank);
        var above = (int)Math.Ceiling(rank);
        return sorted[below] + ((rank - below) * (sorted[above] - sorted[below]));
    }
}
