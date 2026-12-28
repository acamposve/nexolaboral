using Npgsql;
using NpgsqlTypes;

using NexoLaboral.Platform.Api.Domain;

namespace NexoLaboral.Platform.Api.Infrastructure;

/// <summary>
/// Loads the facts needed by the evaluator. The tenant is supplied by the verified service token;
/// the transaction sets the local tenant GUC so that tenant-scoped control-plane tables protected
/// by RLS fail closed if the context is absent.
/// </summary>
public sealed class PostgresEntitlementStore
{
    private readonly PlatformDatabases databases;

    public PostgresEntitlementStore(PlatformDatabases databases)
    {
        this.databases = databases;
    }

    public async Task<EvaluationLoadResult> LoadAsync(
        Guid tenantId,
        string appKey,
        IReadOnlyList<string> capabilities,
        CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection =
            await this.databases.Reader.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction =
            await connection.BeginTransactionAsync(cancellationToken);

        await using (NpgsqlCommand setTenant = new(
            "SELECT set_config('app.tenant_id', @tenant_id, true)",
            connection,
            transaction))
        {
            setTenant.Parameters.Add(new NpgsqlParameter("tenant_id", NpgsqlDbType.Text)
            {
                Value = tenantId.ToString(),
            });
            await setTenant.ExecuteNonQueryAsync(cancellationToken);
        }

        TenantContext? tenant = await LoadTenantAsync(
            connection,
            transaction,
            tenantId,
            cancellationToken);

        if (tenant is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new EvaluationLoadResult(
                EvaluationLoadStatus.TenantNotFound,
                null,
                Array.Empty<CapabilityFacts>());
        }

        bool appIsMapped = await AppIsMappedAsync(
            connection,
            transaction,
            tenantId,
            appKey,
            cancellationToken);

        if (!appIsMapped)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new EvaluationLoadResult(
                EvaluationLoadStatus.AppNotMapped,
                tenant,
                Array.Empty<CapabilityFacts>());
        }

        IReadOnlyList<CapabilityFacts> facts = await LoadFactsAsync(
            connection,
            transaction,
            tenantId,
            appKey,
            tenant.PlanCode,
            capabilities,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return new EvaluationLoadResult(EvaluationLoadStatus.Loaded, tenant, facts);
    }

    private static async Task<TenantContext?> LoadTenantAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(
            """
            SELECT status, plan_code
            FROM platform.tenants
            WHERE id = @tenant_id
            """,
            connection,
            transaction)
        {
            CommandTimeout = 5,
        };

        command.Parameters.Add(new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid)
        {
            Value = tenantId,
        });

        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        string status = reader.GetString(0);
        string? planCode = reader.IsDBNull(1) ? null : reader.GetString(1);
        return new TenantContext(tenantId, status, planCode);
    }

    private static async Task<bool> AppIsMappedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenantId,
        string appKey,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(
            """
            SELECT 1
            FROM platform.tenant_apps ta
            JOIN platform.apps a ON a.id = ta.app_id
            WHERE ta.tenant_id = @tenant_id
              AND a.key = @app_key
              AND ta.status = 'active'
              AND a.status = 'active'
            LIMIT 1
            """,
            connection,
            transaction)
        {
            CommandTimeout = 5,
        };

        command.Parameters.Add(new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid)
        {
            Value = tenantId,
        });
        command.Parameters.Add(new NpgsqlParameter("app_key", NpgsqlDbType.Text)
        {
            Value = appKey,
        });

        return await command.ExecuteScalarAsync(cancellationToken) is not null;
    }

    private static async Task<IReadOnlyList<CapabilityFacts>> LoadFactsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenantId,
        string appKey,
        string? planCode,
        IReadOnlyList<string> capabilities,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(
            """
            WITH requested AS (
                SELECT DISTINCT unnest(@capabilities) AS capability_key
            )
            SELECT r.capability_key,
                   fd.key IS NOT NULL AS feature_defined,
                   COALESCE(fd.default_enabled, false) AS default_enabled,
                   pe.capability_key IS NOT NULL AS plan_entitled,
                   te.status AS tenant_entitlement_status,
                   te.effective_from AS tenant_entitlement_effective_from,
                   te.expires_at AS tenant_entitlement_expires_at,
                   tf.enabled AS tenant_flag_enabled,
                   tf.effective_from AS tenant_flag_effective_from,
                   tf.expires_at AS tenant_flag_expires_at,
                   EXISTS (
                       SELECT 1
                       FROM platform.global_kill_switches k
                       WHERE k.enabled
                         AND (
                             k.key = '*'
                             OR k.key = r.capability_key
                             OR (owner_app.key IS NOT NULL AND k.key = owner_app.key)
                         )
                   ) AS kill_switch_active,
                   (owner_fd.key IS NOT NULL AND fd.key IS NULL) AS feature_app_mismatch
            FROM requested r
            LEFT JOIN platform.feature_definitions owner_fd
                ON owner_fd.key = r.capability_key
            LEFT JOIN platform.apps owner_app
                ON owner_app.id = owner_fd.app_id
            LEFT JOIN platform.feature_definitions fd
                ON fd.key = r.capability_key
               AND fd.app_id = owner_app.id
               AND owner_app.key = @app_key
            LEFT JOIN platform.plan_entitlements pe
                ON pe.plan_code = @plan_code
               AND pe.capability_key = r.capability_key
            LEFT JOIN platform.tenant_entitlements te
                ON te.tenant_id = @tenant_id
               AND te.capability_key = r.capability_key
            LEFT JOIN platform.tenant_feature_flags tf
                ON tf.tenant_id = @tenant_id
               AND tf.feature_key = r.capability_key
            ORDER BY r.capability_key
            """,
            connection,
            transaction)
        {
            CommandTimeout = 5,
        };

        command.Parameters.Add(new NpgsqlParameter("capabilities", NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = capabilities.ToArray(),
        });
        command.Parameters.Add(new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid)
        {
            Value = tenantId,
        });
        command.Parameters.Add(new NpgsqlParameter("app_key", NpgsqlDbType.Text)
        {
            Value = appKey,
        });
        command.Parameters.Add(new NpgsqlParameter("plan_code", NpgsqlDbType.Text)
        {
            Value = (object?)planCode ?? DBNull.Value,
        });

        List<CapabilityFacts> facts = [];
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            facts.Add(new CapabilityFacts(
                CapabilityKey: reader.GetString(0),
                FeatureDefined: reader.GetBoolean(1),
                DefaultEnabled: reader.GetBoolean(2),
                PlanEntitled: reader.GetBoolean(3),
                TenantEntitlementStatus: reader.IsDBNull(4) ? null : reader.GetString(4),
                TenantEntitlementEffectiveFrom: ReadTimestamp(reader, 5),
                TenantEntitlementExpiresAt: ReadTimestamp(reader, 6),
                TenantFeatureFlagEnabled: reader.IsDBNull(7) ? null : reader.GetBoolean(7),
                TenantFeatureFlagEffectiveFrom: ReadTimestamp(reader, 8),
                TenantFeatureFlagExpiresAt: ReadTimestamp(reader, 9),
                KillSwitchActive: reader.GetBoolean(10),
                FeatureAppMismatch: reader.GetBoolean(11)));
        }

        return facts;
    }

    private static DateTimeOffset? ReadTimestamp(NpgsqlDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        DateTime value = reader.GetDateTime(ordinal);
        return new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
