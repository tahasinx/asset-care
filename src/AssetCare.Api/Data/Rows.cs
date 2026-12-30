using System.Linq.Expressions;
using AssetCare.Domain;

namespace AssetCare.Api.Data;

/// <summary>Version goes up with every change. Two people changing the same row at once cannot overwrite each other.</summary>
public abstract class Row
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public int Version { get; set; }
}

/// <summary>Belongs to one company. The session fills in which, so no service can get it wrong.</summary>
public abstract class CompanyRow : Row
{
    public Guid CompanyId { get; set; }
}

public enum Role { Owner, Manager, Technician, Reporter, Platform }

public sealed class Company : Row
{
    public required string Name { get; set; }
    public required string Currency { get; set; }
    public required string TimeZone { get; set; }
    public PlanName Plan { get; set; } = PlanName.Free;
    public PlanName? AskedFor { get; set; }
    public DateOnly? TrialEndsOn { get; set; }
    public bool Suspended { get; set; }
    public required DateTimeOffset Since { get; init; }
    public long FileBytes { get; set; }
}

/// <summary>An account. Staff of the service itself have no company.</summary>
public sealed class User : Row
{
    public Guid? CompanyId { get; init; }
    public required string Email { get; init; }
    public required string Name { get; set; }
    public required Role Role { get; set; }
    /// <summary>What an hour of this person costs, in hundredths.</summary>
    public long HourlyRate { get; set; }
    public bool Active { get; set; } = true;
    public string PasswordHash { get; set; } = "";
    /// <summary>Changes with the password and the role, which signs out every session opened before.</summary>
    public Guid Stamp { get; set; } = Guid.NewGuid();
}

/// <summary>Only a hash of the link's secret is kept, so the database does not hold anything that opens a door.</summary>
public sealed class Invite : CompanyRow
{
    public required string SecretHash { get; init; }
    public required string Email { get; init; }
    public required Role Role { get; init; }
    public required DateTimeOffset EndsAt { get; init; }
    public DateTimeOffset? UsedAt { get; set; }
}

public sealed class ApiKey : CompanyRow
{
    public required string Name { get; init; }
    public required string Prefix { get; init; }
    public required string SecretHash { get; init; }
    public required DateTimeOffset Since { get; init; }
    public DateTimeOffset? LastUsedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}

public sealed class Location : CompanyRow
{
    public required string Name { get; set; }
    public Guid? ParentId { get; set; }
}

public enum AssetState { Running, Down, Retired }
public enum Criticality { Low, Medium, High }

public sealed class Asset : CompanyRow
{
    public required string Code { get; init; }
    public required string Name { get; set; }
    public Guid? LocationId { get; set; }
    public string Category { get; set; } = "";
    public string Maker { get; set; } = "";
    public string Model { get; set; } = "";
    public string Serial { get; set; } = "";
    public DateOnly? BoughtOn { get; set; }
    public long Price { get; set; }
    public int? LifeYears { get; set; }
    public Criticality Criticality { get; set; } = Criticality.Medium;
    public AssetState State { get; set; } = AssetState.Running;
    /// <summary>What the meter counts, such as h or km. Empty when there is none.</summary>
    public string MeterUnit { get; set; } = "";
    public decimal MeterValue { get; set; }
    public DateTimeOffset? MeterAt { get; set; }
    public string Notes { get; set; } = "";
    /// <summary>The secret in the QR label. Whoever scans it may report a fault, and nothing else.</summary>
    public required string LabelToken { get; set; }
}

public sealed class MeterReading : CompanyRow
{
    public required Guid AssetId { get; init; }
    public required decimal Value { get; init; }
    public required DateTimeOffset At { get; init; }
    public required string By { get; init; }
}

public sealed class Downtime : CompanyRow
{
    public required Guid AssetId { get; init; }
    public Guid? WorkOrderId { get; set; }
    public required DateTimeOffset From { get; init; }
    public DateTimeOffset? To { get; set; }
    public required bool Planned { get; init; }
}

public enum FaultStatus { New, Accepted, Declined }

/// <summary>A report that something is wrong, from anybody. A manager turns it into work, or says why not.</summary>
public sealed class Fault : CompanyRow
{
    public required Guid AssetId { get; init; }
    public required string Text { get; init; }
    public required string Reporter { get; init; }
    public string Contact { get; init; } = "";
    public Guid? UserId { get; init; }
    public required bool StopsMachine { get; init; }
    public required DateTimeOffset At { get; init; }
    public FaultStatus Status { get; set; } = FaultStatus.New;
    public string Answer { get; set; } = "";
    public Guid? WorkOrderId { get; set; }
}

public enum WorkKind { Repair, Preventive, Inspection, Improvement }

