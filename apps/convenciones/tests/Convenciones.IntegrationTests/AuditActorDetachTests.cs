using System;
using System.Threading.Tasks;
using Npgsql;
using Shouldly;
using Xunit;

namespace Convenciones.IntegrationTests;

/// <summary>
/// Issue #47: deleting a user account that has audit rows used to fail because
/// platform.audit_entry is append-only and its actor_id foreign key performs ON DELETE SET NULL —
/// an UPDATE the old blanket trigger rejected. The guard now permits exactly that actor-detach
/// shape (actor_id -> null, every other column unchanged) and nothing else, so the audit content
/// stays immutable (ADR-019) while accounts become deletable.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class AuditActorDetachTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string User = "a4711000-0000-0000-0000-000000000001";
    private const string OtherUser = "a4711000-0000-0000-0000-000000000002";

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        // The guard allows the actor-detach UPDATE, so the accounts can be removed even though
        // this test wrote audit rows naming them.
        await ExecuteAsync($"delete from platform.user_account where id in ('{User}', '{OtherUser}');");
    }

    [Fact]
    public async Task Deleting_a_user_with_audit_rows_detaches_the_actor_and_keeps_the_rows()
    {
        await ExecuteAsync($"""
            insert into platform.user_account (id, email, display_name) values
                ('{User}', 'audit-detach.a@example.test', 'Audit Detach A'),
                ('{OtherUser}', 'audit-detach.b@example.test', 'Audit Detach B');
            """);

        await ExecuteAsync($"""
            insert into platform.audit_entry (actor_id, module, entity_type, entity_id, action)
            values ('{User}', 'identity', 'user_account', '{User}', 'created'),
                   ('{OtherUser}', 'identity', 'user_account', '{OtherUser}', 'created');
            """);

        // The delete fires audit_entry.actor_id ON DELETE SET NULL; the guard must allow exactly
        // this shape instead of raising restrict_violation.
        await ExecuteAsync($"delete from platform.user_account where id = '{User}';");

        var rows = await ScalarAsync(
            $"select count(*) from platform.audit_entry where entity_id = '{User}' and action = 'created';");
        rows.ShouldBe(1L, "the audit row outlives the account (ADR-019)");

        var detached = await ScalarAsync(
            $"select count(*) from platform.audit_entry where entity_id = '{User}' and action = 'created' and actor_id is null;");
        detached.ShouldBe(1L, "the actor link is detached, not deleted");

        var intact = await ScalarAsync(
            $"select count(*) from platform.audit_entry where entity_id = '{User}' and action = 'created' and module = 'identity' and entity_type = 'user_account';");
        intact.ShouldBe(1L, "the audit content is untouched");
    }

    [Fact]
    public async Task Rewriting_audit_content_is_still_rejected()
    {
        await ExecuteAsync(
            "insert into platform.user_account (id, email, display_name) " +
            $"values ('{OtherUser}', 'audit-guard.b@example.test', 'Audit Guard B');");

        var entryId = await ScalarAsync(
            "insert into platform.audit_entry (actor_id, module, entity_type, entity_id, action) " +
            $"values ('{OtherUser}', 'identity', 'user_account', '{OtherUser}', 'created') returning id;");

        // Any content rewrite must still raise restrict_violation (23001).
        var rewrite = await Should.ThrowAsync<PostgresException>(async () =>
            await ExecuteAsync($"update platform.audit_entry set action = 'deleted' where id = {entryId};"));
        rewrite.SqlState.ShouldBe("23001");

        // DELETE is rejected outright.
        var delete = await Should.ThrowAsync<PostgresException>(async () =>
            await ExecuteAsync($"delete from platform.audit_entry where id = {entryId};"));
        delete.SqlState.ShouldBe("23001");

        // An update that changes actor_id AND another column is rejected: only the pure detach
        // shape (actor_id -> null, everything else identical) is permitted.
        var mixed = await Should.ThrowAsync<PostgresException>(async () =>
            await ExecuteAsync(
                $"update platform.audit_entry set actor_id = null, action = 'deleted' where id = {entryId};"));
        mixed.SqlState.ShouldBe("23001");
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<long> ScalarAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        var result = await new NpgsqlCommand(sql, connection).ExecuteScalarAsync();
        return (long?)result ?? 0L;
    }
}
