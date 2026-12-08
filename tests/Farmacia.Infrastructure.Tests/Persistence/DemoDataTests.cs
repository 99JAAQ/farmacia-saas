using Farmacia.Domain.Cash;
using Farmacia.Domain.Common;
using Farmacia.Domain.Pharmacies;
using Farmacia.Domain.Sales;
using Farmacia.Infrastructure.Demo;
using Farmacia.Infrastructure.Identity;
using Farmacia.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Farmacia.Infrastructure.Tests.Persistence;

/// <summary>The public demo's data (ADR 0022): believable, consistent like real use, and reset without leftovers.</summary>
[Collection(SqlServerCollection.Name)]
public sealed class DemoDataTests(SqlServerFixture fixture)
{
    // 23:00 in Colombia: the most sales a day can have, the hardest case for the stock to last.
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 23, 0, 0, TimeSpan.FromHours(-5));

    private async Task<(Guid PharmacyId, DemoStaff Staff)> CreatePharmacyWithStaffAsync()
    {
        var pharmacy = Pharmacy.Create("Droguería Demo", Nit.FromNumber(Random.Shared.Next(100_000_000, 999_999_999).ToString()).Value);
        ApplicationUser User(string name) => new() { FullName = name, PharmacyId = pharmacy.Id, UserName = $"{Guid.NewGuid()}@demo.test" };
        var (owner, cashier, keeper) = (User("Dueña"), User("Cajero"), User("Bodeguero"));
        await using var db = fixture.CreateContext();
        db.Pharmacies.Add(pharmacy);
        db.Users.AddRange(owner, cashier, keeper);
        await db.SaveChangesAsync();
        return (pharmacy.Id, new DemoStaff(owner.Id, cashier.Id, keeper.Id));
    }

    private async Task GenerateAsync(Guid pharmacyId, DemoStaff staff, DateTimeOffset now)
    {
        await using var db = fixture.CreateContext();
        await new DemoDataGenerator(db, pharmacyId, staff, now).GenerateAsync(default);
    }

    [Fact]
    public async Task TheDemoWeek_AddsUpLikeRealUse()
    {
        var (pharmacyId, staff) = await CreatePharmacyWithStaffAsync();

        await GenerateAsync(pharmacyId, staff, Now);

        await using var db = fixture.CreateContext();
        var today = DateOnly.FromDateTime(Now.DateTime);

        // Every batch's units are exactly what its kardex says, and none is negative.
        var batches = await db.Batches.Where(b => b.PharmacyId == pharmacyId).ToListAsync();
        var kardex = await db.StockMovements.Where(m => m.PharmacyId == pharmacyId)
            .GroupBy(m => m.BatchId).Select(g => new { BatchId = g.Key, Units = g.Sum(m => m.QuantityChange) })
            .ToDictionaryAsync(x => x.BatchId, x => x.Units);
        Assert.All(batches, b => Assert.Equal(kardex[b.Id], b.Quantity));
        Assert.All(batches, b => Assert.True(b.Quantity >= 0));

        // A visitor can sell anything: every product has sellable units, and a box or more unless it is one of the
        // products left under its minimum on purpose (the alerts).
        var products = await db.Products.Include(p => p.SaleUnits).Where(p => p.PharmacyId == pharmacyId).ToListAsync();
        foreach (var product in products)
        {
            var sellable = batches.Where(b => b.ProductId == product.Id && b.ExpirationDate >= today).Sum(b => b.Quantity);
            var box = product.SaleUnits.Max(u => u.ConversionFactor);
            Assert.True(sellable > 0, $"{product.Name} has no sellable stock left.");
            if (!product.IsBelowMinimum(sellable))
                Assert.True(sellable >= box, $"{product.Name} has {sellable} units left, less than a box ({box}).");
        }

        // Tickets numbered 1..N without gaps, and the counter where the next sale continues.
        var numbers = await db.Sales.Where(s => s.PharmacyId == pharmacyId).Select(s => s.Number).OrderBy(n => n).ToListAsync();
        Assert.Equal(Enumerable.Range(1, numbers.Count).Select(n => (long)n), numbers);
        Assert.Equal(numbers[^1], (await db.DocumentCounters.SingleAsync(c => c.PharmacyId == pharmacyId && c.Document == Application.Abstractions.Persistence.NumberedDocument.Sale)).LastNumber);

        // Six closed shifts and today's, open with sales, ready for the visitor.
        var sessions = await db.CashSessions.Where(s => s.PharmacyId == pharmacyId).ToListAsync();
        Assert.Equal(6, sessions.Count(s => s.Status == CashSessionStatus.Closed));
        var open = Assert.Single(sessions, s => s.Status == CashSessionStatus.Open);
        Assert.Equal(staff.CashierId, open.OpenedBy);
        Assert.True(await db.Sales.CountAsync(s => s.CashSessionId == open.Id) >= 2);

        // What the screens have to show: alerts, a payable overdue, credit customers who owe, a discrepancy.
        Assert.Contains(batches, b => b.ExpirationDate < today && b.Quantity > 0);
        Assert.Contains(batches, b => b.ExpirationDate >= today && b.ExpirationDate <= today.AddDays(90) && b.Quantity > 0);
        var purchases = await db.Purchases.Include(p => p.Items).Include(p => p.Payments).Where(p => p.PharmacyId == pharmacyId).ToListAsync();
        Assert.Contains(purchases, p => p.IsOverdueOn(today) && p.AmountPaid > 0);
        Assert.True(await db.CreditAccounts.CountAsync(a => a.PharmacyId == pharmacyId && a.Balance > 0) >= 2);
        var discrepancy = Assert.Single(await db.SaleDiscrepancies.Where(d => d.PharmacyId == pharmacyId).ToListAsync());
        Assert.Equal(SaleDiscrepancyType.PriceDifference, discrepancy.Type);
    }

    [Fact]
    public async Task EarlyInTheMorning_TodaysShiftIsStillThere()
    {
        var (pharmacyId, staff) = await CreatePharmacyWithStaffAsync();
        var dawn = new DateTimeOffset(2026, 12, 7, 5, 40, 0, TimeSpan.FromHours(-5));

        await GenerateAsync(pharmacyId, staff, dawn);

        await using var db = fixture.CreateContext();
        var open = await db.CashSessions.SingleAsync(s => s.PharmacyId == pharmacyId && s.Status == CashSessionStatus.Open);
        Assert.True(open.OpenedAt < dawn);
        Assert.True(await db.Sales.Where(s => s.PharmacyId == pharmacyId).AllAsync(s => s.SoldAt <= dawn));
    }

    [Fact]
    public async Task APurge_EmptiesThatPharmacyOnly_AndKeepsItAndItsUsers()
    {
        var (demoId, demoStaff) = await CreatePharmacyWithStaffAsync();
        var (otherId, otherStaff) = await CreatePharmacyWithStaffAsync();
        await GenerateAsync(demoId, demoStaff, Now);
        await GenerateAsync(otherId, otherStaff, Now);
        var otherBefore = await CountRowsAsync(otherId);

        await using (var db = fixture.CreateContext())
            await TenantDataPurge.PurgeAsync(db, demoId, default);

        Assert.All(await CountRowsAsync(demoId), table => Assert.Equal(0, table.Value));
        Assert.Equal(otherBefore, await CountRowsAsync(otherId));
        await using (var db = fixture.CreateContext())
        {
            Assert.True(await db.Pharmacies.AnyAsync(p => p.Id == demoId));
            Assert.Equal(3, await db.Users.CountAsync(u => u.PharmacyId == demoId));
        }

        // And it can be generated again on the same pharmacy: the daily reset.
        await GenerateAsync(demoId, demoStaff, Now.AddDays(1));
        Assert.Contains(await CountRowsAsync(demoId), table => table.Value > 0);
    }

    [Fact]
    public void ThePurge_CoversEveryTableWithPharmacyId_DependentsFirst()
    {
        using var db = fixture.CreateContext();
        var order = TenantDataPurge.TablesInDeleteOrder(db.Model);

        Assert.Contains("[dbo].[StockMovements]", order);
        Assert.Contains("[dbo].[DocumentCounters]", order);
        Assert.DoesNotContain("[dbo].[Pharmacies]", order);
        Assert.DoesNotContain("[dbo].[AspNetUsers]", order);
        Assert.True(order.ToList().IndexOf("[dbo].[StockMovements]") < order.ToList().IndexOf("[dbo].[Batches]"));
        Assert.True(order.ToList().IndexOf("[dbo].[SaleItemBatches]") < order.ToList().IndexOf("[dbo].[SaleItems]"));
        Assert.True(order.ToList().IndexOf("[dbo].[SaleItems]") < order.ToList().IndexOf("[dbo].[Sales]"));
    }

    /// <summary>Rows of the pharmacy in every tenant table, by table.</summary>
    private async Task<Dictionary<string, int>> CountRowsAsync(Guid pharmacyId)
    {
        await using var db = fixture.CreateContext();
        var counts = new Dictionary<string, int>();
        foreach (var table in TenantDataPurge.TablesInDeleteOrder(db.Model))
        {
            var sql = "SELECT COUNT(*) AS [Value] FROM " + table + " WHERE PharmacyId = {0}";
            counts[table] = await db.Database.SqlQueryRaw<int>(sql, pharmacyId).SingleAsync();
        }
        return counts;
    }
}
