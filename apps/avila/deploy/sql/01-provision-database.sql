\set ON_ERROR_STOP on

\getenv migrator_password AVILA_MIGRATOR_PASSWORD
\getenv app_password AVILA_APP_PASSWORD
\getenv identity_password AVILA_IDENTITY_PASSWORD
\getenv platform_password AVILA_PLATFORM_PASSWORD

SELECT format(
    'CREATE ROLE %I LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS PASSWORD %L',
    'avila_migrator',
    :'migrator_password')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'avila_migrator')
\gexec

SELECT format(
    'ALTER ROLE %I WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS PASSWORD %L',
    'avila_migrator',
    :'migrator_password')
\gexec

SELECT format(
    'CREATE ROLE %I LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS PASSWORD %L',
    'avila_app',
    :'app_password')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'avila_app')
\gexec

SELECT format(
    'ALTER ROLE %I WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS PASSWORD %L',
    'avila_app',
    :'app_password')
\gexec

SELECT format(
    'CREATE ROLE %I LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS PASSWORD %L',
    'avila_identity',
    :'identity_password')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'avila_identity')
\gexec

SELECT format(
    'ALTER ROLE %I WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS PASSWORD %L',
    'avila_identity',
    :'identity_password')
\gexec

SELECT format(
    'CREATE ROLE %I LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS PASSWORD %L',
    'avila_platform',
    :'platform_password')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'avila_platform')
\gexec

SELECT format(
    'ALTER ROLE %I WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS PASSWORD %L',
    'avila_platform',
    :'platform_password')
\gexec

SELECT format('CREATE DATABASE %I OWNER %I', 'avila', 'avila_migrator')
WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = 'avila')
\gexec

ALTER DATABASE avila OWNER TO avila_migrator;

REVOKE ALL ON DATABASE avila FROM PUBLIC;
GRANT CONNECT ON DATABASE avila
    TO avila_migrator, avila_app, avila_identity, avila_platform;
