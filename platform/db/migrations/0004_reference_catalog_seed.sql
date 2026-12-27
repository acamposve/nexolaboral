-- 0004_reference_catalog_seed.sql
--
-- Curated initial reference data. This is deliberately a small, reviewed subset, not a claim of a
-- complete global census:
--   * four countries and four currencies used by the three applications;
--   * all 23 Venezuelan states plus Distrito Capital (ISO 3166-2:VE codes);
--   * municipalities for Distrito Capital, Miranda and Carabobo.
--
-- The statements are idempotent: re-running the file does not duplicate rows. More countries,
-- states and municipalities must be curated and reviewed in a later migration.

BEGIN;

INSERT INTO platform.countries (code, name)
VALUES
    ('VE', 'Venezuela'),
    ('US', 'Estados Unidos'),
    ('ES', 'España'),
    ('CO', 'Colombia')
ON CONFLICT (code) DO NOTHING;

INSERT INTO platform.currencies (code, numeric_code, name, minor_units)
VALUES
    ('VES', '928', 'Bolívar venezolano', 2),
    ('USD', '840', 'Dólar estadounidense', 2),
    ('EUR', '978', 'Euro', 2),
    ('COP', '170', 'Peso colombiano', 2)
ON CONFLICT (code) DO NOTHING;

INSERT INTO platform.states (country_id, code, name)
SELECT country.id, input.code, input.name
FROM (VALUES
    ('VE-A', 'Distrito Capital'),
    ('VE-B', 'Anzoátegui'),
    ('VE-C', 'Apure'),
    ('VE-D', 'Aragua'),
    ('VE-E', 'Barinas'),
    ('VE-F', 'Bolívar'),
    ('VE-G', 'Carabobo'),
    ('VE-H', 'Cojedes'),
    ('VE-I', 'Falcón'),
    ('VE-J', 'Guárico'),
    ('VE-K', 'Lara'),
    ('VE-L', 'Mérida'),
    ('VE-M', 'Miranda'),
    ('VE-N', 'Monagas'),
    ('VE-O', 'Nueva Esparta'),
    ('VE-P', 'Portuguesa'),
    ('VE-R', 'Sucre'),
    ('VE-S', 'Táchira'),
    ('VE-T', 'Trujillo'),
    ('VE-U', 'Yaracuy'),
    ('VE-V', 'Zulia'),
    ('VE-W', 'La Guaira'),
    ('VE-X', 'Amazonas'),
    ('VE-Y', 'Delta Amacuro')
) AS input(code, name)
JOIN platform.countries country ON country.code = 'VE'
WHERE NOT EXISTS (
    SELECT 1
    FROM platform.states existing
    WHERE existing.country_id = country.id
      AND lower(existing.name) = lower(input.name)
);

INSERT INTO platform.municipalities (state_id, name)
SELECT state.id, input.name
FROM (VALUES
    -- Distrito Capital
    ('Distrito Capital', 'Libertador'),

    -- Miranda (21 municipios)
    ('Miranda', 'Acevedo'),
    ('Miranda', 'Andrés Bello'),
    ('Miranda', 'Baruta'),
    ('Miranda', 'Brión'),
    ('Miranda', 'Buroz'),
    ('Miranda', 'Carrizal'),
    ('Miranda', 'Chacao'),
    ('Miranda', 'Cristóbal Rojas'),
    ('Miranda', 'El Hatillo'),
    ('Miranda', 'Guaicaipuro'),
    ('Miranda', 'Independencia'),
    ('Miranda', 'Lander'),
    ('Miranda', 'Los Salias'),
    ('Miranda', 'Páez'),
    ('Miranda', 'Paz Castillo'),
    ('Miranda', 'Pedro Gual'),
    ('Miranda', 'Plaza'),
    ('Miranda', 'Simón Bolívar'),
    ('Miranda', 'Sucre'),
    ('Miranda', 'Urdaneta'),
    ('Miranda', 'Zamora'),

    -- Carabobo (14 municipios)
    ('Carabobo', 'Bejuma'),
    ('Carabobo', 'Carlos Arvelo'),
    ('Carabobo', 'Diego Ibarra'),
    ('Carabobo', 'Guacara'),
    ('Carabobo', 'Juan José Mora'),
    ('Carabobo', 'Libertador'),
    ('Carabobo', 'Los Guayos'),
    ('Carabobo', 'Miranda'),
    ('Carabobo', 'Montalbán'),
    ('Carabobo', 'Naguanagua'),
    ('Carabobo', 'Puerto Cabello'),
    ('Carabobo', 'San Diego'),
    ('Carabobo', 'San Joaquín'),
    ('Carabobo', 'Valencia')
) AS input(state_name, name)
JOIN platform.states state ON lower(state.name) = lower(input.state_name)
JOIN platform.countries country ON country.id = state.country_id AND country.code = 'VE'
WHERE NOT EXISTS (
    SELECT 1
    FROM platform.municipalities existing
    WHERE existing.state_id = state.id
      AND lower(existing.name) = lower(input.name)
);

COMMIT;
