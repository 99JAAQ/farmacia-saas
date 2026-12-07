using Farmacia.Application.Abstractions;
using Farmacia.Application.Abstractions.Persistence;
using Farmacia.Application.Common.Exceptions;
using Farmacia.Domain.Cash;
using Farmacia.Domain.Sales;
using MediatR;

namespace Farmacia.Application.Sales.RecordCounterSale;

/// <summary>
/// A sale from the POS's queue (ADR 0021): made at the counter, maybe hours ago without internet, with its Id, number
/// and prices decided on the device. Idempotent by Id: the queue retries until it gets an answer, so a sale that
/// already arrived is answered again instead of recorded twice.
/// </summary>
/// <param name="SoldAt">When it happened at the counter (the device's clock).</param>
public sealed record RecordCounterSaleCommand(
    Guid SaleId,
    Guid DeviceId,
    long Number,
    Guid CashSessionId,
    DateTimeOffset SoldAt,
    IReadOnlyList<CounterSaleLineInput> Lines,
    IReadOnlyList<CounterSalePaymentInput> Payments,
    bool PrescriptionChecked) : IRequest<CounterSaleResult>;

/// <param name="UnitPrice">The price charged at the counter for one unit of this presentation.</param>
public sealed record CounterSaleLineInput(Guid ProductId, Guid SaleUnitId, int Quantity, decimal UnitPrice);

/// <param name="Amount">For cash, what the customer handed over.</param>
public sealed record CounterSalePaymentInput(PaymentMethod Method, decimal Amount);

/// <param name="Created">False when the sale had already arrived (a retry of the queue).</param>
/// <param name="Discrepancies">How many mismatches it left for the owner to review.</param>
public sealed record CounterSaleResult(SaleDto Sale, bool Created, int Discrepancies);

public sealed class RecordCounterSaleHandler(
    ISaleRepository sales,
    ITicketNumberBlockRepository blocks,
    ISaleDiscrepancyRepository discrepancies,
    ICashSessionRepository sessions,
    IProductRepository products,
    IBatchRepository batches,
    IUnitOfWork unitOfWork,
    ICurrentPharmacy currentPharmacy,
    ICurrentUser currentUser,
    IClock clock,
    SaleReader reader) : IRequestHandler<RecordCounterSaleCommand, CounterSaleResult>
{
    public async Task<CounterSaleResult> Handle(RecordCounterSaleCommand command, CancellationToken cancellationToken)
    {
        var pharmacyId = currentPharmacy.PharmacyId;

        // Already here: the queue sent it again (its answer got lost). Same answer, nothing recorded twice.
        if (await sales.GetByIdAsync(pharmacyId, command.SaleId, cancellationToken) is { } existing)
            return new CounterSaleResult(await reader.ToDtoAsync(existing, cancellationToken), Created: false, Discrepancies: 0);

        if (command.Lines is not { Count: > 0 })
            throw new ValidationException("La venta no tiene productos.");

        // The number must come from a block this device received: no device can print another's numbers.
        if (!await blocks.IsIssuedAsync(pharmacyId, command.DeviceId, command.Number, cancellationToken))
            throw new ValidationException($"El número {command.Number} no pertenece a los bloques de números de este equipo.");

        var session = await sessions.GetByIdAsync(pharmacyId, command.CashSessionId, cancellationToken)
            ?? throw new NotFoundException("No se encontró el turno de caja de la venta.");
        if (session.OpenedBy != currentUser.UserId)
            throw new ForbiddenException("La venta es de un turno de otro cajero: debe enviarla quien abrió ese turno.");

        var productIds = command.Lines.Select(l => l.ProductId).Distinct().ToList();
        var catalog = (await products.GetByIdsAsync(pharmacyId, productIds, cancellationToken)).ToDictionary(p => p.Id);
        if (catalog.Count != productIds.Count)
            throw new ValidationException("Un producto de la venta no existe.");

        var stock = await batches.GetForCounterSaleAsync(pharmacyId, productIds, cancellationToken);
        var lines = command.Lines
            .Select(l => new CounterSaleLine(
                catalog[l.ProductId], l.SaleUnitId, l.Quantity, l.UnitPrice, stock.Where(b => b.ProductId == l.ProductId).ToList()))
            .ToList();
        var payments = (command.Payments ?? []).Select(p => new PaymentLine(p.Method, p.Amount)).ToList();

        var (sale, flagged) = Sale.RecordFromCounter(
            pharmacyId, command.SaleId, command.Number, session.Id, currentUser.UserId, command.SoldAt, command.DeviceId,
            lines, payments, command.PrescriptionChecked, shiftAlreadyClosed: session.Status == CashSessionStatus.Closed,
            receivedAt: clock.Now);

        // Sale, batches (with their kardex) and discrepancies in one SaveChanges. Two copies of the same sale arriving at
        // once: the second fails on the primary key (409) and its retry gets the answer above.
        sales.Add(sale);
        discrepancies.AddRange(flagged);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new CounterSaleResult(await reader.ToDtoAsync(sale, cancellationToken), Created: true, flagged.Count);
    }
}
