using AssetCare.Api.Data;
using AssetCare.Domain;

namespace AssetCare.Api.Services;

public sealed record LocationView(Guid Id, string Name, Guid? ParentId, string Path, int Assets);
public sealed record LocationInput(string Name, Guid? ParentId);
public sealed record AssetRow(Guid Id, string Code, string Name, string Category, string Location, Criticality Criticality, AssetState State, DateTimeOffset? DownSince, int OpenWork, string MeterUnit, decimal MeterValue);
public sealed record AssetInput(string Code, string Name, Guid? LocationId, string? Category, string? Maker, string? Model, string? Serial, DateOnly? BoughtOn, long Price, int? LifeYears, Criticality Criticality, string? MeterUnit, string? Notes);
public sealed record AssetDetail(AssetRow Asset, Guid? LocationId, string Maker, string Model, string Serial, DateOnly? BoughtOn, long? Price, int? LifeYears, string Notes, string? LabelToken, Worth? Worth, long? CostLastYear,
    ReliabilityFigures LastYear, decimal MeterPerDay, IReadOnlyList<Reading> Readings, IReadOnlyList<FileView> Files, IReadOnlyList<WorkRow> Work, IReadOnlyList<ScheduleView> Schedules, IReadOnlyList<OutageView> Outages);
public sealed record OutageView(DateTimeOffset From, DateTimeOffset? To, bool Planned, int? Work);
public sealed record Label(Guid Id, string Code, string Name, string Location, string Token);

public static class Assets
{
    public static async Task<IReadOnlyList<LocationView>> Locations(Ctx c)
    {
        var all = await c.Db.List(c.Db.Query<Location>());
        var used = (await c.Db.List(c.Db.Query<Asset>().Where(a => a.State != AssetState.Retired).Select(a => a.LocationId))).Where(l => l is not null).CountBy(l => l!.Value).ToDictionary(x => x.Key, x => x.Value);
        return [.. all.Select(l => new LocationView(l.Id, l.Name, l.ParentId, PathOf(all, l.Id), used.GetValueOrDefault(l.Id))).OrderBy(l => l.Path, StringComparer.CurrentCultureIgnoreCase)];
    }

    public static async Task<IReadOnlyList<LocationView>> SaveLocation(Ctx c, Guid? id, LocationInput input)
    {
        var name = Guard.Text(input.Name, 80, "location.name");
        var all = await c.Db.List(c.Db.Query<Location>());
        if (input.ParentId is { } parent && all.All(l => l.Id != parent)) throw new NotFoundException("location");
        if (id is { } known)
        {
            var location = all.Find(l => l.Id == known) ?? throw new NotFoundException("location");
            // A hall cannot stand inside one of its own rooms.
            for (var at = input.ParentId; at is { } up; at = all.Find(l => l.Id == up)?.ParentId) if (up == known) throw new RuleException("location.loop");
            (location.Name, location.ParentId) = (name, input.ParentId);
        }
        else all.Add(c.Db.Add(new Location { Name = name, ParentId = input.ParentId }));
        c.Note(id is null ? "location.add" : "location.change", name);
        return [.. all.Select(l => new LocationView(l.Id, l.Name, l.ParentId, PathOf(all, l.Id), 0)).OrderBy(l => l.Path, StringComparer.CurrentCultureIgnoreCase)];
    }

    public static async Task<bool> RemoveLocation(Ctx c, Guid id)
    {
        var location = await c.Find<Location>(id, "location");
        if (await c.Db.Count(c.Db.Query<Asset>().Where(a => a.LocationId == id)) > 0 || await c.Db.Count(c.Db.Query<Location>().Where(l => l.ParentId == id)) > 0) throw new RuleException("location.used");
        c.Db.Remove(location);
        c.Note("location.remove", location.Name);
        return true;
    }

    public static async Task<IReadOnlyList<AssetRow>> List(Ctx c, bool retired)
    {
        var assets = await c.Db.List(c.Db.Query<Asset>().Where(a => retired ? a.State == AssetState.Retired : a.State != AssetState.Retired).OrderBy(a => a.Code));
        return await Rows(c, assets);
    }

