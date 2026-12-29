using System.Data.Common;
using System.Globalization;

using Bplaboral.Domain.Tenancy;

namespace Bplaboral.Infrastructure.Persistence;

/// <summary>
/// Sets the PostgreSQL session settings consumed by the tenant RLS policies. The values come from
/// the server-resolved tenant context, never from a request field. Every connection open reapplies
/// them so a pooled connection cannot inherit another request's tenant.
/// </summary>
internal static class TenantRlsSession
{
    public static void Apply(
        DbConnection connection,
        bool isPlatformAdmin,
        bool isAuthenticated,
        long tenantId,
        TenantKind? tenantKind,
        bool identityLookup)
    {
        using DbCommand command = CreateCommand(
            connection,
            isPlatformAdmin,
            isAuthenticated,
            tenantId,
            tenantKind,
            identityLookup);
        command.ExecuteNonQuery();
    }

    public static async Task ApplyAsync(
        DbConnection connection,
        bool isPlatformAdmin,
        bool isAuthenticated,
        long tenantId,
        TenantKind? tenantKind,
        bool identityLookup,
        CancellationToken cancellationToken)
    {
        await using DbCommand command = CreateCommand(
            connection,
            isPlatformAdmin,
            isAuthenticated,
            tenantId,
            tenantKind,
            identityLookup);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static DbCommand CreateCommand(
        DbConnection connection,
        bool isPlatformAdmin,
        bool isAuthenticated,
        long tenantId,
        TenantKind? tenantKind,
        bool identityLookup)
    {
        DbCommand command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT set_config('app.tenant_id', @tenant_id, false),
                   set_config('app.is_platform_admin', @is_platform_admin, false),
                   set_config('app.is_authenticated', @is_authenticated, false),
                   set_config('app.tenant_kind', @tenant_kind, false),
                   set_config('app.identity_lookup', @identity_lookup, false)
            """;

        Add(command, "tenant_id", tenantId > 0
            ? tenantId.ToString(CultureInfo.InvariantCulture)
            : string.Empty);
        Add(command, "is_platform_admin", Bool(isPlatformAdmin));
        Add(command, "is_authenticated", Bool(isAuthenticated));
        Add(command, "tenant_kind", tenantKind?.ToString() ?? string.Empty);
        Add(command, "identity_lookup", Bool(identityLookup));
        return command;
    }

    private static void Add(DbCommand command, string name, string value)
    {
        DbParameter parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private static string Bool(bool value) => value ? "true" : "false";
}