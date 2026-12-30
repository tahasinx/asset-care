namespace AssetCare.Domain;

/// <summary>How much there is of a part and what one costs on average, in hundredths of the company's currency.</summary>
public sealed record StockLevel(decimal Quantity, decimal AverageCost)
{
    /// <summary>New stock moves the average. Taking stock out never does.</summary>
    public StockLevel Receive(decimal quantity, decimal unitCost)
    {
        if (quantity <= 0) throw new RuleException("stock.quantity");
        if (unitCost < 0) throw new RuleException("stock.cost");
        var total = Quantity + quantity;
        return new(total, Math.Round((Quantity * AverageCost + quantity * unitCost) / total, 4));
    }

    public StockLevel Take(decimal quantity)
    {
        if (quantity <= 0) throw new RuleException("stock.quantity");
        if (quantity > Quantity) throw new RuleException("stock.short", Quantity);
        return this with { Quantity = Quantity - quantity };
    }

    public StockLevel PutBack(decimal quantity) => quantity <= 0 ? throw new RuleException("stock.quantity") : this with { Quantity = Quantity + quantity };

    public StockLevel Count(decimal found) => found < 0 ? throw new RuleException("stock.quantity") : this with { Quantity = found };
}
