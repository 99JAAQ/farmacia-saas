using Farmacia.Application.Abstractions.Persistence;
using Farmacia.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace Farmacia.Infrastructure.Persistence.Repositories;

internal sealed class BatchRepository(FarmaciaDbContext db) : IBatchRepository
{
    public async Task<IReadOnlyList<Batch>> GetInStockAsync(
        Guid pharmacyId, IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken) =>
        await db.Batches
            .Where(b => b.PharmacyId == pharmacyId && productIds.Contains(b.ProductId) && b.Quantity > 0)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Batch>> GetByIdsAsync(
        Guid pharmacyId, IReadOnlyCollection<Guid> batchIds, CancellationToken cancellationToken) =>
        await db.Batches
            .Where(b => b.PharmacyId == pharmacyId && batchIds.Contains(b.Id))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ProductStock>> GetStockAsync(
        Guid pharmacyId, IReadOnlyCollection<Guid> productIds, DateOnly today, CancellationToken cancellationToken) =>
        await db.Batches
            .Where(b => b.PharmacyId == pharmacyId && productIds.Contains(b.ProductId) && b.Quantity > 0)
            .GroupBy(b => b.ProductId)
            .Select(g => new ProductStock(
                g.Key,
                // A batch can be sold through its expiration date (Batch.IsExpiredOn): expired from the next day on.
                g.Where(b => b.ExpirationDate >= today).Sum(b => b.Quantity),
                g.Where(b => b.ExpirationDate < today).Sum(b => b.Quantity),
                g.Where(b => b.ExpirationDate >= today).Min(b => (DateOnly?)b.ExpirationDate)))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Batch>> GetForCounterSaleAsync(
        Guid pharmacyId, IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        var inStock = await db.Batches
            .Where(b => b.PharmacyId == pharmacyId && productIds.Contains(b.ProductId) && b.Quantity > 0)
            .ToListAsync(cancellationToken);

        // Products whose batches are all empty (or that sold past their stock): their latest-expiring batch.
        var withoutStock = productIds.Except(inStock.Select(b => b.ProductId)).ToList();
        if (withoutStock.Count == 0)
            return inStock;

        var latest = await db.Batches
            .Where(b => b.PharmacyId == pharmacyId && withoutStock.Contains(b.ProductId))
            .GroupBy(b => b.ProductId)
            .Select(g => g.OrderByDescending(b => b.ExpirationDate).ThenByDescending(b => b.ReceivedAt).First().Id)
            .ToListAsync(cancellationToken);
        var absorbing = await db.Batches.Where(b => latest.Contains(b.Id)).ToListAsync(cancellationToken);

        return [.. inStock, .. absorbing];
    }

    public Task<Batch?> GetByIdAsync(Guid pharmacyId, Guid batchId, CancellationToken cancellationToken) =>
        db.Batches.SingleOrDefaultAsync(b => b.PharmacyId == pharmacyId && b.Id == batchId, cancellationToken);

    public async Task<IReadOnlyList<Batch>> ListInStockByProductAsync(
        Guid pharmacyId, Guid productId, CancellationToken cancellationToken) =>
        await db.Batches
            .AsNoTracking()
            .Where(b => b.PharmacyId == pharmacyId && b.ProductId == productId && b.Quantity > 0)
            .OrderBy(b => b.ExpirationDate)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Batch>> ListInStockExpiringByAsync(
        Guid pharmacyId, DateOnly date, CancellationToken cancellationToken) =>
        await db.Batches
            .AsNoTracking()
            .Where(b => b.PharmacyId == pharmacyId && b.Quantity > 0 && b.ExpirationDate <= date)
            .OrderBy(b => b.ExpirationDate)
            .ToListAsync(cancellationToken);

    // FarmaciaDbContext.SaveChanges adds the batch's pending kardex movements in the same transaction.
    public void Add(Batch batch) => db.Batches.Add(batch);
}
