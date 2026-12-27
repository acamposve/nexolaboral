-- 0003_admin_roles_and_audit.sql
--
-- Introduces the administrative write path and the audit writer without giving the read/evaluation
-- role any write privilege. The runtime role separation is documented in docs/DB_ROLES.md.
--
-- Design:
--   platform_app       SELECT only; tenant isolation via app.tenant_id
--   platform_admin     DML on control-plane configuration; RLS sees every tenant via current_user
--   platform_audit_writer NOLOGIN grant group; INSERT-only on the append-only audit table
--   platform_auditor   SELECT-only audit reader
--   platform_migrator  schema owner / migration runner; not used by the API

BEGIN;

ALTER TABLE platform.entitlement_changes
    ADD COLUMN IF NOT EXISTS actor_subject text;

ALTER TABLE platform.entitlement_changes
    DROP CONSTRAINT IF EXISTS entitlement_changes_actor_subject_not_blank;
ALTER TABLE platform.entitlement_changes
    ADD CONSTRAINT entitlement_changes_actor_subject_not_blank
    CHECK (actor_subject IS NULL OR btrim(actor_subject) <> '');

CREATE INDEX IF NOT EXISTS entitlement_changes_correlation_idx
    ON platform.entitlement_changes (correlation_id)
    WHERE correlation_id IS NOT NULL;

-- Replace the four tenant-isolation policies with a version that also recognizes the dedicated
-- administrative role. The matching is by current_user (not by a client-set GUC), so a connection
-- authenticated as platform_app cannot impersonate the admin role without membership.
DROP POLICY IF EXISTS tenant_isolation ON platform.tenant_apps;
CREATE POLICY tenant_isolation ON platform.tenant_apps
    USING (
        current_user = 'platform_admin'
        OR tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
    )
    WITH CHECK (
        current_user = 'platform_admin'
        OR tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
    );

DROP POLICY IF EXISTS tenant_isolation ON platform.memberships;
CREATE POLICY tenant_isolation ON platform.memberships
    USING (
        current_user = 'platform_admin'
        OR tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
    )
    WITH CHECK (
        current_user = 'platform_admin'
        OR tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
    );

DROP POLICY IF EXISTS tenant_isolation ON platform.tenant_entitlements;
CREATE POLICY tenant_isolation ON platform.tenant_entitlements
    USING (
        current_user = 'platform_admin'
        OR tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
    )
    WITH CHECK (
        current_user = 'platform_admin'
        OR tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
    );

DROP POLICY IF EXISTS tenant_isolation ON platform.tenant_feature_flags;
CREATE POLICY tenant_isolation ON platform.tenant_feature_flags
    USING (
        current_user = 'platform_admin'
        OR tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
    )
    WITH CHECK (
        current_user = 'platform_admin'
        OR tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
    );

-- -------------------------------------------------------------------------------------
-- Schema usage and privileges
-- -------------------------------------------------------------------------------------

GRANT USAGE ON SCHEMA platform TO platform_admin, platform_auditor, platform_audit_writer;

-- Administrative writer: read + mutate the configuration tables that the admin API owns.
-- No DELETE on tenant-scoped configuration (lifecycle is expressed by status/effective dates);
-- plan_entitlements can be revoked, which is represented by deleting that one join row.
GRANT SELECT ON platform.apps TO platform_admin;

GRANT SELECT, INSERT, UPDATE ON
    platform.plans,
    platform.tenants,
    platform.tenant_apps,
    platform.feature_definitions,
    platform.tenant_entitlements,
    platform.tenant_feature_flags,
    platform.global_kill_switches
TO platform_admin;

GRANT SELECT, INSERT, DELETE ON platform.plan_entitlements TO platform_admin;

-- Audit: the writer role can append; it cannot modify or delete. The trigger on the table rejects
-- UPDATE/DELETE for every role, and no UPDATE/DELETE grant exists.
GRANT INSERT ON platform.entitlement_changes TO platform_audit_writer;

-- Audit reader: read the append-only log and the tiny context needed to name the tenant/app.
GRANT SELECT ON
    platform.entitlement_changes,
    platform.tenants,
    platform.apps
TO platform_auditor;

COMMIT;
