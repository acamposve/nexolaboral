-- 0002_reference_catalogs.sql
--
-- Reference data owned by the platform. These tables are global, read-only for applications
-- and contain no tenant business rows. ADR-004 defines the catalog contract and the document
-- storage pattern, which lives in each application's own database rather than here.

BEGIN;

CREATE TABLE platform.countries (
    id          uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    code        text        NOT NULL,
    name        text        NOT NULL,
    is_active   boolean     NOT NULL DEFAULT true,
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),

    CONSTRAINT countries_code_format      CHECK (code ~ '^[A-Z]{2}$'),
    CONSTRAINT countries_name_not_blank   CHECK (btrim(name) <> '')
);

CREATE UNIQUE INDEX countries_code_key ON platform.countries (code);
CREATE UNIQUE INDEX countries_name_key ON platform.countries (lower(name));

CREATE TABLE platform.states (
    id          uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    country_id  uuid        NOT NULL,
    code        text,
    name        text        NOT NULL,
    is_active   boolean     NOT NULL DEFAULT true,
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),

    CONSTRAINT states_country_fk       FOREIGN KEY (country_id)
        REFERENCES platform.countries (id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT states_name_not_blank   CHECK (btrim(name) <> ''),
    CONSTRAINT states_code_format      CHECK (code IS NULL OR code ~ '^[A-Z0-9-]+$'),
    CONSTRAINT states_id_country_key   UNIQUE (id, country_id)
);

CREATE UNIQUE INDEX states_country_name_key
    ON platform.states (country_id, lower(name));

CREATE UNIQUE INDEX states_country_code_key
    ON platform.states (country_id, code)
    WHERE code IS NOT NULL;

CREATE TABLE platform.municipalities (
    id          uuid        PRIMARY KEY DEFAULT gen_random_uuid(),
    state_id    uuid        NOT NULL,
    name        text        NOT NULL,
    is_active   boolean     NOT NULL DEFAULT true,
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),

    CONSTRAINT municipalities_state_fk      FOREIGN KEY (state_id)
        REFERENCES platform.states (id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT municipalities_name_not_blank CHECK (btrim(name) <> ''),
    CONSTRAINT municipalities_id_state_key  UNIQUE (id, state_id)
);

CREATE UNIQUE INDEX municipalities_state_name_key
    ON platform.municipalities (state_id, lower(name));

CREATE TABLE platform.currencies (
    code          text        PRIMARY KEY,
    numeric_code  text,
    name          text        NOT NULL,
    minor_units   smallint    NOT NULL DEFAULT 2,
    is_active     boolean     NOT NULL DEFAULT true,
    created_at    timestamptz NOT NULL DEFAULT now(),
    updated_at    timestamptz NOT NULL DEFAULT now(),

    CONSTRAINT currencies_code_format       CHECK (code ~ '^[A-Z]{3}$'),
    CONSTRAINT currencies_numeric_format    CHECK (numeric_code IS NULL OR numeric_code ~ '^[0-9]{3}$'),
    CONSTRAINT currencies_name_not_blank    CHECK (btrim(name) <> ''),
    CONSTRAINT currencies_minor_units_range CHECK (minor_units BETWEEN 0 AND 4)
);

CREATE TRIGGER countries_set_updated_at
    BEFORE UPDATE ON platform.countries
    FOR EACH ROW EXECUTE FUNCTION platform.set_updated_at();

CREATE TRIGGER states_set_updated_at
    BEFORE UPDATE ON platform.states
    FOR EACH ROW EXECUTE FUNCTION platform.set_updated_at();

CREATE TRIGGER municipalities_set_updated_at
    BEFORE UPDATE ON platform.municipalities
    FOR EACH ROW EXECUTE FUNCTION platform.set_updated_at();

CREATE TRIGGER currencies_set_updated_at
    BEFORE UPDATE ON platform.currencies
    FOR EACH ROW EXECUTE FUNCTION platform.set_updated_at();

GRANT SELECT ON
    platform.countries,
    platform.states,
    platform.municipalities,
    platform.currencies
TO platform_app;

COMMIT;
