using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using NexoLaboral.Platform.Api.Contracts;

using Xunit;

namespace NexoLaboral.Platform.Api.IntegrationTests;

[Collection(IntegrationCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AdminIntegrationTests
{
    private readonly PlatformApiFixture fixture;

    public AdminIntegrationTests(PlatformApiFixture fixture)
    {
        this.fixture = fixture;
    }

    [SkippableFact]
    public async Task Registering_and_toggling_a_tenant_is_audited()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        string suffix = Guid.NewGuid().ToString("N")[..10];
        string planCode = $"plan-{suffix}";
        string featureKey = $"avila.test.{suffix}";
        string externalRef = $"integration-{suffix}";

        using HttpClient client = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.admin", "platform.audit.read"));

        using HttpResponseMessage planResponse = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/plans",
            new { code = planCode, name = $"Plan {suffix}", status = "active" },
            $"plan-{suffix}");
        planResponse.EnsureSuccessStatusCode();

        using HttpResponseMessage featureResponse = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/features",
            new
            {
                key = featureKey,
                appKey = "avila",
                name = $"Integration feature {suffix}",
                description = "Synthetic integration feature",
                defaultEnabled = false,
            },
            $"feature-{suffix}");
        featureResponse.EnsureSuccessStatusCode();

        using HttpResponseMessage planEntitlementResponse = await SendJsonAsync(
            client,
            HttpMethod.Put,
            $"/v1/admin/plans/{planCode}/entitlements/{featureKey}",
            new { granted = true, reason = "integration plan entitlement" },
            $"plan-entitlement-{suffix}");
        planEntitlementResponse.EnsureSuccessStatusCode();

        using HttpResponseMessage tenantResponse = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/tenants",
            new { name = $"Integration tenant {suffix}", planCode, status = "active" },
            $"tenant-{suffix}");
        tenantResponse.EnsureSuccessStatusCode();
        AdminTenantDto tenant = (await tenantResponse.Content.ReadFromJsonAsync<AdminTenantDto>())!;

        using HttpResponseMessage mappingResponse = await SendJsonAsync(
            client,
            HttpMethod.Put,
            $"/v1/admin/tenants/{tenant.Id}/apps/avila",
            new { externalTenantRef = externalRef, status = "active" },
            $"mapping-{suffix}");
        mappingResponse.EnsureSuccessStatusCode();

        using HttpResponseMessage entitlementResponse = await SendJsonAsync(
            client,
            HttpMethod.Put,
            $"/v1/admin/tenants/{tenant.Id}/entitlements/{featureKey}",
            new
            {
                status = "active",
                source = "integration",
                reason = "integration contract",
                effectiveFrom = (DateTimeOffset?)null,
                expiresAt = (DateTimeOffset?)null,
            },
            $"entitlement-{suffix}");
        entitlementResponse.EnsureSuccessStatusCode();

        using HttpResponseMessage flagResponse = await SendJsonAsync(
            client,
            HttpMethod.Put,
            $"/v1/admin/tenants/{tenant.Id}/flags/{featureKey}",
            new { enabled = true, reason = "integration enable" },
            $"flag-enable-{suffix}");
        flagResponse.EnsureSuccessStatusCode();

        AdminTenantFeaturesResponse features = await GetFeaturesAsync(client, tenant.Id);
        AdminTenantFeatureDto enabled = Assert.Single(
            features.Features,
            feature => feature.FeatureKey == featureKey);
        Assert.True(enabled.Allowed);
        Assert.Equal("allowed", enabled.Reason);
        Assert.Equal("effective", enabled.Source);
        Assert.True(enabled.TenantFlagEnabled);
        Assert.False(enabled.DefaultEnabled);
        Assert.True(enabled.PlanEntitled);

        using HttpResponseMessage disableResponse = await SendJsonAsync(
            client,
            HttpMethod.Put,
            $"/v1/admin/tenants/{tenant.Id}/flags/{featureKey}",
            new { enabled = false, reason = "integration disable" },
            $"flag-disable-{suffix}");
        disableResponse.EnsureSuccessStatusCode();

        features = await GetFeaturesAsync(client, tenant.Id);
        AdminTenantFeatureDto disabled = Assert.Single(
            features.Features,
            feature => feature.FeatureKey == featureKey);
        Assert.False(disabled.Allowed);
        Assert.Equal("feature_disabled", disabled.Reason);
        Assert.Equal("feature_flag", disabled.Source);

        using HttpResponseMessage killSwitchResponse = await SendJsonAsync(
            client,
            HttpMethod.Put,
            $"/v1/admin/kill-switches/{featureKey}",
            new { enabled = true, reason = "integration kill switch" },
            $"kill-switch-{suffix}");
        killSwitchResponse.EnsureSuccessStatusCode();

        features = await GetFeaturesAsync(client, tenant.Id);
        AdminTenantFeatureDto killed = Assert.Single(
            features.Features,
            feature => feature.FeatureKey == featureKey);
        Assert.False(killed.Allowed);
        Assert.Equal("kill_switch_active", killed.Reason);
        Assert.Equal("kill_switch", killed.Source);
        Assert.Contains(featureKey, killed.KillSwitchKeys);

        using HttpResponseMessage auditResponse = await client.GetAsync(
            $"/v1/admin/changes?correlationId=flag-disable-{suffix}&tenantId={tenant.Id}");
        auditResponse.EnsureSuccessStatusCode();
        List<AdminAuditChangeDto>? changes =
            await auditResponse.Content.ReadFromJsonAsync<List<AdminAuditChangeDto>>();
        Assert.NotNull(changes);
        AdminAuditChangeDto change = Assert.Single(
            changes,
            item => item.CorrelationId == $"flag-disable-{suffix}");
        Assert.Equal("tenant_feature_flag.upserted", change.ChangeType);
        Assert.Equal("integration-operator", change.ActorSubject);
        Assert.Equal(tenant.Id, change.TenantId);
        Assert.Equal(featureKey, change.CapabilityKey);
        Assert.NotNull(change.BeforeState);
        Assert.NotNull(change.AfterState);

        string occurredAfter = Uri.EscapeDataString(change.OccurredAt.AddMinutes(-1).ToString("O"));
        string occurredBefore = Uri.EscapeDataString(change.OccurredAt.AddMinutes(1).ToString("O"));
        using HttpResponseMessage windowResponse = await client.GetAsync(
            $"/v1/admin/changes?tenantId={tenant.Id}&correlationId=flag-disable-{suffix}"
            + $"&occurredAfter={occurredAfter}&occurredBefore={occurredBefore}");
        windowResponse.EnsureSuccessStatusCode();
        List<AdminAuditChangeDto>? windowChanges =
            await windowResponse.Content.ReadFromJsonAsync<List<AdminAuditChangeDto>>();
        Assert.NotNull(windowChanges);
        Assert.Single(windowChanges, item => item.CorrelationId == $"flag-disable-{suffix}");

        string futureAfter = Uri.EscapeDataString(change.OccurredAt.AddDays(1).ToString("O"));
        string futureBefore = Uri.EscapeDataString(change.OccurredAt.AddDays(1).AddMinutes(1).ToString("O"));
        using HttpResponseMessage futureResponse = await client.GetAsync(
            $"/v1/admin/changes?tenantId={tenant.Id}&correlationId=flag-disable-{suffix}"
            + $"&occurredAfter={futureAfter}&occurredBefore={futureBefore}");
        futureResponse.EnsureSuccessStatusCode();
        List<AdminAuditChangeDto>? futureChanges =
            await futureResponse.Content.ReadFromJsonAsync<List<AdminAuditChangeDto>>();
        Assert.NotNull(futureChanges);
        Assert.Empty(futureChanges);

        using HttpResponseMessage invalidWindow = await client.GetAsync(
            $"/v1/admin/changes?occurredAfter={occurredBefore}&occurredBefore={occurredAfter}");
        Assert.Equal(HttpStatusCode.BadRequest, invalidWindow.StatusCode);
        Assert.Equal("invalid_audit_window", await ReadProblemCodeAsync(invalidWindow));

        using HttpResponseMessage listResponse = await client.GetAsync("/v1/admin/tenants");
        listResponse.EnsureSuccessStatusCode();

        List<AdminTenantDto>? tenants =
            await listResponse.Content.ReadFromJsonAsync<List<AdminTenantDto>>();
        Assert.NotNull(tenants);
        Assert.Contains(tenants, item => item.Id == tenant.Id && item.Apps.Any(app => app.AppKey == "avila"));
    }

    [SkippableFact]
    public async Task Idempotency_key_replays_same_request_and_rejects_a_different_one()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        string suffix = Guid.NewGuid().ToString("N")[..10];
        string name = $"Idempotency tenant {suffix}";
        string key = $"idem-{suffix}";
        string firstCorrelation = $"idem-first-{suffix}";
        string replayCorrelation = $"idem-replay-{suffix}";
        string conflictCorrelation = $"idem-conflict-{suffix}";

        using HttpClient client = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.admin", "platform.audit.read"));

        using HttpResponseMessage first = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/tenants",
            new { name, planCode = (string?)null, status = "active" },
            firstCorrelation,
            key);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.False(first.Headers.Contains("Idempotency-Replayed"));
        Assert.Equal(firstCorrelation, first.Headers.GetValues("X-Correlation-ID").Single());
        AdminTenantDto firstTenant = (await first.Content.ReadFromJsonAsync<AdminTenantDto>())!;

        using HttpResponseMessage replay = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/tenants",
            new { name, planCode = (string?)null, status = "active" },
            replayCorrelation,
            key);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.True(replay.Headers.Contains("Idempotency-Replayed"));
        Assert.Equal("true", replay.Headers.GetValues("Idempotency-Replayed").Single());
        Assert.Equal(firstCorrelation, replay.Headers.GetValues("X-Correlation-ID").Single());
        AdminTenantDto replayed = (await replay.Content.ReadFromJsonAsync<AdminTenantDto>())!;
        Assert.Equal(firstTenant.Id, replayed.Id);
        Assert.Equal(firstTenant.Name, replayed.Name);

        using HttpResponseMessage conflict = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/tenants",
            new { name = $"{name} different", planCode = (string?)null, status = "active" },
            conflictCorrelation,
            key);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("idempotency_key_conflict", await ReadProblemCodeAsync(conflict));
        Assert.Equal(conflictCorrelation, conflict.Headers.GetValues("X-Correlation-ID").Single());

        using HttpResponseMessage originalAudit = await client.GetAsync(
            $"/v1/admin/changes?correlationId={firstCorrelation}");
        originalAudit.EnsureSuccessStatusCode();
        List<AdminAuditChangeDto>? originalChanges =
            await originalAudit.Content.ReadFromJsonAsync<List<AdminAuditChangeDto>>();
        Assert.NotNull(originalChanges);
        Assert.Single(originalChanges, change => change.ChangeType == "tenant.created");

        using HttpResponseMessage replayAudit = await client.GetAsync(
            $"/v1/admin/changes?correlationId={replayCorrelation}");
        replayAudit.EnsureSuccessStatusCode();
        List<AdminAuditChangeDto>? replayChanges =
            await replayAudit.Content.ReadFromJsonAsync<List<AdminAuditChangeDto>>();
        Assert.NotNull(replayChanges);
        Assert.Empty(replayChanges);

        using HttpResponseMessage conflictAudit = await client.GetAsync(
            $"/v1/admin/changes?correlationId={conflictCorrelation}");
        conflictAudit.EnsureSuccessStatusCode();
        List<AdminAuditChangeDto>? conflictChanges =
            await conflictAudit.Content.ReadFromJsonAsync<List<AdminAuditChangeDto>>();
        Assert.NotNull(conflictChanges);
        Assert.Empty(conflictChanges);

        using HttpResponseMessage listResponse = await client.GetAsync("/v1/admin/tenants");
        listResponse.EnsureSuccessStatusCode();
        List<AdminTenantDto>? tenants =
            await listResponse.Content.ReadFromJsonAsync<List<AdminTenantDto>>();
        Assert.NotNull(tenants);
        Assert.Single(tenants, tenant => tenant.Name == name);
        Assert.DoesNotContain(tenants, tenant => tenant.Name == $"{name} different");
    }

    [SkippableFact]
    public async Task Expired_idempotency_key_does_not_rehydrate_the_old_response()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        string suffix = Guid.NewGuid().ToString("N")[..10];
        string name = $"Expired idempotency tenant {suffix}";
        string key = $"expired-idem-{suffix}";
        string firstCorrelation = $"expired-idem-first-{suffix}";
        string secondCorrelation = $"expired-idem-second-{suffix}";

        using HttpClient client = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.admin", "platform.audit.read"));

        using HttpResponseMessage first = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/tenants",
            new { name, planCode = (string?)null, status = "active" },
            firstCorrelation,
            key);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.False(first.Headers.Contains("Idempotency-Replayed"));
        AdminTenantDto firstTenant = (await first.Content.ReadFromJsonAsync<AdminTenantDto>())!;

        // Move the stored idempotency row into the past. No scheduler is invoked: the retry itself
        // must treat the expired record as absent, delete it and execute the mutation again.
        await using Npgsql.NpgsqlConnection migratorConnection = new(this.fixture.MigratorConnection!);
        await migratorConnection.OpenAsync();
        await using (Npgsql.NpgsqlCommand expire = new(
            "UPDATE platform.idempotency_keys "
            + "SET created_at = now() - interval '2 days', expires_at = now() - interval '1 minute' "
            + "WHERE idempotency_key = @key",
            migratorConnection))
        {
            expire.Parameters.AddWithValue("key", key);
            Assert.Equal(1, await expire.ExecuteNonQueryAsync());
        }

        using HttpResponseMessage second = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/tenants",
            new { name, planCode = (string?)null, status = "active" },
            secondCorrelation,
            key);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.False(second.Headers.Contains("Idempotency-Replayed"));
        Assert.Equal(secondCorrelation, second.Headers.GetValues("X-Correlation-ID").Single());
        AdminTenantDto secondTenant = (await second.Content.ReadFromJsonAsync<AdminTenantDto>())!;

        Assert.NotEqual(firstTenant.Id, secondTenant.Id);
        Assert.Equal(name, secondTenant.Name);

        using HttpResponseMessage replayAudit = await client.GetAsync(
            $"/v1/admin/changes?correlationId={secondCorrelation}");
        replayAudit.EnsureSuccessStatusCode();
        List<AdminAuditChangeDto>? secondChanges =
            await replayAudit.Content.ReadFromJsonAsync<List<AdminAuditChangeDto>>();
        Assert.NotNull(secondChanges);
        Assert.Single(secondChanges, change => change.ChangeType == "tenant.created");
    }

    [SkippableFact]
    public async Task Concurrent_same_idempotency_key_creates_one_tenant_and_replays_once()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        string suffix = Guid.NewGuid().ToString("N")[..10];
        string name = $"Concurrent tenant {suffix}";
        string key = $"concurrent-{suffix}";
        using HttpClient client = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.admin"));

        Task<HttpResponseMessage> firstTask = SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/tenants",
            new { name, planCode = (string?)null, status = "active" },
            $"concurrent-first-{suffix}",
            key);
        Task<HttpResponseMessage> secondTask = SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/tenants",
            new { name, planCode = (string?)null, status = "active" },
            $"concurrent-second-{suffix}",
            key);

        HttpResponseMessage[] responses = await Task.WhenAll(firstTask, secondTask);
        using HttpResponseMessage first = responses[0];
        using HttpResponseMessage second = responses[1];

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal(1, responses.Count(response => response.Headers.Contains("Idempotency-Replayed")));
        HttpResponseMessage original = responses.Single(
            response => !response.Headers.Contains("Idempotency-Replayed"));
        HttpResponseMessage replay = responses.Single(
            response => response.Headers.Contains("Idempotency-Replayed"));
        Assert.Equal(
            original.Headers.GetValues("X-Correlation-ID").Single(),
            replay.Headers.GetValues("X-Correlation-ID").Single());

        using HttpResponseMessage listResponse = await client.GetAsync("/v1/admin/tenants");
        listResponse.EnsureSuccessStatusCode();
        List<AdminTenantDto>? tenants =
            await listResponse.Content.ReadFromJsonAsync<List<AdminTenantDto>>();
        Assert.NotNull(tenants);
        Assert.Single(tenants, tenant => tenant.Name == name);
    }

    [SkippableFact]
    public async Task Admin_mutations_require_valid_idempotency_and_correlation_headers()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        string suffix = Guid.NewGuid().ToString("N")[..10];
        using HttpClient client = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.admin"));

        using HttpResponseMessage missingKey = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/tenants",
            new { name = $"Missing key {suffix}" },
            $"missing-key-{suffix}",
            includeIdempotencyKey: false);
        Assert.Equal(HttpStatusCode.BadRequest, missingKey.StatusCode);
        Assert.Equal("idempotency_key_required", await ReadProblemCodeAsync(missingKey));

        using HttpResponseMessage invalidKey = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/tenants",
            new { name = $"Invalid key {suffix}" },
            $"invalid-key-{suffix}",
            "invalid key");
        Assert.Equal(HttpStatusCode.BadRequest, invalidKey.StatusCode);
        Assert.Equal("idempotency_key_invalid", await ReadProblemCodeAsync(invalidKey));

        using HttpRequestMessage invalidCorrelation = new(HttpMethod.Post, "/v1/admin/tenants")
        {
            Content = JsonContent.Create(new { name = $"Invalid correlation {suffix}" }),
        };
        invalidCorrelation.Headers.TryAddWithoutValidation("X-Correlation-ID", "invalid correlation");
        invalidCorrelation.Headers.Add("Idempotency-Key", $"idem-correlation-{suffix}");
        using HttpResponseMessage invalidCorrelationResponse = await client.SendAsync(invalidCorrelation);
        Assert.Equal(HttpStatusCode.BadRequest, invalidCorrelationResponse.StatusCode);
        Assert.Equal("invalid_correlation_id", await ReadProblemCodeAsync(invalidCorrelationResponse));
        Assert.NotEqual(
            "invalid correlation",
            invalidCorrelationResponse.Headers.GetValues("X-Correlation-ID").Single());
    }

    [SkippableFact]
    public async Task Entitlement_flag_and_kill_switch_toggles_require_a_reason()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        string suffix = Guid.NewGuid().ToString("N")[..10];
        string featureKey = $"avila.test.{suffix}";
        Guid tenantId = Guid.NewGuid();
        using HttpClient client = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.admin"));

        using HttpResponseMessage entitlement = await SendJsonAsync(
            client,
            HttpMethod.Put,
            $"/v1/admin/tenants/{tenantId}/entitlements/{featureKey}",
            new { status = "active", reason = (string?)null },
            $"missing-reason-entitlement-{suffix}");
        Assert.Equal(HttpStatusCode.BadRequest, entitlement.StatusCode);
        Assert.Equal("reason_required", await ReadProblemCodeAsync(entitlement));

        using HttpResponseMessage flag = await SendJsonAsync(
            client,
            HttpMethod.Put,
            $"/v1/admin/tenants/{tenantId}/flags/{featureKey}",
            new { enabled = true, reason = "   " },
            $"missing-reason-flag-{suffix}");
        Assert.Equal(HttpStatusCode.BadRequest, flag.StatusCode);
        Assert.Equal("reason_required", await ReadProblemCodeAsync(flag));

        using HttpResponseMessage killSwitch = await SendJsonAsync(
            client,
            HttpMethod.Put,
            $"/v1/admin/kill-switches/{featureKey}",
            new { enabled = true, reason = (string?)null },
            $"missing-reason-kill-switch-{suffix}");
        Assert.Equal(HttpStatusCode.BadRequest, killSwitch.StatusCode);
        Assert.Equal("reason_required", await ReadProblemCodeAsync(killSwitch));

        using HttpResponseMessage planEntitlement = await SendJsonAsync(
            client,
            HttpMethod.Put,
            $"/v1/admin/plans/plan-{suffix}/entitlements/{featureKey}",
            new { granted = true, reason = (string?)null },
            $"missing-reason-plan-entitlement-{suffix}");
        Assert.Equal(HttpStatusCode.BadRequest, planEntitlement.StatusCode);
        Assert.Equal("reason_required", await ReadProblemCodeAsync(planEntitlement));
    }

    [SkippableFact]
    public async Task Admin_and_audit_scopes_are_separated()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        string suffix = Guid.NewGuid().ToString("N")[..10];
        using HttpClient adminOnly = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.admin"));
        using HttpClient auditOnly = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.audit.read"));
        using HttpClient serviceToken = this.fixture.CreateClient(this.fixture.CreateServiceToken());
        using HttpClient anonymous = this.fixture.CreateAnonymousClient();

        using HttpResponseMessage adminRead = await adminOnly.GetAsync("/v1/admin/tenants");
        adminRead.EnsureSuccessStatusCode();

        using HttpResponseMessage adminWrite = await SendJsonAsync(
            adminOnly,
            HttpMethod.Post,
            "/v1/admin/tenants",
            new { name = $"Scoped write {suffix}" },
            $"admin-write-{suffix}");
        Assert.Equal(HttpStatusCode.Created, adminWrite.StatusCode);

        using HttpResponseMessage adminOnAudit = await adminOnly.GetAsync("/v1/admin/changes");
        Assert.Equal(HttpStatusCode.Forbidden, adminOnAudit.StatusCode);

        using HttpResponseMessage auditOnAdmin = await auditOnly.GetAsync("/v1/admin/tenants");
        Assert.Equal(HttpStatusCode.Forbidden, auditOnAdmin.StatusCode);

        using HttpResponseMessage auditRead = await auditOnly.GetAsync("/v1/admin/changes");
        auditRead.EnsureSuccessStatusCode();

        using HttpResponseMessage auditWrite = await SendJsonAsync(
            auditOnly,
            HttpMethod.Post,
            "/v1/admin/tenants",
            new { name = $"Audit write must fail {suffix}" },
            $"audit-write-{suffix}");
        Assert.Equal(HttpStatusCode.Forbidden, auditWrite.StatusCode);

        using HttpResponseMessage serviceOnAdmin = await serviceToken.GetAsync("/v1/admin/tenants");
        Assert.Equal(HttpStatusCode.Forbidden, serviceOnAdmin.StatusCode);

        using HttpResponseMessage serviceWrite = await SendJsonAsync(
            serviceToken,
            HttpMethod.Post,
            "/v1/admin/tenants",
            new { name = $"Service write must fail {suffix}" },
            $"service-write-{suffix}");
        Assert.Equal(HttpStatusCode.Forbidden, serviceWrite.StatusCode);

        using HttpResponseMessage anonymousWrite = await SendJsonAsync(
            anonymous,
            HttpMethod.Post,
            "/v1/admin/tenants",
            new { name = $"Anonymous write must fail {suffix}" },
            $"anonymous-write-{suffix}");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousWrite.StatusCode);

        using HttpResponseMessage anonymousAudit = await anonymous.GetAsync("/v1/admin/changes");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousAudit.StatusCode);

        using HttpResponseMessage operatorOnEvaluate = await adminOnly.PostAsJsonAsync(
            "/v1/entitlements/evaluate",
            new { capabilities = new[] { "avila.test.none" } });
        Assert.Equal(HttpStatusCode.Forbidden, operatorOnEvaluate.StatusCode);
    }

    [SkippableFact]
    public async Task Database_roles_keep_read_audit_and_idempotency_separate()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");

        await using Npgsql.NpgsqlConnection readConnection = new(this.fixture.ReadConnection);
        await readConnection.OpenAsync();
        await using Npgsql.NpgsqlCommand readAttempt = new(
            "INSERT INTO platform.tenants (name, status) VALUES ('reader must not write', 'pending')",
            readConnection);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => readAttempt.ExecuteNonQueryAsync());

        await using Npgsql.NpgsqlConnection readerIdempotencyConnection = new(this.fixture.ReadConnection);
        await readerIdempotencyConnection.OpenAsync();
        await using Npgsql.NpgsqlCommand readerIdempotency = new(
            "SELECT count(*) FROM platform.idempotency_keys",
            readerIdempotencyConnection);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => readerIdempotency.ExecuteScalarAsync());

        await using Npgsql.NpgsqlConnection adminConnection = new(this.fixture.AdminConnection);
        await adminConnection.OpenAsync();
        await using Npgsql.NpgsqlCommand auditUpdate = new(
            "UPDATE platform.entitlement_changes SET reason = 'must fail' WHERE id = @id",
            adminConnection);
        auditUpdate.Parameters.AddWithValue("id", Guid.Empty);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => auditUpdate.ExecuteNonQueryAsync());

        await using Npgsql.NpgsqlConnection auditorConnection = new(this.fixture.AuditConnection);
        await auditorConnection.OpenAsync();
        await using Npgsql.NpgsqlCommand auditorIdempotency = new(
            "SELECT count(*) FROM platform.idempotency_keys",
            auditorConnection);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => auditorIdempotency.ExecuteScalarAsync());
    }

    [SkippableFact]
    public async Task Audit_pagination_with_same_timestamp_events_is_deterministic()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        string suffix = Guid.NewGuid().ToString("N")[..10];
        string correlationId = $"cursor-{suffix}";
        string setupCorrelationId = $"cursor-setup-{suffix}";

        using HttpClient client = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.admin", "platform.audit.read"));

        // Create the tenant with a different correlation id: the 5 audit rows inserted below are
        // the only ones carrying the test correlation id, so the pagination assertions are exact.
        using HttpResponseMessage tenantResponse = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/tenants",
            new { name = $"Cursor tenant {suffix}" },
            setupCorrelationId,
            $"cursor-tenant-{suffix}");
        tenantResponse.EnsureSuccessStatusCode();
        AdminTenantDto? tenant = await tenantResponse.Content.ReadFromJsonAsync<AdminTenantDto>();
        Assert.NotNull(tenant);

        await using Npgsql.NpgsqlConnection migratorConnection = new(this.fixture.MigratorConnection!);
        await migratorConnection.OpenAsync();
        DateTimeOffset sharedTimestamp = DateTimeOffset.UtcNow;

        // The audit table is append-only (UPDATE is blocked by trigger even for the migrator), so
        // the test inserts 5 rows directly, all sharing one identical occurred_at, to prove the
        // composite (occurred_at, id) cursor neither skips nor repeats rows across pages.
        await using Npgsql.NpgsqlTransaction insertTransaction = await migratorConnection.BeginTransactionAsync();
        for (int index = 0; index < 5; index++)
        {
            await using Npgsql.NpgsqlCommand insertRow = new(
                """
                INSERT INTO platform.entitlement_changes
                    (tenant_id, capability_key, change_type, actor_subject, reason, correlation_id, occurred_at)
                VALUES
                    (@tenant, @capability, 'test.cursor', 'integration-test', 'cursor pagination test', @correlation, @shared)
                """,
                migratorConnection,
                insertTransaction);
            insertRow.Parameters.AddWithValue("tenant", tenant.Id);
            insertRow.Parameters.AddWithValue("capability", $"avila.test.cursor.{index}");
            insertRow.Parameters.AddWithValue("correlation", correlationId);
            insertRow.Parameters.AddWithValue("shared", sharedTimestamp);
            await insertRow.ExecuteNonQueryAsync();
        }

        await insertTransaction.CommitAsync();

        // Page 1: 2 rows of the 5 sharing the same timestamp.
        using HttpResponseMessage pageOneResponse = await client.GetAsync(
            $"/v1/admin/changes?correlationId={correlationId}&limit=2");
        pageOneResponse.EnsureSuccessStatusCode();
        List<JsonElement>? pageOne = await pageOneResponse.Content.ReadFromJsonAsync<List<JsonElement>>();
        Assert.NotNull(pageOne);
        Assert.Equal(2, pageOne.Count);

        string lastOccurredAt = pageOne[^1].GetProperty("occurredAt").GetString()!;
        string lastId = pageOne[^1].GetProperty("id").GetString()!;

        // Page 2: cursor = (occurredAt, id) of the last row of page 1.
        using HttpResponseMessage pageTwoResponse = await client.GetAsync(
            $"/v1/admin/changes?correlationId={correlationId}&limit=2" +
            $"&occurredBefore={Uri.EscapeDataString(lastOccurredAt)}&cursorId={lastId}");
        pageTwoResponse.EnsureSuccessStatusCode();
        List<JsonElement>? pageTwo = await pageTwoResponse.Content.ReadFromJsonAsync<List<JsonElement>>();
        Assert.NotNull(pageTwo);
        Assert.Equal(2, pageTwo.Count);

        // Page 3: the remaining row.
        string lastOccurredAtTwo = pageTwo[^1].GetProperty("occurredAt").GetString()!;
        string lastIdTwo = pageTwo[^1].GetProperty("id").GetString()!;
        using HttpResponseMessage pageThreeResponse = await client.GetAsync(
            $"/v1/admin/changes?correlationId={correlationId}&limit=2" +
            $"&occurredBefore={Uri.EscapeDataString(lastOccurredAtTwo)}&cursorId={lastIdTwo}");
        pageThreeResponse.EnsureSuccessStatusCode();
        List<JsonElement>? pageThree = await pageThreeResponse.Content.ReadFromJsonAsync<List<JsonElement>>();
        Assert.NotNull(pageThree);
        Assert.Single(pageThree);

        // No row may appear twice across the three pages, and together they must cover all 5.
        HashSet<string> seenIds = [];
        foreach (List<JsonElement> page in new[] { pageOne, pageTwo, pageThree })
        {
            foreach (JsonElement change in page)
            {
                string changeId = change.GetProperty("id").GetString()!;
                Assert.True(seenIds.Add(changeId), $"Row {changeId} appeared on two pages.");
            }
        }

        Assert.Equal(5, seenIds.Count);
    }

    [SkippableFact]
    public async Task Audit_cursor_without_occurred_before_is_rejected_with_400()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        string suffix = Guid.NewGuid().ToString("N")[..10];
        using HttpClient client = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.audit.read"));

        using HttpResponseMessage response = await client.GetAsync(
            $"/v1/admin/changes?correlationId=cursor-validation-{suffix}&cursorId={Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_audit_cursor", await ReadProblemCodeAsync(response));
    }

    [SkippableFact]
    public async Task Audit_listing_is_descending_and_ties_break_by_id_descending()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        string suffix = Guid.NewGuid().ToString("N")[..10];
        string correlationId = $"order-{suffix}";
        string setupCorrelationId = $"order-setup-{suffix}";

        using HttpClient client = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.admin", "platform.audit.read"));

        // The tenant creation is audited with a different correlation id so the assertions below
        // only see the rows this test inserts.
        using HttpResponseMessage tenantResponse = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/tenants",
            new { name = $"Order tenant {suffix}" },
            setupCorrelationId,
            $"order-tenant-{suffix}");
        tenantResponse.EnsureSuccessStatusCode();
        AdminTenantDto? tenant = await tenantResponse.Content.ReadFromJsonAsync<AdminTenantDto>();
        Assert.NotNull(tenant);

        await using Npgsql.NpgsqlConnection migratorConnection = new(this.fixture.MigratorConnection!);
        await migratorConnection.OpenAsync();

        // Three rows: two share the newest timestamp (tie), one is older. The listing must be
        // strictly descending by (occurred_at, id) — newest first, ties broken by id descending.
        // Timestamps are truncated to microseconds because timestamptz stores microseconds and
        // .NET ticks include 100 ns units that PostgreSQL would round, breaking equality asserts.
        DateTimeOffset olderTimestamp = TruncateToMicroseconds(DateTimeOffset.UtcNow.AddMinutes(-1));
        DateTimeOffset newerTimestamp = TruncateToMicroseconds(DateTimeOffset.UtcNow);
        Guid tieIdA = Guid.NewGuid();
        Guid tieIdB = Guid.NewGuid();

        (Guid id, DateTimeOffset occurredAt)[] inserts =
        [
            (tieIdA, newerTimestamp),
            (tieIdB, newerTimestamp),
            (Guid.NewGuid(), olderTimestamp),
        ];

        await using Npgsql.NpgsqlTransaction insertTransaction = await migratorConnection.BeginTransactionAsync();
        foreach ((Guid id, DateTimeOffset occurredAt) in inserts)
        {
            await using Npgsql.NpgsqlCommand insertRow = new(
                """
                INSERT INTO platform.entitlement_changes
                    (tenant_id, capability_key, change_type, actor_subject, reason, correlation_id, occurred_at)
                VALUES
                    (@tenant, @capability, 'test.order', 'integration-test', 'ordering test', @correlation, @occurred)
                """,
                migratorConnection,
                insertTransaction);
            insertRow.Parameters.AddWithValue("tenant", tenant.Id);
            insertRow.Parameters.AddWithValue("capability", $"avila.test.order.{id:N}");
            insertRow.Parameters.AddWithValue("correlation", correlationId);
            insertRow.Parameters.AddWithValue("occurred", occurredAt);
            await insertRow.ExecuteNonQueryAsync();
        }

        await insertTransaction.CommitAsync();

        using HttpResponseMessage listResponse = await client.GetAsync(
            $"/v1/admin/changes?correlationId={correlationId}&limit=10");
        listResponse.EnsureSuccessStatusCode();
        List<JsonElement>? changes = await listResponse.Content.ReadFromJsonAsync<List<JsonElement>>();
        Assert.NotNull(changes);
        Assert.Equal(3, changes.Count);

        // Strictly descending composite order: (occurred_at DESC, id DESC).
        for (int index = 1; index < changes.Count; index++)
        {
            DateTimeOffset previous = changes[index - 1].GetProperty("occurredAt").GetDateTimeOffset();
            DateTimeOffset current = changes[index].GetProperty("occurredAt").GetDateTimeOffset();
            Assert.True(
                previous > current
                || (previous == current
                    && string.CompareOrdinal(
                            changes[index - 1].GetProperty("id").GetString()!,
                            changes[index].GetProperty("id").GetString()!) > 0),
                "Rows are not in strict (occurred_at DESC, id DESC) order.");
        }

        // The two tied rows must be adjacent at the top, in id-descending order.
        Assert.True(
            string.CompareOrdinal(
                changes[0].GetProperty("id").GetString()!,
                changes[1].GetProperty("id").GetString()!) > 0,
            "Tied rows are not ordered by id descending.");
        Assert.Equal(newerTimestamp, changes[0].GetProperty("occurredAt").GetDateTimeOffset());
        Assert.Equal(newerTimestamp, changes[1].GetProperty("occurredAt").GetDateTimeOffset());
        Assert.Equal(olderTimestamp, changes[2].GetProperty("occurredAt").GetDateTimeOffset());
    }

    [SkippableFact]
    public async Task Audit_cursor_pagination_works_with_tenant_and_window_filters()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        string suffix = Guid.NewGuid().ToString("N")[..10];
        string correlationId = $"filtered-cursor-{suffix}";
        string setupCorrelationId = $"filtered-cursor-setup-{suffix}";

        using HttpClient client = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.admin", "platform.audit.read"));

        using HttpResponseMessage tenantResponse = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/tenants",
            new { name = $"Filtered cursor tenant {suffix}" },
            setupCorrelationId,
            $"filtered-cursor-tenant-{suffix}");
        tenantResponse.EnsureSuccessStatusCode();
        AdminTenantDto? tenant = await tenantResponse.Content.ReadFromJsonAsync<AdminTenantDto>();
        Assert.NotNull(tenant);

        await using Npgsql.NpgsqlConnection migratorConnection = new(this.fixture.MigratorConnection!);
        await migratorConnection.OpenAsync();
        DateTimeOffset sharedTimestamp = TruncateToMicroseconds(DateTimeOffset.UtcNow);

        // 6 rows for this tenant, all sharing one occurred_at, so the (occurred_at, id) cursor is
        // exercised together with the tenantId and time-window filters of the real query.
        await using Npgsql.NpgsqlTransaction insertTransaction = await migratorConnection.BeginTransactionAsync();
        for (int index = 0; index < 6; index++)
        {
            await using Npgsql.NpgsqlCommand insertRow = new(
                """
                INSERT INTO platform.entitlement_changes
                    (tenant_id, capability_key, change_type, actor_subject, reason, correlation_id, occurred_at)
                VALUES
                    (@tenant, @capability, 'test.filtered_cursor', 'integration-test', 'filtered cursor test', @correlation, @shared)
                """,
                migratorConnection,
                insertTransaction);
            insertRow.Parameters.AddWithValue("tenant", tenant.Id);
            insertRow.Parameters.AddWithValue("capability", $"avila.test.filtered.{index}");
            insertRow.Parameters.AddWithValue("correlation", correlationId);
            insertRow.Parameters.AddWithValue("shared", sharedTimestamp);
            await insertRow.ExecuteNonQueryAsync();
        }

        await insertTransaction.CommitAsync();

        DateTimeOffset windowStart = sharedTimestamp.AddMinutes(-1);
        HashSet<string> seenIds = [];
        string? cursorOccurredAt = null;
        string? cursorId = null;

        // Paginate 2 rows at a time; the cursor carries occurredBefore + cursorId while the
        // tenantId and occurredAfter filters stay applied on every page.
        for (int page = 0; page < 5; page++)
        {
            string path = $"/v1/admin/changes?tenantId={tenant.Id}&correlationId={correlationId}"
                + $"&occurredAfter={Uri.EscapeDataString(windowStart.ToString("O"))}&limit=2";
            if (cursorId is not null)
            {
                path += $"&occurredBefore={Uri.EscapeDataString(cursorOccurredAt!)}&cursorId={cursorId}";
            }

            using HttpResponseMessage pageResponse = await client.GetAsync(path);
            pageResponse.EnsureSuccessStatusCode();
            List<JsonElement>? rows = await pageResponse.Content.ReadFromJsonAsync<List<JsonElement>>();
            Assert.NotNull(rows);
            Assert.True(rows.Count <= 2);

            foreach (JsonElement change in rows)
            {
                string changeId = change.GetProperty("id").GetString()!;
                Assert.True(seenIds.Add(changeId), $"Row {changeId} appeared twice.");
            }

            if (rows.Count < 2)
            {
                break;
            }

            cursorOccurredAt = rows[^1].GetProperty("occurredAt").GetString();
            cursorId = rows[^1].GetProperty("id").GetString();
        }

        Assert.Equal(6, seenIds.Count);
    }

    [SkippableFact]
    public async Task Audit_pagination_with_tenant_app_and_bounded_window_is_complete()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");
        string suffix = Guid.NewGuid().ToString("N")[..10];
        string correlationId = $"combined-{suffix}";
        string setupCorrelationId = $"combined-setup-{suffix}";

        using HttpClient client = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.admin", "platform.audit.read"));

        // The tenant creation is audited with a different correlation id so the assertions below
        // only see the rows this test inserts.
        using HttpResponseMessage tenantResponse = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/v1/admin/tenants",
            new { name = $"Combined filters tenant {suffix}" },
            setupCorrelationId,
            $"combined-tenant-{suffix}");
        tenantResponse.EnsureSuccessStatusCode();
        AdminTenantDto? tenant = await tenantResponse.Content.ReadFromJsonAsync<AdminTenantDto>();
        Assert.NotNull(tenant);

        await using Npgsql.NpgsqlConnection migratorConnection = new(this.fixture.MigratorConnection!);
        await migratorConnection.OpenAsync();

        // Resolve the seeded app ids (migration 0001 seeds avila, bplaboral, convenciones).
        Guid avilaAppId;
        Guid convencionesAppId;
        await using (Npgsql.NpgsqlCommand lookupApps = new(
            "SELECT key, id FROM platform.apps WHERE key IN ('avila', 'convenciones')",
            migratorConnection))
        {
            await using Npgsql.NpgsqlDataReader appReader = await lookupApps.ExecuteReaderAsync();
            avilaAppId = Guid.Empty;
            convencionesAppId = Guid.Empty;
            while (await appReader.ReadAsync())
            {
                if (appReader.GetString(0) == "avila")
                {
                    avilaAppId = appReader.GetGuid(1);
                }
                else
                {
                    convencionesAppId = appReader.GetGuid(1);
                }
            }
        }

        Assert.NotEqual(Guid.Empty, avilaAppId);
        Assert.NotEqual(Guid.Empty, convencionesAppId);

        // Timestamps are truncated to microseconds because timestamptz stores microseconds and
        // .NET ticks include 100 ns units that PostgreSQL would round, breaking equality asserts.
        DateTimeOffset windowStart = TruncateToMicroseconds(DateTimeOffset.UtcNow.AddMinutes(-10));
        DateTimeOffset insideTimestamp = TruncateToMicroseconds(DateTimeOffset.UtcNow.AddMinutes(-5));
        DateTimeOffset windowEnd = TruncateToMicroseconds(DateTimeOffset.UtcNow.AddMinutes(10));

        // 8 rows inside the window: 5 for (tenant, avila) sharing one timestamp (tie) and 3 for
        // (tenant, convenciones) sharing another. 2 more rows sit outside the window (before the
        // start, after the end) and must never be returned. The combined-filter query is
        // tenantId + appKey + occurredAfter + occurredBefore with the (occurred_at, id) cursor.
        (Guid appId, DateTimeOffset occurredAt)[] inserts =
        [
            (avilaAppId, insideTimestamp),
            (avilaAppId, insideTimestamp),
            (avilaAppId, insideTimestamp),
            (avilaAppId, insideTimestamp),
            (avilaAppId, insideTimestamp),
            (convencionesAppId, insideTimestamp.AddSeconds(1)),
            (convencionesAppId, insideTimestamp.AddSeconds(1)),
            (convencionesAppId, insideTimestamp.AddSeconds(1)),
            (avilaAppId, windowStart.AddMinutes(-1)),        // before the window: excluded
            (convencionesAppId, windowEnd.AddMinutes(1)),    // after the window: excluded
        ];

        await using Npgsql.NpgsqlTransaction insertTransaction = await migratorConnection.BeginTransactionAsync();
        foreach ((Guid appId, DateTimeOffset occurredAt) in inserts)
        {
            await using Npgsql.NpgsqlCommand insertRow = new(
                """
                INSERT INTO platform.entitlement_changes
                    (tenant_id, app_id, capability_key, change_type, actor_subject, reason, correlation_id, occurred_at)
                VALUES
                    (@tenant, @app, @capability, 'test.combined_filters', 'integration-test', 'combined filter test', @correlation, @occurred)
                """,
                migratorConnection,
                insertTransaction);
            insertRow.Parameters.AddWithValue("tenant", tenant.Id);
            insertRow.Parameters.AddWithValue("app", appId);
            insertRow.Parameters.AddWithValue("capability", $"avila.test.combined.{Guid.NewGuid():N}");
            insertRow.Parameters.AddWithValue("correlation", correlationId);
            insertRow.Parameters.AddWithValue("occurred", occurredAt);
            await insertRow.ExecuteNonQueryAsync();
        }

        await insertTransaction.CommitAsync();

        HashSet<string> seenIds = [];
        DateTimeOffset? cursorOccurredAt = null;
        string? cursorId = null;
        int pages = 0;

        // Paginate 3 rows at a time (5 expected rows => 2 pages: 3 + 2). Every page keeps the
        // combined filter: tenantId + appKey + occurredAfter + occurredBefore. The cursor carries
        // the (occurred_at, id) of the last row of the previous page in occurredBefore/cursorId;
        // the window end is only used on the first page because every row before the cursor is
        // inside the window by construction, and the endpoint rejects a duplicated occurredBefore.
        while (true)
        {
            string path = $"/v1/admin/changes?tenantId={tenant.Id}&appKey=avila"
                + $"&correlationId={correlationId}"
                + $"&occurredAfter={Uri.EscapeDataString(windowStart.ToString("O"))}"
                + $"&occurredBefore={Uri.EscapeDataString((cursorOccurredAt ?? windowEnd).ToString("O"))}"
                + "&limit=3";
            if (cursorId is not null)
            {
                path += $"&cursorId={cursorId}";
            }

            using HttpResponseMessage pageResponse = await client.GetAsync(path);
            pageResponse.EnsureSuccessStatusCode();
            List<JsonElement>? rows = await pageResponse.Content.ReadFromJsonAsync<List<JsonElement>>();
            Assert.NotNull(rows);
            Assert.True(rows.Count <= 3);

            foreach (JsonElement change in rows)
            {
                string changeId = change.GetProperty("id").GetString()!;
                Assert.True(seenIds.Add(changeId), $"Row {changeId} appeared twice.");
                Assert.Equal("avila", change.GetProperty("appKey").GetString());
                Assert.Equal(tenant.Id, change.GetProperty("tenantId").GetGuid());
            }

            pages++;
            if (rows.Count < 3)
            {
                break;
            }

            cursorOccurredAt = rows[^1].GetProperty("occurredAt").GetDateTimeOffset();
            cursorId = rows[^1].GetProperty("id").GetString();
            Assert.True(pages < 10, "Pagination did not terminate.");
        }

        Assert.Equal(2, pages);
        Assert.Equal(5, seenIds.Count);

        // Gap check: the convenciones rows share the correlation id but not the app filter, so
        // they must be absent from every page; the outside-window rows must be absent too.
        using HttpResponseMessage convencionesResponse = await client.GetAsync(
            $"/v1/admin/changes?tenantId={tenant.Id}&appKey=convenciones&correlationId={correlationId}"
            + $"&occurredAfter={Uri.EscapeDataString(windowStart.ToString("O"))}"
            + $"&occurredBefore={Uri.EscapeDataString(windowEnd.ToString("O"))}&limit=10");
        convencionesResponse.EnsureSuccessStatusCode();
        List<JsonElement>? convencionesRows =
            await convencionesResponse.Content.ReadFromJsonAsync<List<JsonElement>>();
        Assert.NotNull(convencionesRows);
        Assert.Equal(3, convencionesRows.Count);
        Assert.All(
            convencionesRows,
            row => Assert.Equal("convenciones", row.GetProperty("appKey").GetString()));
        Assert.Equal(0, convencionesRows.Select(row => row.GetProperty("id").GetString())
            .Count(id => seenIds.Contains(id!)));
    }

    [SkippableFact]
    public async Task Audit_changes_rejects_malformed_and_duplicated_query_parameters_with_400()
    {
        Skip.If(!this.fixture.IsConfigured, "Integration database is not configured.");

        using HttpClient client = this.fixture.CreateClient(
            this.fixture.CreateOperatorToken("platform.audit.read"));

        // Duplicated window/cursor parameters used to reach ASP.NET's automatic binding of
        // DateTimeOffset?/Guid? and surface as an unhandled 500. They are malformed requests and
        // must be answered with a consistent 400 problem document.
        (string Query, string ExpectedCode)[] malformedCases =
        [
            ("occurredAfter=2026-01-01T00:00:00Z&occurredAfter=2026-01-02T00:00:00Z", "invalid_audit_filter"),
            ("occurredBefore=2026-01-01T00:00:00Z&occurredBefore=2026-01-02T00:00:00Z", "invalid_audit_filter"),
            ("cursorId=not-a-guid", "invalid_audit_cursor"),
            ("tenantId=not-a-guid", "invalid_audit_filter"),
            ("occurredAfter=not-a-timestamp", "invalid_audit_window"),
            ("occurredBefore=not-a-timestamp", "invalid_audit_window"),
            ("limit=abc", "invalid_limit"),
            ("limit=0", "invalid_limit"),
            ("limit=501", "invalid_limit"),
            ("cursorId=11111111-1111-1111-1111-111111111111", "invalid_audit_cursor"),
        ];

        foreach ((string query, string expectedCode) in malformedCases)
        {
            using HttpResponseMessage response = await client.GetAsync($"/v1/admin/changes?{query}");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal(expectedCode, await ReadProblemCodeAsync(response));
        }
    }

    private static DateTimeOffset TruncateToMicroseconds(DateTimeOffset value)
    {
        long ticks = value.UtcTicks;
        return new DateTimeOffset(ticks - (ticks % 10), value.Offset);
    }

    private static async Task<AdminTenantFeaturesResponse> GetFeaturesAsync(HttpClient client, Guid tenantId)
    {
        AdminTenantFeaturesResponse? response = await client.GetFromJsonAsync<AdminTenantFeaturesResponse>(
            $"/v1/admin/tenants/{tenantId}/features");
        Assert.NotNull(response);
        return response;
    }

    private static async Task<string?> ReadProblemCodeAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.TryGetProperty("code", out JsonElement code)
            ? code.GetString()
            : null;
    }

    private static async Task<HttpResponseMessage> SendJsonAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        object body,
        string correlationId,
        string? idempotencyKey = null,
        bool includeIdempotencyKey = true)
    {
        HttpRequestMessage request = new(method, path)
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Add("X-Correlation-ID", correlationId);
        if (includeIdempotencyKey)
        {
            request.Headers.Add(
                "Idempotency-Key",
                idempotencyKey ?? Guid.NewGuid().ToString("N"));
        }

        return await client.SendAsync(request);
    }
}
