using Farmacia.Domain.Common;
using Farmacia.Domain.Inventory;
using Farmacia.Domain.Products;
using Farmacia.Domain.Sales;

namespace Farmacia.Domain.Tests.Sales;

/// <summary>
/// A sale recorded from the counter's queue, often made without internet (ADR 0021): what happened is the truth,
/// and every mismatch with the server becomes a discrepancy for the owner instead of a rejection.
/// </summary>
public class CounterSaleTests
{
    private static readonly Guid PharmacyId = Guid.CreateVersion7();
    private static readonly Guid CashSessionId = Guid.CreateVersion7();
    private static readonly Guid CashierId = Guid.CreateVersion7();
    private static readonly Guid DeviceId = Guid.CreateVersion7();
    private static readonly DateTimeOffset ReceivedAt = new(2026, 10, 1, 9, 0, 0, TimeSpan.FromHours(-5));
    private static readonly DateTimeOffset SoldAt = new(2026, 12, 7, 10, 0, 0, TimeSpan.FromHours(-5));
    private static readonly DateTimeOffset SyncedAt = SoldAt.AddHours(3); // internet came back three hours later

    private readonly Product _acetaminophen = Product.Create(PharmacyId, "Acetaminofén 500 mg", "Tableta", requiresPrescription: false);
    private readonly SaleUnit _box;

    public CounterSaleTests() => _box = _acetaminophen.AddSaleUnit("Caja x30", 30, 12_000m);

    private static Batch Lot(Product product, string lot, int quantity, DateOnly expiration, decimal unitCost = 250m) =>
        Batch.Receive(PharmacyId, product.Id, lot, expiration, quantity, unitCost, ReceivedAt);

    private static CounterSaleRecord Record(
        IReadOnlyList<CounterSaleLine> lines, IReadOnlyList<PaymentLine> payments, Guid? saleId = null,
        bool prescriptionChecked = false, bool shiftAlreadyClosed = false) =>
        Sale.RecordFromCounter(
            PharmacyId, saleId ?? Guid.CreateVersion7(), 51, CashSessionId, CashierId, SoldAt, DeviceId, lines, payments,
            prescriptionChecked, shiftAlreadyClosed, SyncedAt);

    private static PaymentLine Cash(decimal received) => new(PaymentMethod.Cash, received);

    [Fact]
    public void ASaleThatMatches_IsRecordedAsTheDeviceMadeIt_WithNoDiscrepancy()
    {
        var saleId = Guid.CreateVersion7();
        var batch = Lot(_acetaminophen, "L1", 90, new DateOnly(2027, 6, 30));

        var (sale, discrepancies) = Record([new CounterSaleLine(_acetaminophen, _box.Id, 2, 12_000m, [batch])], [Cash(30_000m)], saleId);

        Assert.Empty(discrepancies);
        Assert.Equal((saleId, 51L, DeviceId), (sale.Id, sale.Number, sale.DeviceId)); // the device's Id: resending it is recognized
        Assert.Equal((SoldAt, SyncedAt), (sale.SoldAt, (DateTimeOffset)sale.ReceivedAt!));
        Assert.Equal(30, batch.Quantity);
        Assert.Equal(6_000m, sale.Change);
    }

    [Fact]
    public void ThePriceCharged_IsKept_AndADifferentCatalogPriceIsFlagged()
    {
        // The owner raised the price while the register was offline: the customer paid the old one.
        var batch = Lot(_acetaminophen, "L1", 90, new DateOnly(2027, 6, 30));

        var (sale, discrepancies) = Record([new CounterSaleLine(_acetaminophen, _box.Id, 1, 11_000m, [batch])], [Cash(11_000m)]);

        Assert.Equal(11_000m, sale.Total);
        var flag = Assert.Single(discrepancies);
        Assert.Equal((SaleDiscrepancyType.PriceDifference, 12_000m, 11_000m), (flag.Type, flag.Expected, flag.Actual));
        Assert.Contains("se cobró $11.000 y el catálogo dice $12.000", flag.Description);
    }

