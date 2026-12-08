using Farmacia.Application.Abstractions.Persistence;
using Farmacia.Domain.Cash;
using Farmacia.Domain.Common;
using Farmacia.Domain.Credit;
using Farmacia.Domain.Customers;
using Farmacia.Domain.Inventory;
using Farmacia.Domain.Products;
using Farmacia.Domain.Purchases;
using Farmacia.Domain.Sales;
using Farmacia.Domain.Suppliers;
using Farmacia.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Farmacia.Infrastructure.Demo;

/// <summary>Who works in the demo pharmacy: the data is made in their names.</summary>
public sealed record DemoStaff(Guid OwnerId, Guid CashierId, Guid StockKeeperId);

/// <summary>
/// A week of a believable Colombian drugstore for the public demo (ADR 0022): catalog, purchases with lots and
/// expirations, a week of shifts and sales (today's included), credit customers, a supplier invoice overdue and a
/// discrepancy from an offline sale. Everything goes through the domain's own methods with explicit dates, so the
/// kardex, the cash closings, the dashboard and the alerts all add up, as they would with real use.
///
/// A fixed seed: every reset has the same shape; only the dates move with <c>now</c>.
/// </summary>
public sealed class DemoDataGenerator(FarmaciaDbContext db, Guid pharmacyId, DemoStaff staff, DateTimeOffset now)
{
    private readonly Random _random = new(2026);
    private readonly DateOnly _today = DateOnly.FromDateTime(now.DateTime);
    private readonly Dictionary<Guid, List<Batch>> _batches = [];
    private readonly List<DemoProduct> _products = [];
    private long _saleNumber;
    private long _creditPaymentNumber;

    private sealed record DemoProduct(Product Product, SaleUnit Large, SaleUnit Small, decimal BoxCost, int Weight);

    private DateTimeOffset At(DateOnly day, int hour, int minute = 0) =>
        new(day.ToDateTime(new TimeOnly(hour, minute)), now.Offset);

