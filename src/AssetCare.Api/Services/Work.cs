using AssetCare.Api.Data;
using AssetCare.Domain;

namespace AssetCare.Api.Services;

public sealed record WorkRow(Guid Id, int Number, string Title, WorkKind Kind, Priority Priority, WorkStatus Status, Guid AssetId, string AssetCode, string AssetName, AssetState AssetState, Guid? AssigneeId, string? Assignee, DateOnly? DueOn, bool Overdue, DateTimeOffset CreatedAt, DateTimeOffset? DoneAt, long? Cost);
public sealed record EntryView(Guid Id, EntryKind Kind, DateTimeOffset At, string By, string Text, int Minutes, Guid? PartId, string? Part, decimal Quantity, long? Cost, Guid? FileId);
public sealed record WorkDetail(WorkRow Work, string Description, bool StopsMachine, DateTimeOffset? StartedAt, string Cause, string Resolution, IReadOnlyList<Check> Checks, IReadOnlyList<bool> OutOfRange, IReadOnlyList<EntryView> Entries, string AssetLocation, string MeterUnit, decimal MeterValue);
public sealed record WorkInput(Guid AssetId, string Title, string? Description, WorkKind Kind, Priority Priority, Guid? AssigneeId, DateOnly? DueOn, bool StopsMachine, IReadOnlyList<Check>? Checks);
public sealed record WorkChange(string Title, string? Description, Priority Priority, Guid? AssigneeId, DateOnly? DueOn);

/// <summary>
/// One thing a technician did. The phone gives it an id and says how long ago it was, so it can be sent late,
/// and sent twice, without harm.
/// </summary>
public sealed record ActionInput(Guid Id, string Kind, double AgeSeconds = 0, Guid? WorkId = null, Guid? AssetId = null, string? Text = null, string? Cause = null, int? Check = null, string? Answer = null,
    int Minutes = 0, Guid? PartId = null, decimal Quantity = 0, decimal Value = 0, long Cost = 0, bool Flag = false, FileInput? File = null);
public sealed record ActionOutcome(Guid Id, string Status, string? Error, IReadOnlyList<string> Values, Guid? WorkId);

public sealed record PhonePack(IReadOnlyList<WorkDetail> Work, IReadOnlyList<AssetRow> Assets, IReadOnlyList<PartChoice> Parts, DateTimeOffset At);
public sealed record PartChoice(Guid Id, string Code, string Name, string Unit, string Shelf, decimal Quantity);

public static class Work
{
    private static readonly TimeSpan Oldest = TimeSpan.FromDays(7);

    public static async Task<IReadOnlyList<WorkRow>> List(Ctx c, string show, Guid? assignee)
    {
        var all = c.Db.Query<WorkOrder>();
        if (assignee is { } who) all = all.Where(w => w.AssigneeId == who);
        var rows = await Rows(c, await c.Db.List(show switch
        {
            "done" => all.Where(w => w.Status == WorkStatus.Done).OrderByDescending(w => w.DoneAt).Take(200),
            "cancelled" => all.Where(w => w.Status == WorkStatus.Cancelled).OrderByDescending(w => w.Number).Take(200),
            _ => all.Where(w => w.Status != WorkStatus.Done && w.Status != WorkStatus.Cancelled),
        }));
        // Most pressing first: a machine that stands still, then priority, then the date.
        return show is "done" or "cancelled" ? rows : [.. rows.OrderByDescending(w => w.AssetState == AssetState.Down && w.Kind == WorkKind.Repair).ThenByDescending(w => w.Priority).ThenBy(w => w.DueOn ?? DateOnly.MaxValue).ThenBy(w => w.Number)];
    }

    public static async Task<IReadOnlyList<WorkRow>> Rows(Ctx c, IReadOnlyList<WorkOrder> work)
    {
        var ids = work.Select(w => w.AssetId).Distinct().ToList();
        var assets = (await c.Db.List(c.Db.Query<Asset>().Where(a => ids.Contains(a.Id)))).ToDictionary(a => a.Id);
        var people = await People(c);
        return [.. work.Select(w => Row(c, w, assets[w.AssetId], people))];
    }

    public static async Task<Dictionary<Guid, string>> People(Ctx c) => (await c.Db.List(c.Db.Query<User>())).ToDictionary(u => u.Id, u => u.Name);

    private static WorkRow Row(Ctx c, WorkOrder w, Asset a, Dictionary<Guid, string> people) => new(w.Id, w.Number, w.Title, w.Kind, w.Priority, w.Status, a.Id, a.Code, a.Name, a.State, w.AssigneeId,
        w.AssigneeId is { } id ? people.GetValueOrDefault(id) : null, w.DueOn, w.Status.IsOpen() && w.DueOn < c.Today, w.CreatedAt, w.DoneAt, c.Manages ? w.Cost : null);

