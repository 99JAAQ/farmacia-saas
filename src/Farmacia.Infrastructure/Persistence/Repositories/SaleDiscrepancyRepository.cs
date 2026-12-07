using Farmacia.Application.Abstractions.Persistence;
using Farmacia.Application.Sales.Discrepancies;
using Farmacia.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace Farmacia.Infrastructure.Persistence.Repositories;

internal sealed class SaleDiscrepancyRepository(FarmaciaDbContext db) : ISaleDiscrepancyRepository
{
    public void AddRange(IEnumerable<SaleDiscrepancy> discrepancies) => db.SaleDiscrepancies.AddRange(discrepancies);

    public Task<SaleDiscrepancy?> GetByIdAsync(Guid pharmacyId, Guid id, CancellationToken cancellationToken) =>
        db.SaleDiscrepancies.FirstOrDefaultAsync(d => d.PharmacyId == pharmacyId && d.Id == id, cancellationToken);
}

/// <summary>Like the kardex: the rows, then a few lookups by key for the ticket, the product and the people.</summary>
internal sealed class SaleDiscrepancyReader(FarmaciaDbContext db) : ISaleDiscrepancyReader
{
    public async Task<IReadOnlyList<SaleDiscrepancyDto>> ListAsync(
        Guid pharmacyId, int reviewedToTake, CancellationToken cancellationToken)
    {
        var mine = db.SaleDiscrepancies.AsNoTracking().Where(d => d.PharmacyId == pharmacyId);
        var pending = await mine.Where(d => d.ReviewedAt == null).OrderBy(d => d.DetectedAt).ThenBy(d => d.Id)
            .ToListAsync(cancellationToken);
        var reviewed = reviewedToTake <= 0
            ? []
            : await mine.Where(d => d.ReviewedAt != null).OrderByDescending(d => d.ReviewedAt).Take(reviewedToTake)
                .ToListAsync(cancellationToken);
        var rows = pending.Concat(reviewed).ToList();

        var saleIds = rows.Select(d => d.SaleId).Distinct().ToList();
        var sales = await db.Sales
            .Where(s => s.PharmacyId == pharmacyId && saleIds.Contains(s.Id))
            .Select(s => new { s.Id, s.Number, s.SoldAt, s.SoldBy })
            .ToDictionaryAsync(s => s.Id, cancellationToken);

        var productIds = rows.Select(d => d.ProductId).OfType<Guid>().Distinct().ToList();
        var products = await db.Products
            .Where(p => p.PharmacyId == pharmacyId && productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);

        var userIds = sales.Values.Select(s => s.SoldBy).Concat(rows.Select(d => d.ReviewedBy).OfType<Guid>()).Distinct().ToList();
        var users = await db.Users
            .Where(u => u.PharmacyId == pharmacyId && userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);

        return rows
            .Select(d =>
            {
                var sale = sales[d.SaleId];
                return new SaleDiscrepancyDto(
                    d.Id, d.SaleId, sale.Number, sale.SoldAt, users.GetValueOrDefault(sale.SoldBy), d.Type,
                    d.ProductId is { } product ? products.GetValueOrDefault(product) : null,
                    d.Description, d.Expected, d.Actual, d.DetectedAt,
                    d.ReviewedBy is { } reviewer ? users.GetValueOrDefault(reviewer) : null, d.ReviewedAt, d.ReviewNote);
            })
            .ToList();
    }
}
