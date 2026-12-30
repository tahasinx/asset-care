using AssetCare.Api.Data;
using AssetCare.Domain;

namespace AssetCare.Api.Services;

public sealed record ScheduleView(Guid Id, Guid AssetId, string AssetCode, string AssetName, string Title, string Description, int? Every, Interval Unit, decimal? EveryMeter, string MeterUnit, DateOnly LastOn, decimal LastMeter, DateOnly? DueOn, int LeadDays, Guid? AssigneeId, bool StopsMachine, bool Active, IReadOnlyList<Check> Checks);
public sealed record ScheduleInput(Guid AssetId, string Title, string? Description, int? Every, Interval Unit, decimal? EveryMeter, DateOnly? LastOn, decimal? LastMeter, int LeadDays, Guid? AssigneeId, bool StopsMachine, bool Active, IReadOnlyList<Check>? Checks);

public static class Schedules
{
    public static ScheduleView View(Ctx c, MaintenanceSchedule s, Asset a, decimal perDay) => new(s.Id, a.Id, a.Code, a.Name, s.Title, s.Description, s.Every, s.Unit, s.EveryMeter, a.MeterUnit, s.LastOn, s.LastMeter,
        s.Active ? s.Rule.Due(s.LastOn, s.LastMeter, a.MeterValue, perDay, c.Today) : null, s.LeadDays, s.AssigneeId, s.StopsMachine, s.Active, s.Checks);

    public static async Task<IReadOnlyList<ScheduleView>> List(Ctx c)
    {
        var assets = (await c.Db.List(c.Db.Query<Asset>())).ToDictionary(a => a.Id);
        var use = await Use(c);
        return [.. (await c.Db.List(c.Db.Query<MaintenanceSchedule>())).Select(s => View(c, s, assets[s.AssetId], use.GetValueOrDefault(s.AssetId))).OrderBy(s => s.DueOn ?? DateOnly.MaxValue).ThenBy(s => s.AssetCode, StringComparer.Ordinal)];
    }

    private static async Task<Dictionary<Guid, decimal>> Use(Ctx c)
    {
        var since = c.Now.AddDays(-60);
        return (await c.Db.List(c.Db.Query<MeterReading>().Where(r => r.At > since))).GroupBy(r => r.AssetId).ToDictionary(g => g.Key, g => Meter.PerDay(g.Select(r => new Reading(r.At, r.Value)), c.Now));
    }

    public static async Task<Guid> Save(Ctx c, Guid? id, ScheduleInput input)
    {
        new Schedule(input.Every, input.Unit, input.EveryMeter).Check();
        if (input.LeadDays is < 0 or > 365) throw new RuleException("plan.lead");
        var checks = Work.CleanChecks(input.Checks);
        await Work.CheckAssignee(c, input.AssigneeId);
        var s = id is { } known ? await c.Find<MaintenanceSchedule>(known, "schedule") : null;
        var a = await c.Find<Asset>(s?.AssetId ?? input.AssetId, "asset");
        if (a.State == AssetState.Retired) throw new RuleException("asset.retired");
        if (input.EveryMeter is not null && a.MeterUnit.Length == 0) throw new RuleException("meter.none");
        if (input.LastOn > c.Today) throw new RuleException("plan.last");
        s ??= c.Db.Add(new MaintenanceSchedule { AssetId = a.Id, Title = "", LastOn = c.Today, LastMeter = a.MeterValue });
        (s.Title, s.Description) = (Guard.Text(input.Title, 160, "work.title"), Guard.Optional(input.Description, 4000, "text.long"));
        (s.Every, s.Unit, s.EveryMeter, s.LastOn, s.LastMeter) = (input.Every, input.Unit, input.EveryMeter, input.LastOn ?? s.LastOn, input.LastMeter ?? s.LastMeter);
        (s.LeadDays, s.AssigneeId, s.StopsMachine, s.Active, s.Checks) = (input.LeadDays, input.AssigneeId, input.StopsMachine, input.Active, checks);
        c.Note(id is null ? "schedule.add" : "schedule.change", a.Code, s.Title);
        return s.Id;
    }

    /// <summary>
    /// Turns the next schedule that has come near into work. Never a second job while the first is still open: a
    /// machine that missed its service once does not need two.
    /// </summary>
    public static async Task<bool> MakeNext(Ctx c)
    {
        var waiting = (await c.Db.List(c.Db.Query<WorkOrder>().Where(w => w.ScheduleId != null && w.Status != WorkStatus.Done && w.Status != WorkStatus.Cancelled).Select(w => w.ScheduleId))).ToHashSet();
        var schedules = (await c.Db.List(c.Db.Query<MaintenanceSchedule>().Where(s => s.Active))).Where(s => !waiting.Contains(s.Id)).ToList();
        if (schedules.Count == 0) return false;
        var assets = (await c.Db.List(c.Db.Query<Asset>().Where(a => a.State != AssetState.Retired))).ToDictionary(a => a.Id);
        var use = await Use(c);
        foreach (var s in schedules)
        {
            if (!assets.TryGetValue(s.AssetId, out var a) || s.Rule.Due(s.LastOn, s.LastMeter, a.MeterValue, use.GetValueOrDefault(a.Id), c.Today) is not { } due || due > c.Today.AddDays(s.LeadDays)) continue;
            // A cancelled job was a decision to skip this turn, so the next one counts from there.
            var skipped = await c.Db.First(c.Db.Query<WorkOrder>().Where(w => w.ScheduleId == s.Id && w.Status == WorkStatus.Cancelled).OrderByDescending(w => w.Number));
            if (skipped?.DueOn >= due) { s.LastOn = skipped.DueOn!.Value; s.LastMeter = a.MeterValue; return true; }
            var person = s.AssigneeId is { } id && await c.Db.Count(c.Db.Query<User>().Where(u => u.Id == id && u.Active)) > 0 ? s.AssigneeId : null;
            var w = await Work.Add(c, a, s.Title, s.Description, WorkKind.Preventive, a.Criticality == Criticality.High ? Priority.High : Priority.Normal, person, due, s.StopsMachine, s.Checks, s.Id);
            c.Note("work.planned", $"#{w.Number}", w.Title, a.Code);
            return true;
        }
        return false;
    }
}

/// <summary>Looks after every company's schedules in turn.</summary>
public sealed partial class ScheduleWatch(Runner run, IConfiguration config, ILogger<ScheduleWatch> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(1, config.GetValue("Schedules:EverySeconds", 60))));
        do await Round(stoppingToken); while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task Round(CancellationToken stop = default)
    {
        try
        {
            foreach (var company in await run.Platform(async (db, _) => await db.List(db.Query<Company>().Where(x => !x.Suspended).Select(x => x.Id))))
            {
                // One company's trouble must not keep the others waiting.
                try { while (!stop.IsCancellationRequested && await run.For(company, "Asset Care", null, null, Schedules.MakeNext)) { } }
                catch (Exception e) when (e is not OperationCanceledException) { Failed(log, company, e); }
            }
        }
        catch (Exception e) when (e is not OperationCanceledException) { Failed(log, Guid.Empty, e); }
    }

    [LoggerMessage(LogLevel.Error, "Making planned work for company {Company} failed. Trying again.")]
    private static partial void Failed(ILogger log, Guid company, Exception error);
}
