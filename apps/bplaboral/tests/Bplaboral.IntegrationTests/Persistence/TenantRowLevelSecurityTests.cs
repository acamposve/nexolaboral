using Bplaboral.Application.Tenancy;
using Bplaboral.Domain.Companies;
using Bplaboral.Domain.Departments;
using Bplaboral.Domain.Identity;
using Bplaboral.Domain.Tenancy;
using Bplaboral.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;

using Npgsql;


namespace Bplaboral.IntegrationTests.Persistence;

/// <summary>
/// PostgreSQL RLS verification with a non-owner, non-superuser, NOBYPASSRLS app role. The role is
/// created per ephemeral database so these tests exercise the same defence the deployed
/// <c>bplaboral_app</c> role must have.
/// </summary>
public sealed class TenantRowLevelSecurityTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public async Task Every_application_table_has_forced_rls_and_no_unconditional_policy()
    {
        PostgresTestDatabase.EnsureAvailable();
        await using PostgresTestDatabase database = await PostgresTestDatabase.CreateAsync();
        await using BplaboralDbContext context = database.CreateContext();
        await context.Database.MigrateAsync();

        await using NpgsqlConnection connection = new(database.ConnectionString);
        await connection.OpenAsync();

        var tables = new List<(string Name, bool Enabled, bool Forced)>();
        await using (var command = new NpgsqlCommand(
            """
            select c.relname, c.relrowsecurity, c.relforcerowsecurity
            from pg_class c
            join pg_namespace n on n.oid = c.relnamespace
            where n.nspname = 'public'
              and c.relkind = 'r'
              and c.relname <> '__EFMigrationsHistory'
            order by c.relname;
            """, connection))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                tables.Add((reader.GetString(0), reader.GetBoolean(1), reader.GetBoolean(2)));
            }
        }

        Assert.Equal(53, tables.Count);
        Assert.All(tables, table => Assert.True(table.Enabled && table.Forced, $"{table.Name} must have RLS enabled and forced."));

        await using (var policies = new NpgsqlCommand(
            "select tablename, qual from pg_policies where schemaname = 'public';", connection))
        await using (var reader = await policies.ExecuteReaderAsync())
        {
            var covered = new HashSet<string>(StringComparer.Ordinal);
            while (await reader.ReadAsync())
            {
                covered.Add(reader.GetString(0));
                var qual = reader.IsDBNull(1) ? null : reader.GetString(1);
                Assert.False(string.Equals(qual, "true", StringComparison.Ordinal) || string.Equals(qual, "(true)", StringComparison.Ordinal));
            }

            foreach (var table in tables)
            {
                Assert.Contains(table.Name, covered);
            }
        }
    }

    [SkippableFact]
    public async Task Customer_app_role_sees_only_its_tenant_even_with_ignore_query_filters()
    {
        PostgresTestDatabase.EnsureAvailable();
        await using PostgresTestDatabase database = await PostgresTestDatabase.CreateAsync();
        Seed seed = await SeedAsync(database);
        await using RuntimeRole role = await RuntimeRole.CreateAsync(database);

        await using BplaboralDbContext tenantA = role.CreateContext(
            new TenantContext(true, false, 10, TenantKind.Customer));

        long[] departments = await tenantA.Departments
            .IgnoreQueryFilters()
            .Select(row => row.TenantId)
            .Distinct()
            .ToArrayAsync();
        Assert.Equal([10L], departments);

        long[] tenants = await tenantA.Tenants
            .IgnoreQueryFilters()
            .Select(row => row.Id)
            .ToArrayAsync();
        Assert.Equal([10L], tenants);

        long[] sectors = await tenantA.CompanySectors
            .IgnoreQueryFilters()
            .Select(row => row.CompanyId)
            .ToArrayAsync();
        Assert.Equal([seed.CompanyAId], sectors);

        long[] catalogTenants = await tenantA.CatalogItems
            .IgnoreQueryFilters()
            .Select(row => row.TenantId)
            .Distinct()
            .OrderBy(id => id)
            .ToArrayAsync();
        Assert.Equal([10L, 83L], catalogTenants);

        long[] usersBeforeLookup = await tenantA.AppUsers
            .IgnoreQueryFilters()
            .Select(row => row.TenantId)
            .ToArrayAsync();
        Assert.Equal([10L], usersBeforeLookup);

        tenantA.EnableIdentityLookup();
        long[] usersAfterLookup = await tenantA.AppUsers
            .IgnoreQueryFilters()
            .Select(row => row.TenantId)
            .OrderBy(id => id)
            .ToArrayAsync();
        Assert.Equal([10L, 11L], usersAfterLookup);

        await using BplaboralDbContext tenantB = role.CreateContext(
            new TenantContext(true, false, 11, TenantKind.Customer));
        long[] tenantBDepartments = await tenantB.Departments
            .IgnoreQueryFilters()
            .Select(row => row.TenantId)
            .ToArrayAsync();
        long[] tenantBSectors = await tenantB.CompanySectors
            .IgnoreQueryFilters()
            .Select(row => row.CompanyId)
            .ToArrayAsync();
        Assert.Equal([11L], tenantBDepartments);
        Assert.Equal([seed.CompanyBId], tenantBSectors);
    }

    [SkippableFact]
    public async Task Customer_app_role_cannot_insert_or_update_another_tenants_rows()
    {
        PostgresTestDatabase.EnsureAvailable();
        await using PostgresTestDatabase database = await PostgresTestDatabase.CreateAsync();
        Seed seed = await SeedAsync(database);
        await using RuntimeRole role = await RuntimeRole.CreateAsync(database);

        await using BplaboralDbContext tenantA = role.CreateContext(
            new TenantContext(true, false, 10, TenantKind.Customer));

        tenantA.Departments.Add(Department.Create(
            11,
            "Cross-tenant department",
            DepartmentCategory.Administrative,
            Now));
        DbUpdateException exception = await Assert.ThrowsAsync<DbUpdateException>(
            () => tenantA.SaveChangesAsync());
        PostgresException postgres = Assert.IsType<PostgresException>(exception.InnerException);
        Assert.Equal("42501", postgres.SqlState);

        int affected = await tenantA.Database.ExecuteSqlRawAsync(
            """UPDATE public.departments SET "Name" = 'intruder' WHERE "TenantId" = 11;""");
        Assert.Equal(0, affected);

        await using BplaboralDbContext admin = database.CreateContext();
        string? name = await admin.Departments
            .IgnoreQueryFilters()
            .Where(row => row.Id == seed.DepartmentBId)
            .Select(row => row.Name)
            .SingleAsync();
        Assert.Equal("Department B", name);
    }

    [SkippableFact]
    public async Task Platform_admin_context_sees_all_tenants_through_the_same_app_role()
    {
        PostgresTestDatabase.EnsureAvailable();
        await using PostgresTestDatabase database = await PostgresTestDatabase.CreateAsync();
        await SeedAsync(database);
        await using RuntimeRole role = await RuntimeRole.CreateAsync(database);

        await using BplaboralDbContext admin = role.CreateContext(
            new TenantContext(false, true, null, null));

        long[] tenants = await admin.Tenants
            .IgnoreQueryFilters()
            .Select(row => row.Id)
            .OrderBy(id => id)
            .ToArrayAsync();
        Assert.Equal([10L, 11L, 83L], tenants);

        long[] departments = await admin.Departments
            .IgnoreQueryFilters()
            .Select(row => row.TenantId)
            .OrderBy(id => id)
            .ToArrayAsync();
        Assert.Equal([10L, 11L], departments);
    }

    [SkippableFact]
    public async Task Anonymous_app_role_sees_no_tenant_or_catalog_rows()
    {
        PostgresTestDatabase.EnsureAvailable();
        await using PostgresTestDatabase database = await PostgresTestDatabase.CreateAsync();
        await SeedAsync(database);
        await using RuntimeRole role = await RuntimeRole.CreateAsync(database);

        await using BplaboralDbContext anonymous = role.CreateContext(TenantContext.Anonymous);

        Assert.Empty(await anonymous.Tenants.IgnoreQueryFilters().ToArrayAsync());
        Assert.Empty(await anonymous.CatalogItems.IgnoreQueryFilters().ToArrayAsync());
    }

    [SkippableFact]
    public async Task Runtime_role_is_not_superuser_bypassrls_or_table_owner()
    {
        PostgresTestDatabase.EnsureAvailable();
        await using PostgresTestDatabase database = await PostgresTestDatabase.CreateAsync();
        await using BplaboralDbContext context = database.CreateContext();
        await context.Database.MigrateAsync();
        await using RuntimeRole role = await RuntimeRole.CreateAsync(database);

        await using NpgsqlConnection connection = new(database.ConnectionString);
        await connection.OpenAsync();

        await using (var roleCommand = new NpgsqlCommand(
            "select rolsuper, rolbypassrls from pg_roles where rolname = @role;", connection))
        {
            roleCommand.Parameters.AddWithValue("role", role.RoleName);
            await using var reader = await roleCommand.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.False(reader.GetBoolean(0));
            Assert.False(reader.GetBoolean(1));
        }

        await using (var ownedCommand = new NpgsqlCommand(
            "select count(*) from pg_tables where schemaname = 'public' and tableowner = @role;", connection))
        {
            ownedCommand.Parameters.AddWithValue("role", role.RoleName);
            Assert.Equal(0, Convert.ToInt32(await ownedCommand.ExecuteScalarAsync()));
        }
    }

    private static async Task<Seed> SeedAsync(PostgresTestDatabase database)
    {
        await using BplaboralDbContext context = database.CreateContext();
        await context.Database.MigrateAsync();

        Tenant tenantA = Tenant.CreateCustomer(10, "RLS Tenant A", Now);
        Tenant tenantB = Tenant.CreateCustomer(11, "RLS Tenant B", Now);
        Tenant reference = Tenant.CreateReferenceTest(83, "RLS Reference", Now);

        AppUser userA = AppUser.Create(
            10, "rls-a@example.test", "rls-a@example.test", "synthetic-hash",
            UserRole.TenantAdmin, isTrial: false, trialEndsAtUtc: null, requiresPasswordReset: false, Now);
        AppUser userB = AppUser.Create(
            11, "rls-b@example.test", "rls-b@example.test", "synthetic-hash",
            UserRole.TenantAdmin, isTrial: false, trialEndsAtUtc: null, requiresPasswordReset: false, Now);

        context.Tenants.AddRange(tenantA, tenantB, reference);
        context.AppUsers.AddRange(userA, userB);
        await context.SaveChangesAsync();

        Company companyA = Company.Create(10, userA.Id, "RLS Company A", Now);
        Company companyB = Company.Create(11, userB.Id, "RLS Company B", Now);
        CatalogItem sharedSector = CatalogItem.CreateSharedItem(reference, CatalogType.Sector, "RLS Shared Sector", Now);
        CatalogItem privateA = CatalogItem.CreateCustomerItem(tenantA, CatalogType.Glossary, "RLS Private A", Now);
        CatalogItem privateB = CatalogItem.CreateCustomerItem(tenantB, CatalogType.Glossary, "RLS Private B", Now);

        context.Companies.AddRange(companyA, companyB);
        context.CatalogItems.AddRange(sharedSector, privateA, privateB);
        await context.SaveChangesAsync();

        Department departmentA = Department.Create(10, "Department A", DepartmentCategory.Administrative, Now);
        Department departmentB = Department.Create(11, "Department B", DepartmentCategory.Workshop, Now);
        context.Departments.AddRange(departmentA, departmentB);
        context.CompanySectors.AddRange(
            CompanySector.Create(companyA.Id, sharedSector.Id),
            CompanySector.Create(companyB.Id, sharedSector.Id));
        await context.SaveChangesAsync();

        return new Seed(
            companyA.Id,
            companyB.Id,
            departmentA.Id,
            departmentB.Id,
            sharedSector.Id,
            privateA.Id,
            privateB.Id);
    }

    private sealed record Seed(
        long CompanyAId,
        long CompanyBId,
        long DepartmentAId,
        long DepartmentBId,
        long SharedCatalogId,
        long PrivateCatalogAId,
        long PrivateCatalogBId);

    /// <summary>
    /// Ephemeral login role with DML on the test database. It is deliberately not a superuser,
    /// not BYPASSRLS and not the owner of any table.
    /// </summary>
    private sealed class RuntimeRole : IAsyncDisposable
    {
        private readonly string adminConnectionString;

        private RuntimeRole(string adminConnectionString, string roleName, string connectionString)
        {
            this.adminConnectionString = adminConnectionString;
            this.RoleName = roleName;
            this.ConnectionString = connectionString;
        }

        public string RoleName { get; }

        public string ConnectionString { get; }

        public static async Task<RuntimeRole> CreateAsync(PostgresTestDatabase database)
        {
            var builder = new NpgsqlConnectionStringBuilder(database.ConnectionString);
            string roleName = $"bplaboral_rls_{Guid.NewGuid():N}"[..32];
            string credential = Guid.NewGuid().ToString("N");

            await using (var connection = new NpgsqlConnection(database.ConnectionString))
            {
                await connection.OpenAsync();
                await using (var create = new NpgsqlCommand(
                    $"CREATE ROLE {roleName} LOGIN PASSWORD '{credential}' " +
                    "NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS;",
                    connection))
                {
                    await create.ExecuteNonQueryAsync();
                }

                await using (var grants = new NpgsqlCommand(
                    $"GRANT CONNECT ON DATABASE \"{builder.Database}\" TO {roleName};" +
                    $"GRANT USAGE ON SCHEMA public TO {roleName};" +
                    $"GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO {roleName};" +
                    $"GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO {roleName};" +
                    $"GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA public TO {roleName};",
                    connection))
                {
                    await grants.ExecuteNonQueryAsync();
                }
            }

            var roleBuilder = new NpgsqlConnectionStringBuilder(database.ConnectionString);
            roleBuilder["Username"] = roleName;
            roleBuilder["Password"] = credential;
            return new RuntimeRole(database.ConnectionString, roleName, roleBuilder.ConnectionString);
        }

        public BplaboralDbContext CreateContext(ITenantContext tenantContext)
        {
            var options = new DatabaseOptions { ConnectionString = this.ConnectionString };
            var builder = new DbContextOptionsBuilder<BplaboralDbContext>();
            builder.UseBplaboralNpgsql(options);
            return new BplaboralDbContext(builder.Options, new FixedAccessor(tenantContext));
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await using var connection = new NpgsqlConnection(this.adminConnectionString);
                await connection.OpenAsync();

                await using (var terminate = new NpgsqlCommand(
                    "SELECT pg_terminate_backend(pid) FROM pg_stat_activity " +
                    "WHERE usename = @role AND pid <> pg_backend_pid();",
                    connection))
                {
                    terminate.Parameters.AddWithValue("role", this.RoleName);
                    await terminate.ExecuteNonQueryAsync();
                }

                await using (var dropOwned = new NpgsqlCommand(
                    $"DROP OWNED BY {this.RoleName};", connection))
                {
                    await dropOwned.ExecuteNonQueryAsync();
                }

                await using (var dropRole = new NpgsqlCommand(
                    $"DROP ROLE IF EXISTS {this.RoleName};", connection))
                {
                    await dropRole.ExecuteNonQueryAsync();
                }
            }
            catch (NpgsqlException)
            {
                // Cleanup must not mask a test failure; the ephemeral server is discarded anyway.
            }
        }

        private sealed class FixedAccessor(ITenantContext current) : ITenantContextAccessor
        {
            public ITenantContext Current { get; } = current;
        }
    }
}