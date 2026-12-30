-- =====================================================================
-- 20261230000100_audit_actor_detach.sql
--
-- Allow the internal ON DELETE SET NULL update of audit_entry.actor_id
-- (issue #47). The append-only contract (ADR-019) protects the *content*
-- of the audit log: module, entity, action, states, changes and timestamps
-- must never be rewritten. The actor link is not content: it is a reference
-- to an account that the domain may legitimately remove (staging teardown,
-- account deletion). The old trigger rejected every UPDATE, which made any
-- account with audit rows undeletable and left the staging teardown unable
-- to remove the exercise users.
--
-- The trigger now permits exactly one mutation shape: setting actor_id to
-- null. Every other column must be unchanged, and the new value must be
-- null. Anything else still raises. DELETE remains rejected outright, so
-- rows can never be removed or rewritten; the log still outlives its
-- entities (ADR-019).
-- =====================================================================

create or replace function platform.audit_entry_guard()
returns trigger
language plpgsql
as $$
begin
    if tg_op = 'DELETE' then
        raise exception 'table %.% is append-only and rejects %',
            tg_table_schema, tg_table_name, tg_op
            using errcode = 'restrict_violation';
    end if;

    -- UPDATE: only the actor-detach shape is allowed (actor_id -> null),
    -- with every other column identical. Anything else is a rewrite of
    -- history and is rejected.
    if new.actor_id is not null
        or old.module is distinct from new.module
        or old.entity_type is distinct from new.entity_type
        or old.entity_id is distinct from new.entity_id
        or old.action is distinct from new.action
        or old.from_state is distinct from new.from_state
        or old.to_state is distinct from new.to_state
        or old.changes is distinct from new.changes
        or old.correlation_id is distinct from new.correlation_id
        or old.occurred_at is distinct from new.occurred_at
        or old.id is distinct from new.id
    then
        raise exception 'table %.% is append-only and rejects % (only actor detach is permitted)',
            tg_table_schema, tg_table_name, tg_op
            using errcode = 'restrict_violation';
    end if;

    return new;
end;
$$;

-- Replace the blanket reject_mutation trigger with the scoped guard.
drop trigger audit_entry_append_only on platform.audit_entry;
create trigger audit_entry_append_only
    before update or delete on platform.audit_entry
    for each row execute function platform.audit_entry_guard();

comment on function platform.audit_entry_guard() is
  'BEFORE UPDATE OR DELETE on platform.audit_entry: the log is append-only (ADR-019). '
  'DELETE is always rejected. UPDATE is rejected except for the single actor-detach shape '
  '(actor_id set to null, every other column unchanged), which is the internal effect of '
  'user_account.actor_id ON DELETE SET NULL when an account is removed (issue #47). The audit '
  'content itself remains immutable.';
