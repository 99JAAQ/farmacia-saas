using Farmacia.Application.Abstractions;
using Farmacia.Application.Abstractions.Persistence;
using Farmacia.Application.Authorization;
using Farmacia.Application.Sales.ReserveTicketNumbers;
using Farmacia.Domain.Common;
using Farmacia.Domain.Pharmacies;
using Farmacia.Domain.Sales;
using Farmacia.Infrastructure.Identity;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace Farmacia.Infrastructure.Tests.Persistence;

/// <summary>Blocks of ticket numbers for offline devices (ADR 0021), against SQL Server's locking.</summary>
[Collection(SqlServerCollection.Name)]
public sealed class TicketNumberBlockTests(SqlServerFixture fixture) : IAsyncLifetime
{
    private Guid _pharmacyId;
    private ServiceProvider _services = null!;

    public async Task InitializeAsync()
    {
        var pharmacy = Pharmacy.Create("Droguería de Bloques", Nit.FromNumber(Random.Shared.Next(100_000_000, 999_999_999).ToString()).Value);
        var cashier = new ApplicationUser { FullName = "Ana Cajera", PharmacyId = pharmacy.Id };
        await using (var db = fixture.CreateContext())
        {
            db.Pharmacies.Add(pharmacy);
            db.Users.Add(cashier);
            await db.SaveChangesAsync();
        }

        _pharmacyId = pharmacy.Id;
        _services = InfrastructureServices.Build(fixture, pharmacyId: _pharmacyId, currentUser: new FixedUser(cashier.Id));
    }

    public Task DisposeAsync() => _services.DisposeAsync().AsTask();

    [Fact]
    public async Task DevicesReservingAtTheSameTime_AndOnlineSalesInBetween_NeverShareANumber()
    {
        // Five registers get their blocks while ten online sales take numbers one by one, all at once.
        var blocks = Enumerable.Range(0, 5).Select(_ => SendAsync(new ReserveTicketNumbersCommand(Guid.CreateVersion7())));
        var singles = Enumerable.Range(0, 10).Select(_ => NextSaleNumberAsync());

        var reserved = await Task.WhenAll(blocks);
        var taken = await Task.WhenAll(singles);

        var all = reserved.SelectMany(b => Enumerable.Range((int)b.First, (int)(b.Last - b.First + 1)).Select(n => (long)n))
            .Concat(taken)
            .ToList();
        Assert.All(reserved, b => Assert.Equal(TicketNumberBlock.DefaultSize, b.Last - b.First + 1));
        Assert.Equal(all.Count, all.Distinct().Count()); // not a single number twice
        Assert.Equal(Enumerable.Range(1, all.Count).Select(n => (long)n), all.Order()); // and no gap between them
    }

    private async Task<T> SendAsync<T>(IRequest<T> request)
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request);
    }

    private async Task<long> NextSaleNumberAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        await using var transaction = await unitOfWork.BeginTransactionAsync(default);
        var number = await scope.ServiceProvider.GetRequiredService<IDocumentNumberSequence>().NextAsync(_pharmacyId, NumberedDocument.Sale, default);
        await transaction.CommitAsync(default);
        return number;
    }

    private sealed class FixedUser(Guid userId) : ICurrentUser
    {
        public Guid UserId { get; } = userId;
        public bool IsInRole(string role) => role == Roles.Cashier;
    }
}
