using System.Net;
using System.Net.Http.Json;

using NexoLaboral.Platform.Api.Contracts;

using Xunit;

namespace NexoLaboral.Platform.Api.IntegrationTests;

[Collection(IntegrationCollection.Name)]
[Trait("Category", "Integration")]
public sealed class CatalogIntegrationTests
{
    private readonly PlatformApiFixture fixture;

    public CatalogIntegrationTests(PlatformApiFixture fixture)
    {
        this.fixture = fixture;
    }

    [SkippableFact]
    public async Task Countries_endpoint_returns_the_seeded_reference_set()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        using HttpClient client = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.admin"));

        using HttpResponseMessage response = await client.GetAsync("/v1/catalogs/countries");
        response.EnsureSuccessStatusCode();

        List<CountryDto>? countries = await response.Content.ReadFromJsonAsync<List<CountryDto>>();
        Assert.NotNull(countries);
        Assert.Contains(countries, country => country.Code == "VE" && country.Name == "Venezuela");
        Assert.Contains(countries, country => country.Code == "US");
    }

    [SkippableFact]
    public async Task States_and_municipalities_follow_the_seeded_hierarchy()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        using HttpClient client = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.admin"));

        CountryDto venezuela = await GetCountryAsync(client, "VE");
        List<StateDto>? states = await client.GetFromJsonAsync<List<StateDto>>(
            $"/v1/catalogs/countries/{venezuela.Id}/states");
        Assert.NotNull(states);
        Assert.Contains(states, state => state.Name == "Distrito Capital");
        Assert.Contains(states, state => state.Name == "Miranda");
        Assert.Contains(states, state => state.Name == "Carabobo");

        StateDto miranda = Assert.Single(states, state => state.Name == "Miranda");
        List<MunicipalityDto>? municipalities = await client.GetFromJsonAsync<List<MunicipalityDto>>(
            $"/v1/catalogs/states/{miranda.Id}/municipalities");
        Assert.NotNull(municipalities);
        Assert.Equal(21, municipalities.Count);
        Assert.Contains(municipalities, municipality => municipality.Name == "Baruta");
        Assert.Contains(municipalities, municipality => municipality.Name == "Chacao");
        Assert.Contains(municipalities, municipality => municipality.Name == "Sucre");
    }

    [SkippableFact]
    public async Task Currencies_endpoint_returns_seeded_iso_codes()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        using HttpClient client = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.admin"));

        List<CurrencyDto>? currencies = await client.GetFromJsonAsync<List<CurrencyDto>>(
            "/v1/catalogs/currencies");
        Assert.NotNull(currencies);
        Assert.Contains(currencies, currency => currency.Code == "VES");
        Assert.Contains(currencies, currency => currency.Code == "USD");
        Assert.Contains(currencies, currency => currency.Code == "EUR");
    }

    [SkippableFact]
    public async Task Unknown_parent_returns_404()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        using HttpClient client = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.admin"));

        using HttpResponseMessage response = await client.GetAsync(
            $"/v1/catalogs/countries/{Guid.NewGuid()}/states");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [SkippableFact]
    public async Task Catalog_reads_require_authentication()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        using HttpClient anonymous = this.fixture.CreateAnonymousClient();
        using HttpResponseMessage noToken = await anonymous.GetAsync("/v1/catalogs/countries");
        Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);

        using HttpClient invalid = this.fixture.CreateClient("not-a-valid-token");
        using HttpResponseMessage invalidToken = await invalid.GetAsync("/v1/catalogs/countries");
        Assert.Equal(HttpStatusCode.Unauthorized, invalidToken.StatusCode);
    }

    [SkippableFact]
    public async Task Catalog_reads_accept_the_app_service_token()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        using HttpClient client = this.fixture.CreateClient(this.fixture.CreateServiceToken());

        using HttpResponseMessage response = await client.GetAsync("/v1/catalogs/currencies");

        response.EnsureSuccessStatusCode();
    }

    private static async Task<CountryDto> GetCountryAsync(HttpClient client, string code)
    {
        List<CountryDto>? countries = await client.GetFromJsonAsync<List<CountryDto>>(
            "/v1/catalogs/countries");
        Assert.NotNull(countries);
        return Assert.Single(countries, country => country.Code == code);
    }
}
