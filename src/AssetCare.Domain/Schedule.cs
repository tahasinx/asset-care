namespace AssetCare.Domain;

public enum Interval { Day, Week, Month, Year }

/// <summary>Every so many days, weeks, months or years, every so many running hours, or whichever comes first.</summary>
public sealed record Schedule(int? Every, Interval Unit, decimal? EveryMeter)
{
    public void Check()
    {
        if (Every is null && EveryMeter is null) throw new RuleException("plan.interval");
        if (Every is < 1 or > 1000) throw new RuleException("plan.interval");
        if (EveryMeter is <= 0 or > 10_000_000) throw new RuleException("plan.meter");
    }

    public DateOnly? NextByDate(DateOnly last) => Every is not { } n ? null : Unit switch
    {
        Interval.Day => last.AddDays(n),
        Interval.Week => last.AddDays(7 * n),
        // The last day of a short month stands in for a day it does not have: 31 January + 1 month = 28 February.
        Interval.Month => last.AddMonths(n),
        _ => last.AddYears(n),
    };

    /// <summary>
    /// The day this work is due. Running hours become a date through the machine's recent use, so a planner sees
    /// one calendar. A machine that stands still is never due by hours.
    /// </summary>
    public DateOnly? Due(DateOnly last, decimal lastMeter, decimal meter, decimal perDay, DateOnly today)
    {
        var byDate = NextByDate(last);
        DateOnly? byMeter = null;
        if (EveryMeter is { } every)
        {
            var left = lastMeter + every - meter;
            if (left <= 0) byMeter = today;
            else if (perDay > 0 && left / perDay < 36_500) byMeter = today.AddDays((int)Math.Floor(left / perDay));
        }
        return byDate is { } a && byMeter is { } b ? (a < b ? a : b) : byDate ?? byMeter;
    }
}

public sealed record Reading(DateTimeOffset At, decimal Value);

public static class Meter
{
    /// <summary>Average use per day over the readings of the last weeks. One reading says nothing about use.</summary>
    public static decimal PerDay(IEnumerable<Reading> readings, DateTimeOffset now, int days = 60)
    {
        var recent = readings.Where(r => r.At >= now.AddDays(-days)).OrderBy(r => r.At).ToList();
        if (recent.Count < 2) return 0;
        var span = (decimal)(recent[^1].At - recent[0].At).TotalDays;
        return span < 1 ? 0 : (recent[^1].Value - recent[0].Value) / span;
    }

    /// <summary>A meter only counts up. A jump of more than a day's worth of hours for each day passed is a typing mistake.</summary>
    public static void Check(decimal previous, decimal next, DateTimeOffset previousAt, DateTimeOffset at, bool hours)
    {
        if (next < previous) throw new RuleException("meter.backwards", previous);
        var most = Math.Max(1, Math.Ceiling((decimal)(at - previousAt).TotalHours));
        if (hours && previous > 0 && next - previous > most) throw new RuleException("meter.tooFast", most);
    }
}