    public static async Task<IReadOnlyList<AssetRow>> Rows(Ctx c, IReadOnlyList<Asset> assets)
    {
        var places = await c.Db.List(c.Db.Query<Location>());
        var open = (await c.Db.List(c.Db.Query<WorkOrder>().Where(w => w.Status != WorkStatus.Done && w.Status != WorkStatus.Cancelled).Select(w => w.AssetId))).CountBy(a => a).ToDictionary(x => x.Key, x => x.Value);
        var down = (await c.Db.List(c.Db.Query<Downtime>().Where(d => d.To == null))).GroupBy(d => d.AssetId).ToDictionary(g => g.Key, g => g.Min(d => d.From));
        return [.. assets.Select(a => new AssetRow(a.Id, a.Code, a.Name, a.Category, a.LocationId is { } l ? PathOf(places, l) : "", a.Criticality, a.State, down.TryGetValue(a.Id, out var since) ? since : null, open.GetValueOrDefault(a.Id), a.MeterUnit, a.MeterValue))];
    }

    public static async Task<AssetDetail> Get(Ctx c, Guid id)
    {
        var a = await c.Find<Asset>(id, "asset");
        var year = c.Now.AddDays(-365);
        var readings = await c.Db.List(c.Db.Query<MeterReading>().Where(r => r.AssetId == id).OrderByDescending(r => r.At).Take(60));
        var outages = await c.Db.List(c.Db.Query<Downtime>().Where(d => d.AssetId == id && (d.To == null || d.To > year)).OrderByDescending(d => d.From));
        var work = await c.Db.List(c.Db.Query<WorkOrder>().Where(w => w.AssetId == id).OrderByDescending(w => w.Number).Take(50));
        var cost = (await c.Db.List(c.Db.Query<WorkEntry>().Where(e => e.AssetId == id && e.At > year && e.Cost != 0).Select(e => e.Cost))).Sum();
        var schedules = await c.Db.List(c.Db.Query<MaintenanceSchedule>().Where(s => s.AssetId == id));
        // Nobody can be blamed for the time before the machine was here.
        var since = a.BoughtOn is { } bought && new DateTimeOffset(bought.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) is var day && day > year && day < c.Now ? day : year;
        var perDay = Meter.PerDay(readings.Select(r => new Reading(r.At, r.Value)), c.Now);
        var numbers = work.ToDictionary(w => w.Id, w => w.Number);
        return new((await Rows(c, [a]))[0], a.LocationId, a.Maker, a.Model, a.Serial, a.BoughtOn, c.Manages ? a.Price : null, a.LifeYears, a.Notes, c.Manages ? a.LabelToken : null,
            c.Manages ? Value.Assess(a.Price, a.BoughtOn, a.LifeYears, cost, c.Today) : null, c.Manages ? cost : null,
            Reliability.For(outages.Select(d => new Outage(d.From, d.To, d.Planned)), since, c.Now), perDay,
            [.. readings.OrderBy(r => r.At).Select(r => new Reading(r.At, r.Value))], await Files.Of(c, c.Db.Query<StoredFile>().Where(f => f.AssetId == id)),
            await Work.Rows(c, work), [.. schedules.Select(s => Schedules.View(c, s, a, perDay)).OrderBy(s => s.DueOn ?? DateOnly.MaxValue)],
            [.. outages.Take(20).Select(d => new OutageView(d.From, d.To, d.Planned, d.WorkOrderId is { } w && numbers.TryGetValue(w, out var n) ? n : null))]);
    }

    public static async Task<Guid> Save(Ctx c, Guid? id, AssetInput input)
    {
        if (input.LocationId is { } place) await c.Find<Location>(place, "location");
        if (input.LifeYears is < 1 or > 100) throw new RuleException("asset.life");
        if (input.BoughtOn > c.Today) throw new RuleException("asset.bought");
        Asset a;
        if (id is { } known) a = await c.Find<Asset>(known, "asset");
        else
        {
            Plans.CheckRoom(c.Limits.Assets, await c.Db.Count(c.Db.Query<Asset>().Where(x => x.State != AssetState.Retired)), "assets");
            a = c.Db.Add(new Asset { Code = Guard.Code(input.Code, "asset.code"), Name = "", LabelToken = Secrets.New(16) });
        }
        a.Name = Guard.Text(input.Name, 120, "asset.name");
        (a.LocationId, a.BoughtOn, a.Price, a.LifeYears, a.Criticality) = (input.LocationId, input.BoughtOn, Guard.Money(input.Price), input.LifeYears, input.Criticality);
        (a.Category, a.Maker, a.Model, a.Serial) = (Guard.Optional(input.Category, 60, "text.long"), Guard.Optional(input.Maker, 80, "text.long"), Guard.Optional(input.Model, 80, "text.long"), Guard.Optional(input.Serial, 80, "text.long"));
        (a.MeterUnit, a.Notes) = (Guard.Optional(input.MeterUnit, 10, "text.long"), Guard.Optional(input.Notes, 2000, "text.long"));
        c.Note(id is null ? "asset.add" : "asset.change", a.Code, a.Name);
        return a.Id;
    }