    public static async Task<WorkDetail> Get(Ctx c, Guid id) => (await Details(c, [await c.Find<WorkOrder>(id, "work")]))[0];

    private static async Task<IReadOnlyList<WorkDetail>> Details(Ctx c, IReadOnlyList<WorkOrder> work)
    {
        var ids = work.Select(w => w.Id).ToList();
        var entries = (await c.Db.List(c.Db.Query<WorkEntry>().Where(e => ids.Contains(e.WorkOrderId)))).ToLookup(e => e.WorkOrderId);
        var parts = (await c.Db.List(c.Db.Query<Part>())).ToDictionary(p => p.Id, p => p.Name);
        var places = await c.Db.List(c.Db.Query<Location>());
        var assetIds = work.Select(w => w.AssetId).ToList();
        var assets = (await c.Db.List(c.Db.Query<Asset>().Where(a => assetIds.Contains(a.Id)))).ToDictionary(a => a.Id);
        var people = await People(c);
        return [.. work.Select(w =>
        {
            var a = assets[w.AssetId];
            return new WorkDetail(Row(c, w, a, people), w.Description, w.StopsMachine, w.StartedAt, w.Cause, w.Resolution, w.Checks, [.. w.Checks.Select(x => x.OutOfRange)],
                [.. entries[w.Id].OrderBy(e => e.At).ThenBy(e => e.Id).Select(e => new EntryView(e.Id, e.Kind, e.At, e.By, e.Text, e.Minutes, e.PartId, e.PartId is { } p ? parts.GetValueOrDefault(p) : null, e.Quantity, c.Manages ? e.Cost : null, e.FileId))],
                a.LocationId is { } l ? Assets.PathOf(places, l) : "", a.MeterUnit, a.MeterValue);
        })];
    }

    public static async Task<Guid> Create(Ctx c, WorkInput input)
    {
        var a = await c.Find<Asset>(input.AssetId, "asset");
        if (a.State == AssetState.Retired) throw new RuleException("asset.retired");
        await CheckAssignee(c, input.AssigneeId);
        var w = await Add(c, a, input.Title, input.Description, input.Kind, input.Priority, input.AssigneeId, input.DueOn, input.StopsMachine, CleanChecks(input.Checks));
        c.Note("work.create", $"#{w.Number}", w.Title, a.Code);
        return w.Id;
    }

    internal static async Task<WorkOrder> Add(Ctx c, Asset a, string title, string? description, WorkKind kind, Priority priority, Guid? assignee, DateOnly? due, bool stops, IReadOnlyList<Check> checks, Guid? schedule = null)
    {
        var last = await c.Db.First(c.Db.Query<WorkOrder>().OrderByDescending(w => w.Number));
        return c.Db.Add(new WorkOrder
        {
            Number = (last?.Number ?? 0) + 1, AssetId = a.Id, Title = Guard.Text(title, 160, "work.title"), Description = Guard.Optional(description, 4000, "text.long"), Kind = kind, Priority = priority,
            AssigneeId = assignee, DueOn = due, StopsMachine = stops, Checks = checks, CreatedAt = c.Now, ScheduleId = schedule,
        });
    }

    public static async Task<bool> Change(Ctx c, Guid id, WorkChange input)
    {
        var w = await c.Find<WorkOrder>(id, "work");
        if (!w.Status.IsOpen()) throw new RuleException("work.closed");
        await CheckAssignee(c, input.AssigneeId);
        (w.Title, w.Description, w.Priority, w.AssigneeId, w.DueOn) = (Guard.Text(input.Title, 160, "work.title"), Guard.Optional(input.Description, 4000, "text.long"), input.Priority, input.AssigneeId, input.DueOn);
        c.Note("work.change", $"#{w.Number}");
        return true;
    }

    internal static async Task CheckAssignee(Ctx c, Guid? id)
    {
        if (id is { } user && (await c.Db.First(c.Db.Query<User>().Where(u => u.Id == user)) is not { Active: true } person || person.Role == Role.Reporter)) throw new RuleException("work.assignee");
    }

    internal static IReadOnlyList<Check> CleanChecks(IReadOnlyList<Check>? checks)
    {
        if (checks is null) return [];
        if (checks.Count > 100) throw new RuleException("check.many", 100);
        return [.. checks.Select(x => x.Min > x.Max ? throw new RuleException("check.range", x.Text) : x with { Text = Guard.Text(x.Text, 200, "check.text"), Unit = Guard.Optional(x.Unit, 10, "text.long"), Answer = null })];
    }

