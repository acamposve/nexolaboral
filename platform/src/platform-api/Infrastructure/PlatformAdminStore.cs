using System.Text.Json;
using System.Text.RegularExpressions;

using Npgsql;
using NpgsqlTypes;

using NexoLaboral.Platform.Api.Contracts;
using NexoLaboral.Platform.Api.Domain;

namespace NexoLaboral.Platform.Api.Infrastructure;

/// <summary>
/// Administrative control-plane operations. Every mutation and its audit row run in the same
/// transaction on the platform_admin connection. Reads used by the admin UI also use that role,
/// because the admin view is intentionally cross-tenant.
/// </summary>
public sealed class PlatformAdminStore
{
    private static readonly Regex PlanCodePattern = new("^[a-z][a-z0-9_-]*$", RegexOptions.Compiled);
    private static readonly Regex FeatureKeyPattern = new("^[a-z][a-z0-9_.-]*$", RegexOptions.Compiled);
    private static readonly Regex KillSwitchKeyPattern = new(@"^(\*|[a-z][a-z0-9_.-]*)$", RegexOptions.Compiled);

    private static readonly HashSet<string> PlanStatuses = ["active", "retired"];
    private static readonly HashSet<string> TenantStatuses = ["pending", "active", "suspended", "closing", "closed"];
    private static readonly HashSet<string> TenantAppStatuses = ["active", "suspended", "retired"];
    private static readonly HashSet<string> TenantEntitlementStatuses = ["active", "suspended", "revoked"];

    private static readonly JsonSerializerOptions IdempotencyJsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan IdempotencyTtl = TimeSpan.FromHours(24);

    private readonly PlatformDatabases databases;
    private readonly PlatformAuditWriter auditWriter;
    private readonly EntitlementEvaluator evaluator;
    private readonly TimeProvider timeProvider;

    public PlatformAdminStore(
        PlatformDatabases databases,
        PlatformAuditWriter auditWriter,
        EntitlementEvaluator evaluator,
        TimeProvider timeProvider)
    {
        this.databases = databases;
        this.auditWriter = auditWriter;
        this.evaluator = evaluator;
        this.timeProvider = timeProvider;
    }

    public async Task<IReadOnlyList<AdminTenantDto>> ListTenantsAsync(CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection =
            await this.databases.Admin.OpenConnectionAsync(cancellationToken);

        List<AdminTenantDto> tenants = [];
        await using (NpgsqlCommand command = new(
            """
            SELECT id, name, status, plan_code, created_at, updated_at
            FROM platform.tenants
            ORDER BY name
            """,
            connection)
        {
            CommandTimeout = 5,
        })
        {
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                tenants.Add(new AdminTenantDto(
                    Id: reader.GetGuid(0),
                    Name: reader.GetString(1),
                    Status: reader.GetString(2),
                    PlanCode: reader.IsDBNull(3) ? null : reader.GetString(3),
                    CreatedAt: reader.GetUtcTimestamp(4),
                    UpdatedAt: reader.GetUtcTimestamp(5),
                    Apps: Array.Empty<AdminTenantAppDto>()));
            }
        }

