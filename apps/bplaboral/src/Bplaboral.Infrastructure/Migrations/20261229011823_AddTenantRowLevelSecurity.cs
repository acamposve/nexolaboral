using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bplaboral.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTenantRowLevelSecurity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
            CREATE OR REPLACE FUNCTION public.bplaboral_is_platform_admin()
            RETURNS boolean
            LANGUAGE sql
            STABLE
            SET search_path = pg_catalog
            AS $$
                SELECT coalesce(current_setting('app.is_platform_admin', true), '') = 'true';
            $$;

            CREATE OR REPLACE FUNCTION public.bplaboral_is_authenticated()
            RETURNS boolean
            LANGUAGE sql
            STABLE
            SET search_path = pg_catalog
            AS $$
                SELECT coalesce(current_setting('app.is_authenticated', true), '') = 'true';
            $$;

            CREATE OR REPLACE FUNCTION public.bplaboral_is_customer()
            RETURNS boolean
            LANGUAGE sql
            STABLE
            SET search_path = pg_catalog
            AS $$
                SELECT public.bplaboral_is_authenticated()
                    AND coalesce(current_setting('app.tenant_kind', true), '') = 'Customer';
            $$;

            CREATE OR REPLACE FUNCTION public.bplaboral_current_tenant_id()
            RETURNS bigint
            LANGUAGE sql
            STABLE
            SET search_path = pg_catalog
            AS $$
                SELECT nullif(current_setting('app.tenant_id', true), '')::bigint;
            $$;

            CREATE OR REPLACE FUNCTION public.bplaboral_identity_lookup_allows()
            RETURNS boolean
            LANGUAGE sql
            STABLE
            SET search_path = pg_catalog
            AS $$
                SELECT coalesce(current_setting('app.identity_lookup', true), '') = 'true';
            $$;

            CREATE OR REPLACE FUNCTION public.bplaboral_tenant_allows(row_tenant_id bigint)
            RETURNS boolean
            LANGUAGE sql
            STABLE
            SET search_path = pg_catalog, public
            AS $$
                SELECT public.bplaboral_is_platform_admin()
                    OR (public.bplaboral_is_customer()
                        AND row_tenant_id = public.bplaboral_current_tenant_id());
            $$;

            CREATE OR REPLACE FUNCTION public.bplaboral_catalog_allows(
                row_tenant_id bigint,
                is_active boolean,
                is_shared boolean)
            RETURNS boolean
            LANGUAGE sql
            STABLE
            SET search_path = pg_catalog, public
            AS $$
                SELECT public.bplaboral_is_platform_admin()
                    OR (public.bplaboral_is_authenticated()
                        AND is_active
                        AND (is_shared
                            OR (public.bplaboral_is_customer()
                                AND row_tenant_id = public.bplaboral_current_tenant_id())));
            $$;

            CREATE OR REPLACE FUNCTION public.bplaboral_company_allows(row_company_id bigint)
            RETURNS boolean
            LANGUAGE sql
            STABLE
            SET search_path = pg_catalog, public
            AS $$
                SELECT EXISTS (
                    SELECT 1
                    FROM public.companies c
                    WHERE c."Id" = row_company_id
                      AND public.bplaboral_tenant_allows(c."TenantId"));
            $$;

            CREATE OR REPLACE FUNCTION public.bplaboral_salary_scale_allows(row_salary_scale_id bigint)
            RETURNS boolean
            LANGUAGE sql
            STABLE
            SET search_path = pg_catalog, public
            AS $$
                SELECT EXISTS (
                    SELECT 1
                    FROM public.company_salary_scales s
                    JOIN public.companies c ON c."Id" = s."CompanyId"
                    WHERE s."Id" = row_salary_scale_id
                      AND public.bplaboral_tenant_allows(c."TenantId"));
            $$;
            """);

            // Direct tenant_id tables: the tenant column is the row's authority. Every table gets
            // ENABLE + FORCE plus a tenant policy; no table uses an unconditional USING (true).
            migrationBuilder.Sql(
                """
            DO $$
            DECLARE
                target_table text;
            BEGIN
                FOREACH target_table IN ARRAY ARRAY[
                    'benefits',
                    'benefit_level_assignments',
                    'benefit_level_audits',
                    'benefits_import_staging_rows',
                    'organizational_levels',
                    'companies',
                    'glossary_entries',
                    'interest_links',
                    'stored_documents',
                    'departments',
                    'job_descriptions',
                    'job_description_items',
                    'job_roles',
                    'user_department_access',
                    'imported_valuations',
                    'legacy_import_staging_rows',
                    'legacy_import_targets',
                    'slice2_import_staging_rows',
                    'export_audits',
                    'user_management_audits',
                    'compensation_period_inputs',
                    'legacy_month_codes',
                    'payroll_entries',
                    'payroll_import_staging_rows',
                    'periods',
                    'period_audits',
                    'performance_competencies',
                    'performance_evaluations',
                    'performance_import_staging_rows',
                    'performance_objectives',
                    'performance_evaluation_revisions',
                    'performance_tasks',
                    'performance_task_revisions',
                    'job_valuations',
                    'salary_band_audits',
                    'salary_band_parameters'
                ]
                LOOP
                    EXECUTE format('ALTER TABLE public.%I ENABLE ROW LEVEL SECURITY', target_table);
                    EXECUTE format('ALTER TABLE public.%I FORCE ROW LEVEL SECURITY', target_table);
                    EXECUTE format('DROP POLICY IF EXISTS tenant_isolation ON public.%I', target_table);
                    EXECUTE format(
                        'CREATE POLICY tenant_isolation ON public.%I USING (public.bplaboral_tenant_allows("TenantId")) WITH CHECK (public.bplaboral_tenant_allows("TenantId"))',
                        target_table);
                END LOOP;
            END $$;
            """);

            // Identity tables: authentication and e-mail uniqueness need a narrow cross-tenant
            // lookup. The flag is set by the identity services on the server, never by the client.
            migrationBuilder.Sql(
                """
            ALTER TABLE public.tenants ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.tenants FORCE ROW LEVEL SECURITY;
            DROP POLICY IF EXISTS tenant_isolation ON public.tenants;
            CREATE POLICY tenant_isolation ON public.tenants
                USING (
                    public.bplaboral_is_platform_admin()
                    OR (public.bplaboral_is_customer()
                        AND "Id" = public.bplaboral_current_tenant_id())
                    OR public.bplaboral_identity_lookup_allows())
                WITH CHECK (
                    public.bplaboral_is_platform_admin()
                    OR (public.bplaboral_is_customer()
                        AND "Id" = public.bplaboral_current_tenant_id())
                    OR public.bplaboral_identity_lookup_allows());

            ALTER TABLE public.app_users ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.app_users FORCE ROW LEVEL SECURITY;
            DROP POLICY IF EXISTS tenant_isolation ON public.app_users;
            CREATE POLICY tenant_isolation ON public.app_users
                USING (
                    public.bplaboral_tenant_allows("TenantId")
                    OR public.bplaboral_identity_lookup_allows())
                WITH CHECK (
                    public.bplaboral_tenant_allows("TenantId")
                    OR public.bplaboral_identity_lookup_allows());

            ALTER TABLE public.catalog_items ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.catalog_items FORCE ROW LEVEL SECURITY;
            DROP POLICY IF EXISTS tenant_isolation ON public.catalog_items;
            CREATE POLICY tenant_isolation ON public.catalog_items
                USING (
                    public.bplaboral_catalog_allows("TenantId", "IsActive", "IsShared"))
                WITH CHECK (
                    public.bplaboral_is_platform_admin()
                    OR (public.bplaboral_is_customer()
                        AND "TenantId" = public.bplaboral_current_tenant_id()
                        AND NOT "IsShared"));
            """);

            // Company-derived tables have no TenantId of their own; ownership is proven through the
            // company. The salary-band table is one join deeper through company_salary_scales.
            migrationBuilder.Sql(
                """
            DO $$
            DECLARE
                target_table text;
            BEGIN
                FOREACH target_table IN ARRAY ARRAY[
                    'company_matrices',
                    'company_product_services',
                    'company_profile_audits',
                    'company_sectors',
                    'company_salary_scales'
                ]
                LOOP
                    EXECUTE format('ALTER TABLE public.%I ENABLE ROW LEVEL SECURITY', target_table);
                    EXECUTE format('ALTER TABLE public.%I FORCE ROW LEVEL SECURITY', target_table);
                    EXECUTE format('DROP POLICY IF EXISTS tenant_isolation ON public.%I', target_table);
                    EXECUTE format(
                        'CREATE POLICY tenant_isolation ON public.%I USING (public.bplaboral_company_allows("CompanyId")) WITH CHECK (public.bplaboral_company_allows("CompanyId"))',
                        target_table);
                END LOOP;

                FOREACH target_table IN ARRAY ARRAY[
                    'company_salary_scale_bands'
                ]
                LOOP
                    EXECUTE format('ALTER TABLE public.%I ENABLE ROW LEVEL SECURITY', target_table);
                    EXECUTE format('ALTER TABLE public.%I FORCE ROW LEVEL SECURITY', target_table);
                    EXECUTE format('DROP POLICY IF EXISTS tenant_isolation ON public.%I', target_table);
                    EXECUTE format(
                        'CREATE POLICY tenant_isolation ON public.%I USING (public.bplaboral_salary_scale_allows("SalaryScaleId")) WITH CHECK (public.bplaboral_salary_scale_allows("SalaryScaleId"))',
                        target_table);
                END LOOP;
            END $$;
            """);

            // Platform-operational/global tables have no canonical tenant column. They remain
            // platform-admin-only rather than silently open to every tenant.
            migrationBuilder.Sql(
                """
            DO $$
            DECLARE
                target_table text;
            BEGIN
                FOREACH target_table IN ARRAY ARRAY[
                    'benefits_import_quarantine_records',
                    'benefits_legacy_archive',
                    'legacy_import_batches',
                    'legacy_quarantine_records',
                    'slice2_import_quarantine',
                    'payroll_import_quarantine_records',
                    'performance_import_quarantine_records',
                    'valuation_score_snapshots'
                ]
                LOOP
                    EXECUTE format('ALTER TABLE public.%I ENABLE ROW LEVEL SECURITY', target_table);
                    EXECUTE format('ALTER TABLE public.%I FORCE ROW LEVEL SECURITY', target_table);
                    EXECUTE format('DROP POLICY IF EXISTS tenant_isolation ON public.%I', target_table);
                    EXECUTE format(
                        'CREATE POLICY tenant_isolation ON public.%I USING (public.bplaboral_is_platform_admin()) WITH CHECK (public.bplaboral_is_platform_admin())',
                        target_table);
                END LOOP;
            END $$;
            """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
            DO $$
            DECLARE
                target_table text;
            BEGIN
                FOREACH target_table IN ARRAY ARRAY[
                    'benefits',
                    'benefit_level_assignments',
                    'benefit_level_audits',
                    'benefits_import_staging_rows',
                    'organizational_levels',
                    'companies',
                    'glossary_entries',
                    'interest_links',
                    'stored_documents',
                    'departments',
                    'job_descriptions',
                    'job_description_items',
                    'job_roles',
                    'user_department_access',
                    'imported_valuations',
                    'legacy_import_staging_rows',
                    'legacy_import_targets',
                    'slice2_import_staging_rows',
                    'export_audits',
                    'user_management_audits',
                    'compensation_period_inputs',
                    'legacy_month_codes',
                    'payroll_entries',
                    'payroll_import_staging_rows',
                    'periods',
                    'period_audits',
                    'performance_competencies',
                    'performance_evaluations',
                    'performance_import_staging_rows',
                    'performance_objectives',
                    'performance_evaluation_revisions',
                    'performance_tasks',
                    'performance_task_revisions',
                    'job_valuations',
                    'salary_band_audits',
                    'salary_band_parameters',
                    'company_matrices',
                    'company_product_services',
                    'company_profile_audits',
                    'company_sectors',
                    'company_salary_scales',
                    'company_salary_scale_bands',
                    'benefits_import_quarantine_records',
                    'benefits_legacy_archive',
                    'legacy_import_batches',
                    'legacy_quarantine_records',
                    'slice2_import_quarantine',
                    'payroll_import_quarantine_records',
                    'performance_import_quarantine_records',
                    'valuation_score_snapshots',
                    'tenants',
                    'app_users',
                    'catalog_items'
                ]
                LOOP
                    EXECUTE format('DROP POLICY IF EXISTS tenant_isolation ON public.%I', target_table);
                    EXECUTE format('ALTER TABLE public.%I NO FORCE ROW LEVEL SECURITY', target_table);
                    EXECUTE format('ALTER TABLE public.%I DISABLE ROW LEVEL SECURITY', target_table);
                END LOOP;
            END $$;
            """);

            migrationBuilder.Sql(
                """
            DROP FUNCTION IF EXISTS public.bplaboral_salary_scale_allows(bigint);
            DROP FUNCTION IF EXISTS public.bplaboral_company_allows(bigint);
            DROP FUNCTION IF EXISTS public.bplaboral_catalog_allows(bigint, boolean, boolean);
            DROP FUNCTION IF EXISTS public.bplaboral_tenant_allows(bigint);
            DROP FUNCTION IF EXISTS public.bplaboral_identity_lookup_allows();
            DROP FUNCTION IF EXISTS public.bplaboral_current_tenant_id();
            DROP FUNCTION IF EXISTS public.bplaboral_is_customer();
            DROP FUNCTION IF EXISTS public.bplaboral_is_authenticated();
            DROP FUNCTION IF EXISTS public.bplaboral_is_platform_admin();
            """);
        }
    }
}