    /// <summary>What a technician's phone needs to work without a network: their jobs, all machines, and the parts.</summary>
    public static async Task<PhonePack> Pack(Ctx c)
    {
        var mine = await c.Db.List(c.Db.Query<WorkOrder>().Where(w => w.Status != WorkStatus.Done && w.Status != WorkStatus.Cancelled && (w.AssigneeId == c.UserId || w.AssigneeId == null)).OrderBy(w => w.Number).Take(200));
        return new(await Details(c, mine), await Assets.List(c, false),
            [.. (await c.Db.List(c.Db.Query<Part>().Where(p => p.Active).OrderBy(p => p.Code))).Select(p => new PartChoice(p.Id, p.Code, p.Name, p.Unit, p.Shelf, p.Quantity))], c.Now);
    }

    /// <summary>Carries out one action, once.</summary>
    public static async Task<ActionOutcome> Act(Ctx c, ActionInput input)
    {
        if (input.Id == Guid.Empty) throw new RuleException("action.id");
        if (await c.Db.Count(c.Db.Query<DoneAction>().Where(d => d.Id == input.Id)) > 0) return new(input.Id, "duplicate", null, [], input.WorkId);
        var age = TimeSpan.FromSeconds(double.IsFinite(input.AgeSeconds) ? Math.Clamp(input.AgeSeconds, 0, Oldest.TotalSeconds + 1) : 0);
        if (age > Oldest) throw new RuleException("action.tooOld", Oldest.Days);
        var at = c.Now - age;
        c.Db.Add(new DoneAction { Id = input.Id, At = c.Now });

        if (input.Kind == "meter")
        {
            var asset = await c.Find<Asset>(input.AssetId ?? Guid.Empty, "asset");
            await Assets.Read(c, asset, input.Value, at);
            return new(input.Id, "saved", null, [], null);
        }
        if (input.Kind == "fault")
        {
            await Faults.Report(c, await c.Find<Asset>(input.AssetId ?? Guid.Empty, "asset"), input.Text, c.By, "", input.Flag, input.File, at);
            return new(input.Id, "saved", null, [], null);
        }

        var w = await c.Find<WorkOrder>(input.WorkId ?? Guid.Empty, "work");
        var a = await c.Find<Asset>(w.AssetId, "asset");
        switch (input.Kind)
        {
            case "start": await Start(c, w, a, at); break;
            case "wait": Step(c, w, WorkStatus.Waiting, at, Guard.Text(input.Text, 500, "work.reason")); break;
            case "finish": await Finish(c, w, a, input, at); break;
            case "cancel":
                if (!c.Manages) throw new RuleException("forbidden");
                Step(c, w, WorkStatus.Cancelled, at, Guard.Text(input.Text, 500, "work.reason"));
                await EndOutages(c, w, a, at);
                break;
            case "reopen":
                if (!c.Manages) throw new RuleException("forbidden");
                Step(c, w, w.Status == WorkStatus.Cancelled ? WorkStatus.Open : WorkStatus.InProgress, at, "");
                w.DoneAt = null;
                break;
            default:
                if (!w.Status.IsOpen()) throw new RuleException("work.closed");
                await Record(c, w, a, input, at);
                break;
        }
        return new(input.Id, "saved", null, [], w.Id);
    }

    private static async Task Start(Ctx c, WorkOrder w, Asset a, DateTimeOffset at)
    {
        Step(c, w, WorkStatus.InProgress, at, "");
        w.StartedAt ??= at;
        // Whoever starts a job nobody had takes it on.
        w.AssigneeId ??= c.UserId;
        if (w.StopsMachine && a.State == AssetState.Running)
        {
            a.State = AssetState.Down;
            c.Db.Add(new Downtime { AssetId = a.Id, WorkOrderId = w.Id, From = at, Planned = w.Kind != WorkKind.Repair });
        }
        await Task.CompletedTask;
    }

    private static async Task Finish(Ctx c, WorkOrder w, Asset a, ActionInput input, DateTimeOffset at)
    {
        WorkRules.CheckDone(w.Checks, input.Text);
        (w.Resolution, w.Cause) = (Guard.Text(input.Text, 4000, "work.resolution"), Guard.Optional(input.Cause, 200, "text.long"));
        Step(c, w, WorkStatus.Done, at, "");
        w.DoneAt = at;
        // Flag: the machine runs again. A repair can be done while the machine still waits for something else.
        if (input.Flag) await EndOutages(c, w, a, at, everything: true);
        if (w.ScheduleId is { } id && await c.Db.First(c.Db.Query<MaintenanceSchedule>().Where(s => s.Id == id)) is { } schedule)
        {
            schedule.LastOn = c.DayOf(at);
            schedule.LastMeter = a.MeterValue;
        }
        c.Note("work.done", $"#{w.Number}", a.Code);
    }

