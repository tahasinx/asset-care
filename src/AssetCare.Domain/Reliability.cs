namespace AssetCare.Domain;

/// <summary>Time a machine stood still. No end means that it still does.</summary>
public sealed record Outage(DateTimeOffset From, DateTimeOffset? To, bool Planned);
public sealed record ReliabilityFigures(int Failures, double DownHours, double PlannedHours, double Availability, double? HoursBetweenFailures, double? HoursToRepair);

public static class Reliability
{
    /// <summary>
    /// Figures for one machine over a period. Stops are cut to the period and overlapping ones are joined first:
    /// two people reporting the same breakdown must not double the time lost. Planned service is not a failure.
    /// </summary>
    public static ReliabilityFigures For(IEnumerable<Outage> stops, DateTimeOffset from, DateTimeOffset to)
    {
        if (to <= from) throw new RuleException("report.period");
        var cut = stops.Select(s => (From: Later(s.From, from), To: Earlier(s.To ?? to, to), s.Planned)).Where(s => s.To > s.From).ToList();
        var failures = Join(cut.Where(s => !s.Planned).Select(s => (s.From, s.To)));
        var all = Join(cut.Select(s => (s.From, s.To)));
        var down = Hours(failures);
        var total = (to - from).TotalHours;
        var standing = Hours(all);
        var running = total - standing;
        return new(failures.Count, down, standing - down, running / total, failures.Count == 0 ? null : running / failures.Count, failures.Count == 0 ? null : down / failures.Count);
    }

    private static List<(DateTimeOffset From, DateTimeOffset To)> Join(IEnumerable<(DateTimeOffset From, DateTimeOffset To)> parts)
    {
        var joined = new List<(DateTimeOffset From, DateTimeOffset To)>();
        foreach (var part in parts.OrderBy(p => p.From))
        {
            if (joined.Count > 0 && part.From <= joined[^1].To) joined[^1] = (joined[^1].From, Later(joined[^1].To, part.To));
            else joined.Add(part);
        }
        return joined;
    }

    private static double Hours(IEnumerable<(DateTimeOffset From, DateTimeOffset To)> parts) => parts.Sum(p => (p.To - p.From).TotalHours);
    private static DateTimeOffset Later(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
    private static DateTimeOffset Earlier(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;
}

public sealed record Worth(long BookValue, double AgeYears, double? CostShare, bool ConsiderReplacing);

public static class Value
{
    /// <summary>
    /// Straight-line book value, and whether another year of repairs still makes sense. A machine is worth a second
    /// look when a year of upkeep costs more than a third of a new one, or when it is worn out and still costs a tenth.
    /// </summary>
    public static Worth Assess(long price, DateOnly? boughtOn, int? lifeYears, long upkeepLastYear, DateOnly today)
    {
        var age = boughtOn is { } day ? Math.Max(0, (today.DayNumber - day.DayNumber) / 365.25) : 0;
        var used = lifeYears is > 0 ? Math.Min(1, age / lifeYears.Value) : 0;
        double? share = price > 0 ? upkeepLastYear / (double)price : null;
        return new((long)Math.Round(price * (1 - used)), age, share, share > 1.0 / 3 || (used >= 1 && share > 0.1));
    }
}
