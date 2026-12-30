using AssetCare.Api.Data;
using AssetCare.Domain;

namespace AssetCare.Api.Services;

public sealed record AssetFigures(Guid Id, string Code, string Name, string Category, ReliabilityFigures Figures, long Cost);
public sealed record MonthCost(DateOnly Month, long Repair, long Planned);
public sealed record CauseCount(string Cause, int Jobs, long Cost);
public sealed record ReportView(DateOnly From, DateOnly To, double Availability, int Failures, double DownHours, double? HoursBetweenFailures, double? HoursToRepair, long Labour, long Parts, long Other, int Done, int DoneInTime, int PlannedDone, IReadOnlyList<AssetFigures> Assets, IReadOnlyList<MonthCost> Months, IReadOnlyList<CauseCount> Causes);

public sealed record OverviewView(DateOnly Today, int Assets, int Down, int NewFaults, int OpenWork, int Overdue, int DueThisWeek, int LowParts, int Mine, double Availability, IReadOnlyList<AssetRow> DownAssets, IReadOnlyList<WorkRow> Next, IReadOnlyList<MonthCost>? Months, IReadOnlyList<DayLoad> Week);
public sealed record DayLoad(DateOnly Day, int Jobs);

public static class Reports
{
    public static async Task<ReportView> Get(Ctx c, DateOnly from, DateOnly to)
    {
        if (to < from || to.DayNumber - from.DayNumber > 800) throw new RuleException("report.period");
        var (start, end) = (Midnight(c, from), Midnight(c, to.AddDays(1)));
        if (end > c.Now) end = c.Now;
        if (end <= start) throw new RuleException("report.period");
        var assets = await c.Db.List(c.Db.Query<Asset>().Where(a => a.State != AssetState.Retired));
        var outages = (await c.Db.List(c.Db.Query<Downtime>().Where(d => d.From < end && (d.To == null || d.To > start)))).ToLookup(d => d.AssetId);
        var entries = await c.Db.List(c.Db.Query<WorkEntry>().Where(e => e.At >= start && e.At < end && e.Cost != 0));
        var done = await c.Db.List(c.Db.Query<WorkOrder>().Where(w => w.Status == WorkStatus.Done && w.DoneAt >= start && w.DoneAt < end));
        var cost = entries.GroupBy(e => e.AssetId).ToDictionary(g => g.Key, g => g.Sum(e => e.Cost));
        var rows = assets.Select(a => new AssetFigures(a.Id, a.Code, a.Name, a.Category, Reliability.For(outages[a.Id].Select(d => new Outage(d.From, d.To, d.Planned)), Since(a, start, end), end), cost.GetValueOrDefault(a.Id))).ToList();
        var failures = rows.Sum(r => r.Figures.Failures);
        var hours = assets.Sum(a => (end - Since(a, start, end)).TotalHours);
        var down = rows.Sum(r => r.Figures.DownHours);
        var running = hours - down - rows.Sum(r => r.Figures.PlannedHours);
        return new(from, to, hours <= 0 ? 1 : running / hours, failures, down, failures == 0 ? null : running / failures, failures == 0 ? null : down / failures,
            Sum(EntryKind.Time), Sum(EntryKind.Part) + Sum(EntryKind.PartBack), Sum(EntryKind.Cost), done.Count, done.Count(w => w.DueOn is null || c.DayOf(w.DoneAt!.Value) <= w.DueOn), done.Count(w => w.Kind != WorkKind.Repair),
            [.. rows.OrderByDescending(r => r.Figures.DownHours).ThenByDescending(r => r.Cost)], await Months(c, to),
            [.. done.Where(w => w.Kind == WorkKind.Repair && w.Cause.Length > 0).GroupBy(w => w.Cause.Trim(), StringComparer.OrdinalIgnoreCase).Select(g => new CauseCount(g.Key, g.Count(), g.Sum(w => w.Cost))).OrderByDescending(x => x.Jobs).Take(8)]);

        long Sum(EntryKind kind) => entries.Where(e => e.Kind == kind).Sum(e => e.Cost);
    }

    /// <summary>A machine bought in the middle of the period is judged from the day it came.</summary>
    private static DateTimeOffset Since(Asset a, DateTimeOffset start, DateTimeOffset end) =>
        a.BoughtOn is { } day && new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) is var bought && bought > start && bought < end ? bought : start;

    private static DateTimeOffset Midnight(Ctx c, DateOnly day)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(local, c.Zone.GetUtcOffset(local)).ToUniversalTime();
    }

    private static async Task<IReadOnlyList<MonthCost>> Months(Ctx c, DateOnly to)
    {
        var first = new DateOnly(to.Year, to.Month, 1).AddMonths(-11);
        var (start, end) = (Midnight(c, first), Midnight(c, first.AddMonths(12)));
        var entries = await c.Db.List(c.Db.Query<WorkEntry>().Where(e => e.At >= start && e.At < end && e.Cost != 0));
        var ids = entries.Select(e => e.WorkOrderId).Distinct().ToList();
        var repairs = (await c.Db.List(c.Db.Query<WorkOrder>().Where(w => ids.Contains(w.Id) && w.Kind == WorkKind.Repair).Select(w => w.Id))).ToHashSet();
        var sums = entries.GroupBy(e => (Month: new DateOnly(c.DayOf(e.At).Year, c.DayOf(e.At).Month, 1), Repair: repairs.Contains(e.WorkOrderId))).ToDictionary(g => g.Key, g => g.Sum(e => e.Cost));
        return [.. Enumerable.Range(0, 12).Select(i => first.AddMonths(i)).Select(m => new MonthCost(m, sums.GetValueOrDefault((m, true)), sums.GetValueOrDefault((m, false))))];
    }

    public static async Task<OverviewView> Overview(Ctx c)
    {
        var assets = await Assets.List(c, false);
        var open = await Work.List(c, "open", null);
        var month = c.Now.AddDays(-30);
        var outages = await c.Db.List(c.Db.Query<Downtime>().Where(d => d.To == null || d.To > month));
        var lost = outages.GroupBy(d => d.AssetId).Sum(g => { var f = Reliability.For(g.Select(d => new Outage(d.From, d.To, d.Planned)), month, c.Now); return f.DownHours + f.PlannedHours; });
        return new(c.Today, assets.Count, assets.Count(a => a.State == AssetState.Down), await c.Db.Count(c.Db.Query<Fault>().Where(f => f.Status == FaultStatus.New)), open.Count, open.Count(w => w.Overdue),
            open.Count(w => w.DueOn >= c.Today && w.DueOn <= c.Today.AddDays(6)), (await Parts.List(c)).Count(p => p.Low), open.Count(w => w.AssigneeId == c.UserId), assets.Count == 0 ? 1 : 1 - lost / (assets.Count * 720),
            [.. assets.Where(a => a.State == AssetState.Down).OrderBy(a => a.DownSince)], [.. (c.Role == Role.Technician ? open.Where(w => w.AssigneeId == c.UserId || w.AssigneeId is null) : open).Take(8)],
            c.Manages ? await Months(c, c.Today) : null, [.. Enumerable.Range(0, 14).Select(i => c.Today.AddDays(i)).Select((d, i) => new DayLoad(d, open.Count(w => w.DueOn == d || (i == 0 && w.DueOn < d))))]);
    }
}
