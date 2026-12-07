using Farmacia.Application.Sales.Discrepancies;
using Farmacia.Domain.Sales;

namespace Farmacia.Application.Abstractions.Persistence;

public interface ISaleDiscrepancyRepository
{
    void AddRange(IEnumerable<SaleDiscrepancy> discrepancies);

    Task<SaleDiscrepancy?> GetByIdAsync(Guid pharmacyId, Guid id, CancellationToken cancellationToken);
}

/// <summary>The owner's list of discrepancies, with the ticket number and the names, read straight from the database.</summary>
public interface ISaleDiscrepancyReader
{
    /// <summary>All pending ones, plus the latest <paramref name="reviewedToTake"/> reviewed ones.</summary>
    Task<IReadOnlyList<SaleDiscrepancyDto>> ListAsync(Guid pharmacyId, int reviewedToTake, CancellationToken cancellationToken);
}
