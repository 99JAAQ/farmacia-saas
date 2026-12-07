using Farmacia.Application.Abstractions;
using Farmacia.Application.Abstractions.Persistence;
using Farmacia.Application.Common.Exceptions;
using Farmacia.Domain.Sales;
using MediatR;

namespace Farmacia.Application.Sales.ReserveTicketNumbers;

/// <summary>
/// A block of ticket numbers for this device, to number its sales with or without internet (ADR 0021). The POS asks
/// for a new one while it still has a few numbers left, so it never runs out in the middle of an outage.
/// </summary>
public sealed record ReserveTicketNumbersCommand(Guid DeviceId) : IRequest<TicketNumberBlockDto>;

public sealed record TicketNumberBlockDto(long First, long Last);

public sealed class ReserveTicketNumbersHandler(
    IDocumentNumberSequence documentNumbers,
    ITicketNumberBlockRepository blocks,
    IUnitOfWork unitOfWork,
    ICurrentPharmacy currentPharmacy,
    ICurrentUser currentUser,
    IClock clock) : IRequestHandler<ReserveTicketNumbersCommand, TicketNumberBlockDto>
{
    public async Task<TicketNumberBlockDto> Handle(ReserveTicketNumbersCommand command, CancellationToken cancellationToken)
    {
        if (command.DeviceId == Guid.Empty)
            throw new ValidationException("Falta el identificador del equipo.");

        var pharmacyId = currentPharmacy.PharmacyId;

        // The counter advances by the whole block and the block is saved in the same transaction: if saving fails, the
        // numbers go back to the counter.
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        var (first, last) = await documentNumbers.ReserveBlockAsync(
            pharmacyId, NumberedDocument.Sale, TicketNumberBlock.DefaultSize, cancellationToken);

        blocks.Add(new TicketNumberBlock(pharmacyId, command.DeviceId, first, last, currentUser.UserId, clock.Now));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new TicketNumberBlockDto(first, last);
    }
}