    [Fact]
    public void WithoutEnoughStock_TheSaleIsStillRecorded_TheLastBatchGoesNegative_AndItIsFlaggedOncePerProduct()
    {
        // Another register sold the same product while this one was offline: 40 tablets left, 60 sold here (two lines).
        var early = Lot(_acetaminophen, "PRIMERO", 10, new DateOnly(2027, 1, 31));
        var late = Lot(_acetaminophen, "ULTIMO", 30, new DateOnly(2028, 1, 31));
        var tablet = _acetaminophen.AddSaleUnit("Tableta", 1, 500m);

        var (sale, discrepancies) = Record(
            [new CounterSaleLine(_acetaminophen, _box.Id, 1, 12_000m, [early, late]), new CounterSaleLine(_acetaminophen, tablet.Id, 30, 500m, [early, late])],
            [Cash(27_000m)]);

        Assert.Equal((0, -20), (early.Quantity, late.Quantity));
        Assert.Equal(60, sale.Items.Sum(i => i.Batches.Sum(b => b.Quantity))); // every unit is traced to a batch, with its cost
        var flag = Assert.Single(discrepancies);
        Assert.Equal((SaleDiscrepancyType.StockShortage, 20m), (flag.Type, flag.Actual));
        Assert.Contains("un lote quedó en negativo", flag.Description);
    }

    [Fact]
    public void AProductWithNoBatchAtAll_IsStillSold_AndFlaggedAsNotDiscounted()
    {
        var (sale, discrepancies) = Record([new CounterSaleLine(_acetaminophen, _box.Id, 1, 12_000m, [])], [Cash(12_000m)]);

        Assert.Single(sale.Items);
        Assert.Contains("el stock no se pudo descontar", Assert.Single(discrepancies).Description);
    }

    [Fact]
    public void ADiscontinuedProduct_AndAClosedShift_AreFlagged_NotRejected()
    {
        var batch = Lot(_acetaminophen, "L1", 90, new DateOnly(2027, 6, 30));
        _acetaminophen.Deactivate();

        var (_, discrepancies) = Record([new CounterSaleLine(_acetaminophen, _box.Id, 1, 12_000m, [batch])], [Cash(12_000m)], shiftAlreadyClosed: true);

        Assert.Equal([SaleDiscrepancyType.InactiveProduct, SaleDiscrepancyType.ClosedShift], discrepancies.Select(d => d.Type));
        Assert.Equal(12_000m, discrepancies.Single(d => d.Type == SaleDiscrepancyType.ClosedShift).Actual); // the cash not counted
    }

    [Fact]
    public void WhatCannotHappenAtAWorkingCounter_IsStillRefused()
    {
        var batch = Lot(_acetaminophen, "L1", 90, new DateOnly(2027, 6, 30));
        var line = new CounterSaleLine(_acetaminophen, _box.Id, 1, 12_000m, [batch]);
        var other = Product.Create(PharmacyId, "Otro", "Unidad", false);
        var antibiotic = Product.Create(PharmacyId, "Amoxicilina", "Cápsula", requiresPrescription: true);
        var capsules = antibiotic.AddSaleUnit("Caja x12", 12, 18_000m);

        Assert.Throws<DomainException>(() => Record([line], [Cash(10_000m)])); // the payments do not cover it
        Assert.Throws<DomainException>(() => Record([line], [new PaymentLine(PaymentMethod.Credit, 12_000m)])); // no "fiado" offline
        Assert.Throws<DomainException>(() => Record([new CounterSaleLine(other, _box.Id, 1, 12_000m, [])], [Cash(12_000m)]));
        Assert.Throws<DomainException>(() => Record([new CounterSaleLine(antibiotic, capsules.Id, 1, 18_000m, [])], [Cash(18_000m)]));
        Assert.Throws<DomainException>(() => Record([new CounterSaleLine(_acetaminophen, _box.Id, 1, 0m, [batch])], [Cash(1m)]));
        Assert.Equal(90, batch.Quantity); // nothing was taken by the refused attempts
    }

    [Fact]
    public void TheOwner_ReviewsADiscrepancyOnce_WithANote()
    {
        var batch = Lot(_acetaminophen, "L1", 90, new DateOnly(2027, 6, 30));
        var flag = Record([new CounterSaleLine(_acetaminophen, _box.Id, 1, 11_000m, [batch])], [Cash(11_000m)]).Discrepancies.Single();
        var owner = Guid.CreateVersion7();

        Assert.Throws<DomainException>(() => flag.MarkReviewed(owner, "  ", SyncedAt));
        flag.MarkReviewed(owner, "Precio viejo: se cobró bien, el cambio era de ese día.", SyncedAt);

        Assert.True(flag.IsReviewed);
        Assert.Throws<DomainException>(() => flag.MarkReviewed(owner, "otra vez", SyncedAt));
    }
}
