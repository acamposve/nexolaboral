-- 0006_audit_cursor_index.sql
--
-- Dedicated index for the deterministic audit cursor introduced in F0.4. The audit listing
-- (/v1/admin/changes) paginates with the composite keyset cursor (occurred_at, id):
--
--     ORDER BY ec.occurred_at DESC, ec.id DESC
--     ... AND (ec.occurred_at < @occurred_before
--              OR (ec.occurred_at = @occurred_before AND ec.id < @cursor_id))
--
-- The existing entitlement_changes_occurred_idx (occurred_at DESC) resolves the ORDER BY but
-- cannot resolve the id tie-break, so rows sharing occurred_at with the cursor require a filter
-- after fetching. This index makes the composite cursor fully index-resolved: the scan stops
-- exactly at the cursor position, with no post-filter on id.
--
-- Non-concurrent on purpose: the audit table is small in F0 and the migrator runs in a
-- maintenance window. For a large production table, apply this as CREATE INDEX CONCURRENTLY
-- (outside a transaction) instead.

BEGIN;

CREATE INDEX IF NOT EXISTS entitlement_changes_cursor_idx
    ON platform.entitlement_changes (occurred_at DESC, id DESC);

COMMIT;
