using AssetCare.Api.Data;
using AssetCare.Domain;

namespace AssetCare.Api.Services;

public sealed record FaultView(Guid Id, Guid AssetId, string AssetCode, string AssetName, string Text, string Reporter, string Contact, bool StopsMachine, DateTimeOffset At, FaultStatus Status, string Answer, int? Work, Guid? WorkId, bool Repaired, IReadOnlyList<FileView> Photos);
public sealed record AcceptInput(string Title, Priority Priority, Guid? AssigneeId, DateOnly? DueOn);
public sealed record DeclineInput(string Answer);
public sealed record PublicAsset(string Code, string Name, string Company, bool Down);
public sealed record PublicFault(string Text, string Name, string? Contact, bool StopsMachine, FileInput? Photo);

public static class Faults
{
    public static async Task<Fault> Report(Ctx c, Asset a, string? text, string reporter, string? contact, bool stops, FileInput? photo, DateTimeOffset at)
    {
        if (a.State == AssetState.Retired) throw new RuleException("asset.retired");
        var fault = c.Db.Add(new Fault { AssetId = a.Id, Text = Guard.Text(text, 1000, "fault.text"), Reporter = Guard.Text(reporter, 80, "fault.name"), Contact = Guard.Optional(contact, 80, "text.long"), UserId = c.UserId, StopsMachine = stops, At = at });
        if (photo is not null) Files.Store(c, photo, fault: fault.Id);
        // Somebody the company knows may say that a machine stands still. A passer-by with a label only reports it.
        if (stops && c.UserId is not null) await Down(c, a, at, null);
        c.Note("fault.report", a.Code, fault.Text.Length > 80 ? fault.Text[..80] : fault.Text);
        return fault;
    }

    private static async Task Down(Ctx c, Asset a, DateTimeOffset at, Guid? work)
    {
        a.State = AssetState.Down;
        var open = await c.Db.First(c.Db.Query<Downtime>().Where(d => d.AssetId == a.Id && d.To == null && !d.Planned));
        if (open is null) c.Db.Add(new Downtime { AssetId = a.Id, WorkOrderId = work, From = at, Planned = false });
        else open.WorkOrderId ??= work;
    }

    public static async Task<IReadOnlyList<FaultView>> List(Ctx c)
    {
        var query = c.Db.Query<Fault>();
        if (c.Role == Role.Reporter) query = query.Where(f => f.UserId == c.UserId);
        var faults = await c.Db.List(query.OrderByDescending(f => f.At).Take(200));
        var ids = faults.Select(f => f.Id).ToList();
        var assetIds = faults.Select(f => f.AssetId).Distinct().ToList();
        var assets = (await c.Db.List(c.Db.Query<Asset>().Where(a => assetIds.Contains(a.Id)))).ToDictionary(a => a.Id);
        var workIds = faults.Where(f => f.WorkOrderId != null).Select(f => f.WorkOrderId!.Value).ToList();
        var work = (await c.Db.List(c.Db.Query<WorkOrder>().Where(w => workIds.Contains(w.Id)))).ToDictionary(w => w.Id);
        var photos = (await c.Db.List(c.Db.Query<StoredFile>().Where(f => f.FaultId != null && ids.Contains(f.FaultId.Value)))).ToLookup(f => f.FaultId!.Value, f => new FileView(f.Id, f.Name, f.Type, f.Size, f.At, f.By));
        return [.. faults.OrderBy(f => f.Status != FaultStatus.New).ThenByDescending(f => f.At).Select(f => new FaultView(f.Id, f.AssetId, assets[f.AssetId].Code, assets[f.AssetId].Name, f.Text, f.Reporter, f.Contact, f.StopsMachine, f.At, f.Status, f.Answer,
            f.WorkOrderId is { } w ? work[w].Number : null, f.WorkOrderId, f.WorkOrderId is { } id && work[id].Status == WorkStatus.Done, [.. photos[f.Id]]))];
    }

    public static async Task<Guid> Accept(Ctx c, Guid id, AcceptInput input)
    {
        var fault = await Open(c, id);
        var a = await c.Find<Asset>(fault.AssetId, "asset");
        if (a.State == AssetState.Retired) throw new RuleException("asset.retired");
        await Work.CheckAssignee(c, input.AssigneeId);
        var w = await Work.Add(c, a, input.Title, $"{fault.Text}\n{fault.Reporter} {fault.Contact}".Trim(), WorkKind.Repair, input.Priority, input.AssigneeId, input.DueOn, fault.StopsMachine, []);
        (fault.Status, fault.WorkOrderId) = (FaultStatus.Accepted, w.Id);
        // The clock starts when the fault was reported, not when somebody found the time to read it.
        if (fault.StopsMachine) await Down(c, a, fault.At, w.Id);
        c.Note("fault.accept", a.Code, $"#{w.Number}");
        return w.Id;
    }

    public static async Task<bool> Decline(Ctx c, Guid id, DeclineInput input)
    {
        var fault = await Open(c, id);
        (fault.Status, fault.Answer) = (FaultStatus.Declined, Guard.Text(input.Answer, 500, "fault.answer"));
        var a = await c.Find<Asset>(fault.AssetId, "asset");
        // The stop this report opened was no stop after all, unless some job is dealing with it by now.
        foreach (var d in await c.Db.List(c.Db.Query<Downtime>().Where(d => d.AssetId == a.Id && d.To == null && d.WorkOrderId == null && d.From == fault.At)))
        {
            c.Db.Remove(d);
            if (a.State == AssetState.Down && await c.Db.Count(c.Db.Query<Downtime>().Where(x => x.AssetId == a.Id && x.To == null && x.Id != d.Id)) == 0) a.State = AssetState.Running;
        }
        c.Note("fault.decline", a.Code, fault.Answer);
        return true;
    }

    private static async Task<Fault> Open(Ctx c, Guid id)
    {
        var fault = await c.Find<Fault>(id, "fault");
        return fault.Status == FaultStatus.New ? fault : throw new RuleException("fault.answered");
    }
}

/// <summary>For whoever scans the label on a machine, without an account.</summary>
public sealed class PublicReports(Runner run)
{
    public async Task<PublicAsset> Find(string token)
    {
        var (company, asset) = await Resolve(token);
        return await run.For(company, "", null, null, async c => { var a = await c.Find<Asset>(asset, "label"); return new PublicAsset(a.Code, a.Name, c.Company.Name, a.State == AssetState.Down); });
    }

    public async Task<bool> Report(string token, PublicFault input)
    {
        var (company, asset) = await Resolve(token);
        return await run.For(company, "QR", null, null, async c => { await Faults.Report(c, await c.Find<Asset>(asset, "label"), input.Text, input.Name, input.Contact, input.StopsMachine, input.Photo, c.Now); return true; });
    }

    private Task<(Guid Company, Guid Asset)> Resolve(string token) => run.Platform(async (db, _) =>
        await db.First(db.Query<Asset>().Where(a => a.LabelToken == token && a.State != AssetState.Retired)) is { } a ? (a.CompanyId, a.Id) : throw new NotFoundException("label"));
}
