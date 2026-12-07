using Farmacia.Application.Abstractions;
using Farmacia.Application.Abstractions.Persistence;
using Farmacia.Application.Common.Exceptions;
using Farmacia.Domain.Sales;
using MediatR;

namespace Farmacia.Application.Sales.Discrepancies;

/// <summary>
/// What differed between a counter sale and the server when it arrived (ADR 0021), for the owner to look at: a price
/// changed meanwhile, stock that was not there, a discontinued product, a shift already closed.
/// </summary>
/// <param name="SaleNumber">The ticket number, to find the paper.</param>
/// <param name="SoldByName">The cashier who made the sale.</param>
public sealed record SaleDiscrepancyDto(
    Guid Id,
    Guid SaleId,
    long SaleNumber,
    DateTimeOffset SoldAt,
    string? SoldByName,
    SaleDiscrepancyType Type,
    string? ProductName,
    string Description,
    decimal? Expected,
    decimal? Actual,
    DateTimeOffset DetectedAt,
    string? ReviewedByName,
    DateTimeOffset? ReviewedAt,
    string? ReviewNote);

/// <summary>Pending ones first (oldest first: the longest waiting), then, if asked, the latest reviewed.</summary>
public sealed record ListSaleDiscrepanciesQuery(bool IncludeReviewed = false) : IRequest<IReadOnlyList<SaleDiscrepancyDto>>;

public sealed class ListSaleDiscrepanciesHandler(ISaleDiscrepancyReader reader, ICurrentPharmacy currentPharmacy)
    : IRequestHandler<ListSaleDiscrepanciesQuery, IReadOnlyList<SaleDiscrepancyDto>>
{
    /// <summary>Reviewed ones are history: the latest are enough on screen.</summary>
    private const int ReviewedShown = 100;

    public Task<IReadOnlyList<SaleDiscrepancyDto>> Handle(ListSaleDiscrepanciesQuery query, CancellationToken cancellationToken) =>
        reader.ListAsync(currentPharmacy.PharmacyId, query.IncludeReviewed ? ReviewedShown : 0, cancellationToken);
}

/// <summary>The owner closes a discrepancy saying what was done ("se ajustó por conteo", "precio correcto").</summary>
public sealed record ReviewSaleDiscrepancyCommand(Guid Id, string Note) : IRequest;

public sealed class ReviewSaleDiscrepancyHandler(
    ISaleDiscrepancyRepository discrepancies,
    IUnitOfWork unitOfWork,
    ICurrentPharmacy currentPharmacy,
    ICurrentUser currentUser,
    IClock clock) : IRequestHandler<ReviewSaleDiscrepancyCommand>
{
    public async Task Handle(ReviewSaleDiscrepancyCommand command, CancellationToken cancellationToken)
    {
        var discrepancy = await discrepancies.GetByIdAsync(currentPharmacy.PharmacyId, command.Id, cancellationToken)
            ?? throw new NotFoundException("La inconsistencia no existe.");

        // The domain refuses an empty note and a second review.
        discrepancy.MarkReviewed(currentUser.UserId, command.Note, clock.Now);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
