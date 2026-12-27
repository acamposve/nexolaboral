-- Bootstrap role for the platform API.
--
-- This file is intentionally free of passwords. The deployment creates the role with LOGIN and
-- a secret supplied from the environment; locally the role may be created NOLOGIN and altered
-- by the operator for a smoke test. The role is not the table owner and has no BYPASSRLS.

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'platform_app') THEN
        CREATE ROLE platform_app NOLOGIN;
    END IF;
END
$$;

COMMENT ON ROLE platform_app IS
    'Read-only control-plane API role. Tenant-scoped tables use RLS through app.tenant_id.';
