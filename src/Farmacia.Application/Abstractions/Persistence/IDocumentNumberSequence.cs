namespace Farmacia.Application.Abstractions.Persistence;

/// <summary>The documents with a consecutive number per pharmacy. The values are stored: do not renumber them.</summary>
public enum NumberedDocument
{
    /// <summary>The sale ticket.</summary>
    Sale = 1,

    SaleReturn = 2,

    /// <summary>A payment towards a customer's credit balance ("abono").</summary>
    CreditPayment = 3,
}

/// <summary>The consecutive numbers of each pharmacy's documents (1, 2, 3...), one sequence per kind of document.</summary>
public interface IDocumentNumberSequence
{
    /// <summary>
    /// Reserves the next number. Call it inside a transaction (<see cref="IUnitOfWork.BeginTransactionAsync"/>):
    /// a simultaneous use case for the same document waits until this one commits, and a rollback gives the number
    /// back, so numbers never repeat nor skip.
    /// </summary>
    Task<long> NextAsync(Guid pharmacyId, NumberedDocument document, CancellationToken cancellationToken);

    /// <summary>
    /// Reserves <paramref name="size"/> consecutive numbers at once, for a device to use without internet (ADR 0021).
    /// Same rules as <see cref="NextAsync"/>: inside a transaction, atomic, given back on rollback.
    /// </summary>
    Task<(long First, long Last)> ReserveBlockAsync(Guid pharmacyId, NumberedDocument document, int size, CancellationToken cancellationToken);
}
