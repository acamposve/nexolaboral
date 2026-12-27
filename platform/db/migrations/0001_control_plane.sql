-- 0001_control_plane.sql
--
-- Initial control plane for NexoLaboral Platform.
-- PostgreSQL is the only persistence target. This migration contains no app business tables and
-- no cross-app foreign keys. The platform database is owned by the platform, not by the apps.

BEGIN;

CREATE SCHEMA IF NOT EXISTS platform;

CREATE OR REPLACE FUNCTION platform.set_updated_at()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    NEW.updated_at = now();
    RETURN NEW;
END;
$$;

CREATE OR REPLACE FUNCTION platform.reject_append_only_mutation()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    RAISE EXCEPTION 'platform.% is append-only', TG_TABLE_NAME
        USING ERRCODE = '55000';
END;
$$;

-- -------------------------------------------------------------------------------------
-- Plans and applications
-- -------------------------------------------------------------------------------------

CREATE TABLE platform.plans (
    code        text        PRIMARY KEY,
    name        text        NOT NULL,
    status      text        NOT NULL DEFAULT 'active',
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),

    CONSTRAINT plans_code_format      CHECK (code ~ '^[a-z][a-z0-9_-]*$'),
    CONSTRAINT plans_name_not_blank   CHECK (btrim(name) <> ''),
    CONSTRAINT plans_status_allowed   CHECK (status IN ('active', 'retired'))
);

CREATE TABLE platform.apps (
    id          uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    key         text        NOT NULL,
    name        text        NOT NULL,
    status      text        NOT NULL DEFAULT 'active',
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),

    CONSTRAINT apps_key_format      CHECK (key ~ '^[a-z][a-z0-9_-]*$'),
    CONSTRAINT apps_name_not_blank  CHECK (btrim(name) <> ''),
    CONSTRAINT apps_status_allowed  CHECK (status IN ('active', 'suspended', 'retired'))
);

CREATE UNIQUE INDEX apps_key_key ON platform.apps (key);

-- -------------------------------------------------------------------------------------
-- Platform users and memberships
--
-- Identity is implemented in a later iteration (ADR-001). This table is the stable subject row
-- that memberships and account links will reference; it stores no password or token.
-- -------------------------------------------------------------------------------------

CREATE TABLE platform.users (
    id            uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    email         text        NOT NULL,
    display_name  text        NOT NULL,
    status        text        NOT NULL DEFAULT 'active',
    created_at    timestamptz NOT NULL DEFAULT now(),
    updated_at    timestamptz NOT NULL DEFAULT now(),

    CONSTRAINT users_email_not_blank      CHECK (btrim(email) <> ''),
    CONSTRAINT users_display_not_blank    CHECK (btrim(display_name) <> ''),
    CONSTRAINT users_status_allowed       CHECK (status IN ('active', 'suspended', 'disabled'))
);

CREATE UNIQUE INDEX users_email_key ON platform.users (lower(email));

-- -------------------------------------------------------------------------------------
-- Tenants and app mappings
-- -------------------------------------------------------------------------------------

CREATE TABLE platform.tenants (
    id          uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    name        text        NOT NULL,
    status      text        NOT NULL DEFAULT 'pending',
    plan_code   text,
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),

    CONSTRAINT tenants_name_not_blank  CHECK (btrim(name) <> ''),
    CONSTRAINT tenants_status_allowed  CHECK (status IN ('pending', 'active', 'suspended', 'closing', 'closed')),
    CONSTRAINT tenants_plan_fk         FOREIGN KEY (plan_code)
        REFERENCES platform.plans (code) ON DELETE RESTRICT ON UPDATE RESTRICT
);

