using Npgsql;
using NpgsqlTypes;

using NexoLaboral.Platform.Api.Contracts;

namespace NexoLaboral.Platform.Api.Infrastructure;

/// <summary>
/// Read-only access to the platform reference catalogs. It always uses the reader connection so
/// the catalog API cannot mutate reference data even if a caller holds a broader token.
/// </summary>
public sealed class PlatformCatalogStore
{
    private readonly PlatformDatabases databases;

    public PlatformCatalogStore(PlatformDatabases databases)
    {
        this.databases = databases;
    }

    public async Task<IReadOnlyList<CountryDto>> ListCountriesAsync(CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection =
            await this.databases.Reader.OpenConnectionAsync(cancellationToken);

        await using NpgsqlCommand command = new(
            """
            SELECT id, code, name, is_active
            FROM platform.countries
            ORDER BY name
            """,
            connection)
        {
            CommandTimeout = 5,
        };

        List<CountryDto> countries = [];
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            countries.Add(new CountryDto(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetBoolean(3)));
        }

        return countries;
    }

    public async Task<IReadOnlyList<StateDto>?> ListStatesAsync(
        Guid countryId,
        CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection =
            await this.databases.Reader.OpenConnectionAsync(cancellationToken);

        if (!await ExistsAsync(
            connection,
            "SELECT 1 FROM platform.countries WHERE id = @id",
            countryId,
            cancellationToken))
        {
            return null;
        }

        await using NpgsqlCommand command = new(
            """
            SELECT id, country_id, code, name, is_active
            FROM platform.states
            WHERE country_id = @country_id
            ORDER BY name
            """,
            connection)
        {
            CommandTimeout = 5,
        };
        command.Parameters.Add(new NpgsqlParameter("country_id", NpgsqlDbType.Uuid)
        {
            Value = countryId,
        });

        List<StateDto> states = [];
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            states.Add(new StateDto(
                reader.GetGuid(0),
                reader.GetGuid(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.GetString(3),
                reader.GetBoolean(4)));
        }

        return states;
    }

    public async Task<IReadOnlyList<MunicipalityDto>?> ListMunicipalitiesAsync(
        Guid stateId,
        CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection =
            await this.databases.Reader.OpenConnectionAsync(cancellationToken);

        if (!await ExistsAsync(
            connection,
            "SELECT 1 FROM platform.states WHERE id = @id",
            stateId,
            cancellationToken))
        {
            return null;
        }

        await using NpgsqlCommand command = new(
            """
            SELECT id, state_id, name, is_active
            FROM platform.municipalities
            WHERE state_id = @state_id
            ORDER BY name
            """,
            connection)
        {
            CommandTimeout = 5,
        };
        command.Parameters.Add(new NpgsqlParameter("state_id", NpgsqlDbType.Uuid)
        {
            Value = stateId,
        });

        List<MunicipalityDto> municipalities = [];
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            municipalities.Add(new MunicipalityDto(
                reader.GetGuid(0),
                reader.GetGuid(1),
                reader.GetString(2),
                reader.GetBoolean(3)));
        }

        return municipalities;
    }

    public async Task<IReadOnlyList<CurrencyDto>> ListCurrenciesAsync(CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection =
            await this.databases.Reader.OpenConnectionAsync(cancellationToken);

        await using NpgsqlCommand command = new(
            """
            SELECT code, numeric_code, name, minor_units, is_active
            FROM platform.currencies
            ORDER BY code
            """,
            connection)
        {
            CommandTimeout = 5,
        };

        List<CurrencyDto> currencies = [];
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            currencies.Add(new CurrencyDto(
                reader.GetString(0),
                reader.IsDBNull(1) ? null : reader.GetString(1),
                reader.GetString(2),
                reader.GetInt16(3),
                reader.GetBoolean(4)));
        }

        return currencies;
    }

    private static async Task<bool> ExistsAsync(
        NpgsqlConnection connection,
        string sql,
        Guid id,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(sql, connection)
        {
            CommandTimeout = 5,
        };
        command.Parameters.Add(new NpgsqlParameter("id", NpgsqlDbType.Uuid)
        {
            Value = id,
        });

        return await command.ExecuteScalarAsync(cancellationToken) is not null;
    }
}
