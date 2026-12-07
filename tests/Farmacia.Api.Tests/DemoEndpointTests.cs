using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Farmacia.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Farmacia.Api.Tests;

/// <summary>The public demo (ADR 0022): enter without a password, today's data, and nothing that affects other visitors.</summary>
[Collection(ApiCollection.Name)]
public sealed class DemoEndpointTests(ApiFactory api)
{
    private sealed record DemoAccount(string Role, string FullName);
    private sealed record AccountsResponse(List<DemoAccount> Accounts);
    private sealed record UserDto(Guid Id, Guid? PharmacyId, List<string> Roles, bool IsDemo);
    private sealed record SessionDto(string AccessToken, UserDto User);
    private sealed record CurrentShift(ShiftDto? Session);
    private sealed record ShiftDto(Guid Id, Guid OpenedBy);
    private sealed record SaleDto(long Number);

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> DemoHost() =>
        api.WithWebHostBuilder(builder => builder.UseSetting("Demo:Enabled", "true"));

    private static async Task<(HttpClient Client, SessionDto Session, HttpResponseMessage Response)> EnterAsync(
        Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host, string role)
    {
        var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var response = await client.PostAsJsonAsync("/api/auth/demo", new { role });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var session = (await response.Content.ReadFromJsonAsync<SessionDto>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        return (client, session, response);
    }

    [Fact]
    public async Task WhenTheDemoIsOff_ItDoesNotExist()
    {
        var client = api.CreateHttpsClient();

        Assert.Empty((await client.GetFromJsonAsync<AccountsResponse>("/api/auth/demo"))!.Accounts);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/auth/demo", new { role = "Owner" })).StatusCode);
    }

    [Fact]
    public async Task TheCashier_EntersWithoutPassword_ToTodaysOpenShiftWithSales()
    {
        await using var host = DemoHost();

        var accounts = await host.CreateClient(new() { BaseAddress = new Uri("https://localhost") })
            .GetFromJsonAsync<AccountsResponse>("/api/auth/demo");
        Assert.Equal(["Owner", "Cashier", "StockKeeper"], accounts!.Accounts.Select(a => a.Role));

        var (client, session, _) = await EnterAsync(host, "Cashier");

        Assert.True(session.User.IsDemo);
        Assert.Equal(["Cashier"], session.User.Roles);
        var shift = await client.GetFromJsonAsync<CurrentShift>("/api/cash-sessions/current");
        Assert.Equal(session.User.Id, shift!.Session!.OpenedBy);
        var sales = await client.GetFromJsonAsync<List<SaleDto>>($"/api/sales?cashSessionId={shift.Session.Id}");
        Assert.NotEmpty(sales!);
    }

    [Fact]
    public async Task TheData_IsRegeneratedOncePerDay_AndTheTicketNumbersContinue()
    {
        await using var host = DemoHost();
        var (owner, session, _) = await EnterAsync(host, "Owner");
        var pharmacyId = session.User.PharmacyId!.Value;

        // A visitor's change survives the rest of the day...
        var created = await owner.PostAsJsonAsync("/api/customers",
            new { fullName = "Visitante Curioso", documentType = "CitizenshipCard", documentNumber = "1010101010" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        await EnterAsync(host, "Cashier");
        Assert.True(await CustomerExistsAsync(pharmacyId, "Visitante Curioso"));
        var lastNumberToday = await LastTicketNumberAsync(pharmacyId);

        // ...and the next day it is gone: the data was generated again (yesterday = the shifts moved back a day).
        await using (var scope = api.CreateSeedingScope())
            await scope.ServiceProvider.GetRequiredService<FarmaciaDbContext>().Database.ExecuteSqlAsync(
                $"UPDATE CashSessions SET OpenedAt = DATEADD(day, -1, OpenedAt) WHERE PharmacyId = {pharmacyId}");
        await EnterAsync(host, "Cashier");

        Assert.False(await CustomerExistsAsync(pharmacyId, "Visitante Curioso"));
        // The counter was kept: a register's block from yesterday stays valid, and no number is repeated.
        Assert.True(await FirstTicketNumberAsync(pharmacyId) > lastNumberToday);
    }

    [Fact]
    public async Task TheDemoOwner_RunsThePharmacy_ButCannotTouchPasswordsUsersOrItsDetails()
    {
        await using var host = DemoHost();
        var (owner, _, _) = await EnterAsync(host, "Owner");

        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/dashboard/today")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/pharmacy")).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync("/api/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PutAsJsonAsync("/api/pharmacy",
            new { name = "Otra", address = (string?)null, phone = (string?)null, isVatResponsible = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync("/api/auth/change-password",
            new { currentPassword = "x", newPassword = "Nueva2026x" })).StatusCode);
    }

    [Fact]
    public async Task ADemoSession_EndsByMidnight_SoTheNextDayGoesThroughTheReset()
    {
        await using var host = DemoHost();
        var (_, _, response) = await EnterAsync(host, "StockKeeper");

        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("farmacia_refresh="));
        var expires = DateTimeOffset.Parse(cookie.Split(';').Single(p => p.Trim().StartsWith("expires=", StringComparison.OrdinalIgnoreCase)).Split('=')[1]);
        var colombiaNow = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-5));
        var nextMidnight = new DateTimeOffset(colombiaNow.Date.AddDays(1), colombiaNow.Offset);
        Assert.True(expires <= nextMidnight, $"The demo's refresh cookie lasts until {expires:O}, after {nextMidnight:O}.");
    }

    [Fact]
    public async Task OnlyTheDemoRoles_CanBeEntered()
    {
        await using var host = DemoHost();
        var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/auth/demo", new { role = "PlatformAdmin" })).StatusCode);
    }

    [Fact]
    public async Task TheDemoLogin_IsLimitedPerAddress()
    {
        // A host of its own: the limiter's count is per host, and the other tests must not run into it.
        await using var host = DemoHost();
        var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 21; i++)
            statuses.Add((await client.PostAsJsonAsync("/api/auth/demo", new { role = "Cashier" })).StatusCode);

        Assert.Equal(20, statuses.Count(s => s == HttpStatusCode.OK));
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[^1]);
    }

    private async Task<bool> CustomerExistsAsync(Guid pharmacyId, string name)
    {
        await using var scope = api.CreateSeedingScope();
        return await scope.ServiceProvider.GetRequiredService<FarmaciaDbContext>().Customers
            .AnyAsync(c => c.PharmacyId == pharmacyId && c.FullName == name);
    }

    private async Task<long> LastTicketNumberAsync(Guid pharmacyId)
    {
        await using var scope = api.CreateSeedingScope();
        return await scope.ServiceProvider.GetRequiredService<FarmaciaDbContext>().Sales
            .Where(s => s.PharmacyId == pharmacyId).MaxAsync(s => s.Number);
    }

    private async Task<long> FirstTicketNumberAsync(Guid pharmacyId)
    {
        await using var scope = api.CreateSeedingScope();
        return await scope.ServiceProvider.GetRequiredService<FarmaciaDbContext>().Sales
            .Where(s => s.PharmacyId == pharmacyId).MinAsync(s => s.Number);
    }
}
