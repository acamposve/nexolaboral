using System.Text.Json;

using Npgsql;
using NpgsqlTypes;

namespace NexoLaboral.Platform.Api.Infrastructure;

public sealed record PlatformAuditChange(
    Guid? TenantId,
    Guid? AppId,
    string? CapabilityKey,
    string ChangeType,
    string ActorSubject,
    object? BeforeState,
    object? AfterState,
    string? Reason,
    string CorrelationId);

/// <summary>
/// Appends to platform.entitlement_changes inside the caller's transaction. The connection must
/// use the platform_admin role, which inherits INSERT-only permission from platform_audit_writer;
/// it has no UPDATE/DELETE grant and the table trigger enforces append-only semantics.
/// </summary>
public sealed class PlatformAuditWriter
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public async Task<Guid> WriteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        PlatformAuditChange change,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(change.ActorSubject))
        {
            throw new InvalidOperationException("An audit actor subject is required.");
        }

        if (string.IsNullOrWhiteSpace(change.CorrelationId))
        {
            throw new InvalidOperationException("An audit correlation id is required.");
        }

        Guid id = Guid.NewGuid();
        string? beforeJson = change.BeforeState is null
            ? null
            : JsonSerializer.Serialize(change.BeforeState, SerializerOptions);
        string? afterJson = change.AfterState is null
            ? null
            : JsonSerializer.Serialize(change.AfterState, SerializerOptions);

        await using NpgsqlCommand command = new(
            """
            INSERT INTO platform.entitlement_changes
                (id, tenant_id, app_id, capability_key, change_type, actor_subject,
                 before_state, after_state, reason, correlation_id, occurred_at)
            VALUES
                (@id, @tenant_id, @app_id, @capability_key, @change_type, @actor_subject,
                 @before_state, @after_state, @reason, @correlation_id, now())
            """,
            connection,
            transaction)
        {
            CommandTimeout = 5,
        };

        command.Parameters.Add(new NpgsqlParameter("id", NpgsqlDbType.Uuid) { Value = id });
        command.Parameters.Add(new NpgsqlParameter("tenant_id", NpgsqlDbType.Uuid)
        {
            Value = (object?)change.TenantId ?? DBNull.Value,
        });
        command.Parameters.Add(new NpgsqlParameter("app_id", NpgsqlDbType.Uuid)
        {
            Value = (object?)change.AppId ?? DBNull.Value,
        });
        command.Parameters.Add(new NpgsqlParameter("capability_key", NpgsqlDbType.Text)
        {
            Value = (object?)change.CapabilityKey ?? DBNull.Value,
        });
        command.Parameters.Add(new NpgsqlParameter("change_type", NpgsqlDbType.Text)
        {
            Value = change.ChangeType,
        });
        command.Parameters.Add(new NpgsqlParameter("actor_subject", NpgsqlDbType.Text)
        {
            Value = change.ActorSubject,
        });
        command.Parameters.Add(new NpgsqlParameter("before_state", NpgsqlDbType.Jsonb)
        {
            Value = (object?)beforeJson ?? DBNull.Value,
        });
        command.Parameters.Add(new NpgsqlParameter("after_state", NpgsqlDbType.Jsonb)
        {
            Value = (object?)afterJson ?? DBNull.Value,
        });
        command.Parameters.Add(new NpgsqlParameter("reason", NpgsqlDbType.Text)
        {
            Value = (object?)change.Reason ?? DBNull.Value,
        });
        command.Parameters.Add(new NpgsqlParameter("correlation_id", NpgsqlDbType.Text)
        {
            Value = change.CorrelationId,
        });

        await command.ExecuteNonQueryAsync(cancellationToken);
        return id;
    }
}
