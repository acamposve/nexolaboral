-- 0005_admin_idempotency.sql
--
-- F0.2: transactional idempotency for administrative mutations.
--
-- The admin API requires Idempotency-Key on every mutation under /v1/admin. A key is scoped to
-- (operation, actor_subject, idempotency_key); the same key with the same request hash replays the
-- stored response, while the same key with another request is rejected with 409. The record is
-- written in the same transaction as the configuration change and its audit row.
--
-- This is an operational table, not an append-only audit log. It is accessible only to
-- platform_admin; platform_app, platform_auditor and platform_audit_writer receive no grant.

BEGIN;

CREATE TABLE platform.idempotency_keys (
    id                 uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    operation          text        NOT NULL,
    actor_subject      text        NOT NULL,
    idempotency_key    text        NOT NULL,
    request_hash       text        NOT NULL,
    correlation_id     text        NOT NULL,
    response_status    integer     NOT NULL,
    response_body      jsonb       NOT NULL,
    created_at         timestamptz NOT NULL DEFAULT now(),
    expires_at         timestamptz NOT NULL,

    CONSTRAINT idempotency_keys_operation_not_blank CHECK (btrim(operation) <> ''),
    CONSTRAINT idempotency_keys_actor_not_blank CHECK (btrim(actor_subject) <> ''),
    CONSTRAINT idempotency_keys_key_format CHECK (idempotency_key ~ '^[A-Za-z0-9._:-]{1,128}$'),
    CONSTRAINT idempotency_keys_hash_format CHECK (request_hash ~ '^[0-9a-f]{64}$'),
    CONSTRAINT idempotency_keys_correlation_format CHECK (correlation_id ~ '^[A-Za-z0-9._:-]{1,128}$'),
    CONSTRAINT idempotency_keys_status_range CHECK (response_status BETWEEN 200 AND 299),
    CONSTRAINT idempotency_keys_expiry_after_creation CHECK (expires_at > created_at)
);

CREATE UNIQUE INDEX idempotency_keys_operation_actor_key
    ON platform.idempotency_keys (operation, actor_subject, idempotency_key);

CREATE INDEX idempotency_keys_expires_idx
    ON platform.idempotency_keys (expires_at);

GRANT SELECT, INSERT, UPDATE, DELETE ON platform.idempotency_keys TO platform_admin;

COMMIT;
