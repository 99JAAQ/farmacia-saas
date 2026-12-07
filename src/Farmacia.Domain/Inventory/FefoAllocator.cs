using Farmacia.Domain.Common;

namespace Farmacia.Domain.Inventory;

public sealed record BatchAllocation(Batch Batch, int Quantity);

/// <param name="Shortfall">Units that no sellable batch could cover (0 when the stock was enough).</param>
public sealed record FefoPlan(IReadOnlyList<BatchAllocation> Allocations, int Shortfall);

/// <summary>
/// Domain service: decides which batches a sale takes stock from, First Expired, First Out.
/// It only plans; the caller applies each allocation with <see cref="Batch.Sell"/>.
/// </summary>
public static class FefoAllocator
{
    public static IReadOnlyList<BatchAllocation> Allocate(IEnumerable<Batch> batches, int quantity, DateOnly date)
    {
        var plan = AllocateAvailable(batches, quantity, date);
        if (plan.Shortfall > 0)
            throw new DomainException($"Stock insuficiente: disponible {quantity - plan.Shortfall}, solicitado {quantity}.");

        return plan.Allocations;
    }

    /// <summary>
    /// Like <see cref="Allocate"/>, but never refuses: it takes what the sellable batches have and reports the rest as
    /// a shortfall. For sales that already happened at the counter (ADR 0021): the product left the shelf, so the
    /// sale is recorded and the difference is reviewed, instead of rejected.
    /// </summary>
    public static FefoPlan AllocateAvailable(IEnumerable<Batch> batches, int quantity, DateOnly date)
    {
        if (quantity <= 0)
            throw new DomainException("La cantidad debe ser mayor que cero.");

        var all = batches.ToList();

        // A programming error, not a business rule: the caller must load batches for a single product.
        if (all.Select(b => b.ProductId).Distinct().Count() > 1)
            throw new ArgumentException("Todos los lotes deben ser del mismo producto.", nameof(batches));

        var candidates = all
            .Where(b => b.Quantity > 0 && !b.IsExpiredOn(date))
            .OrderBy(b => b.ExpirationDate)
            .ThenBy(b => b.ReceivedAt)
            .ToList();

        var allocations = new List<BatchAllocation>();
        var remaining = quantity;

        foreach (var batch in candidates)
        {
            if (remaining == 0)
                break;

            var taken = Math.Min(batch.Quantity, remaining);
            allocations.Add(new BatchAllocation(batch, taken));
            remaining -= taken;
        }

        return new FefoPlan(allocations, remaining);
    }
}
