using Ecom.Api.Ai;

namespace Ecom.Api.Delivery;

public sealed record ZoneRule(string Name, string Keywords, int MinDays, int MaxDays);

/// <summary>
/// What the store can promise for an address. Configured = the store has set up delivery zones at all;
/// Serviceable = the address falls in one of them. The dates are Vietnam local dates.
/// </summary>
public sealed record DeliveryEstimate(
    bool Configured, bool Serviceable, string? Zone, int? MinDays, int? MaxDays,
    DateOnly? Earliest, DateOnly? Latest, bool AfterCutoff, int? CutoffHour, string? Window);

/// <summary>Pure functions: zone matching by address and the delivery date range. Easy to unit test.</summary>
public static class DeliveryEstimator
{
    private const int VietnamOffsetHours = 7;

    /// <summary>The first zone (zones come in priority order) with a keyword in the address. "*" matches everything.</summary>
    public static ZoneRule? Match(IEnumerable<ZoneRule> zones, string? address)
    {
        var padded = " " + ProductMatcher.Normalize(address) + " ";
        foreach (var zone in zones)
            foreach (var raw in zone.Keywords.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (raw == "*") return zone;
                var keyword = ProductMatcher.Normalize(raw);
                if (keyword.Length >= 2 && padded.Contains(" " + keyword + " ", StringComparison.Ordinal)) return zone;
            }
        return null;
    }

    /// <summary>Orders placed from the cut-off hour on (Vietnam time) are prepared the next day; the range then counts from that day.</summary>
    public static DeliveryEstimate Estimate(IReadOnlyList<ZoneRule> zones, int? cutoffHour, string? window, string? address, DateTime orderedAtUtc)
    {
        if (zones.Count == 0)
            return new DeliveryEstimate(false, false, null, null, null, null, null, false, cutoffHour, window);
        var zone = Match(zones, address);
        if (zone is null)
            return new DeliveryEstimate(true, false, null, null, null, null, null, false, cutoffHour, window);

        var local = orderedAtUtc.AddHours(VietnamOffsetHours);
        var after = cutoffHour is { } hour && local.Hour >= hour;
        var start = DateOnly.FromDateTime(local).AddDays(after ? 1 : 0);
        return new DeliveryEstimate(true, true, zone.Name, zone.MinDays, zone.MaxDays,
            start.AddDays(zone.MinDays), start.AddDays(zone.MaxDays), after, cutoffHour, window);
    }
}
