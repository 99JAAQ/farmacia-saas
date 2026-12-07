using Farmacia.Application.Abstractions.Persistence;
using Farmacia.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace Farmacia.Infrastructure.Persistence.Repositories;

internal sealed class TicketNumberBlockRepository(FarmaciaDbContext db) : ITicketNumberBlockRepository
{
    public Task<bool> IsIssuedAsync(Guid pharmacyId, Guid deviceId, long number, CancellationToken cancellationToken) =>
        db.TicketNumberBlocks.AnyAsync(
            b => b.PharmacyId == pharmacyId && b.DeviceId == deviceId && b.First <= number && b.Last >= number,
            cancellationToken);

    public void Add(TicketNumberBlock block) => db.TicketNumberBlocks.Add(block);
}
