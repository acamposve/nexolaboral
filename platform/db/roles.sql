-- Bootstrap roles for the platform database.
--
-- This file is intentionally free of passwords. The deployment creates runtime roles with LOGIN
-- and secrets supplied from the environment; locally the roles may be created NOLOGIN and altered
-- by the operator for a smoke test. None of these roles is the table owner or has BYPASSRLS.
--
-- Runtime role model (see docs/DB_ROLES.md):
--   platform_app          read/evaluate/catalog role (SELECT only; RLS via app.tenant_id)
--   platform_admin        administrative write role (DML; RLS via current_user = platform_admin)
--   platform_audit_writer append-only audit grant group (NOLOGIN; inherited by platform_admin)
--   platform_auditor      audit read role (SELECT on append-only audit and context tables)
--   platform_migrator     schema owner / migration runner; not used by the API

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'platform_app') THEN
        CREATE ROLE platform_app NOLOGIN;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'platform_admin') THEN
        CREATE ROLE platform_admin NOLOGIN;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'platform_auditor') THEN
        CREATE ROLE platform_auditor NOLOGIN;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'platform_audit_writer') THEN
        CREATE ROLE platform_audit_writer NOLOGIN;
    END IF;
END
$$;

-- Audit insert is granted to the narrow grant group and inherited by the admin role. The audit
-- table has no UPDATE/DELETE grant and a trigger rejects those operations for every role.
GRANT platform_audit_writer TO platform_admin;

COMMENT ON ROLE platform_app IS
    'Read-only runtime role for evaluation and catalogs. SELECT only; RLS via app.tenant_id.';
COMMENT ON ROLE platform_admin IS
    'Administrative runtime role. DML on control-plane configuration; audit insert via platform_audit_writer. No DDL, no BYPASSRLS.';
COMMENT ON ROLE platform_audit_writer IS
    'NOLOGIN grant group for append-only audit inserts. Inherited by platform_admin.';
COMMENT ON ROLE platform_auditor IS
    'Read-only audit role. SELECT on entitlement_changes plus tenant/app context; no writes.';