    /// <summary>A machine that is sold or scrapped keeps its history. Its plans stop and its open work is called off.</summary>
    public static async Task<bool> Retire(Ctx c, Guid id, bool retired)
    {
        var a = await c.Find<Asset>(id, "asset");
        if (retired == (a.State == AssetState.Retired)) return true;
        if (!retired) Plans.CheckRoom(c.Limits.Assets, await c.Db.Count(c.Db.Query<Asset>().Where(x => x.State != AssetState.Retired)), "assets");
        a.State = retired ? AssetState.Retired : AssetState.Running;
        if (retired)
        {
            foreach (var s in await c.Db.List(c.Db.Query<MaintenanceSchedule>().Where(s => s.AssetId == id && s.Active))) s.Active = false;
            foreach (var w in await c.Db.List(c.Db.Query<WorkOrder>().Where(w => w.AssetId == id && w.Status != WorkStatus.Done && w.Status != WorkStatus.Cancelled))) w.Status = WorkStatus.Cancelled;
            foreach (var d in await c.Db.List(c.Db.Query<Downtime>().Where(d => d.AssetId == id && d.To == null))) d.To = c.Now;
        }
        c.Note(retired ? "asset.retire" : "asset.return", a.Code);
        return true;
    }

    /// <summary>A lost or copied label stops working at once.</summary>
    public static async Task<bool> NewLabel(Ctx c, Guid id)
    {
        var a = await c.Find<Asset>(id, "asset");
        a.LabelToken = Secrets.New(16);
        c.Note("asset.label", a.Code);
        return true;
    }

    public static async Task<IReadOnlyList<Label>> Labels(Ctx c)
    {
        var places = await c.Db.List(c.Db.Query<Location>());
        return [.. (await c.Db.List(c.Db.Query<Asset>().Where(a => a.State != AssetState.Retired).OrderBy(a => a.Code))).Select(a => new Label(a.Id, a.Code, a.Name, a.LocationId is { } l ? PathOf(places, l) : "", a.LabelToken))];
    }

    public static async Task<FileView> AddFile(Ctx c, Guid id, FileInput input)
    {
        var a = await c.Find<Asset>(id, "asset");
        var f = Files.Store(c, input, asset: id);
        c.Note("file.add", a.Code, f.Name);
        return new(f.Id, f.Name, f.Type, f.Size, f.At, f.By);
    }

    /// <summary>A reading may arrive late, from a phone without a network. Then it only fills in the history.</summary>
    public static async Task Read(Ctx c, Asset a, decimal value, DateTimeOffset at)
    {
        if (a.MeterUnit.Length == 0) throw new RuleException("meter.none");
        if (value is < 0 or > 1_000_000_000) throw new RuleException("meter.value");
        var before = await c.Db.First(c.Db.Query<MeterReading>().Where(r => r.AssetId == a.Id && r.At <= at).OrderByDescending(r => r.At));
        var after = await c.Db.First(c.Db.Query<MeterReading>().Where(r => r.AssetId == a.Id && r.At > at).OrderBy(r => r.At));
        if (before is not null) Meter.Check(before.Value, value, before.At, at, a.MeterUnit == "h");
        if (after is not null && value > after.Value) throw new RuleException("meter.backwards", value);
        c.Db.Add(new MeterReading { AssetId = a.Id, Value = value, At = at, By = c.By });
        if (after is null) (a.MeterValue, a.MeterAt) = (value, at);
    }

    internal static string PathOf(IReadOnlyList<Location> all, Guid id)
    {
        var names = new List<string>();
        for (var at = all.FirstOrDefault(l => l.Id == id); at is not null && names.Count < 10; at = all.FirstOrDefault(l => l.Id == at.ParentId)) names.Insert(0, at.Name);
        return string.Join(" / ", names);
    }
}