CREATE TABLE platform.tenant_apps (
    tenant_id            uuid        NOT NULL,
    app_id               uuid        NOT NULL,
    external_tenant_ref  text        NOT NULL,
    status               text        NOT NULL DEFAULT 'active',
    created_at           timestamptz NOT NULL DEFAULT now(),
    updated_at           timestamptz NOT NULL DEFAULT now(),

    CONSTRAINT tenant_apps_pk            PRIMARY KEY (tenant_id, app_id),
    CONSTRAINT tenant_apps_tenant_fk     FOREIGN KEY (tenant_id)
        REFERENCES platform.tenants (id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT tenant_apps_app_fk        FOREIGN KEY (app_id)
        REFERENCES platform.apps (id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT tenant_apps_ref_not_blank CHECK (btrim(external_tenant_ref) <> ''),
    CONSTRAINT tenant_apps_status_allowed CHECK (status IN ('active', 'suspended', 'retired'))
);

CREATE UNIQUE INDEX tenant_apps_app_external_ref_key
    ON platform.tenant_apps (app_id, external_tenant_ref);

CREATE TABLE platform.memberships (
    user_id         uuid        NOT NULL,
    tenant_id       uuid        NOT NULL,
    role_template   text        NOT NULL,
    status          text        NOT NULL DEFAULT 'active',
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),

    CONSTRAINT memberships_pk            PRIMARY KEY (user_id, tenant_id),
    CONSTRAINT memberships_user_fk       FOREIGN KEY (user_id)
        REFERENCES platform.users (id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT memberships_tenant_fk     FOREIGN KEY (tenant_id)
        REFERENCES platform.tenants (id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT memberships_role_format   CHECK (role_template ~ '^[a-z][a-z0-9_]*$'),
    CONSTRAINT memberships_status_allowed CHECK (status IN ('active', 'suspended', 'revoked'))
);

CREATE INDEX memberships_tenant_idx ON platform.memberships (tenant_id);

-- -------------------------------------------------------------------------------------
-- Entitlements, feature definitions and kill switches
-- -------------------------------------------------------------------------------------

CREATE TABLE platform.feature_definitions (
    key              text        PRIMARY KEY,
    app_id           uuid        NOT NULL,
    name             text        NOT NULL,
    description      text,
    default_enabled  boolean     NOT NULL DEFAULT false,
    created_at       timestamptz NOT NULL DEFAULT now(),
    updated_at       timestamptz NOT NULL DEFAULT now(),

    CONSTRAINT feature_definitions_app_fk     FOREIGN KEY (app_id)
        REFERENCES platform.apps (id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT feature_definitions_key_format CHECK (key ~ '^[a-z][a-z0-9_.-]*$'),
    CONSTRAINT feature_definitions_name       CHECK (btrim(name) <> '')
);

CREATE INDEX feature_definitions_app_idx ON platform.feature_definitions (app_id);

CREATE TABLE platform.plan_entitlements (
    plan_code        text        NOT NULL,
    capability_key   text        NOT NULL,
    created_at       timestamptz NOT NULL DEFAULT now(),

    CONSTRAINT plan_entitlements_pk          PRIMARY KEY (plan_code, capability_key),
    CONSTRAINT plan_entitlements_plan_fk     FOREIGN KEY (plan_code)
        REFERENCES platform.plans (code) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT plan_entitlements_capability_fk FOREIGN KEY (capability_key)
        REFERENCES platform.feature_definitions (key) ON DELETE RESTRICT ON UPDATE RESTRICT
);

CREATE TABLE platform.tenant_entitlements (
    id               uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id        uuid        NOT NULL,
    capability_key   text        NOT NULL,
    status           text        NOT NULL DEFAULT 'active',
    effective_from   timestamptz NOT NULL DEFAULT now(),
    expires_at       timestamptz,
    source           text,
    reason           text,
    created_by       uuid,
    created_at       timestamptz NOT NULL DEFAULT now(),
    updated_at       timestamptz NOT NULL DEFAULT now(),

    CONSTRAINT tenant_entitlements_tenant_fk FOREIGN KEY (tenant_id)
        REFERENCES platform.tenants (id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT tenant_entitlements_capability_fk FOREIGN KEY (capability_key)
        REFERENCES platform.feature_definitions (key) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT tenant_entitlements_creator_fk FOREIGN KEY (created_by)
        REFERENCES platform.users (id) ON DELETE SET NULL ON UPDATE RESTRICT,
    CONSTRAINT tenant_entitlements_status_allowed CHECK (status IN ('active', 'suspended', 'revoked')),
    CONSTRAINT tenant_entitlements_expiry CHECK (expires_at IS NULL OR expires_at > effective_from)
);

CREATE UNIQUE INDEX tenant_entitlements_tenant_capability_key
    ON platform.tenant_entitlements (tenant_id, capability_key);

CREATE TABLE platform.tenant_feature_flags (
    id             uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id      uuid        NOT NULL,
    feature_key    text        NOT NULL,
    enabled        boolean     NOT NULL,
    effective_from timestamptz NOT NULL DEFAULT now(),
    expires_at     timestamptz,
    reason         text,
    updated_by     uuid,
    created_at     timestamptz NOT NULL DEFAULT now(),
    updated_at     timestamptz NOT NULL DEFAULT now(),

    CONSTRAINT tenant_feature_flags_tenant_fk FOREIGN KEY (tenant_id)
        REFERENCES platform.tenants (id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT tenant_feature_flags_feature_fk FOREIGN KEY (feature_key)
        REFERENCES platform.feature_definitions (key) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT tenant_feature_flags_updater_fk FOREIGN KEY (updated_by)
        REFERENCES platform.users (id) ON DELETE SET NULL ON UPDATE RESTRICT,
    CONSTRAINT tenant_feature_flags_expiry CHECK (expires_at IS NULL OR expires_at > effective_from)
);

CREATE UNIQUE INDEX tenant_feature_flags_tenant_feature_key
    ON platform.tenant_feature_flags (tenant_id, feature_key);

CREATE TABLE platform.global_kill_switches (
    key         text        PRIMARY KEY,
    enabled     boolean     NOT NULL DEFAULT false,
    reason      text,
    updated_by  uuid,
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),

    CONSTRAINT global_kill_switches_key_not_blank CHECK (btrim(key) <> ''),
    CONSTRAINT global_kill_switches_updater_fk FOREIGN KEY (updated_by)
        REFERENCES platform.users (id) ON DELETE SET NULL ON UPDATE RESTRICT
);

-- -------------------------------------------------------------------------------------
-- Append-only change log for entitlements, flags and kill switches
-- -------------------------------------------------------------------------------------

CREATE TABLE platform.entitlement_changes (
    id             uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id      uuid,
    app_id         uuid,
    capability_key text,
    change_type    text        NOT NULL,
    actor_user_id  uuid,
    before_state   jsonb,
    after_state    jsonb,
    reason         text,
    correlation_id text,
    occurred_at    timestamptz NOT NULL DEFAULT now(),

    CONSTRAINT entitlement_changes_tenant_fk FOREIGN KEY (tenant_id)
        REFERENCES platform.tenants (id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT entitlement_changes_app_fk FOREIGN KEY (app_id)
        REFERENCES platform.apps (id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT entitlement_changes_actor_fk FOREIGN KEY (actor_user_id)
        REFERENCES platform.users (id) ON DELETE SET NULL ON UPDATE RESTRICT,
    CONSTRAINT entitlement_changes_type_not_blank CHECK (btrim(change_type) <> '')
);

CREATE INDEX entitlement_changes_tenant_time_idx
    ON platform.entitlement_changes (tenant_id, occurred_at DESC);

CREATE INDEX entitlement_changes_app_time_idx
    ON platform.entitlement_changes (app_id, occurred_at DESC);

CREATE INDEX entitlement_changes_occurred_idx
    ON platform.entitlement_changes (occurred_at DESC);

-- -------------------------------------------------------------------------------------
-- updated_at triggers
-- -------------------------------------------------------------------------------------

CREATE TRIGGER plans_set_updated_at
    BEFORE UPDATE ON platform.plans
    FOR EACH ROW EXECUTE FUNCTION platform.set_updated_at();

CREATE TRIGGER apps_set_updated_at
    BEFORE UPDATE ON platform.apps
    FOR EACH ROW EXECUTE FUNCTION platform.set_updated_at();

CREATE TRIGGER users_set_updated_at
    BEFORE UPDATE ON platform.users
    FOR EACH ROW EXECUTE FUNCTION platform.set_updated_at();

CREATE TRIGGER tenants_set_updated_at
    BEFORE UPDATE ON platform.tenants
    FOR EACH ROW EXECUTE FUNCTION platform.set_updated_at();

CREATE TRIGGER tenant_apps_set_updated_at
    BEFORE UPDATE ON platform.tenant_apps
    FOR EACH ROW EXECUTE FUNCTION platform.set_updated_at();

CREATE TRIGGER memberships_set_updated_at
    BEFORE UPDATE ON platform.memberships
    FOR EACH ROW EXECUTE FUNCTION platform.set_updated_at();

CREATE TRIGGER feature_definitions_set_updated_at
    BEFORE UPDATE ON platform.feature_definitions
    FOR EACH ROW EXECUTE FUNCTION platform.set_updated_at();

CREATE TRIGGER tenant_entitlements_set_updated_at
    BEFORE UPDATE ON platform.tenant_entitlements
    FOR EACH ROW EXECUTE FUNCTION platform.set_updated_at();

CREATE TRIGGER tenant_feature_flags_set_updated_at
    BEFORE UPDATE ON platform.tenant_feature_flags
    FOR EACH ROW EXECUTE FUNCTION platform.set_updated_at();

CREATE TRIGGER global_kill_switches_set_updated_at
    BEFORE UPDATE ON platform.global_kill_switches
    FOR EACH ROW EXECUTE FUNCTION platform.set_updated_at();

CREATE TRIGGER entitlement_changes_append_only
    BEFORE UPDATE OR DELETE ON platform.entitlement_changes
    FOR EACH ROW EXECUTE FUNCTION platform.reject_append_only_mutation();

CREATE TRIGGER entitlement_changes_no_truncate
    BEFORE TRUNCATE ON platform.entitlement_changes
    FOR EACH STATEMENT EXECUTE FUNCTION platform.reject_append_only_mutation();

-- -------------------------------------------------------------------------------------
-- RLS for tenant-scoped control-plane tables
--
-- The platform API runs as platform_app (not the owner) and sets app.tenant_id locally inside
-- the transaction. The global registry tables (tenants, apps, plans, feature definitions, plan
-- entitlements and kill switches) are intentionally platform-global; apps never receive a
-- database connection to this database.
-- -------------------------------------------------------------------------------------

ALTER TABLE platform.tenant_apps ENABLE ROW LEVEL SECURITY;
ALTER TABLE platform.tenant_apps FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant_isolation ON platform.tenant_apps
    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

ALTER TABLE platform.memberships ENABLE ROW LEVEL SECURITY;
ALTER TABLE platform.memberships FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant_isolation ON platform.memberships
    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

ALTER TABLE platform.tenant_entitlements ENABLE ROW LEVEL SECURITY;
ALTER TABLE platform.tenant_entitlements FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant_isolation ON platform.tenant_entitlements
    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

ALTER TABLE platform.tenant_feature_flags ENABLE ROW LEVEL SECURITY;
ALTER TABLE platform.tenant_feature_flags FORCE ROW LEVEL SECURITY;
CREATE POLICY tenant_isolation ON platform.tenant_feature_flags
    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

-- -------------------------------------------------------------------------------------
-- API grants (least privilege; no writes for the F0 evaluation endpoint)
-- -------------------------------------------------------------------------------------

GRANT USAGE ON SCHEMA platform TO platform_app;

GRANT SELECT ON
    platform.plans,
    platform.apps,
    platform.tenants,
    platform.feature_definitions,
    platform.plan_entitlements,
    platform.global_kill_switches
TO platform_app;

GRANT SELECT ON
    platform.tenant_apps,
    platform.memberships,
    platform.tenant_entitlements,
    platform.tenant_feature_flags
TO platform_app;

-- -------------------------------------------------------------------------------------
-- Registered applications (infrastructure seed; no tenant data)
-- -------------------------------------------------------------------------------------

INSERT INTO platform.apps (key, name)
VALUES
    ('avila', 'Ávila ERP'),
    ('bplaboral', 'BP Laboral'),
    ('convenciones', 'Convenciones')
ON CONFLICT (key) DO NOTHING;

COMMIT;
