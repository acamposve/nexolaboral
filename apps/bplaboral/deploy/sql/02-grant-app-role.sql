\set ON_ERROR_STOP on

-- The migrator owns the schema objects. The runtime role must never become owner and keeps
-- NOBYPASSRLS; only these explicit DML/sequence/function grants are added.
GRANT USAGE, CREATE ON SCHEMA public TO bplaboral_migrator;
GRANT USAGE ON SCHEMA public TO bplaboral_app;

GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO bplaboral_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO bplaboral_app;
GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA public TO bplaboral_app;

ALTER DEFAULT PRIVILEGES FOR ROLE bplaboral_migrator IN SCHEMA public
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO bplaboral_app;
ALTER DEFAULT PRIVILEGES FOR ROLE bplaboral_migrator IN SCHEMA public
    GRANT USAGE, SELECT ON SEQUENCES TO bplaboral_app;
ALTER DEFAULT PRIVILEGES FOR ROLE bplaboral_migrator IN SCHEMA public
    GRANT EXECUTE ON FUNCTIONS TO bplaboral_app;
