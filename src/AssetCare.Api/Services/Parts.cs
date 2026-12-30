using AssetCare.Api.Data;
using AssetCare.Domain;

namespace AssetCare.Api.Services;

public sealed record PartRow(Guid Id, string Code, string Name, string Unit, string Shelf, decimal Quantity, decimal Minimum, bool Low, decimal? AverageCost, long? Value, bool Active);
public sealed record PartInput(string Code, string Name, string? Unit, string? Shelf, decimal Minimum, bool Active = true);
public sealed record StockInput(string Kind, decimal Quantity, decimal UnitCost);
public sealed record MoveView(DateTimeOffset At, MoveKind Kind, decimal Quantity, decimal After, int? Work, Guid? WorkId, string By);
public sealed record PartDetail(PartRow Part, IReadOnlyList<MoveView> Moves);

public static class Parts
{
    private static PartRow Row(Ctx c, Part p) => new(p.Id, p.Code, p.Name, p.Unit, p.Shelf, p.Quantity, p.Minimum, p.Active && p.Quantity < p.Minimum, c.Manages ? p.AverageCost : null, c.Manages ? (long)Math.Round(p.Quantity * p.AverageCost) : null, p.Active);

    public static async Task<IReadOnlyList<PartRow>> List(Ctx c) => [.. (await c.Db.List(c.Db.Query<Part>().OrderBy(p => p.Code))).Select(p => Row(c, p)).OrderByDescending(p => p.Active).ThenByDescending(p => p.Low)];

    public static async Task<PartDetail> Get(Ctx c, Guid id)
    {
        var p = await c.Find<Part>(id, "part");
        var moves = await c.Db.List(c.Db.Query<StockMove>().Where(m => m.PartId == id).OrderByDescending(m => m.At).ThenByDescending(m => m.Id).Take(100));
        var ids = moves.Where(m => m.WorkOrderId != null).Select(m => m.WorkOrderId!.Value).Distinct().ToList();
        var work = (await c.Db.List(c.Db.Query<WorkOrder>().Where(w => ids.Contains(w.Id)))).ToDictionary(w => w.Id, w => w.Number);
        return new(Row(c, p), [.. moves.Select(m => new MoveView(m.At, m.Kind, m.Quantity, m.After, m.WorkOrderId is { } w ? work.GetValueOrDefault(w) : null, m.WorkOrderId, m.By))]);
    }

    public static async Task<Guid> Save(Ctx c, Guid? id, PartInput input)
    {
        var p = id is { } known ? await c.Find<Part>(known, "part") : c.Db.Add(new Part { Code = Guard.Code(input.Code, "part.code"), Name = "" });
        p.Name = Guard.Text(input.Name, 120, "part.name");
        if (input.Minimum is < 0 or > 1_000_000) throw new RuleException("stock.quantity");
        (p.Unit, p.Shelf, p.Minimum, p.Active) = (Guard.Optional(input.Unit, 10, "text.long"), Guard.Optional(input.Shelf, 40, "text.long"), input.Minimum, input.Active);
        c.Note(id is null ? "part.add" : "part.change", p.Code, p.Name);
        return p.Id;
    }

    /// <summary>Receives a delivery, or sets the stock to what somebody counted on the shelf.</summary>
    public static async Task<bool> Stock(Ctx c, Guid id, StockInput input)
    {
        var p = await c.Find<Part>(id, "part");
        if (input.Quantity > 1_000_000 || input.UnitCost > 1_000_000_000) throw new RuleException("stock.quantity");
        var before = p.Quantity;
        p.Set(input.Kind switch { "receive" => p.Level.Receive(input.Quantity, input.UnitCost), "count" => p.Level.Count(input.Quantity), _ => throw new RuleException("action.kind") });
        c.Db.Add(new StockMove { PartId = id, Kind = input.Kind == "receive" ? MoveKind.Received : MoveKind.Counted, Quantity = p.Quantity - before, After = p.Quantity, UnitCost = input.Kind == "receive" ? input.UnitCost : p.AverageCost, At = c.Now, By = c.By });
        c.Note($"part.{input.Kind}", p.Code, input.Quantity);
        return true;
    }
}
