namespace Farmacia.Application.Abstractions.Authentication;

/// <summary>
/// The public demo (ADR 0022): anyone can enter a demo pharmacy as its owner, cashier or stock keeper without a
/// password. Off unless configured (<c>Demo:Enabled</c>). The demo's data is regenerated at the first demo login of
/// each day, so every visitor sees a working pharmacy "today", whatever the visitors before did.
/// </summary>
public interface IDemoSessions
{
    bool IsEnabled { get; }

    /// <summary>Who a visitor can enter as.</summary>
    IReadOnlyList<DemoAccount> Accounts { get; }

    /// <exception cref="Common.Exceptions.NotFoundException">The demo is off.</exception>
    /// <exception cref="Common.Exceptions.ValidationException">Not a demo role.</exception>
    Task<AuthResult> StartAsync(string role, CancellationToken cancellationToken);
}

public sealed record DemoAccount(string Role, string FullName);