    public async Task GenerateAsync(CancellationToken cancellationToken)
    {
        // The numbers continue from where the pharmacy's counters are: a daily reset keeps them (and the blocks the
        // registers hold), so a register that still has numbers from yesterday's block can keep selling with them.
        var saleCounter = await CounterAsync(NumberedDocument.Sale, cancellationToken);
        var creditPaymentCounter = await CounterAsync(NumberedDocument.CreditPayment, cancellationToken);
        _saleNumber = saleCounter.LastNumber;
        _creditPaymentNumber = creditPaymentCounter.LastNumber;

        CreateCatalog();
        CreatePurchases();
        var (fiado1, fiado2) = CreateCustomers();
        CreateWeekOfShifts(fiado1, fiado2);

        saleCounter.LastNumber = _saleNumber;
        creditPaymentCounter.LastNumber = _creditPaymentNumber;

        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<DocumentCounter> CounterAsync(NumberedDocument document, CancellationToken cancellationToken)
    {
        var counter = await db.DocumentCounters.SingleOrDefaultAsync(
            c => c.PharmacyId == pharmacyId && c.Document == document, cancellationToken);
        if (counter is null)
        {
            counter = new DocumentCounter { PharmacyId = pharmacyId, Document = document };
            db.DocumentCounters.Add(counter);
        }
        return counter;
    }

    private void CreateCatalog()
    {
        var categories = new[] { "Analgésicos", "Antibióticos", "Gastrointestinal", "Respiratorio", "Cardiovascular", "Vitaminas", "Cuidado personal" }
            .ToDictionary(name => name, name => Category.Create(pharmacyId, name));
        db.Categories.AddRange(categories.Values);

        // Name, base unit, active ingredient, concentration, form, prescription, category, VAT,
        // large presentation (name, factor, price), small presentation (name, factor, price), cost of a large one,
        // how often it sells (weight).
        Add("Acetaminofén 500 mg", "Tableta", "Acetaminofén", "500 mg", "Tableta", false, "Analgésicos", VatRate.Exempt,
            ("Caja x100", 100, 9_000m), ("Sobre x10", 10, 1_200m), 5_400m, 10, "7702057012345");
        Add("Ibuprofeno 400 mg", "Tableta", "Ibuprofeno", "400 mg", "Tableta recubierta", false, "Analgésicos", VatRate.Exempt,
            ("Caja x30", 30, 12_000m), ("Sobre x10", 10, 4_500m), 7_200m, 8, "7702057023456");
        Add("Dolex Forte", "Tableta", "Acetaminofén + Cafeína", "500 mg / 65 mg", "Tableta", false, "Analgésicos", VatRate.Exempt,
            ("Caja x24", 24, 18_500m), ("Sobre x8", 8, 6_500m), 12_500m, 7, "7702057034567");
        Add("Naproxeno 250 mg", "Tableta", "Naproxeno", "250 mg", "Tableta", false, "Analgésicos", VatRate.Exempt,
            ("Caja x20", 20, 11_000m), ("Sobre x10", 10, 6_000m), 6_300m, 4, "7702057045678");
        Add("Amoxicilina 500 mg", "Cápsula", "Amoxicilina", "500 mg", "Cápsula", true, "Antibióticos", VatRate.Exempt,
            ("Caja x50", 50, 22_000m), ("Blíster x10", 10, 5_000m), 13_000m, 4, "7702057056789");
        Add("Azitromicina 500 mg", "Tableta", "Azitromicina", "500 mg", "Tableta recubierta", true, "Antibióticos", VatRate.Exempt,
            ("Caja x3", 3, 14_000m), ("Tableta", 1, 5_000m), 8_200m, 2, "7702057067890");
        Add("Omeprazol 20 mg", "Cápsula", "Omeprazol", "20 mg", "Cápsula", false, "Gastrointestinal", VatRate.Exempt,
            ("Caja x30", 30, 8_500m), ("Blíster x10", 10, 3_200m), 4_800m, 6, "7702057078901");
        Add("Suero oral 500 ml", "Botella", "Sales de rehidratación oral", null, "Solución oral", false, "Gastrointestinal", VatRate.Exempt,
            ("Paquete x6", 6, 25_000m), ("Botella", 1, 4_500m), 16_000m, 5, "7702057089012");
        Add("Loratadina 10 mg", "Tableta", "Loratadina", "10 mg", "Tableta", false, "Respiratorio", VatRate.Exempt,
            ("Caja x10", 10, 4_000m), ("Tableta", 1, 500m), 2_300m, 5, "7702057090123");
        Add("Jarabe para la tos 120 ml", "Frasco", "Dextrometorfano", "15 mg / 5 ml", "Jarabe", false, "Respiratorio", VatRate.Exempt,
            ("Caja x12", 12, 130_000m), ("Frasco", 1, 11_500m), 82_000m, 4, "7702057101234");
        Add("Losartán 50 mg", "Tableta", "Losartán potásico", "50 mg", "Tableta recubierta", true, "Cardiovascular", VatRate.Exempt,
            ("Caja x30", 30, 7_500m), ("Blíster x10", 10, 2_800m), 4_100m, 3, "7702057112345");
        Add("Vitamina C 500 mg", "Tableta", "Ácido ascórbico", "500 mg", "Tableta masticable", false, "Vitaminas", VatRate.Exempt,
            ("Frasco x100", 100, 15_000m), ("Sobre x10", 10, 1_800m), 8_900m, 3, "7702057123456");
        Add("Crema dental 100 ml", "Tubo", null, null, null, false, "Cuidado personal", VatRate.Standard,
            ("Caja x12", 12, 75_000m), ("Tubo", 1, 6_800m), 52_000m, 4, "7702057134567");
        Add("Protector solar FPS 50", "Tubo", null, null, "Crema", false, "Cuidado personal", VatRate.Standard,
            ("Caja x6", 6, 240_000m), ("Tubo", 1, 42_000m), 168_000m, 1, "7702057145678");
        Add("Alcohol antiséptico 350 ml", "Frasco", "Etanol", "70 %", "Solución", false, "Cuidado personal", VatRate.Standard,
            ("Caja x12", 12, 70_000m), ("Frasco", 1, 6_500m), 46_000m, 3, "7702057156789");

        // Two products under their minimum (low purchases on purpose), so the alerts screen has something to show.
        _products.Single(p => p.Product.Name.StartsWith("Loratadina")).Product.SetMinimumStock(200);
        _products.Single(p => p.Product.Name.StartsWith("Protector")).Product.SetMinimumStock(18);
        _products.Single(p => p.Product.Name.StartsWith("Acetaminofén")).Product.SetMinimumStock(300);

        void Add(
            string name, string baseUnit, string? ingredient, string? concentration, string? form, bool prescription,
            string category, VatRate vat, (string Name, int Factor, decimal Price) large, (string Name, int Factor, decimal Price) small,
            decimal boxCost, int weight, string barcode)
        {
            var product = Product.Create(pharmacyId, name, baseUnit, prescription, ingredient, concentration, form,
                sanitaryRegistration: $"INVIMA 20{_random.Next(10, 25)}M-{_random.Next(100000, 999999)}",
                categoryId: categories[category].Id, vatRate: vat);
            var largeUnit = product.AddSaleUnit(large.Name, large.Factor, large.Price, barcode);
            var smallUnit = product.AddSaleUnit(small.Name, small.Factor, small.Price);
            db.Products.Add(product);
            _products.Add(new DemoProduct(product, largeUnit, smallUnit, boxCost, weight));
        }
    }

    private void CreatePurchases()
    {
        var andina = Supplier.Create(pharmacyId, "Distribuidora Andina S.A.S.", Nit.FromNumber("900456789").Value,
            "Laura Méndez", "6015550123", "pedidos@andina.example");
        var valle = Supplier.Create(pharmacyId, "Droguerías Mayoristas del Valle", Nit.FromNumber("805012345").Value,
            "Hernán Ríos", "6024440987", "ventas@mayoristasvalle.example");
        db.Suppliers.AddRange(andina, valle);

        // 40 days ago, on credit for 30 days: overdue now and paid in part. Has a lot that expired five days ago
        // (still on the shelf: to write off) and one that expires within the 90-day alert.
        Receive(valle, "MV-10233", _today.AddDays(-40), PaymentTerm.Credit, dueInDays: 30, lines:
        [
            ("Azitromicina", 30, _today.AddDays(-5)),
            ("Omeprazol", 30, _today.AddDays(45)),
            ("Losartán", 15, _today.AddDays(400)),
        ]).RegisterPayment(60_000m, SupplierPaymentMethod.BankTransfer, "TRF-458712", At(_today.AddDays(-20), 10), staff.OwnerId);

        // 25 days ago, cash: the bulk of the stock.
        Receive(andina, "FE-77801", _today.AddDays(-25), PaymentTerm.Cash, dueInDays: null, lines:
        [
            ("Acetaminofén", 14, _today.AddDays(520)),
            ("Ibuprofeno", 14, _today.AddDays(610)),
            ("Dolex", 30, _today.AddDays(480)),
            ("Naproxeno", 15, _today.AddDays(300)),
            ("Amoxicilina", 12, _today.AddDays(250)),
            ("Suero", 30, _today.AddDays(200)),
            ("Loratadina", 15, _today.AddDays(700)),
            ("Vitamina", 8, _today.AddDays(365)),
            ("Crema dental", 10, _today.AddDays(800)),
            ("Protector", 2, _today.AddDays(540)),
            ("Alcohol", 8, _today.AddDays(900)),
        ]);

        // 12 days ago, on credit for 30 days: still to pay, not due yet.
        Receive(valle, "MV-10418", _today.AddDays(-12), PaymentTerm.Credit, dueInDays: 30, lines:
        [
            ("Azitromicina", 8, _today.AddDays(330)),
            ("Omeprazol", 12, _today.AddDays(420)),
            ("Jarabe", 6, _today.AddDays(280)),
            ("Ibuprofeno", 6, _today.AddDays(640)),
        ]);
    }

    private Purchase Receive(
        Supplier supplier, string invoice, DateOnly day, PaymentTerm term, int? dueInDays,
        IReadOnlyList<(string Product, int Boxes, DateOnly Expires)> lines)
    {
        var purchase = Purchase.CreateDraft(pharmacyId, supplier.Id, invoice, day, term, dueInDays is { } days ? day.AddDays(days) : null);
        foreach (var (name, boxes, expires) in lines)
        {
            var item = _products.Single(p => p.Product.Name.StartsWith(name));
            purchase.AddItem(item.Product.Id, item.Large.Id, item.Large.ConversionFactor, boxes, bonusQuantity: 0,
                item.BoxCost, lineDiscount: 0, item.Product.VatRate, $"L{_random.Next(10000, 99999)}", expires);
        }

        var batches = purchase.Confirm(purchase.CalculateTotals().Total, vatIsPartOfCost: false, At(day, 9, 30), staff.StockKeeperId);
        foreach (var batch in batches)
        {
            if (!_batches.TryGetValue(batch.ProductId, out var list))
                _batches[batch.ProductId] = list = [];
            list.Add(batch);
        }

        db.Purchases.Add(purchase);
        db.Batches.AddRange(batches);
        return purchase;
    }

    private (CreditAccount First, CreditAccount Second) CreateCustomers()
    {
        var maria = Customer.Create(pharmacyId, "María Fernanda López", DocumentType.CitizenshipCard, "52345678", "3104567890");
        var jose = Customer.Create(pharmacyId, "José Hernández Ruiz", DocumentType.CitizenshipCard, "79123456", "3157894561");
        var ana = Customer.Create(pharmacyId, "Ana Lucía Restrepo", DocumentType.CitizenshipCard, "43987654", "3009876543");
        db.Customers.AddRange(maria, jose, ana);

        var mariaAccount = CreditAccount.Open(pharmacyId, maria.Id, 300_000m);
        var joseAccount = CreditAccount.Open(pharmacyId, jose.Id, 150_000m);
        db.CreditAccounts.AddRange(mariaAccount, joseAccount);
        return (mariaAccount, joseAccount);
    }

    private void CreateWeekOfShifts(CreditAccount maria, CreditAccount jose)
    {
        for (var daysAgo = 6; daysAgo >= 1; daysAgo--)
        {
            var day = _today.AddDays(-daysAgo);
            var session = CashSession.Open(pharmacyId, staff.CashierId, 150_000m, At(day, 7));
            var cash = 0m;

            if (daysAgo == 4) session.RecordMovement(CashMovementType.Expense, 25_000m, "Pago del aseo del local", staff.CashierId, At(day, 12, 15));

            foreach (var soldAt in Times(At(day, 7, 20), At(day, 19, 40), count: _random.Next(12, 18)))
                cash += Sell(session, soldAt);

            // Store credit: two sales on credit and a payment received in cash.
            if (daysAgo == 5) cash += Sell(session, At(day, 18, 10), maria);
            if (daysAgo == 3) cash += Sell(session, At(day, 11, 5), jose);
            // Half of what she owes, in round thousands: a partial payment, so she still owes.
            if (daysAgo == 2 && Math.Floor(maria.Balance / 2_000m) * 1_000m is > 0 and var half)
                cash += ReceiveCreditPayment(session, maria, half, At(day, 16, 30));

            var expected = session.OpeningFloat + cash - (daysAgo == 4 ? 25_000m : 0);
            // One closing with a small shortage, as real ones have now and then.
            var counted = daysAgo == 3 ? expected - 2_000m : expected;
            session.Close(counted, cash, staff.CashierId, At(day, 20), daysAgo == 3 ? "Faltaron $2.000" : null);
            db.CashSessions.Add(session);
        }

        // Today: the cashier's shift is open, with the morning's sales, ready for the visitor to sell.
        var opensAt = now >= At(_today, 8) ? At(_today, 7) : now.AddHours(-1);
        var today = CashSession.Open(pharmacyId, staff.CashierId, 150_000m, opensAt);
        var lastSale = now.AddMinutes(-10);
        var hours = Math.Max((lastSale - opensAt).TotalHours, 0);
        foreach (var soldAt in Times(opensAt.AddMinutes(15), lastSale, count: (int)Math.Clamp(hours * 1.5, 2, 18)))
            Sell(today, soldAt);
        RecordOfflineSaleWithOldPrice(today, now.AddMinutes(-35));
        db.CashSessions.Add(today);
    }

    /// <summary><paramref name="count"/> times between the two, in order.</summary>
    private IEnumerable<DateTimeOffset> Times(DateTimeOffset from, DateTimeOffset to, int count)
    {
        if (to <= from) return [];
        var span = (to - from).TotalMinutes;
        return Enumerable.Range(0, count).Select(_ => from.AddMinutes(_random.NextDouble() * span)).Order().ToList();
    }

    /// <returns>The cash that stayed in the drawer.</returns>
    private decimal Sell(CashSession session, DateTimeOffset soldAt, CreditAccount? onCredit = null)
    {
        var lines = new List<SaleLine>();
        foreach (var item in PickProducts(_random.Next(1, 4)))
        {
            var unit = _random.NextDouble() < 0.7 ? item.Small : item.Large;
            var quantity = unit == item.Small ? _random.Next(1, 3) : 1;
            var batches = _batches.GetValueOrDefault(item.Product.Id, []);
            var available = batches.Where(b => b.ExpirationDate >= DateOnly.FromDateTime(soldAt.DateTime)).Sum(b => b.Quantity);
            // The last two boxes are never sold, at any hour: the visitor must find everything in stock (the
            // generated sales vary with the time of day, the purchases do not).
            var reserve = 2 * item.Large.ConversionFactor;
            if (available - quantity * unit.ConversionFactor < reserve) continue; // the customer takes something else
            lines.Add(new SaleLine(item.Product, unit.Id, quantity, batches));
        }

        if (lines.Count == 0) return 0;
        var total = lines.Sum(l => l.Product.SaleUnits.Single(u => u.Id == l.SaleUnitId).Price * l.Quantity);
        var prescription = lines.Any(l => l.Product.RequiresPrescription);

        var payments = onCredit is not null
            ? [new PaymentLine(PaymentMethod.Credit, total)]
            : PaymentsFor(total);
        var sale = Sale.Register(pharmacyId, ++_saleNumber, session.Id, staff.CashierId, soldAt, lines, payments, prescription, onCredit);
        db.Sales.Add(sale);
        return sale.Payments.Where(p => p.Method == PaymentMethod.Cash).Sum(p => p.Amount);
    }

    /// <summary>Mostly cash (handed over in round bills), then card and Nequi/Daviplata, sometimes both.</summary>
    private List<PaymentLine> PaymentsFor(decimal total)
    {
        var roll = _random.NextDouble();
        if (roll < 0.55) return [new PaymentLine(PaymentMethod.Cash, RoundUpToBill(total))];
        if (roll < 0.75) return [new PaymentLine(PaymentMethod.Card, total)];
        if (roll < 0.92) return [new PaymentLine(PaymentMethod.DigitalWallet, total)];
        var card = Math.Floor(total / 2_000m) * 1_000m;
        return card <= 0
            ? [new PaymentLine(PaymentMethod.Cash, RoundUpToBill(total))]
            : [new PaymentLine(PaymentMethod.Card, card), new PaymentLine(PaymentMethod.Cash, RoundUpToBill(total - card))];
    }

    private decimal RoundUpToBill(decimal amount)
    {
        var bill = _random.NextDouble() < 0.4 ? 1_000m : amount > 20_000m ? 50_000m : 10_000m;
        return Math.Ceiling(amount / bill) * bill;
    }

    private IEnumerable<DemoProduct> PickProducts(int count)
    {
        var picked = new HashSet<DemoProduct>();
        var totalWeight = _products.Sum(p => p.Weight);
        while (picked.Count < count)
        {
            var roll = _random.Next(totalWeight);
            picked.Add(_products.First(p => (roll -= p.Weight) < 0));
        }
        return picked;
    }

    private decimal ReceiveCreditPayment(CashSession session, CreditAccount account, decimal amount, DateTimeOffset at)
    {
        var payment = CreditPayment.Register(++_creditPaymentNumber, account, session.Id, staff.CashierId, at, PaymentMethod.Cash, amount);
        db.CreditPayments.Add(payment);
        return amount;
    }

    /// <summary>
    /// A sale made while the register had no internet, with the price it had before the owner raised it: it reaches
    /// the server as it happened and leaves a discrepancy for the owner (ADR 0021).
    /// </summary>
    private void RecordOfflineSaleWithOldPrice(CashSession session, DateTimeOffset soldAt)
    {
        var dolex = _products.Single(p => p.Product.Name.StartsWith("Dolex"));
        var record = Sale.RecordFromCounter(
            pharmacyId, Guid.CreateVersion7(), ++_saleNumber, session.Id, staff.CashierId, soldAt, Guid.CreateVersion7(),
            [new CounterSaleLine(dolex.Product, dolex.Small.Id, 1, dolex.Small.Price - 500m, _batches[dolex.Product.Id])],
            [new PaymentLine(PaymentMethod.Cash, 10_000m)],
            prescriptionChecked: false, shiftAlreadyClosed: false, receivedAt: soldAt.AddMinutes(4));
        db.Sales.Add(record.Sale);
        db.SaleDiscrepancies.AddRange(record.Discrepancies);
    }
}
