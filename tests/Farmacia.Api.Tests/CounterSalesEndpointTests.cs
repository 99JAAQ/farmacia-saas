using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Farmacia.Application.Authorization;
using Farmacia.Domain.Sales;
using Farmacia.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Farmacia.Api.Tests;

/// <summary>
/// Sales from the POS's queue (ADR 0021): numbered from the device's block, idempotent by the device's Id, and
/// recorded as they happened even when they no longer match the server.
/// </summary>
[Collection(ApiCollection.Name)]
public class CounterSalesEndpointTests(ApiFactory api)
{
    private static readonly DateTimeOffset SoldAt = new(2026, 12, 7, 10, 30, 0, TimeSpan.FromHours(-5));

    private sealed record Counter(HttpClient Cashier, Guid PharmacyId, Guid ShiftId, Guid DeviceId, long First, long Last);

    /// <summary>A pharmacy of its own, a cashier with an open shift, and a block of numbers for one device.</summary>
    private async Task<Counter> OpenCounterAsync()
    {
        var pharmacyId = await api.CreatePharmacyAsync();
        var cashier = await api.LoggedInClientAsync(pharmacyId, Roles.Cashier);
        var shift = await cashier.PostAsJsonAsync("/api/cash-sessions", new { openingFloat = 0 });
        var shiftId = (await shift.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var deviceId = Guid.CreateVersion7();
        var block = await ReserveAsync(cashier, deviceId);
        return new Counter(cashier, pharmacyId, shiftId, deviceId, block.First, block.Last);
    }

    private static async Task<(long First, long Last)> ReserveAsync(HttpClient client, Guid deviceId)
    {
        var response = await client.PostAsJsonAsync("/api/sales/number-blocks", new { deviceId });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var block = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (block.GetProperty("first").GetInt64(), block.GetProperty("last").GetInt64());
    }

    private static Task<HttpResponseMessage> SyncAsync(
        Counter counter, Guid saleId, long number, Guid productId, Guid boxId, int boxes, decimal unitPrice,
        string method = "Cash", Guid? deviceId = null) =>
        counter.Cashier.PutAsJsonAsync($"/api/sales/{saleId}", new
        {
            deviceId = deviceId ?? counter.DeviceId,
            number,
            cashSessionId = counter.ShiftId,
            soldAt = SoldAt,
            lines = new[] { new { productId, saleUnitId = boxId, quantity = boxes, unitPrice } },
            payments = new[] { new { method, amount = boxes * unitPrice } },
            prescriptionChecked = false,
        });

    [Fact]
    public async Task ASaleFromTheQueue_IsRecordedOnce_EvenIfTheQueueSendsItAgain()
    {
        var counter = await OpenCounterAsync();
        var (productId, boxId) = await api.SeedProductWithStockAsync(counter.PharmacyId, tablets: 90);
        var saleId = Guid.CreateVersion7();

        var first = await SyncAsync(counter, saleId, counter.First, productId, boxId, 1, 12_000m);
        var retry = await SyncAsync(counter, saleId, counter.First, productId, boxId, 1, 12_000m); // the answer got lost

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var ticket = await first.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((saleId, counter.First), (ticket.GetProperty("id").GetGuid(), ticket.GetProperty("number").GetInt64()));
        Assert.Equal(saleId, (await retry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());

        await using var scope = api.CreateSeedingScope();
        var db = scope.ServiceProvider.GetRequiredService<FarmaciaDbContext>();
        Assert.Equal(1, await db.Sales.CountAsync(s => s.PharmacyId == counter.PharmacyId));
        Assert.Equal(60, (await db.Batches.SingleAsync(b => b.ProductId == productId)).Quantity); // taken once
        var stored = await db.Sales.SingleAsync(s => s.Id == saleId);
        Assert.Equal((counter.DeviceId, SoldAt), ((Guid)stored.DeviceId!, stored.SoldAt));
    }

    [Fact]
    public async Task OnlyTheDevicesOwnNumbers_AreAccepted()
    {
        var counter = await OpenCounterAsync();
        var (productId, boxId) = await api.SeedProductWithStockAsync(counter.PharmacyId, tablets: 90);
        var otherDevice = Guid.CreateVersion7();
        var other = await ReserveAsync(counter.Cashier, otherDevice);

        Assert.True(other.First > counter.Last); // blocks never overlap
        Assert.Equal(HttpStatusCode.BadRequest,
            (await SyncAsync(counter, Guid.CreateVersion7(), other.First, productId, boxId, 1, 12_000m)).StatusCode); // another device's number
        Assert.Equal(HttpStatusCode.BadRequest,
            (await SyncAsync(counter, Guid.CreateVersion7(), other.Last + 1000, productId, boxId, 1, 12_000m)).StatusCode); // never issued
        Assert.Equal(HttpStatusCode.Created,
            (await SyncAsync(counter, Guid.CreateVersion7(), other.First, productId, boxId, 1, 12_000m, deviceId: otherDevice)).StatusCode);
    }

    [Fact]
    public async Task WhatNoLongerMatches_IsRecordedAsItHappened_AndLeftForTheOwner()
    {
        // While the register was offline the owner raised the price and another register sold the stock.
        var counter = await OpenCounterAsync();
        var (productId, boxId) = await api.SeedProductWithStockAsync(counter.PharmacyId, tablets: 30); // 1 box left
        var saleId = Guid.CreateVersion7();

        var response = await SyncAsync(counter, saleId, counter.First, productId, boxId, 2, 11_000m);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(22_000m, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("total").GetDecimal());

        await using var scope = api.CreateSeedingScope();
        var db = scope.ServiceProvider.GetRequiredService<FarmaciaDbContext>();
        var flags = await db.SaleDiscrepancies.Where(d => d.SaleId == saleId).Select(d => d.Type).OrderBy(t => t).ToListAsync();
        Assert.Equal([SaleDiscrepancyType.PriceDifference, SaleDiscrepancyType.StockShortage], flags);
        Assert.Equal(-30, (await db.Batches.SingleAsync(b => b.ProductId == productId)).Quantity);
    }

    [Fact]
    public async Task ASaleThatArrivesAfterTheShiftClosed_IsRecorded_AndFlagged()
    {
        // The cashier closed the shift before the queue could send this sale (e.g. internet came back late).
        var counter = await OpenCounterAsync();
        var (productId, boxId) = await api.SeedProductWithStockAsync(counter.PharmacyId, tablets: 90);
        var closed = await counter.Cashier.PostAsJsonAsync($"/api/cash-sessions/{counter.ShiftId}/close", new { countedCash = 12_000m, notes = (string?)null });
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        var saleId = Guid.CreateVersion7();

        Assert.Equal(HttpStatusCode.Created, (await SyncAsync(counter, saleId, counter.First, productId, boxId, 1, 12_000m)).StatusCode);

        await using var scope = api.CreateSeedingScope();
        var db = scope.ServiceProvider.GetRequiredService<FarmaciaDbContext>();
        var flag = await db.SaleDiscrepancies.SingleAsync(d => d.SaleId == saleId);
        Assert.Equal((SaleDiscrepancyType.ClosedShift, 12_000m), (flag.Type, flag.Actual));
    }

    [Fact]
    public async Task TheRules_OwnShiftOnly_NoCreditOffline_CashOperatorsOnly_OwnPharmacyOnly()
    {
        var counter = await OpenCounterAsync();
        var (productId, boxId) = await api.SeedProductWithStockAsync(counter.PharmacyId, tablets: 90);

        // "Fiado" needs the server to check the limit: never from the queue.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await SyncAsync(counter, Guid.CreateVersion7(), counter.First, productId, boxId, 1, 12_000m, method: "Credit")).StatusCode);

        // Another cashier cannot send sales of this shift, even with numbers of their own.
        var other = await api.LoggedInClientAsync(counter.PharmacyId, Roles.Cashier);
        var otherDevice = Guid.CreateVersion7();
        var otherBlock = await ReserveAsync(other, otherDevice);
        var foreign = counter with { Cashier = other, DeviceId = otherDevice };
        Assert.Equal(HttpStatusCode.Forbidden,
            (await SyncAsync(foreign, Guid.CreateVersion7(), otherBlock.First, productId, boxId, 1, 12_000m)).StatusCode);

        var keeper = await api.LoggedInClientAsync(counter.PharmacyId, Roles.StockKeeper);
        Assert.Equal(HttpStatusCode.Forbidden, (await keeper.PostAsJsonAsync("/api/sales/number-blocks", new { deviceId = Guid.CreateVersion7() })).StatusCode);

        // A shift of another pharmacy does not exist for this one.
        var stranger = await OpenCounterAsync();
        var strangerOnOurShift = stranger with { ShiftId = counter.ShiftId };
        var (theirProduct, theirBox) = await api.SeedProductWithStockAsync(stranger.PharmacyId, tablets: 90);
        Assert.Equal(HttpStatusCode.NotFound,
            (await SyncAsync(strangerOnOurShift, Guid.CreateVersion7(), stranger.First, theirProduct, theirBox, 1, 12_000m)).StatusCode);
    }

    [Fact]
    public async Task TwoCopiesOfTheSameSale_ArrivingTogether_LeaveOneSale()
    {
        // Two tabs, or a retry that overtakes a slow first attempt: the primary key stops the second copy.
        var counter = await OpenCounterAsync();
        var (productId, boxId) = await api.SeedProductWithStockAsync(counter.PharmacyId, tablets: 90);
        var saleId = Guid.CreateVersion7();

        var responses = await Task.WhenAll(
            SyncAsync(counter, saleId, counter.First, productId, boxId, 1, 12_000m),
            SyncAsync(counter, saleId, counter.First, productId, boxId, 1, 12_000m));
        var retry = await SyncAsync(counter, saleId, counter.First, productId, boxId, 1, 12_000m);

        Assert.Contains(HttpStatusCode.Created, responses.Select(r => r.StatusCode));
        Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.OK, HttpStatusCode.Conflict }));
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);

        await using var scope = api.CreateSeedingScope();
        var db = scope.ServiceProvider.GetRequiredService<FarmaciaDbContext>();
        Assert.Equal(1, await db.Sales.CountAsync(s => s.Id == saleId));
        Assert.Equal(60, (await db.Batches.SingleAsync(b => b.ProductId == productId)).Quantity);
    }

    [Fact]
    public async Task TheOwner_ReviewsEachDiscrepancyOnce_WithANote()
    {
        var counter = await OpenCounterAsync();
        var (productId, boxId) = await api.SeedProductWithStockAsync(counter.PharmacyId, tablets: 90);
        await SyncAsync(counter, Guid.CreateVersion7(), counter.First, productId, boxId, 1, 11_000m); // price changed
        var owner = await api.LoggedInClientAsync(counter.PharmacyId, Roles.Owner);

        var pending = (await owner.GetFromJsonAsync<JsonElement>("/api/sale-discrepancies")).EnumerateArray().ToList();
        var flag = Assert.Single(pending);
        Assert.Equal("PriceDifference", flag.GetProperty("type").GetString());
        Assert.Equal(counter.First, flag.GetProperty("saleNumber").GetInt64());
        Assert.False(string.IsNullOrEmpty(flag.GetProperty("soldByName").GetString()));
        Assert.False(string.IsNullOrEmpty(flag.GetProperty("productName").GetString()));
        Assert.Equal((12_000m, 11_000m), (flag.GetProperty("expected").GetDecimal(), flag.GetProperty("actual").GetDecimal()));
        var id = flag.GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.BadRequest,
            (await owner.PostAsJsonAsync($"/api/sale-discrepancies/{id}/review", new { note = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await owner.PostAsJsonAsync($"/api/sale-discrepancies/{id}/review", new { note = "Precio viejo, se aceptó." })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await owner.PostAsJsonAsync($"/api/sale-discrepancies/{id}/review", new { note = "Otra vez" })).StatusCode);

        Assert.Empty((await owner.GetFromJsonAsync<JsonElement>("/api/sale-discrepancies")).EnumerateArray());
        var history = Assert.Single((await owner.GetFromJsonAsync<JsonElement>("/api/sale-discrepancies?includeReviewed=true")).EnumerateArray());
        Assert.Equal("Precio viejo, se aceptó.", history.GetProperty("reviewNote").GetString());
        Assert.False(string.IsNullOrEmpty(history.GetProperty("reviewedByName").GetString()));
    }

    [Fact]
    public async Task OnlyTheOwnerOfThatPharmacy_SeesAndReviewsThem()
    {
        var counter = await OpenCounterAsync();
        var (productId, boxId) = await api.SeedProductWithStockAsync(counter.PharmacyId, tablets: 90);
        await SyncAsync(counter, Guid.CreateVersion7(), counter.First, productId, boxId, 1, 11_000m);
        var owner = await api.LoggedInClientAsync(counter.PharmacyId, Roles.Owner);
        var id = (await owner.GetFromJsonAsync<JsonElement>("/api/sale-discrepancies"))[0].GetProperty("id").GetGuid();
        var otherOwner = await api.LoggedInClientAsync(await api.CreatePharmacyAsync(), Roles.Owner);

        Assert.Equal(HttpStatusCode.Forbidden, (await counter.Cashier.GetAsync("/api/sale-discrepancies")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await counter.Cashier.PostAsJsonAsync($"/api/sale-discrepancies/{id}/review", new { note = "Yo misma" })).StatusCode);
        Assert.Empty((await otherOwner.GetFromJsonAsync<JsonElement>("/api/sale-discrepancies")).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound,
            (await otherOwner.PostAsJsonAsync($"/api/sale-discrepancies/{id}/review", new { note = "Ajena" })).StatusCode);
    }
}
