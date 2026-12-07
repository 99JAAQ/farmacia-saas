using Farmacia.Application.Abstractions;
using Farmacia.Application.Abstractions.Authentication;
using Farmacia.Application.Authorization;
using Farmacia.Application.Common.Exceptions;
using Farmacia.Domain.Common;
using Farmacia.Domain.Pharmacies;
using Farmacia.Domain.Sales;
using Farmacia.Infrastructure.Identity;
using Farmacia.Infrastructure.Persistence;
using Farmacia.Infrastructure.Persistence.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Farmacia.Infrastructure.Demo;

/// <summary>
/// The public demo's login (ADR 0022). Before opening a session, makes sure the demo pharmacy exists with its three
/// users and that its data is from today: at the first demo login of a day, the business data is deleted and a new
/// believable week is generated. Cheap the rest of the day (one query).
/// </summary>
internal sealed class DemoSessions(
    IOptions<DemoOptions> options,
    IServiceScopeFactory scopes,
    AuthService auth,
    UserManager<ApplicationUser> users,
    IClock clock,
    ILogger<DemoSessions> logger) : IDemoSessions
{
    // The number sequences survive a reset: registers keep the blocks of ticket numbers they hold (ADR 0021).
    private static readonly IReadOnlySet<Type> KeptOnReset = new HashSet<Type> { typeof(DocumentCounter), typeof(TicketNumberBlock) };

    // One reset at a time in this process (the demo runs a single replica); the database lock below covers the rest.
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public bool IsEnabled => options.Value.Enabled;

    public IReadOnlyList<DemoAccount> Accounts => IsEnabled ? DemoAccounts.Public : [];

    public async Task<AuthResult> StartAsync(string role, CancellationToken cancellationToken)
    {
        if (!IsEnabled)
            throw new NotFoundException("La demostración no está habilitada.");

        var account = DemoAccounts.All.SingleOrDefault(a => a.Role == role)
            ?? throw new ValidationException("Elija dueño, cajero o bodeguero.");

        await EnsureReadyAsync(cancellationToken);

        var user = await users.FindByEmailAsync(account.Email)
            ?? throw new InvalidOperationException($"The demo user {account.Email} is missing.");
        return await auth.StartSessionAsync(user, cancellationToken);
    }

    /// <summary>The pharmacy, its users and today's data. Public for the tests.</summary>
    internal async Task EnsureReadyAsync(CancellationToken cancellationToken)
    {
        // A scope of its own: the bypass of Row-Level Security must not reach the services of the request.
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<TenantDatabaseScope>().BypassIsolation();
        var db = services.GetRequiredService<FarmaciaDbContext>();

        var startOfToday = new DateTimeOffset(clock.Now.Date, clock.Now.Offset);
        var pharmacyId = await FindPharmacyAsync(db, cancellationToken);
        if (pharmacyId is { } existing && await IsFreshAsync(db, existing, startOfToday, cancellationToken))
            return;

        await Gate.WaitAsync(cancellationToken);
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // Two instances (a deployment swapping replicas) must not regenerate at the same time either.
            await db.Database.ExecuteSqlRawAsync(
                "EXEC sp_getapplock @Resource = 'demo-reset', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 60000",
                cancellationToken);

            var pharmacy = await EnsurePharmacyAsync(db, cancellationToken);
            if (await IsFreshAsync(db, pharmacy.Id, startOfToday, cancellationToken))
                return; // someone else regenerated while this one waited

            var staff = await EnsureUsersAsync(services.GetRequiredService<UserManager<ApplicationUser>>(), pharmacy.Id);

            await TenantDataPurge.PurgeAsync(db, pharmacy.Id, cancellationToken, KeptOnReset);
            await new DemoDataGenerator(db, pharmacy.Id, staff, clock.Now).GenerateAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            logger.LogInformation("Regenerated the demo pharmacy's data for {Day}.", DateOnly.FromDateTime(clock.Now.DateTime));
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>The data is today's while today's shift exists (the generator always opens one).</summary>
    private static Task<bool> IsFreshAsync(FarmaciaDbContext db, Guid pharmacyId, DateTimeOffset startOfToday, CancellationToken cancellationToken) =>
        db.CashSessions.AnyAsync(s => s.PharmacyId == pharmacyId && s.OpenedAt >= startOfToday, cancellationToken);

    private async Task<Guid?> FindPharmacyAsync(FarmaciaDbContext db, CancellationToken cancellationToken)
    {
        var nit = Nit.FromNumber(options.Value.PharmacyNitNumber);
        return await db.Pharmacies.Where(p => p.TaxId == nit).Select(p => (Guid?)p.Id).SingleOrDefaultAsync(cancellationToken);
    }

    private async Task<Pharmacy> EnsurePharmacyAsync(FarmaciaDbContext db, CancellationToken cancellationToken)
    {
        var nit = Nit.FromNumber(options.Value.PharmacyNitNumber);
        var pharmacy = await db.Pharmacies.SingleOrDefaultAsync(p => p.TaxId == nit, cancellationToken);
        if (pharmacy is not null)
        {
            // A visitor cannot edit it (policy), but a reset puts it back as it should be anyway.
            pharmacy.UpdateDetails(options.Value.PharmacyName, "Calle 10 # 4-25, Barrio Centro", "6017451234");
            pharmacy.SetVatResponsibility(true);
            return pharmacy;
        }

        pharmacy = Pharmacy.Create(options.Value.PharmacyName, nit.Value, "Calle 10 # 4-25, Barrio Centro", "6017451234");
        db.Pharmacies.Add(pharmacy);
        await db.SaveChangesAsync(cancellationToken);
        return pharmacy;
    }

    /// <summary>
    /// The three users, as they should be: active, without lockout, in their role. A random password nobody knows:
    /// a demo user only enters through the demo login, never with a password.
    /// </summary>
    private static async Task<DemoStaff> EnsureUsersAsync(UserManager<ApplicationUser> userManager, Guid pharmacyId)
    {
        var ids = new Dictionary<string, Guid>();
        foreach (var account in DemoAccounts.All)
        {
            var user = await userManager.FindByEmailAsync(account.Email);
            if (user is null)
            {
                user = new ApplicationUser
                {
                    UserName = account.Email,
                    Email = account.Email,
                    EmailConfirmed = true,
                    FullName = account.FullName,
                    PharmacyId = pharmacyId,
                };
                ThrowIfFailed(await userManager.CreateAsync(user, UnknowablePassword()));
            }
            else
            {
                user.FullName = account.FullName;
                user.IsActive = true;
                user.MustChangePassword = false;
                user.LockoutEnd = null;
                user.AccessFailedCount = 0;
                ThrowIfFailed(await userManager.UpdateAsync(user));
            }

            var roles = await userManager.GetRolesAsync(user);
            if (roles.Count != 1 || roles[0] != account.Role)
            {
                ThrowIfFailed(await userManager.RemoveFromRolesAsync(user, roles));
                ThrowIfFailed(await userManager.AddToRoleAsync(user, account.Role));
            }

            ids[account.Role] = user.Id;
        }

        return new DemoStaff(ids[Roles.Owner], ids[Roles.Cashier], ids[Roles.StockKeeper]);
    }

    // 32 random bytes plus the classes Identity requires: never shown, never stored outside the hash.
    private static string UnknowablePassword() =>
        Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)) + "aA1";

    private static void ThrowIfFailed(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException("Demo users: " + string.Join("; ", result.Errors.Select(e => e.Description)));
    }
}
