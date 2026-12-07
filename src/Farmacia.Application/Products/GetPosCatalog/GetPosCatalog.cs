using Farmacia.Application.Abstractions;
using Farmacia.Application.Abstractions.Persistence;
using MediatR;

namespace Farmacia.Application.Products.GetPosCatalog;

/// <summary>
/// Everything the POS can sell, at once (ADR 0021): the browser keeps a copy to search and price without internet.
/// Active products only, with their presentations, prices and barcodes; no stock and no costs (the cashier sees
/// neither, and stock changes by the minute: the sale settles it on the server).
/// </summary>
public sealed record GetPosCatalogQuery : IRequest<IReadOnlyList<ProductDto>>;

public sealed class GetPosCatalogHandler(IProductRepository products, ICurrentPharmacy currentPharmacy)
    : IRequestHandler<GetPosCatalogQuery, IReadOnlyList<ProductDto>>
{
    /// <summary>A pharmacy sells a few thousand products; the cap only guards against a runaway answer.</summary>
    private const int MaxProducts = 20_000;

    public async Task<IReadOnlyList<ProductDto>> Handle(GetPosCatalogQuery query, CancellationToken cancellationToken)
    {
        var all = await products.SearchAsync(currentPharmacy.PharmacyId, search: null, MaxProducts, cancellationToken);
        return all.Select(ProductDto.From).ToList();
    }
}
