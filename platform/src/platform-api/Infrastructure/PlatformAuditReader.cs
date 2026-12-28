using System.Text.Json;

using Npgsql;
using NpgsqlTypes;

using NexoLaboral.Platform.Api.Contracts;

namespace NexoLaboral.Platform.Api.Infrastructure;

/// <summary>
/// Read-only audit access, explicitly isolated on the platform_auditor connection. The audit table
/// has no RLS and no update/delete grant; this reader only selects.
/// </summary>
public sealed class PlatformAuditReader
{
    private readonly PlatformDatabases databases;

    public PlatformAuditReader(PlatformDatabases databases)
    {
        this.databases = databases;
    }

    public async Task<IReadOnlyList<AdminAuditChangeDto>> ListAsync(
        Guid? tenantId,
        string? appKey,
        string? correlationId,
        DateTimeOffset? occurredAfter,
        DateTimeOffset? occurredBefore,
        Guid? cursorId,
        int limit,
        CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection =
            await this.databases.Audit.OpenConnectionAsync(cancellationToken);

        // Deterministic keyset pagination: the cursor is the composite (occurred_at, id) of the
        // last row of the previous page. Rows sharing occurred_at with the cursor are only
        // returned when their id sorts strictly before the cursor id, so no row is skipped or
        // repeated even when several events share the same timestamp.
        await using NpgsqlCommand command = new(
            """
            SELECT ec.id,
                   ec.tenant_id,
                   t.name,
                   ec.app_id,
                   a.key,
                   ec.capability_key,
                   ec.change_type,
                   ec.actor_subject,
                   ec.actor_user_id,
                   ec.before_state::text,
                   ec.after_state::text,
                   ec.reason,
                   ec.correlation_id,
                   ec.occurred_at
            FROM platform.entitlement_changes ec
            LEFT JOIN platform.tenants t ON t.id = ec.tenant_id
            LEFT JOIN platform.apps a ON a.id = ec.app_id
            WHERE (@tenant_id IS NULL OR ec.tenant_id = @tenant_id)
              AND (@app_key IS NULL OR a.key = @app_key)
              AND (@correlation_id IS NULL OR ec.correlation_id = @correlation_id)
              AND (@occurred_after IS NULL OR ec.occurred_at >= @occurred_after)
              AND (
                    @occurred_before IS NULL
                    OR ec.occurred_at < @occurred_before
                    OR (@cursor_id IS NOT NULL
                        AND ec.occurred_at = @occurred_before
                        AND ec.id < @cursor_id)
                  )
            ORDER BY ec.occurred_at DESC, ec.id DESC
            LIMIT @limit
            """,
            connection)
        {
            CommandTimeout = 5,
        };

        command.Parameters.Add(new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid)
        {
            Value = (object?)tenantId ?? DBNull.Value,
        });
        command.Parameters.Add(new NpgsqlParameter("app_key", NpgsqlDbType.Text)
        {
            Value = (object?)appKey ?? DBNull.Value,
        });
        command.Parameters.Add(new NpgsqlParameter("correlation_id", NpgsqlDbType.Text)
        {
            Value = (object?)correlationId ?? DBNull.Value,
        });
        command.Parameters.Add(new NpgsqlParameter("occurred_after", NpgsqlDbType.TimestampTz)
        {
            Value = (object?)occurredAfter ?? DBNull.Value,
        });
        command.Parameters.Add(new NpgsqlParameter("occurred_before", NpgsqlDbType.TimestampTz)
        {
            Value = (object?)occurredBefore ?? DBNull.Value,
        });
        command.Parameters.Add(new NpgsqlParameter("cursor_id", NpgsqlDbType.Uuid)
        {
            Value = (object?)cursorId ?? DBNull.Value,
        });
        command.Parameters.Add(new NpgsqlParameter("limit", NpgsqlDbType.Integer)
        {
            Value = limit,
        });

        List<AdminAuditChangeDto> changes = [];
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            changes.Add(new AdminAuditChangeDto(
                Id: reader.GetGuid(0),
                TenantId: reader.IsDBNull(1) ? null : reader.GetGuid(1),
                TenantName: reader.IsDBNull(2) ? null : reader.GetString(2),
                AppId: reader.IsDBNull(3) ? null : reader.GetGuid(3),
                AppKey: reader.IsDBNull(4) ? null : reader.GetString(4),
                CapabilityKey: reader.IsDBNull(5) ? null : reader.GetString(5),
                ChangeType: reader.GetString(6),
                ActorSubject: reader.IsDBNull(7) ? null : reader.GetString(7),
                ActorUserId: reader.IsDBNull(8) ? null : reader.GetGuid(8),
                BeforeState: reader.IsDBNull(9) ? null : ParseJson(reader.GetString(9)),
                AfterState: reader.IsDBNull(10) ? null : ParseJson(reader.GetString(10)),
                Reason: reader.IsDBNull(11) ? null : reader.GetString(11),
                CorrelationId: reader.IsDBNull(12) ? null : reader.GetString(12),
                OccurredAt: ToDateTimeOffset(reader.GetDateTime(13))));
        }

        return changes;
    }

    private static JsonElement ParseJson(string value)
    {
        using JsonDocument document = JsonDocument.Parse(value);
        return document.RootElement.Clone();
    }

    private static DateTimeOffset ToDateTimeOffset(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
