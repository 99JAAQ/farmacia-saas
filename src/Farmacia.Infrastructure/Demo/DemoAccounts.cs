using Farmacia.Application.Abstractions.Authentication;
using Farmacia.Application.Authorization;

namespace Farmacia.Infrastructure.Demo;

/// <summary>
/// The public demo's users (ADR 0022). Their emails use the reserved ".invalid" domain (RFC 2606): no real mailbox can
/// have it, so they can never collide with a real user, and the domain alone tells a demo user apart (no extra column).
/// </summary>
public static class DemoAccounts
{
    public const string Domain = "demo.invalid";

    public sealed record Account(string Role, string Email, string FullName);

    public static readonly IReadOnlyList<Account> All =
    [
        new(Roles.Owner, $"duena@{Domain}", "Marta Gómez"),
        new(Roles.Cashier, $"cajero@{Domain}", "Andrés Pérez"),
        new(Roles.StockKeeper, $"bodega@{Domain}", "Luisa Torres"),
    ];

    public static IReadOnlyList<DemoAccount> Public { get; } = All.Select(a => new DemoAccount(a.Role, a.FullName)).ToList();

    public static bool IsDemo(string? email) =>
        email is not null && email.EndsWith("@" + Domain, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A demo session lasts until the next local midnight at most: the next day, the visitor goes through the demo login
    /// again, which regenerates the data. Otherwise a refresh cookie from yesterday would open yesterday's pharmacy.
    /// </summary>
    public static DateTimeOffset SessionEndsBy(DateTimeOffset utcNow)
    {
        var colombia = utcNow.ToOffset(TimeSpan.FromHours(-5));
        return new DateTimeOffset(colombia.Date.AddDays(1), colombia.Offset);
    }
}
