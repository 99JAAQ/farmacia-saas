using Farmacia.Domain.Sales;

namespace Farmacia.Application.Abstractions.Persistence;

public interface ITicketNumberBlockRepository
{
    /// <summary>Whether the number belongs to a block issued to this device.</summary>
    Task<bool> IsIssuedAsync(Guid pharmacyId, Guid deviceId, long number, CancellationToken cancellationToken);

    void Add(TicketNumberBlock block);
}
