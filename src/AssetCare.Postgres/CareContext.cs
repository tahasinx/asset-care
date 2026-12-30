using System.Linq.Expressions;
using System.Text.Json;
using AssetCare.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AssetCare.Postgres;

/// <summary>
/// One table for each kind of row. Every query is narrowed to one company here, and a second time by the
/// database's own row security (see the Separation migration), so a mistake in one place does not open the other.
/// </summary>
public sealed class CareContext(DbContextOptions<CareContext> options, Guid? company = null) : DbContext(options)
{
    private readonly Guid? _company = company;

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<decimal>().HavePrecision(18, 4);
        configurationBuilder.Properties<string>().HaveMaxLength(200);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        Table<Company>(modelBuilder, "Companies", e => e.HasQueryFilter(x => _company == null || x.Id == _company));
        Table<User>(modelBuilder, "Users", e =>
        {
            e.HasQueryFilter(x => _company == null || x.CompanyId == _company);
            e.Property(x => x.PasswordHash).HasMaxLength(500);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        });
        Owned<Invite>(modelBuilder, "Invites");
        Owned<ApiKey>(modelBuilder, "ApiKeys");
        Owned<Location>(modelBuilder, "Locations", e => Parent<Location, Location>(e, x => new { x.CompanyId, x.ParentId }));
        Owned<Asset>(modelBuilder, "Assets", e =>
        {
            e.Property(x => x.Notes).HasMaxLength(2000);
            Parent<Asset, Location>(e, x => new { x.CompanyId, x.LocationId });
        });
        Owned<MeterReading>(modelBuilder, "MeterReadings", e =>
        {
            Parent<MeterReading, Asset>(e, x => new { x.CompanyId, x.AssetId });
            e.HasIndex(x => new { x.AssetId, x.At });
        });
        Owned<MaintenanceSchedule>(modelBuilder, "Schedules", e =>
        {
            e.Ignore(x => x.Rule);
            e.Property(x => x.Description).HasMaxLength(4000);
            Json(e.Property(x => x.Checks));
            Parent<MaintenanceSchedule, Asset>(e, x => new { x.CompanyId, x.AssetId });
            Person(e, x => x.AssigneeId);
        });
        Owned<WorkOrder>(modelBuilder, "WorkOrders", e =>
        {
            e.Property(x => x.Description).HasMaxLength(4000);
            e.Property(x => x.Resolution).HasMaxLength(4000);
            Json(e.Property(x => x.Checks));
            Parent<WorkOrder, Asset>(e, x => new { x.CompanyId, x.AssetId });
            Parent<WorkOrder, MaintenanceSchedule>(e, x => new { x.CompanyId, x.ScheduleId });
            Person(e, x => x.AssigneeId);
            e.HasIndex(x => new { x.CompanyId, x.Status });
        });
        Owned<Downtime>(modelBuilder, "Downtimes", e =>
        {
            Parent<Downtime, Asset>(e, x => new { x.CompanyId, x.AssetId });
            Parent<Downtime, WorkOrder>(e, x => new { x.CompanyId, x.WorkOrderId });
            e.ToTable(t => t.HasCheckConstraint("CK_Downtimes_Order", "\"To\" >= \"From\""));
        });
        Owned<Fault>(modelBuilder, "Faults", e =>
        {
            e.Property(x => x.Text).HasMaxLength(1000);
            e.Property(x => x.Answer).HasMaxLength(500);
            Parent<Fault, Asset>(e, x => new { x.CompanyId, x.AssetId });
            Parent<Fault, WorkOrder>(e, x => new { x.CompanyId, x.WorkOrderId });
            Person(e, x => x.UserId);
        });
        Owned<Part>(modelBuilder, "Parts", e =>
        {
            e.Ignore(x => x.Level);
            e.ToTable(t => t.HasCheckConstraint("CK_Parts_Quantity", "\"Quantity\" >= 0"));
        });
        Owned<StoredFile>(modelBuilder, "Files", e =>
        {
            Parent<StoredFile, Asset>(e, x => new { x.CompanyId, x.AssetId });
            Parent<StoredFile, WorkOrder>(e, x => new { x.CompanyId, x.WorkOrderId });
            Parent<StoredFile, Fault>(e, x => new { x.CompanyId, x.FaultId });
        });
        Owned<FileContent>(modelBuilder, "FileContents", e => Parent<FileContent, StoredFile>(e, x => new { x.CompanyId, x.Id }));
        Owned<WorkEntry>(modelBuilder, "WorkEntries", e =>
        {
            e.Property(x => x.Text).HasMaxLength(2000);
            Parent<WorkEntry, WorkOrder>(e, x => new { x.CompanyId, x.WorkOrderId });
            Parent<WorkEntry, Asset>(e, x => new { x.CompanyId, x.AssetId });
            Parent<WorkEntry, Part>(e, x => new { x.CompanyId, x.PartId });
            Parent<WorkEntry, StoredFile>(e, x => new { x.CompanyId, x.FileId });
            Person(e, x => x.UserId);
            e.HasIndex(x => new { x.CompanyId, x.At });
        });
        Owned<StockMove>(modelBuilder, "StockMoves", e =>
        {
            Parent<StockMove, Part>(e, x => new { x.CompanyId, x.PartId });
            Parent<StockMove, WorkOrder>(e, x => new { x.CompanyId, x.WorkOrderId });
        });
        Owned<DoneAction>(modelBuilder, "DoneActions");
        Owned<Activity>(modelBuilder, "Activities", e =>
        {
            Json(e.Property(x => x.Values));
            e.HasIndex(x => new { x.CompanyId, x.At });
        });
        // The index carries the name of the rule it guards, which is also the code of the message people get.
        foreach (var rule in Unique.Rules) modelBuilder.Entity(rule.Row).HasIndex([.. Columns(rule.Key)], rule.Error).IsUnique();
    }

    private static EntityTypeBuilder<T> Table<T>(ModelBuilder model, string name, Action<EntityTypeBuilder<T>>? more = null) where T : Row
    {
        var entity = model.Entity<T>();
        entity.ToTable(name).HasKey(x => x.Id);
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.Version).IsConcurrencyToken();
        more?.Invoke(entity);
        return entity;
    }

    private void Owned<T>(ModelBuilder model, string name, Action<EntityTypeBuilder<T>>? more = null) where T : CompanyRow
    {
        var entity = Table<T>(model, name);
        entity.HasQueryFilter(x => _company == null || x.CompanyId == _company);
        entity.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        more?.Invoke(entity);
    }

    /// <summary>The company is part of the key, so the database itself refuses a row that points into another company.</summary>
    private static void Parent<T, TParent>(EntityTypeBuilder<T> entity, Expression<Func<T, object?>> key) where T : CompanyRow where TParent : CompanyRow =>
        entity.HasOne<TParent>().WithMany().HasForeignKey(key).HasPrincipalKey(p => new { p.CompanyId, p.Id }).OnDelete(DeleteBehavior.Restrict);

    private static void Person<T>(EntityTypeBuilder<T> entity, Expression<Func<T, object?>> key) where T : class => entity.HasOne<User>().WithMany().HasForeignKey(key).OnDelete(DeleteBehavior.Restrict);

    private static IEnumerable<string> Columns(LambdaExpression key) => key.Body is NewExpression many ? many.Members!.Select(m => m.Name) : [((MemberExpression)key.Body).Member.Name];

    /// <summary>Lists that are only ever read and written whole stay in one column.</summary>
    private static void Json<T>(PropertyBuilder<IReadOnlyList<T>> property)
    {
        property.HasColumnType("jsonb").HasConversion(
            list => JsonSerializer.Serialize(list, JsonSerializerOptions.Default),
            text => JsonSerializer.Deserialize<List<T>>(text, JsonSerializerOptions.Default)!,
            new ValueComparer<IReadOnlyList<T>>((a, b) => a!.SequenceEqual(b!), list => list.Count, list => list));
        property.Metadata.SetMaxLength(null);
    }
}

/// <summary>Lets "dotnet ef migrations add" run without a server.</summary>
public sealed class CareContextFactory : IDesignTimeDbContextFactory<CareContext>
{
    public CareContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<CareContext>().UseNpgsql("Host=design-time-only").Options);
}
