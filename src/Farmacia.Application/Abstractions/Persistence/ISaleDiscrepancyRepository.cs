using Farmacia.Domain.Sales;

namespace Farmacia.Application.Abstractions.Persistence;

public interface ISaleDiscrepancyRepository
{
    void AddRange(IEnumerable<SaleDiscrepancy> discrepancies);
}
