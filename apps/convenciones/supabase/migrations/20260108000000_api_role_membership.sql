-- =====================================================================================
-- 20260108000000 - SET membership for the API's role switch
--
-- The API opens a pooled connection as the configured database user and runs `set role app_api`
-- (or `anon`) per request, so RLS and the capability guards evaluate the caller's role rather than
-- the login's.
--
-- PostgreSQL 16 changed role grants: the creator of a role receives ADMIN but not SET, and
-- `set role` requires SET. On the hosted PostgreSQL deployment this surfaced as `42501 permission
-- denied to set role "app_api"` after the first deployment. Granting SET explicitly fixes it, on a
-- hosted instance and on a plain PostgreSQL instance alike. Re-running the grant is harmless: it updates the options.
-- =====================================================================================
do $$
begin
    -- The migration/deployment user is also the API's connection user in this deployment. Grant
    -- the role switch to it explicitly; a dedicated migrator/API split must grant the API role too.
    execute format('grant app_api to %I with inherit true, set true', current_user);
    execute format('grant anon to %I with inherit true, set true', current_user);
    execute format('grant authenticated to %I with inherit true, set true', current_user);

    if exists (select 1 from pg_roles where rolname = 'postgres') then
        execute 'grant app_api to postgres with inherit true, set true';
        execute 'grant anon to postgres with inherit true, set true';
        execute 'grant authenticated to postgres with inherit true, set true';
    end if;
end $$;