    private static async Task EndOutages(Ctx c, WorkOrder w, Asset a, DateTimeOffset at, bool everything = false)
    {
        var open = await c.Db.List(c.Db.Query<Downtime>().Where(d => d.AssetId == a.Id && d.To == null));
        foreach (var d in open.Where(d => everything || d.WorkOrderId == w.Id)) d.To = at < d.From ? d.From : at;
        if (open.All(d => d.To is not null) && a.State == AssetState.Down) a.State = AssetState.Running;
    }

    private static void Step(Ctx c, WorkOrder w, WorkStatus to, DateTimeOffset at, string reason)
    {
        WorkRules.CheckStep(w.Status, to);
        w.Status = to;
        Entry(c, w, EntryKind.Status, at, text: reason.Length > 0 ? $"{to}: {reason}" : $"{to}");
    }

    private static async Task Record(Ctx c, WorkOrder w, Asset a, ActionInput input, DateTimeOffset at)
    {
        switch (input.Kind)
        {
            case "check":
                if (input.Check is not { } index || index < 0 || index >= w.Checks.Count) throw new RuleException("check.missing");
                w.Checks = [.. w.Checks.Select((x, i) => i == index ? x.With(input.Answer) : x)];
                break;
            case "note": Entry(c, w, EntryKind.Note, at, text: Guard.Text(input.Text, 2000, "text.long")); break;
            case "time":
                if (input.Minutes is < 1 or > 24 * 60) throw new RuleException("time.minutes");
                var rate = c.UserId is { } me ? (await c.Find<User>(me, "user")).HourlyRate : 0;
                Entry(c, w, EntryKind.Time, at, text: Guard.Optional(input.Text, 500, "text.long"), minutes: input.Minutes, cost: (long)Math.Round(rate * input.Minutes / 60m, MidpointRounding.AwayFromZero));
                break;
            case "part": await UsePart(c, w, input, at); break;
            case "partBack": await ReturnPart(c, w, input, at); break;
            case "cost": Entry(c, w, EntryKind.Cost, at, text: Guard.Text(input.Text, 200, "cost.text"), cost: input.Cost > 0 ? Guard.Money(input.Cost) : throw new RuleException("money")); break;
            case "photo": Entry(c, w, EntryKind.Photo, at, text: Guard.Optional(input.Text, 200, "text.long"), file: Files.Store(c, input.File ?? throw new RuleException("file.type"), work: w.Id).Id); break;
            default: throw new RuleException("action.kind");
        }
    }

    private static async Task UsePart(Ctx c, WorkOrder w, ActionInput input, DateTimeOffset at)
    {
        var part = await c.Find<Part>(input.PartId ?? Guid.Empty, "part");
        part.Set(part.Level.Take(input.Quantity));
        c.Db.Add(new StockMove { PartId = part.Id, Kind = MoveKind.Used, Quantity = -input.Quantity, After = part.Quantity, UnitCost = part.AverageCost, WorkOrderId = w.Id, At = at, By = c.By });
        Entry(c, w, EntryKind.Part, at, part: part.Id, quantity: input.Quantity, cost: (long)Math.Round(input.Quantity * part.AverageCost, MidpointRounding.AwayFromZero));
    }

    /// <summary>Only what was taken for this job can come back from it, at the price it left with.</summary>
    private static async Task ReturnPart(Ctx c, WorkOrder w, ActionInput input, DateTimeOffset at)
    {
        var part = await c.Find<Part>(input.PartId ?? Guid.Empty, "part");
        var used = await c.Db.List(c.Db.Query<WorkEntry>().Where(e => e.WorkOrderId == w.Id && e.PartId == part.Id));
        var here = used.Sum(e => e.Kind == EntryKind.Part ? e.Quantity : -e.Quantity);
        if (input.Quantity > here) throw new RuleException("stock.notUsed", here);
        part.Set(part.Level.PutBack(input.Quantity));
        c.Db.Add(new StockMove { PartId = part.Id, Kind = MoveKind.Returned, Quantity = input.Quantity, After = part.Quantity, UnitCost = part.AverageCost, WorkOrderId = w.Id, At = at, By = c.By });
        var paid = used.Sum(e => e.Cost);
        Entry(c, w, EntryKind.PartBack, at, part: part.Id, quantity: input.Quantity, cost: -(long)Math.Round(paid * input.Quantity / here, MidpointRounding.AwayFromZero));
    }

    private static void Entry(Ctx c, WorkOrder w, EntryKind kind, DateTimeOffset at, string text = "", int minutes = 0, Guid? part = null, decimal quantity = 0, long cost = 0, Guid? file = null)
    {
        c.Db.Add(new WorkEntry { WorkOrderId = w.Id, AssetId = w.AssetId, Kind = kind, At = at, By = c.By, UserId = c.UserId, Text = text, Minutes = minutes, PartId = part, Quantity = quantity, Cost = cost, FileId = file });
        w.Cost += cost;
    }
}