        Dictionary<Guid, List<AdminTenantAppDto>> mappings = [];
        await using (NpgsqlCommand command = new(
            """
            SELECT ta.tenant_id, ta.app_id, a.key, a.name, ta.external_tenant_ref,
                   ta.status, ta.created_at, ta.updated_at
            FROM platform.tenant_apps ta
            JOIN platform.apps a ON a.id = ta.app_id
            ORDER BY ta.tenant_id, a.key
            """,
            connection)
        {
            CommandTimeout = 5,
        })
        {
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                Guid tenantId = reader.GetGuid(0);
                if (!mappings.TryGetValue(tenantId, out List<AdminTenantAppDto>? list))
                {
                    list = [];
                    mappings[tenantId] = list;
                }

                list.Add(ReadTenantApp(reader, 1));
            }
        }

        return tenants
            .Select(tenant => tenant with
            {
                Apps = mappings.TryGetValue(tenant.Id, out List<AdminTenantAppDto>? apps)
                    ? apps
                    : Array.Empty<AdminTenantAppDto>(),
            })
            .ToArray();
    }

    public async Task<IReadOnlyList<AdminAppDto>> ListAppsAsync(CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection =
            await this.databases.Admin.OpenConnectionAsync(cancellationToken);

        await using NpgsqlCommand command = new(
            """
            SELECT id, key, name, status
            FROM platform.apps
            ORDER BY key
            """,
            connection)
        {
            CommandTimeout = 5,
        };

        List<AdminAppDto> apps = [];
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            apps.Add(new AdminAppDto(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3)));
        }

        return apps;
    }

    public async Task<IReadOnlyList<AdminKillSwitchDto>> ListKillSwitchesAsync(CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection =
            await this.databases.Admin.OpenConnectionAsync(cancellationToken);

        await using NpgsqlCommand command = new(
            """
            SELECT key, enabled, reason, updated_at
            FROM platform.global_kill_switches
            ORDER BY key
            """,
            connection)
        {
            CommandTimeout = 5,
        };

        List<AdminKillSwitchDto> switches = [];
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            switches.Add(new AdminKillSwitchDto(
                reader.GetString(0),
                reader.GetBoolean(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.GetUtcTimestamp(3)));
        }

        return switches;
    }

    public async Task<AdminTenantFeaturesResponse> ListTenantFeaturesAsync(
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection =
            await this.databases.Admin.OpenConnectionAsync(cancellationToken);

        AdminTenantDto tenant = await ReadTenantAsync(
            connection,
            transaction: null,
            tenantId,
            cancellationToken);

        List<TenantFeatureRow> rows = [];
        await using (NpgsqlCommand command = new(
            """
            SELECT fd.key,
                   fd.name,
                   a.key,
                   a.name,
                   fd.default_enabled,
                   pe.capability_key IS NOT NULL,
                   te.status,
                   te.effective_from,
                   te.expires_at,
                   tf.enabled,
                   tf.effective_from,
                   tf.expires_at,
                   COALESCE(
                       (
                           SELECT array_agg(k.key ORDER BY k.key)
                           FROM platform.global_kill_switches k
                           WHERE k.enabled
                             AND k.key IN ('*', a.key, fd.key)
                       ),
                       ARRAY[]::text[]
                   )
            FROM platform.tenant_apps ta
            JOIN platform.apps a ON a.id = ta.app_id
            JOIN platform.feature_definitions fd ON fd.app_id = a.id
            LEFT JOIN platform.plan_entitlements pe
                ON pe.plan_code = @plan_code
               AND pe.capability_key = fd.key
            LEFT JOIN platform.tenant_entitlements te
                ON te.tenant_id = @tenant_id
               AND te.capability_key = fd.key
            LEFT JOIN platform.tenant_feature_flags tf
                ON tf.tenant_id = @tenant_id
               AND tf.feature_key = fd.key
            WHERE ta.tenant_id = @tenant_id
              AND ta.status = 'active'
            ORDER BY a.key, fd.key
            """,
            connection)
        {
            CommandTimeout = 5,
        })
        {
            command.Parameters.Add(new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid)
            {
                Value = tenantId,
            });
            command.Parameters.Add(new NpgsqlParameter("plan_code", NpgsqlDbType.Text)
            {
                Value = (object?)tenant.PlanCode ?? DBNull.Value,
            });

            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                string featureKey = reader.GetString(0);
                string featureName = reader.GetString(1);
                string appKey = reader.GetString(2);
                string appName = reader.GetString(3);
                bool defaultEnabled = reader.GetBoolean(4);
                bool planEntitled = reader.GetBoolean(5);
                string? entitlementStatus = reader.IsDBNull(6) ? null : reader.GetString(6);
                DateTimeOffset? entitlementFrom = reader.GetUtcTimestampOrNull(7);
                DateTimeOffset? entitlementExpires = reader.GetUtcTimestampOrNull(8);
                bool? flagEnabled = reader.IsDBNull(9) ? null : reader.GetBoolean(9);
                DateTimeOffset? flagFrom = reader.GetUtcTimestampOrNull(10);
                DateTimeOffset? flagExpires = reader.GetUtcTimestampOrNull(11);
                string[] killSwitchKeys = reader.GetFieldValue<string[]>(12);

                rows.Add(new TenantFeatureRow(
                    featureKey,
                    featureName,
                    appKey,
                    appName,
                    new CapabilityFacts(
                        CapabilityKey: featureKey,
                        FeatureDefined: true,
                        DefaultEnabled: defaultEnabled,
                        PlanEntitled: planEntitled,
                        TenantEntitlementStatus: entitlementStatus,
                        TenantEntitlementEffectiveFrom: entitlementFrom,
                        TenantEntitlementExpiresAt: entitlementExpires,
                        TenantFeatureFlagEnabled: flagEnabled,
                        TenantFeatureFlagEffectiveFrom: flagFrom,
                        TenantFeatureFlagExpiresAt: flagExpires,
                        KillSwitchActive: killSwitchKeys.Length > 0),
                    killSwitchKeys));
            }
        }

        DateTimeOffset now = this.timeProvider.GetUtcNow();
        IReadOnlyList<EntitlementDecision> decisions = this.evaluator.Evaluate(
            new TenantContext(tenant.Id, tenant.Status, tenant.PlanCode),
            rows.Select(row => row.Facts).ToArray(),
            rows.Select(row => row.FeatureKey).ToArray(),
            now);
        Dictionary<string, EntitlementDecision> decisionsByKey = decisions
            .ToDictionary(decision => decision.CapabilityKey, StringComparer.Ordinal);

        List<AdminTenantFeatureDto> features = [];
        foreach (TenantFeatureRow row in rows)
        {
            EntitlementDecision decision = decisionsByKey[row.FeatureKey];
            features.Add(new AdminTenantFeatureDto(
                FeatureKey: row.FeatureKey,
                FeatureName: row.FeatureName,
                AppKey: row.AppKey,
                AppName: row.AppName,
                DefaultEnabled: row.Facts.DefaultEnabled,
                PlanEntitled: row.Facts.PlanEntitled,
                TenantEntitlementStatus: row.Facts.TenantEntitlementStatus,
                TenantEntitlementEffectiveFrom: row.Facts.TenantEntitlementEffectiveFrom,
                TenantEntitlementExpiresAt: row.Facts.TenantEntitlementExpiresAt,
                TenantFlagEnabled: row.Facts.TenantFeatureFlagEnabled,
                TenantFlagEffectiveFrom: row.Facts.TenantFeatureFlagEffectiveFrom,
                TenantFlagExpiresAt: row.Facts.TenantFeatureFlagExpiresAt,
                KillSwitchKeys: row.KillSwitchKeys,
                KillSwitchActive: row.Facts.KillSwitchActive,
                Allowed: decision.Allowed,
                Reason: decision.Reason,
                Source: SourceFor(decision.Reason)));
        }

        return new AdminTenantFeaturesResponse(
            tenant.Id,
            tenant.Name,
            tenant.Status,
            tenant.PlanCode,
            features);
    }

    public async Task<AdminWriteResult<AdminTenantDto>> CreateTenantAsync(
        CreateTenantRequest request,
        IdempotencyContext idempotency,
        CancellationToken cancellationToken)
    {
        string name = RequireText(request.Name, "name", 200, "tenant_name_invalid");
        string status = OptionalStatus(request.Status, "status", TenantStatuses, "pending", "tenant_status_invalid");
        string? planCode = OptionalPlanCode(request.PlanCode);

        string actorSubject = idempotency.ActorSubject;
        string correlationId = idempotency.CorrelationId;

        return await this.ExecuteIdempotentAsync(idempotency, StatusCodes.Status201Created, async (connection, transaction) =>
        {
            if (planCode is not null)
            {
                await EnsurePlanExistsAsync(connection, transaction, planCode, cancellationToken);
            }

            Guid id;
            await using (NpgsqlCommand command = new(
                """
                INSERT INTO platform.tenants (name, status, plan_code)
                VALUES (@name, @status, @plan_code)
                RETURNING id
                """,
                connection,
                transaction)
            {
                CommandTimeout = 5,
            })
            {
                command.Parameters.Add(new NpgsqlParameter("name", NpgsqlDbType.Text) { Value = name });
                command.Parameters.Add(new NpgsqlParameter("status", NpgsqlDbType.Text) { Value = status });
                command.Parameters.Add(new NpgsqlParameter("plan_code", NpgsqlDbType.Text)
                {
                    Value = (object?)planCode ?? DBNull.Value,
                });
                id = (Guid)(await command.ExecuteScalarAsync(cancellationToken)
                    ?? throw new InvalidOperationException("Tenant insert returned no id."));
            }

            AdminTenantDto tenant = await ReadTenantAsync(connection, transaction, id, cancellationToken);
            await this.auditWriter.WriteAsync(
                connection,
                transaction,
                new PlatformAuditChange(
                    TenantId: id,
                    AppId: null,
                    CapabilityKey: null,
                    ChangeType: "tenant.created",
                    ActorSubject: actorSubject,
                    BeforeState: null,
                    AfterState: tenant,
                    Reason: null,
                    CorrelationId: correlationId),
                cancellationToken);

            return tenant;
        }, cancellationToken);
    }

    public async Task<AdminWriteResult<AdminTenantDto>> UpdateTenantAsync(
        Guid tenantId,
        UpdateTenantRequest request,
        IdempotencyContext idempotency,
        CancellationToken cancellationToken)
    {
        string name = RequireText(request.Name, "name", 200, "tenant_name_invalid");
        if (string.IsNullOrWhiteSpace(request.Status))
        {
            throw AdminOperationException.BadRequest("tenant_status_invalid", "status is required.");
        }

        string status = OptionalStatus(request.Status, "status", TenantStatuses, "pending", "tenant_status_invalid");
        string? planCode = OptionalPlanCode(request.PlanCode);

        string actorSubject = idempotency.ActorSubject;
        string correlationId = idempotency.CorrelationId;

        return await this.ExecuteIdempotentAsync(idempotency, StatusCodes.Status200OK, async (connection, transaction) =>
        {
            AdminTenantDto before = await ReadTenantAsync(connection, transaction, tenantId, cancellationToken);

            if (planCode is not null)
            {
                await EnsurePlanExistsAsync(connection, transaction, planCode, cancellationToken);
            }

            await using (NpgsqlCommand command = new(
                """
                UPDATE platform.tenants
                SET name = @name, status = @status, plan_code = @plan_code
                WHERE id = @id
                """,
                connection,
                transaction)
            {
                CommandTimeout = 5,
            })
            {
                command.Parameters.Add(new NpgsqlParameter("name", NpgsqlDbType.Text) { Value = name });
                command.Parameters.Add(new NpgsqlParameter("status", NpgsqlDbType.Text) { Value = status });
                command.Parameters.Add(new NpgsqlParameter("plan_code", NpgsqlDbType.Text)
                {
                    Value = (object?)planCode ?? DBNull.Value,
                });
                command.Parameters.Add(new NpgsqlParameter("id", NpgsqlDbType.Uuid) { Value = tenantId });
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            AdminTenantDto after = await ReadTenantAsync(connection, transaction, tenantId, cancellationToken);
            await this.auditWriter.WriteAsync(
                connection,
                transaction,
                new PlatformAuditChange(
                    TenantId: tenantId,
                    AppId: null,
                    CapabilityKey: null,
                    ChangeType: "tenant.updated",
                    ActorSubject: actorSubject,
                    BeforeState: before,
                    AfterState: after,
                    Reason: null,
                    CorrelationId: correlationId),
                cancellationToken);

            return after;
        }, cancellationToken);
    }

    public async Task<AdminWriteResult<AdminTenantAppDto>> UpsertTenantAppAsync(
        Guid tenantId,
        string appKey,
        UpsertTenantAppRequest request,
        IdempotencyContext idempotency,
        CancellationToken cancellationToken)
    {
        string externalRef = RequireText(request.ExternalTenantRef, "externalTenantRef", 500, "tenant_app_ref_invalid");
        string status = OptionalStatus(request.Status, "status", TenantAppStatuses, "active", "tenant_app_status_invalid");

        string actorSubject = idempotency.ActorSubject;
        string correlationId = idempotency.CorrelationId;

        return await this.ExecuteIdempotentAsync(idempotency, StatusCodes.Status200OK, async (connection, transaction) =>
        {
            await EnsureTenantExistsAsync(connection, transaction, tenantId, cancellationToken);
            AppRow app = await GetAppAsync(connection, transaction, appKey, cancellationToken);

            AdminTenantAppDto? before = await ReadTenantAppOrNullAsync(
                connection,
                transaction,
                tenantId,
                app.Id,
                cancellationToken);

            await using (NpgsqlCommand command = new(
                """
                INSERT INTO platform.tenant_apps
                    (tenant_id, app_id, external_tenant_ref, status)
                VALUES
                    (@tenant_id, @app_id, @external_tenant_ref, @status)
                ON CONFLICT (tenant_id, app_id) DO UPDATE
                SET external_tenant_ref = EXCLUDED.external_tenant_ref,
                    status = EXCLUDED.status
                """,
                connection,
                transaction)
            {
                CommandTimeout = 5,
            })
            {
                command.Parameters.Add(new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid) { Value = tenantId });
                command.Parameters.Add(new NpgsqlParameter("app_id", NpgsqlDbType.Uuid) { Value = app.Id });
                command.Parameters.Add(new NpgsqlParameter("external_tenant_ref", NpgsqlDbType.Text) { Value = externalRef });
                command.Parameters.Add(new NpgsqlParameter("status", NpgsqlDbType.Text) { Value = status });
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            AdminTenantAppDto after = (await ReadTenantAppOrNullAsync(
                connection,
                transaction,
                tenantId,
                app.Id,
                cancellationToken))!;

            await this.auditWriter.WriteAsync(
                connection,
                transaction,
                new PlatformAuditChange(
                    TenantId: tenantId,
                    AppId: app.Id,
                    CapabilityKey: null,
                    ChangeType: "tenant_app.upserted",
                    ActorSubject: actorSubject,
                    BeforeState: before,
                    AfterState: after,
                    Reason: null,
                    CorrelationId: correlationId),
                cancellationToken);

            return after;
        }, cancellationToken);
    }

    public async Task<AdminWriteResult<AdminPlanDto>> UpsertPlanAsync(
        UpsertPlanRequest request,
        IdempotencyContext idempotency,
        CancellationToken cancellationToken)
    {
        string code = RequireKey(request.Code, "code", PlanCodePattern, 64, "plan_code_invalid");
        string name = RequireText(request.Name, "name", 200, "plan_name_invalid");
        string status = OptionalStatus(request.Status, "status", PlanStatuses, "active", "plan_status_invalid");

        string actorSubject = idempotency.ActorSubject;
        string correlationId = idempotency.CorrelationId;

        return await this.ExecuteIdempotentAsync(idempotency, StatusCodes.Status200OK, async (connection, transaction) =>
        {
            AdminPlanDto? before = await ReadPlanOrNullAsync(connection, transaction, code, cancellationToken);

            await using (NpgsqlCommand command = new(
                """
                INSERT INTO platform.plans (code, name, status)
                VALUES (@code, @name, @status)
                ON CONFLICT (code) DO UPDATE
                SET name = EXCLUDED.name, status = EXCLUDED.status
                """,
                connection,
                transaction)
            {
                CommandTimeout = 5,
            })
            {
                command.Parameters.Add(new NpgsqlParameter("code", NpgsqlDbType.Text) { Value = code });
                command.Parameters.Add(new NpgsqlParameter("name", NpgsqlDbType.Text) { Value = name });
                command.Parameters.Add(new NpgsqlParameter("status", NpgsqlDbType.Text) { Value = status });
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            AdminPlanDto after = (await ReadPlanOrNullAsync(connection, transaction, code, cancellationToken))!;
            await this.auditWriter.WriteAsync(
                connection,
                transaction,
                new PlatformAuditChange(
                    TenantId: null,
                    AppId: null,
                    CapabilityKey: null,
                    ChangeType: "plan.upserted",
                    ActorSubject: actorSubject,
                    BeforeState: before,
                    AfterState: after,
                    Reason: null,
                    CorrelationId: correlationId),
                cancellationToken);

            return after;
        }, cancellationToken);
    }

    public async Task<AdminWriteResult<AdminFeatureDefinitionDto>> UpsertFeatureAsync(
        UpsertFeatureRequest request,
        IdempotencyContext idempotency,
        CancellationToken cancellationToken)
    {
        string key = RequireKey(request.Key, "key", FeatureKeyPattern, 200, "feature_key_invalid");
        string appKey = RequireText(request.AppKey, "appKey", 100, "app_key_invalid");
        string name = RequireText(request.Name, "name", 200, "feature_name_invalid");
        string? description = string.IsNullOrWhiteSpace(request.Description)
            ? null
            : RequireText(request.Description, "description", 2000, "feature_description_invalid");

        string actorSubject = idempotency.ActorSubject;
        string correlationId = idempotency.CorrelationId;

        return await this.ExecuteIdempotentAsync(idempotency, StatusCodes.Status200OK, async (connection, transaction) =>
        {
            AppRow app = await GetAppAsync(connection, transaction, appKey, cancellationToken);
            AdminFeatureDefinitionDto? before = await ReadFeatureOrNullAsync(
                connection,
                transaction,
                key,
                cancellationToken);

            await using (NpgsqlCommand command = new(
                """
                INSERT INTO platform.feature_definitions
                    (key, app_id, name, description, default_enabled)
                VALUES
                    (@key, @app_id, @name, @description, @default_enabled)
                ON CONFLICT (key) DO UPDATE
                SET app_id = EXCLUDED.app_id,
                    name = EXCLUDED.name,
                    description = EXCLUDED.description,
                    default_enabled = EXCLUDED.default_enabled
                """,
                connection,
                transaction)
            {
                CommandTimeout = 5,
            })
            {
                command.Parameters.Add(new NpgsqlParameter("key", NpgsqlDbType.Text) { Value = key });
                command.Parameters.Add(new NpgsqlParameter("app_id", NpgsqlDbType.Uuid) { Value = app.Id });
                command.Parameters.Add(new NpgsqlParameter("name", NpgsqlDbType.Text) { Value = name });
                command.Parameters.Add(new NpgsqlParameter("description", NpgsqlDbType.Text)
                {
                    Value = (object?)description ?? DBNull.Value,
                });
                command.Parameters.Add(new NpgsqlParameter("default_enabled", NpgsqlDbType.Boolean)
                {
                    Value = request.DefaultEnabled ?? false,
                });
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            AdminFeatureDefinitionDto after = (await ReadFeatureOrNullAsync(
                connection,
                transaction,
                key,
                cancellationToken))!;

            await this.auditWriter.WriteAsync(
                connection,
                transaction,
                new PlatformAuditChange(
                    TenantId: null,
                    AppId: app.Id,
                    CapabilityKey: key,
                    ChangeType: "feature_definition.upserted",
                    ActorSubject: actorSubject,
                    BeforeState: before,
                    AfterState: after,
                    Reason: null,
                    CorrelationId: correlationId),
                cancellationToken);

            return after;
        }, cancellationToken);
    }

    public async Task<AdminWriteResult<AdminPlanEntitlementDto>> SetPlanEntitlementAsync(
        string planCode,
        string capabilityKey,
        SetPlanEntitlementRequest request,
        IdempotencyContext idempotency,
        CancellationToken cancellationToken)
    {
        RequireKey(planCode, "planCode", PlanCodePattern, 64, "plan_code_invalid");
        RequireKey(capabilityKey, "capabilityKey", FeatureKeyPattern, 200, "feature_key_invalid");
        if (request.Granted is null)
        {
            throw AdminOperationException.BadRequest("granted_required", "granted is required.");
        }

        string reason = RequireReason(request.Reason);
        bool granted = request.Granted.Value;

        string actorSubject = idempotency.ActorSubject;
        string correlationId = idempotency.CorrelationId;

        return await this.ExecuteIdempotentAsync(idempotency, StatusCodes.Status200OK, async (connection, transaction) =>
        {
            await EnsurePlanExistsAsync(connection, transaction, planCode, cancellationToken);
            FeatureRow feature = await GetFeatureAsync(connection, transaction, capabilityKey, cancellationToken);

            bool before = await PlanEntitlementExistsAsync(
                connection,
                transaction,
                planCode,
                capabilityKey,
                cancellationToken);

            if (granted)
            {
                await using NpgsqlCommand command = new(
                    """
                    INSERT INTO platform.plan_entitlements (plan_code, capability_key)
                    VALUES (@plan_code, @capability_key)
                    ON CONFLICT (plan_code, capability_key) DO NOTHING
                    """,
                    connection,
                    transaction)
                {
                    CommandTimeout = 5,
                };
                command.Parameters.Add(new NpgsqlParameter("plan_code", NpgsqlDbType.Text) { Value = planCode });
                command.Parameters.Add(new NpgsqlParameter("capability_key", NpgsqlDbType.Text) { Value = capabilityKey });
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
            else
            {
                await using NpgsqlCommand command = new(
                    """
                    DELETE FROM platform.plan_entitlements
                    WHERE plan_code = @plan_code AND capability_key = @capability_key
                    """,
                    connection,
                    transaction)
                {
                    CommandTimeout = 5,
                };
                command.Parameters.Add(new NpgsqlParameter("plan_code", NpgsqlDbType.Text) { Value = planCode });
                command.Parameters.Add(new NpgsqlParameter("capability_key", NpgsqlDbType.Text) { Value = capabilityKey });
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            AdminPlanEntitlementDto beforeDto = new(planCode, capabilityKey, before);
            AdminPlanEntitlementDto afterDto = new(planCode, capabilityKey, granted);

            await this.auditWriter.WriteAsync(
                connection,
                transaction,
                new PlatformAuditChange(
                    TenantId: null,
                    AppId: feature.AppId,
                    CapabilityKey: capabilityKey,
                    ChangeType: granted ? "plan_entitlement.granted" : "plan_entitlement.revoked",
                    ActorSubject: actorSubject,
                    BeforeState: beforeDto,
                    AfterState: afterDto,
                    Reason: reason,
                    CorrelationId: correlationId),
                cancellationToken);

            return afterDto;
        }, cancellationToken);
    }

    public async Task<AdminWriteResult<AdminTenantEntitlementDto>> UpsertTenantEntitlementAsync(
        Guid tenantId,
        string capabilityKey,
        UpsertTenantEntitlementRequest request,
        IdempotencyContext idempotency,
        CancellationToken cancellationToken)
    {
        RequireKey(capabilityKey, "capabilityKey", FeatureKeyPattern, 200, "feature_key_invalid");
        string status = RequireStatus(request.Status, "status", TenantEntitlementStatuses, "tenant_entitlement_status_invalid");
        DateTimeOffset now = this.timeProvider.GetUtcNow();
        DateTimeOffset effectiveFrom = request.EffectiveFrom ?? now;
        ValidateWindow(effectiveFrom, request.ExpiresAt, "tenant_entitlement_window_invalid");
        string reason = RequireReason(request.Reason);

        string actorSubject = idempotency.ActorSubject;
        string correlationId = idempotency.CorrelationId;

        return await this.ExecuteIdempotentAsync(idempotency, StatusCodes.Status200OK, async (connection, transaction) =>
        {
            await EnsureTenantExistsAsync(connection, transaction, tenantId, cancellationToken);
            FeatureRow feature = await GetFeatureAsync(connection, transaction, capabilityKey, cancellationToken);

            AdminTenantEntitlementDto? before = await ReadTenantEntitlementOrNullAsync(
                connection,
                transaction,
                tenantId,
                capabilityKey,
                cancellationToken);

            await using (NpgsqlCommand command = new(
                """
                INSERT INTO platform.tenant_entitlements
                    (tenant_id, capability_key, status, effective_from, expires_at, source, reason)
                VALUES
                    (@tenant_id, @capability_key, @status, @effective_from, @expires_at, @source, @reason)
                ON CONFLICT (tenant_id, capability_key) DO UPDATE
                SET status = EXCLUDED.status,
                    effective_from = EXCLUDED.effective_from,
                    expires_at = EXCLUDED.expires_at,
                    source = EXCLUDED.source,
                    reason = EXCLUDED.reason
                """,
                connection,
                transaction)
            {
                CommandTimeout = 5,
            })
            {
                command.Parameters.Add(new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid) { Value = tenantId });
                command.Parameters.Add(new NpgsqlParameter("capability_key", NpgsqlDbType.Text) { Value = capabilityKey });
                command.Parameters.Add(new NpgsqlParameter("status", NpgsqlDbType.Text) { Value = status });
                command.Parameters.Add(new NpgsqlParameter("effective_from", NpgsqlDbType.TimestampTz) { Value = effectiveFrom });
                command.Parameters.Add(new NpgsqlParameter("expires_at", NpgsqlDbType.TimestampTz)
                {
                    Value = (object?)request.ExpiresAt ?? DBNull.Value,
                });
                command.Parameters.Add(new NpgsqlParameter("source", NpgsqlDbType.Text)
                {
                    Value = (object?)NormalizeOptional(request.Source) ?? DBNull.Value,
                });
                command.Parameters.Add(new NpgsqlParameter("reason", NpgsqlDbType.Text)
                {
                    Value = reason,
                });
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            AdminTenantEntitlementDto after = (await ReadTenantEntitlementOrNullAsync(
                connection,
                transaction,
                tenantId,
                capabilityKey,
                cancellationToken))!;

            await this.auditWriter.WriteAsync(
                connection,
                transaction,
                new PlatformAuditChange(
                    TenantId: tenantId,
                    AppId: feature.AppId,
                    CapabilityKey: capabilityKey,
                    ChangeType: "tenant_entitlement.upserted",
                    ActorSubject: actorSubject,
                    BeforeState: before,
                    AfterState: after,
                    Reason: reason,
                    CorrelationId: correlationId),
                cancellationToken);

            return after;
        }, cancellationToken);
    }

    public async Task<AdminWriteResult<AdminTenantFeatureFlagDto>> UpsertTenantFeatureFlagAsync(
        Guid tenantId,
        string featureKey,
        UpsertTenantFeatureFlagRequest request,
        IdempotencyContext idempotency,
        CancellationToken cancellationToken)
    {
        RequireKey(featureKey, "featureKey", FeatureKeyPattern, 200, "feature_key_invalid");
        if (request.Enabled is null)
        {
            throw AdminOperationException.BadRequest("enabled_required", "enabled is required.");
        }

        DateTimeOffset now = this.timeProvider.GetUtcNow();
        DateTimeOffset effectiveFrom = request.EffectiveFrom ?? now;
        ValidateWindow(effectiveFrom, request.ExpiresAt, "tenant_flag_window_invalid");
        string reason = RequireReason(request.Reason);

        string actorSubject = idempotency.ActorSubject;
        string correlationId = idempotency.CorrelationId;

        return await this.ExecuteIdempotentAsync(idempotency, StatusCodes.Status200OK, async (connection, transaction) =>
        {
            await EnsureTenantExistsAsync(connection, transaction, tenantId, cancellationToken);
            FeatureRow feature = await GetFeatureAsync(connection, transaction, featureKey, cancellationToken);

            AdminTenantFeatureFlagDto? before = await ReadTenantFeatureFlagOrNullAsync(
                connection,
                transaction,
                tenantId,
                featureKey,
                cancellationToken);

            await using (NpgsqlCommand command = new(
                """
                INSERT INTO platform.tenant_feature_flags
                    (tenant_id, feature_key, enabled, effective_from, expires_at, reason)
                VALUES
                    (@tenant_id, @feature_key, @enabled, @effective_from, @expires_at, @reason)
                ON CONFLICT (tenant_id, feature_key) DO UPDATE
                SET enabled = EXCLUDED.enabled,
                    effective_from = EXCLUDED.effective_from,
                    expires_at = EXCLUDED.expires_at,
                    reason = EXCLUDED.reason
                """,
                connection,
                transaction)
            {
                CommandTimeout = 5,
            })
            {
                command.Parameters.Add(new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid) { Value = tenantId });
                command.Parameters.Add(new NpgsqlParameter("feature_key", NpgsqlDbType.Text) { Value = featureKey });
                command.Parameters.Add(new NpgsqlParameter("enabled", NpgsqlDbType.Boolean) { Value = request.Enabled.Value });
                command.Parameters.Add(new NpgsqlParameter("effective_from", NpgsqlDbType.TimestampTz) { Value = effectiveFrom });
                command.Parameters.Add(new NpgsqlParameter("expires_at", NpgsqlDbType.TimestampTz)
                {
                    Value = (object?)request.ExpiresAt ?? DBNull.Value,
                });
                command.Parameters.Add(new NpgsqlParameter("reason", NpgsqlDbType.Text)
                {
                    Value = reason,
                });
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            AdminTenantFeatureFlagDto after = (await ReadTenantFeatureFlagOrNullAsync(
                connection,
                transaction,
                tenantId,
                featureKey,
                cancellationToken))!;

            await this.auditWriter.WriteAsync(
                connection,
                transaction,
                new PlatformAuditChange(
                    TenantId: tenantId,
                    AppId: feature.AppId,
                    CapabilityKey: featureKey,
                    ChangeType: "tenant_feature_flag.upserted",
                    ActorSubject: actorSubject,
                    BeforeState: before,
                    AfterState: after,
                    Reason: reason,
                    CorrelationId: correlationId),
                cancellationToken);

            return after;
        }, cancellationToken);
    }

    public async Task<AdminWriteResult<AdminKillSwitchDto>> UpsertKillSwitchAsync(
        string key,
        UpsertKillSwitchRequest request,
        IdempotencyContext idempotency,
        CancellationToken cancellationToken)
    {
        string normalizedKey = RequireKey(key, "key", KillSwitchKeyPattern, 200, "kill_switch_key_invalid");
        if (request.Enabled is null)
        {
            throw AdminOperationException.BadRequest("enabled_required", "enabled is required.");
        }

        string reason = RequireReason(request.Reason);

        string actorSubject = idempotency.ActorSubject;
        string correlationId = idempotency.CorrelationId;

        return await this.ExecuteIdempotentAsync(idempotency, StatusCodes.Status200OK, async (connection, transaction) =>
        {
            AdminKillSwitchDto? before = await ReadKillSwitchOrNullAsync(
                connection,
                transaction,
                normalizedKey,
                cancellationToken);

            await using (NpgsqlCommand command = new(
                """
                INSERT INTO platform.global_kill_switches (key, enabled, reason)
                VALUES (@key, @enabled, @reason)
                ON CONFLICT (key) DO UPDATE
                SET enabled = EXCLUDED.enabled, reason = EXCLUDED.reason
                """,
                connection,
                transaction)
            {
                CommandTimeout = 5,
            })
            {
                command.Parameters.Add(new NpgsqlParameter("key", NpgsqlDbType.Text) { Value = normalizedKey });
                command.Parameters.Add(new NpgsqlParameter("enabled", NpgsqlDbType.Boolean) { Value = request.Enabled.Value });
                command.Parameters.Add(new NpgsqlParameter("reason", NpgsqlDbType.Text)
                {
                    Value = reason,
                });
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            AdminKillSwitchDto after = (await ReadKillSwitchOrNullAsync(
                connection,
                transaction,
                normalizedKey,
                cancellationToken))!;

            await this.auditWriter.WriteAsync(
                connection,
                transaction,
                new PlatformAuditChange(
                    TenantId: null,
                    AppId: null,
                    CapabilityKey: null,
                    ChangeType: "global_kill_switch.upserted",
                    ActorSubject: actorSubject,
                    BeforeState: before,
                    AfterState: after,
                    Reason: reason,
                    CorrelationId: correlationId),
                cancellationToken);

            return after;
        }, cancellationToken);
    }

    private async Task<AdminWriteResult<T>> ExecuteIdempotentAsync<T>(
        IdempotencyContext idempotency,
        int successStatusCode,
        Func<NpgsqlConnection, NpgsqlTransaction, Task<T>> action,
        CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection =
            await this.databases.Admin.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction =
            await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            await AcquireIdempotencyLockAsync(connection, transaction, idempotency, cancellationToken);
            IdempotencyRecord? existing = await ReadIdempotencyAsync(
                connection,
                transaction,
                idempotency,
                cancellationToken);

            DateTimeOffset now = this.timeProvider.GetUtcNow();
            if (existing is not null)
            {
                if (existing.ExpiresAt <= now)
                {
                    await DeleteIdempotencyAsync(connection, transaction, idempotency, cancellationToken);
                }
                else if (!string.Equals(
                    existing.RequestHash,
                    idempotency.RequestHash,
                    StringComparison.Ordinal))
                {
                    throw AdminOperationException.Conflict(
                        "idempotency_key_conflict",
                        "The Idempotency-Key was already used with a different request.");
                }
                else
                {
                    T replayed = JsonSerializer.Deserialize<T>(
                        existing.ResponseBody,
                        IdempotencyJsonOptions)
                        ?? throw new InvalidOperationException(
                            "The stored idempotency response could not be deserialized.");

                    // No writes were performed on this path; disposing the transaction rolls it
                    // back and releases the transaction-scoped advisory lock.
                    return new AdminWriteResult<T>(
                        replayed,
                        existing.ResponseStatus,
                        Replayed: true,
                        existing.CorrelationId);
                }
            }

            T value = await action(connection, transaction);
            string responseJson = JsonSerializer.Serialize(value, IdempotencyJsonOptions);
            await InsertIdempotencyAsync(
                connection,
                transaction,
                idempotency,
                successStatusCode,
                responseJson,
                now.Add(IdempotencyTtl),
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return new AdminWriteResult<T>(
                value,
                successStatusCode,
                Replayed: false,
                idempotency.CorrelationId);
        }
        catch (PostgresException exception) when (
            exception.SqlState is "23505" or "23503" or "23514")
        {
            throw MapPostgresException(exception);
        }
    }

    private static async Task AcquireIdempotencyLockAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        IdempotencyContext idempotency,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(
            "SELECT pg_advisory_xact_lock(hashtextextended(@lock_key, 0))",
            connection,
            transaction)
        {
            CommandTimeout = 5,
        };
        command.Parameters.Add(new NpgsqlParameter("lock_key", NpgsqlDbType.Text)
        {
            Value = $"{idempotency.Operation}\n{idempotency.ActorSubject}\n{idempotency.Key}",
        });
        await command.ExecuteScalarAsync(cancellationToken);
    }

    private static async Task<IdempotencyRecord?> ReadIdempotencyAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        IdempotencyContext idempotency,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(
            """
            SELECT request_hash, response_status, response_body::text, correlation_id, expires_at
            FROM platform.idempotency_keys
            WHERE operation = @operation
              AND actor_subject = @actor_subject
              AND idempotency_key = @idempotency_key
            """,
            connection,
            transaction)
        {
            CommandTimeout = 5,
        };
        AddIdempotencyScopeParameters(command, idempotency);

        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new IdempotencyRecord(
            reader.GetString(0),
            reader.GetInt32(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetFieldValue<DateTimeOffset>(4));
    }

    private static async Task DeleteIdempotencyAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        IdempotencyContext idempotency,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(
            """
            DELETE FROM platform.idempotency_keys
            WHERE operation = @operation
              AND actor_subject = @actor_subject
              AND idempotency_key = @idempotency_key
            """,
            connection,
            transaction)
        {
            CommandTimeout = 5,
        };
        AddIdempotencyScopeParameters(command, idempotency);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task InsertIdempotencyAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        IdempotencyContext idempotency,
        int responseStatus,
        string responseBody,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(
            """
            INSERT INTO platform.idempotency_keys
                (id, operation, actor_subject, idempotency_key, request_hash,
                 correlation_id, response_status, response_body, expires_at)
            VALUES
                (@id, @operation, @actor_subject, @idempotency_key, @request_hash,
                 @correlation_id, @response_status, @response_body, @expires_at)
            """,
            connection,
            transaction)
        {
            CommandTimeout = 5,
        };
        command.Parameters.Add(new NpgsqlParameter("id", NpgsqlDbType.Uuid) { Value = Guid.NewGuid() });
        AddIdempotencyScopeParameters(command, idempotency);
        command.Parameters.Add(new NpgsqlParameter("request_hash", NpgsqlDbType.Text)
        {
            Value = idempotency.RequestHash,
        });
        command.Parameters.Add(new NpgsqlParameter("correlation_id", NpgsqlDbType.Text)
        {
            Value = idempotency.CorrelationId,
        });
        command.Parameters.Add(new NpgsqlParameter("response_status", NpgsqlDbType.Integer)
        {
            Value = responseStatus,
        });
        command.Parameters.Add(new NpgsqlParameter("response_body", NpgsqlDbType.Jsonb)
        {
            Value = responseBody,
        });
        command.Parameters.Add(new NpgsqlParameter("expires_at", NpgsqlDbType.TimestampTz)
        {
            Value = expiresAt,
        });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void AddIdempotencyScopeParameters(
        NpgsqlCommand command,
        IdempotencyContext idempotency)
    {
        command.Parameters.Add(new NpgsqlParameter("operation", NpgsqlDbType.Text)
        {
            Value = idempotency.Operation,
        });
        command.Parameters.Add(new NpgsqlParameter("actor_subject", NpgsqlDbType.Text)
        {
            Value = idempotency.ActorSubject,
        });
        command.Parameters.Add(new NpgsqlParameter("idempotency_key", NpgsqlDbType.Text)
        {
            Value = idempotency.Key,
        });
    }

    private static AdminOperationException MapPostgresException(PostgresException exception) =>
        exception.SqlState switch
        {
            "23505" => AdminOperationException.Conflict(
                "unique_conflict",
                "A record with the same unique key already exists."),
            "23503" => AdminOperationException.BadRequest(
                "invalid_reference",
                "A referenced record does not exist."),
            "23514" => AdminOperationException.BadRequest(
                "invalid_value",
                "A value violates a database constraint."),
            _ => throw new InvalidOperationException("Unexpected SQLSTATE.", exception),
        };

    private static async Task<AdminTenantDto> ReadTenantAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        AdminTenantDto? tenant = null;

        await using (NpgsqlCommand command = new(
            """
            SELECT id, name, status, plan_code, created_at, updated_at
            FROM platform.tenants
            WHERE id = @id
            """,
            connection,
            transaction)
        {
            CommandTimeout = 5,
        })
        {
            command.Parameters.Add(new NpgsqlParameter("id", NpgsqlDbType.Uuid) { Value = tenantId });
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                tenant = new AdminTenantDto(
                    Id: reader.GetGuid(0),
                    Name: reader.GetString(1),
                    Status: reader.GetString(2),
                    PlanCode: reader.IsDBNull(3) ? null : reader.GetString(3),
                    CreatedAt: reader.GetUtcTimestamp(4),
                    UpdatedAt: reader.GetUtcTimestamp(5),
                    Apps: Array.Empty<AdminTenantAppDto>());
            }
        }

        if (tenant is null)
        {
            throw AdminOperationException.NotFound("tenant_not_found", "The tenant does not exist.");
        }

        List<AdminTenantAppDto> apps = [];
        await using (NpgsqlCommand command = new(
            """
            SELECT ta.tenant_id, ta.app_id, a.key, a.name, ta.external_tenant_ref,
                   ta.status, ta.created_at, ta.updated_at
            FROM platform.tenant_apps ta
            JOIN platform.apps a ON a.id = ta.app_id
            WHERE ta.tenant_id = @tenant_id
            ORDER BY a.key
            """,
            connection,
            transaction)
        {
            CommandTimeout = 5,
        })
        {
            command.Parameters.Add(new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid) { Value = tenantId });
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                apps.Add(ReadTenantApp(reader, 1));
            }
        }

        return tenant with { Apps = apps };
    }

    private static AdminTenantAppDto ReadTenantApp(NpgsqlDataReader reader, int startOrdinal) =>
        new(
            AppId: reader.GetGuid(startOrdinal),
            AppKey: reader.GetString(startOrdinal + 1),
            AppName: reader.GetString(startOrdinal + 2),
            ExternalTenantRef: reader.GetString(startOrdinal + 3),
            Status: reader.GetString(startOrdinal + 4),
            CreatedAt: reader.GetUtcTimestamp(startOrdinal + 5),
            UpdatedAt: reader.GetUtcTimestamp(startOrdinal + 6));

    private static async Task<AdminTenantAppDto?> ReadTenantAppOrNullAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenantId,
        Guid appId,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(
            """
            SELECT ta.tenant_id, ta.app_id, a.key, a.name, ta.external_tenant_ref,
                   ta.status, ta.created_at, ta.updated_at
            FROM platform.tenant_apps ta
            JOIN platform.apps a ON a.id = ta.app_id
            WHERE ta.tenant_id = @tenant_id AND ta.app_id = @app_id
            """,
            connection,
            transaction)
        {
            CommandTimeout = 5,
        };
        command.Parameters.Add(new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid) { Value = tenantId });
        command.Parameters.Add(new NpgsqlParameter("app_id", NpgsqlDbType.Uuid) { Value = appId });

        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? ReadTenantApp(reader, 1)
            : null;
    }

    private static async Task<AdminPlanDto?> ReadPlanOrNullAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string code,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(
            "SELECT code, name, status FROM platform.plans WHERE code = @code",
            connection,
            transaction)
        {
            CommandTimeout = 5,
        };
        command.Parameters.Add(new NpgsqlParameter("code", NpgsqlDbType.Text) { Value = code });

        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new AdminPlanDto(reader.GetString(0), reader.GetString(1), reader.GetString(2))
            : null;
    }

    private static async Task<AdminFeatureDefinitionDto?> ReadFeatureOrNullAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string key,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(
            """
            SELECT fd.key, a.key, fd.name, fd.description, fd.default_enabled
            FROM platform.feature_definitions fd
            JOIN platform.apps a ON a.id = fd.app_id
            WHERE fd.key = @key
            """,
            connection,
            transaction)
        {
            CommandTimeout = 5,
        };
        command.Parameters.Add(new NpgsqlParameter("key", NpgsqlDbType.Text) { Value = key });

        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new AdminFeatureDefinitionDto(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.GetBoolean(4))
            : null;
    }

    private static async Task<AdminTenantEntitlementDto?> ReadTenantEntitlementOrNullAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenantId,
        string capabilityKey,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(
            """
            SELECT tenant_id, capability_key, status, effective_from, expires_at, source, reason
            FROM platform.tenant_entitlements
            WHERE tenant_id = @tenant_id AND capability_key = @capability_key
            """,
            connection,
            transaction)
        {
            CommandTimeout = 5,
        };
        command.Parameters.Add(new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid) { Value = tenantId });
        command.Parameters.Add(new NpgsqlParameter("capability_key", NpgsqlDbType.Text) { Value = capabilityKey });

        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new AdminTenantEntitlementDto(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetUtcTimestamp(3),
                reader.GetUtcTimestampOrNull(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6))
            : null;
    }

    private static async Task<AdminTenantFeatureFlagDto?> ReadTenantFeatureFlagOrNullAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenantId,
        string featureKey,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(
            """
            SELECT tenant_id, feature_key, enabled, effective_from, expires_at, reason
            FROM platform.tenant_feature_flags
            WHERE tenant_id = @tenant_id AND feature_key = @feature_key
            """,
            connection,
            transaction)
        {
            CommandTimeout = 5,
        };
        command.Parameters.Add(new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid) { Value = tenantId });
        command.Parameters.Add(new NpgsqlParameter("feature_key", NpgsqlDbType.Text) { Value = featureKey });

        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new AdminTenantFeatureFlagDto(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetBoolean(2),
                reader.GetUtcTimestamp(3),
                reader.GetUtcTimestampOrNull(4),
                reader.IsDBNull(5) ? null : reader.GetString(5))
            : null;
    }

    private static async Task<AdminKillSwitchDto?> ReadKillSwitchOrNullAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string key,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(
            "SELECT key, enabled, reason, updated_at FROM platform.global_kill_switches WHERE key = @key",
            connection,
            transaction)
        {
            CommandTimeout = 5,
        };
        command.Parameters.Add(new NpgsqlParameter("key", NpgsqlDbType.Text) { Value = key });

        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new AdminKillSwitchDto(
                reader.GetString(0),
                reader.GetBoolean(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.GetUtcTimestamp(3))
            : null;
    }

    private static async Task<bool> PlanEntitlementExistsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string planCode,
        string capabilityKey,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(
            """
            SELECT 1
            FROM platform.plan_entitlements
            WHERE plan_code = @plan_code AND capability_key = @capability_key
            """,
            connection,
            transaction)
        {
            CommandTimeout = 5,
        };
        command.Parameters.Add(new NpgsqlParameter("plan_code", NpgsqlDbType.Text) { Value = planCode });
        command.Parameters.Add(new NpgsqlParameter("capability_key", NpgsqlDbType.Text) { Value = capabilityKey });
        return await command.ExecuteScalarAsync(cancellationToken) is not null;
    }

    private static async Task EnsureTenantExistsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(
            "SELECT 1 FROM platform.tenants WHERE id = @id",
            connection,
            transaction)
        {
            CommandTimeout = 5,
        };
        command.Parameters.Add(new NpgsqlParameter("id", NpgsqlDbType.Uuid) { Value = tenantId });
        if (await command.ExecuteScalarAsync(cancellationToken) is null)
        {
            throw AdminOperationException.NotFound("tenant_not_found", "The tenant does not exist.");
        }
    }

    private static async Task EnsurePlanExistsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string planCode,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(
            "SELECT 1 FROM platform.plans WHERE code = @code",
            connection,
            transaction)
        {
            CommandTimeout = 5,
        };
        command.Parameters.Add(new NpgsqlParameter("code", NpgsqlDbType.Text) { Value = planCode });
        if (await command.ExecuteScalarAsync(cancellationToken) is null)
        {
            throw AdminOperationException.NotFound("plan_not_found", "The plan does not exist.");
        }
    }

    private static async Task<AppRow> GetAppAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string appKey,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(
            "SELECT id, key, name FROM platform.apps WHERE key = @key",
            connection,
            transaction)
        {
            CommandTimeout = 5,
        };
        command.Parameters.Add(new NpgsqlParameter("key", NpgsqlDbType.Text) { Value = appKey });

        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw AdminOperationException.NotFound("app_not_found", "The app does not exist.");
        }

        return new AppRow(reader.GetGuid(0), reader.GetString(1), reader.GetString(2));
    }

    private static async Task<FeatureRow> GetFeatureAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string featureKey,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(
            "SELECT app_id FROM platform.feature_definitions WHERE key = @key",
            connection,
            transaction)
        {
            CommandTimeout = 5,
        };
        command.Parameters.Add(new NpgsqlParameter("key", NpgsqlDbType.Text) { Value = featureKey });

        object? value = await command.ExecuteScalarAsync(cancellationToken);
        if (value is not Guid appId)
        {
            throw AdminOperationException.NotFound("feature_not_found", "The feature definition does not exist.");
        }

        return new FeatureRow(appId);
    }

    private static string RequireText(string? value, string field, int maxLength, string code)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw AdminOperationException.BadRequest(code, $"{field} is required.");
        }

        string trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw AdminOperationException.BadRequest(code, $"{field} must be at most {maxLength} characters.");
        }

        return trimmed;
    }

    private static string RequireKey(
        string? value,
        string field,
        Regex pattern,
        int maxLength,
        string code)
    {
        string key = RequireText(value, field, maxLength, code);
        if (!pattern.IsMatch(key))
        {
            throw AdminOperationException.BadRequest(code, $"{field} has an invalid format.");
        }

        return key;
    }

    private static string OptionalStatus(
        string? value,
        string field,
        HashSet<string> allowed,
        string defaultValue,
        string code)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return defaultValue;
        }

        string status = value.Trim();
        if (!allowed.Contains(status))
        {
            throw AdminOperationException.BadRequest(code, $"{field} is not an allowed status.");
        }

        return status;
    }

    private static string RequireStatus(
        string? value,
        string field,
        HashSet<string> allowed,
        string code)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw AdminOperationException.BadRequest(code, $"{field} is required.");
        }

        string status = value.Trim();
        if (!allowed.Contains(status))
        {
            throw AdminOperationException.BadRequest(code, $"{field} is not an allowed status.");
        }

        return status;
    }

    private static string? OptionalPlanCode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string planCode = value.Trim();
        if (!PlanCodePattern.IsMatch(planCode) || planCode.Length > 64)
        {
            throw AdminOperationException.BadRequest("plan_code_invalid", "planCode has an invalid format.");
        }

        return planCode;
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string RequireReason(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw AdminOperationException.BadRequest("reason_required", "reason is required.");
        }

        string reason = value.Trim();
        if (reason.Length > 500)
        {
            throw AdminOperationException.BadRequest(
                "reason_invalid",
                "reason must be at most 500 characters.");
        }

        return reason;
    }

    private static void ValidateWindow(
        DateTimeOffset effectiveFrom,
        DateTimeOffset? expiresAt,
        string code)
    {
        if (expiresAt is not null && expiresAt <= effectiveFrom)
        {
            throw AdminOperationException.BadRequest(code, "expiresAt must be after effectiveFrom.");
        }
    }

    private static string SourceFor(string reason) =>
        reason switch
        {
            DecisionReasons.Allowed => "effective",
            DecisionReasons.KillSwitchActive => "kill_switch",
            DecisionReasons.TenantNotActive => "tenant_status",
            DecisionReasons.PlanMissing => "plan",
            DecisionReasons.PlanEntitlementMissing => "plan_entitlement",
            DecisionReasons.TenantEntitlementMissing => "tenant_entitlement",
            DecisionReasons.TenantEntitlementInactive => "tenant_entitlement",
            DecisionReasons.FeatureDefinitionMissing => "feature_definition",
            DecisionReasons.FeatureDisabled => "feature_flag",
            DecisionReasons.EvaluationFactMissing => "evaluation",
            _ => "unknown",
        };

    private sealed record IdempotencyRecord(
        string RequestHash,
        int ResponseStatus,
        string ResponseBody,
        string CorrelationId,
        DateTimeOffset ExpiresAt);

    private sealed record AppRow(Guid Id, string Key, string Name);

    private sealed record FeatureRow(Guid AppId);

    private sealed record TenantFeatureRow(
        string FeatureKey,
        string FeatureName,
        string AppKey,
        string AppName,
        CapabilityFacts Facts,
        string[] KillSwitchKeys);
}
