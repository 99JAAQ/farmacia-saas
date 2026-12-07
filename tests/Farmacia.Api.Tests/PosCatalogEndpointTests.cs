using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Farmacia.Application.Authorization;

namespace Farmacia.Api.Tests;

[Collection(ApiCollection.Name)]
public class PosCatalogEndpointTests(ApiFactory api)
{
    [Fact]
    public async Task ThePos_GetsEverythingItCanSell_ToKeepWithoutInternet()
    {
        var pharmacyId = await api.CreatePharmacyAsync();
        var (sold, _) = await api.SeedProductWithStockAsync(pharmacyId, tablets: 30);
        var (discontinued, _) = await api.SeedProductWithStockAsync(pharmacyId, tablets: 30);
        var owner = await api.LoggedInClientAsync(pharmacyId, Roles.Owner);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsync($"/api/products/{discontinued}/deactivate", null)).StatusCode);
        var (foreign, _) = await api.SeedProductWithStockAsync(await api.CreatePharmacyAsync(), tablets: 30);
        var cashier = await api.LoggedInClientAsync(pharmacyId, Roles.Cashier);

        var catalog = (await cashier.GetFromJsonAsync<JsonElement>("/api/products/pos-catalog")).EnumerateArray().ToList();

        var ids = catalog.Select(p => p.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(sold, ids);
        Assert.DoesNotContain(discontinued, ids); // never offered for sale
        Assert.DoesNotContain(foreign, ids);
        var product = catalog.Single(p => p.GetProperty("id").GetGuid() == sold);
        Assert.Equal(12_000m, product.GetProperty("saleUnits")[0].GetProperty("price").GetDecimal());
        Assert.DoesNotContain("cost", product.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OnlyCashOperators_DownloadIt()
    {
        var keeper = await api.LoggedInClientAsync(await api.CreatePharmacyAsync(), Roles.StockKeeper);

        Assert.Equal(HttpStatusCode.Forbidden, (await keeper.GetAsync("/api/products/pos-catalog")).StatusCode);
    }
}
