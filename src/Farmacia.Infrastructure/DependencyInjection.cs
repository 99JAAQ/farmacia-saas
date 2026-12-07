using Farmacia.Infrastructure.Demo;
using Farmacia.Application.Abstractions;
using Farmacia.Application.Abstractions.Authentication;
using Farmacia.Application.Abstractions.Persistence;
using Farmacia.Infrastructure.Identity;
using Farmacia.Infrastructure.Persistence;
using Farmacia.Infrastructure.Persistence.Repositories;
using Farmacia.Infrastructure.Persistence.Tenancy;
using Farmacia.Infrastructure.Platform;
using Farmacia.Infrastructure.Realtime;
using Farmacia.Application.Abstractions.Realtime;
using Farmacia.Infrastructure.Time;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Farmacia.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Farmacia")
            ?? throw new InvalidOperationException(
                "Connection string 'Farmacia' is missing. Set it with: dotnet user-secrets set \"ConnectionStrings:Farmacia\" \"...\" --project src/Farmacia.Api");

        // Row-Level Security: every connection carries this scope's tenant (by default, the token's pharmacy).
        services.AddScoped<TenantDatabaseScope>();
        services.AddDbContext<FarmaciaDbContext>((provider, options) => options
            .UseSqlServer(connectionString)
            .AddInterceptors(
                new TenantSessionInterceptor(() => provider.GetRequiredService<TenantDatabaseScope>().Session),
                // Real time: what each SaveChanges wrote becomes a notice, sent after the use case commits.
                new RealtimeChangesInterceptor(() => provider.GetRequiredService<IRealtimeNotifications>())));

        // Scoped, like the DbContext: one unit of work per request.
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<ICategoryRepository, CategoryRepository>();
        services.AddScoped<IPurchaseRepository, PurchaseRepository>();
        services.AddScoped<ISupplierRepository, SupplierRepository>();
        services.AddScoped<IBatchRepository, BatchRepository>();
        services.AddScoped<IPharmacyRepository, PharmacyRepository>();
        services.AddScoped<ICashSessionRepository, CashSessionRepository>();
        services.AddScoped<ICashSalesReader, CashSalesReader>();
        services.AddScoped<IUserReader, UserReader>();
        services.AddScoped<ISaleRepository, SaleRepository>();
        services.AddScoped<ISaleReturnRepository, SaleReturnRepository>();
        services.AddScoped<ICustomerRepository, CustomerRepository>();
        services.AddScoped<ICreditAccountRepository, CreditAccountRepository>();
        services.AddScoped<ICreditPaymentRepository, CreditPaymentRepository>();
        services.AddScoped<IKardexReader, KardexReader>();
        services.AddScoped<IDailySalesData, DailySalesReader>();
        services.AddScoped<ITicketNumberBlockRepository, TicketNumberBlockRepository>();
        services.AddScoped<ISaleDiscrepancyRepository, SaleDiscrepancyRepository>();
        services.AddScoped<ISaleDiscrepancyReader, SaleDiscrepancyReader>();
        services.AddScoped<IDocumentNumberSequence, DocumentNumberSequence>();
        services.AddScoped<IPlatformPharmacies, PlatformPharmacies>();
        services.AddScoped<IUserAccounts, UserAccounts>();

        // Identity core only (users, roles, password hashing, lockout): no cookies, the API issues its own JWT.
        services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.User.RequireUniqueEmail = true;

                // Length over complexity: cashiers type it many times a day.
                options.Password.RequiredLength = 8;
                options.Password.RequireNonAlphanumeric = false;

                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<FarmaciaDbContext>()
            .AddErrorDescriber<SpanishIdentityErrorDescriber>();

        // Fails at startup, not at the first login, if the signing key is missing or too short.
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .Validate(o => o.IsValid(),
                $"Invalid '{JwtOptions.SectionName}' settings: Issuer, Audience and a base64 SigningKey of at least " +
                $"{JwtOptions.MinimumKeyBytes} bytes are required (set the key with dotnet user-secrets).")
            .ValidateOnStart();

        // TryAdd: tests replace it with a fake clock.
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IClock, ColombiaClock>();
        services.AddSingleton<AccessTokenIssuer>();
        services.AddScoped<AuthService>();
        services.AddScoped<IAuthService>(provider => provider.GetRequiredService<AuthService>());

        // The public demo (ADR 0022): off unless Demo:Enabled.
        services.AddOptions<DemoOptions>().Bind(configuration.GetSection(DemoOptions.SectionName));
        services.AddScoped<IDemoSessions, DemoSessions>();

        return services;
    }
}
