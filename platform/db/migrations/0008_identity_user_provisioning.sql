-- H-1: the platform_admin runtime role provisions and compensates platform users.
--
-- 0007 granted only SELECT on platform.memberships because the OIDC provider only needed the
-- tenant_id claim. User provisioning now creates a membership for a new subject and removes all
-- memberships before a compensating user delete; both are administrative writes under the existing
-- RLS policy that admits current_user = 'platform_admin'.

BEGIN;

GRANT INSERT, DELETE ON platform.memberships TO platform_admin;

COMMIT;
