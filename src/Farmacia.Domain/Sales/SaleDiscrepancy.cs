using Farmacia.Domain.Common;

namespace Farmacia.Domain.Sales;

/// <summary>Why a sale recorded from the counter did not match what the server knew (ADR 0021).</summary>
public enum SaleDiscrepancyType
{
    /// <summary>The price charged was not the catalog's price when the sale reached the server.</summary>
    PriceDifference = 1,

    /// <summary>There was not enough sellable stock: a batch was left negative (or no batch could take the units).</summary>
    StockShortage = 2,

    /// <summary>The product had been discontinued when the sale reached the server.</summary>
    InactiveProduct = 3,

    /// <summary>The shift was already closed when the sale reached the server: its cash was not in the expected amount.</summary>
    ClosedShift = 4,
}

/// <summary>
/// Something the owner should look at: a sale made at the counter (often without internet) was recorded as it
/// happened, even though it did not match the server. Nothing is lost and nothing is corrected silently; the owner
/// reviews it and writes what was done (an adjustment, a talk with the cashier, nothing).
/// </summary>
public class SaleDiscrepancy : TenantEntity
{
    private SaleDiscrepancy() { } // EF Core

    internal SaleDiscrepancy(
        Guid pharmacyId, Guid saleId, SaleDiscrepancyType type, Guid? productId, string description,
        decimal? expected, decimal? actual, DateTimeOffset detectedAt)
        : base(pharmacyId)
    {
        SaleId = saleId;
        Type = type;
        ProductId = productId;
        Description = description;
        Expected = expected;
        Actual = actual;
        DetectedAt = detectedAt;
    }

    public Guid SaleId { get; private init; }
    public SaleDiscrepancyType Type { get; private init; }
    public Guid? ProductId { get; private init; }

    /// <summary>In words, for the owner: "Acetaminofén: se cobró $11.000 y el catálogo dice $12.000".</summary>
    public string Description { get; private init; } = null!;

    /// <summary>What the server expected (catalog price, sellable units), when it is a number.</summary>
    public decimal? Expected { get; private init; }

    /// <summary>What actually happened (price charged, units sold).</summary>
    public decimal? Actual { get; private init; }

    public DateTimeOffset DetectedAt { get; private init; }
    public Guid? ReviewedBy { get; private set; }
    public DateTimeOffset? ReviewedAt { get; private set; }
    public string? ReviewNote { get; private set; }

    public bool IsReviewed => ReviewedAt is not null;

    public void MarkReviewed(Guid reviewedBy, string note, DateTimeOffset reviewedAt)
    {
        if (IsReviewed)
            throw new DomainException("Esta inconsistencia ya fue revisada.");

        if (reviewedBy == Guid.Empty)
            throw new DomainException("La revisión necesita a quien la hizo.");

        ReviewNote = Guard.Required(note, "La nota de la revisión");
        ReviewedBy = reviewedBy;
        ReviewedAt = reviewedAt;
    }
}
