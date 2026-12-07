using Farmacia.Application.Abstractions.Persistence;
using Farmacia.Domain.Sales;

namespace Farmacia.Infrastructure.Persistence.Repositories;

internal sealed class SaleDiscrepancyRepository(FarmaciaDbContext db) : ISaleDiscrepancyRepository
{
    public void AddRange(IEnumerable<SaleDiscrepancy> discrepancies) => db.SaleDiscrepancies.AddRange(discrepancies);
}