public sealed class WorkOrder : CompanyRow
{
    public required int Number { get; init; }
    public required Guid AssetId { get; init; }
    public required string Title { get; set; }
    public string Description { get; set; } = "";
    public required WorkKind Kind { get; init; }
    public Priority Priority { get; set; } = Priority.Normal;
    public WorkStatus Status { get; set; } = WorkStatus.Open;
    public Guid? AssigneeId { get; set; }
    public DateOnly? DueOn { get; set; }
    public Guid? ScheduleId { get; init; }
    /// <summary>For planned work: the machine has to stand still for it.</summary>
    public bool StopsMachine { get; set; }
    public required DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? DoneAt { get; set; }
    public string Cause { get; set; } = "";
    public string Resolution { get; set; } = "";
    public IReadOnlyList<Check> Checks { get; set; } = [];
    public long Cost { get; set; }
}

public enum EntryKind { Note, Time, Part, PartBack, Cost, Status, Photo }

/// <summary>Everything that happened on a job, in order: notes, hours, parts, bills and steps.</summary>
public sealed class WorkEntry : CompanyRow
{
    public required Guid WorkOrderId { get; init; }
    public required Guid AssetId { get; init; }
    public required EntryKind Kind { get; init; }
    public required DateTimeOffset At { get; init; }
    public required string By { get; init; }
    public Guid? UserId { get; init; }
    public string Text { get; init; } = "";
    public int Minutes { get; init; }
    public Guid? PartId { get; init; }
    public decimal Quantity { get; init; }
    public long Cost { get; init; }
    public Guid? FileId { get; init; }
}

public sealed class MaintenanceSchedule : CompanyRow
{
    public required Guid AssetId { get; init; }
    public required string Title { get; set; }
    public string Description { get; set; } = "";
    public int? Every { get; set; }
    public Interval Unit { get; set; } = Interval.Month;
    public decimal? EveryMeter { get; set; }
    public required DateOnly LastOn { get; set; }
    public decimal LastMeter { get; set; }
    /// <summary>How many days before it is due the work appears.</summary>
    public int LeadDays { get; set; } = 7;
    public Guid? AssigneeId { get; set; }
    public bool StopsMachine { get; set; }
    public bool Active { get; set; } = true;
    public IReadOnlyList<Check> Checks { get; set; } = [];
    public Schedule Rule => new(Every, Unit, EveryMeter);
}

public sealed class Part : CompanyRow
{
    public required string Code { get; init; }
    public required string Name { get; set; }
    public string Unit { get; set; } = "";
    public string Shelf { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal Minimum { get; set; }
    public decimal AverageCost { get; set; }
    public bool Active { get; set; } = true;
    public StockLevel Level => new(Quantity, AverageCost);
    public void Set(StockLevel level) => (Quantity, AverageCost) = (level.Quantity, level.AverageCost);
}

public enum MoveKind { Received, Used, Returned, Counted }

public sealed class StockMove : CompanyRow
{
    public required Guid PartId { get; init; }
    public required MoveKind Kind { get; init; }
    public required decimal Quantity { get; init; }
    public required decimal After { get; init; }
    public decimal UnitCost { get; init; }
    public Guid? WorkOrderId { get; init; }
    public required DateTimeOffset At { get; init; }
    public required string By { get; init; }
}

public sealed class StoredFile : CompanyRow
{
    public Guid? AssetId { get; init; }
    public Guid? WorkOrderId { get; init; }
    public Guid? FaultId { get; init; }
    public required string Name { get; init; }
    public required string Type { get; init; }
    public required int Size { get; init; }
    public required DateTimeOffset At { get; init; }
    public required string By { get; init; }
}

/// <summary>Kept apart from the file's details, so that a list of files never drags their contents along.</summary>
public sealed class FileContent : CompanyRow
{
    public required byte[] Bytes { get; init; }
}

/// <summary>An action a phone has sent. Its id is made on the phone, so sending it twice cannot do it twice.</summary>
public sealed class DoneAction : CompanyRow
{
    public required DateTimeOffset At { get; init; }
}

/// <summary>Who did what, and when. Rows are added and never changed.</summary>
public sealed class Activity : CompanyRow
{
    public required DateTimeOffset At { get; init; }
    public required string By { get; init; }
    public required string Action { get; init; }
    public required string Subject { get; init; }
    public IReadOnlyList<string> Values { get; init; } = [];
}

/// <summary>What must be unique, stated once for the database and for the copy in memory.</summary>
public static class Unique
{
    public sealed record Rule(Type Row, string Error, LambdaExpression Key, Func<Row, object?> Read);

    public static readonly IReadOnlyList<Rule> Rules =
    [
        On<User>("user.emailTaken", u => u.Email),
        On<Asset>("asset.codeTaken", a => new { a.CompanyId, a.Code }),
        On<Asset>("asset.label", a => a.LabelToken),
        On<Part>("part.codeTaken", p => new { p.CompanyId, p.Code }),
        On<WorkOrder>("work.number", w => new { w.CompanyId, w.Number }),
        On<Invite>("invite.secret", i => i.SecretHash),
        On<ApiKey>("key.secret", k => k.SecretHash),
    ];

    private static Rule On<T>(string error, Expression<Func<T, object>> key) where T : Row
    {
        var read = key.Compile();
        return new(typeof(T), error, key, row => read((T)row));
    }
}
