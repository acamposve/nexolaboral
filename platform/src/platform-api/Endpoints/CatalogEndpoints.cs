using NexoLaboral.Platform.Api.Contracts;
using NexoLaboral.Platform.Api.Infrastructure;

namespace NexoLaboral.Platform.Api.Endpoints;

public static class CatalogEndpoints
{
    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/v1/catalogs/countries", ListCountriesAsync)
            .RequireAuthorization()
            .WithName("ListCatalogCountries")
            .WithTags("Catalogs");

        endpoints.MapGet("/v1/catalogs/countries/{countryId:guid}/states", ListStatesAsync)
            .RequireAuthorization()
            .WithName("ListCatalogStates")
            .WithTags("Catalogs");

        endpoints.MapGet("/v1/catalogs/states/{stateId:guid}/municipalities", ListMunicipalitiesAsync)
            .RequireAuthorization()
            .WithName("ListCatalogMunicipalities")
            .WithTags("Catalogs");

        endpoints.MapGet("/v1/catalogs/currencies", ListCurrenciesAsync)
            .RequireAuthorization()
            .WithName("ListCatalogCurrencies")
            .WithTags("Catalogs");

        return endpoints;
    }

    private static async Task<IResult> ListCountriesAsync(
        PlatformCatalogStore store,
        ILogger<PlatformCatalogStore> logger,
        CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<CountryDto> countries = await store.ListCountriesAsync(cancellationToken);
            return Results.Ok(countries);
        }
        catch (Exception exception) when (DatabaseFailures.IsTransient(exception))
        {
            return DatabaseFailure(logger, exception);
        }
        catch (Exception exception) when (DatabaseFailures.IsNonTransient(exception))
        {
            return NonTransientDatabaseFailure(logger, exception);
        }
    }

    private static async Task<IResult> ListStatesAsync(
        Guid countryId,
        PlatformCatalogStore store,
        ILogger<PlatformCatalogStore> logger,
        CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<StateDto>? states = await store.ListStatesAsync(countryId, cancellationToken);
            return states is null
                ? ApiProblems.Create(
                    StatusCodes.Status404NotFound,
                    "Not found",
                    "The country does not exist in the reference catalog.",
                    "catalog_country_not_found")
                : Results.Ok(states);
        }
        catch (Exception exception) when (DatabaseFailures.IsTransient(exception))
        {
            return DatabaseFailure(logger, exception);
        }
        catch (Exception exception) when (DatabaseFailures.IsNonTransient(exception))
        {
            return NonTransientDatabaseFailure(logger, exception);
        }
    }

    private static async Task<IResult> ListMunicipalitiesAsync(
        Guid stateId,
        PlatformCatalogStore store,
        ILogger<PlatformCatalogStore> logger,
        CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<MunicipalityDto>? municipalities =
                await store.ListMunicipalitiesAsync(stateId, cancellationToken);
            return municipalities is null
                ? ApiProblems.Create(
                    StatusCodes.Status404NotFound,
                    "Not found",
                    "The state does not exist in the reference catalog.",
                    "catalog_state_not_found")
                : Results.Ok(municipalities);
        }
        catch (Exception exception) when (DatabaseFailures.IsTransient(exception))
        {
            return DatabaseFailure(logger, exception);
        }
        catch (Exception exception) when (DatabaseFailures.IsNonTransient(exception))
        {
            return NonTransientDatabaseFailure(logger, exception);
        }
    }

    private static async Task<IResult> ListCurrenciesAsync(
        PlatformCatalogStore store,
        ILogger<PlatformCatalogStore> logger,
        CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<CurrencyDto> currencies = await store.ListCurrenciesAsync(cancellationToken);
            return Results.Ok(currencies);
        }
        catch (Exception exception) when (DatabaseFailures.IsTransient(exception))
        {
            return DatabaseFailure(logger, exception);
        }
        catch (Exception exception) when (DatabaseFailures.IsNonTransient(exception))
        {
            return NonTransientDatabaseFailure(logger, exception);
        }
    }

    private static IResult DatabaseFailure(ILogger logger, Exception exception)
    {
        logger.LogError(
            "Transient reference catalog read failure: {ExceptionType}",
            exception.GetType().Name);

        return ApiProblems.Create(
            StatusCodes.Status503ServiceUnavailable,
            "Service unavailable",
            "The reference catalog is temporarily unavailable.",
            "database_unavailable");
    }

    private static IResult NonTransientDatabaseFailure(ILogger logger, Exception exception)
    {
        logger.LogError(
            "Non-transient reference catalog read failure: {ExceptionType} SQLSTATE {SqlState}",
            exception.GetType().Name,
            DatabaseFailures.SqlState(exception));

        return ApiProblems.Create(
            StatusCodes.Status500InternalServerError,
            "Internal server error",
            "The request could not be processed.",
            "internal_error");
    }
}
