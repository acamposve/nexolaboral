-- Synthetic smoke data for local/stage validation. NEVER apply to production and never load
-- client data. The two tenants exist to exercise tenant-scoped reads and the fail-closed
-- evaluation path. Run manually after the migrations:
--
--   psql -v ON_ERROR_STOP=1 -f db/dev/0001_smoke_data.sql

BEGIN;

INSERT INTO platform.plans (code, name, status)
VALUES ('stage-demo', 'Stage demo plan', 'active')
ON CONFLICT (code) DO NOTHING;

INSERT INTO platform.tenants (id, name, status, plan_code)
VALUES
    ('11111111-1111-1111-1111-111111111111', 'Stage Tenant A', 'active', 'stage-demo'),
    ('22222222-2222-2222-2222-222222222222', 'Stage Tenant B', 'active', 'stage-demo')
ON CONFLICT (id) DO NOTHING;

INSERT INTO platform.tenant_apps (tenant_id, app_id, external_tenant_ref, status)
SELECT tenant_id, app.id, external_ref, 'active'
FROM (VALUES
    ('11111111-1111-1111-1111-111111111111'::uuid, 'avila', 'stage-avila-a'),
    ('22222222-2222-2222-2222-222222222222'::uuid, 'avila', 'stage-avila-b')
) AS input(tenant_id, app_key, external_ref)
JOIN platform.apps app ON app.key = input.app_key
ON CONFLICT (tenant_id, app_id) DO NOTHING;

INSERT INTO platform.feature_definitions (key, app_id, name, default_enabled)
SELECT feature_key, app.id, feature_name, default_enabled
FROM (VALUES
    ('avila.sales.invoice.issue', 'avila', 'Issue sales invoices', false),
    ('avila.inventory.stock.read', 'avila', 'Read inventory stock', true)
) AS feature(feature_key, app_key, feature_name, default_enabled)
JOIN platform.apps app ON app.key = feature.app_key
ON CONFLICT (key) DO NOTHING;

INSERT INTO platform.plan_entitlements (plan_code, capability_key)
VALUES
    ('stage-demo', 'avila.sales.invoice.issue'),
    ('stage-demo', 'avila.inventory.stock.read')
ON CONFLICT (plan_code, capability_key) DO NOTHING;

INSERT INTO platform.tenant_entitlements (tenant_id, capability_key, status)
VALUES
    ('11111111-1111-1111-1111-111111111111', 'avila.sales.invoice.issue', 'active'),
    ('11111111-1111-1111-1111-111111111111', 'avila.inventory.stock.read', 'active'),
    ('22222222-2222-2222-2222-222222222222', 'avila.sales.invoice.issue', 'active'),
    ('22222222-2222-2222-2222-222222222222', 'avila.inventory.stock.read', 'active')
ON CONFLICT (tenant_id, capability_key) DO NOTHING;

INSERT INTO platform.tenant_feature_flags (tenant_id, feature_key, enabled)
VALUES
    ('11111111-1111-1111-1111-111111111111', 'avila.sales.invoice.issue', true)
ON CONFLICT (tenant_id, feature_key) DO NOTHING;

COMMIT;
