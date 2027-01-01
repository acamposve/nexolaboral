\set ON_ERROR_STOP on

\getenv migrator_password BPLABORAL_MIGRATOR_PASSWORD
\getenv app_password BPLABORAL_APP_PASSWORD

SELECT format(
    'CREATE ROLE %I LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS PASSWORD %L',
    'bplaboral_migrator',
    :'migrator_password')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bplaboral_migrator')
\gexec

SELECT format(
    'ALTER ROLE %I WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS PASSWORD %L',
    'bplaboral_migrator',
    :'migrator_password')
\gexec

SELECT format(
    'CREATE ROLE %I LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS PASSWORD %L',
    'bplaboral_app',
    :'app_password')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'bplaboral_app')
\gexec

SELECT format(
    'ALTER ROLE %I WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS PASSWORD %L',
    'bplaboral_app',
    :'app_password')
\gexec

SELECT format('CREATE DATABASE %I OWNER %I', 'bplaboral', 'bplaboral_migrator')
WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = 'bplaboral')
\gexec

ALTER DATABASE bplaboral OWNER TO bplaboral_migrator;

REVOKE ALL ON DATABASE bplaboral FROM PUBLIC;
GRANT CONNECT ON DATABASE bplaboral TO bplaboral_migrator, bplaboral_app;
