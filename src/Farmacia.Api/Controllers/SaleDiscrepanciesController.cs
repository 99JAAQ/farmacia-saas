using Farmacia.Api.Authentication;
using Farmacia.Application.Sales.Discrepancies;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Farmacia.Api.Controllers;

/// <summary>
/// What differed when counter sales reached the server (ADR 0021): the sale was recorded as it happened, and the owner
/// reviews each difference here. The owner only.
/// </summary>
[ApiController]
[Route("api/sale-discrepancies")]
[Authorize(Policy = Policies.ReviewDiscrepancies)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class SaleDiscrepanciesController(ISender sender) : ControllerBase
{
    /// <summary>Pending ones, oldest first; with includeReviewed, also the latest reviewed ones.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<SaleDiscrepancyDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] bool includeReviewed, CancellationToken cancellationToken) =>
        Ok(await sender.Send(new ListSaleDiscrepanciesQuery(includeReviewed), cancellationToken));

    /// <summary>Marks it as reviewed, with a note saying what was done.</summary>
    /// <response code="400">Without a note, or already reviewed.</response>
    [HttpPost("{id:guid}/review")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Review(Guid id, ReviewDiscrepancyRequest request, CancellationToken cancellationToken)
    {
        await sender.Send(new ReviewSaleDiscrepancyCommand(id, request.Note), cancellationToken);
        return NoContent();
    }
}

public sealed record ReviewDiscrepancyRequest(string Note);
