# Paradigm AppHost patterns

## Root configuration

Resolve the repository root from rooted `aspire.config.json`, not only the current directory. Load `<root>/.env` into the current process before creating the AppHost builder and never replace variables already supplied by the shell or CI.

Parse UTF-8 lines conservatively: ignore blank lines and full-line comments, allow an optional `export ` prefix, split on the first `=`, remove matching single or double quotes, and reject malformed or duplicate keys. Do not expand variables or execute the file as a shell script.

Use these keys:

| Key | Meaning |
| --- | --- |
| `Database__Provider` | `SqlServer`, `PostgreSql`, `MySql`, or `Oracle` |
| `Database__Mode` | `Managed` or `External` |
| `Database__Name` | Logical and physical database name |
| `Database__Password` | Secret password for a managed local server |
| `Database__PublishOnStart` | Explicit schema-publish switch |
| `ConnectionStrings__DatabaseConnection` | Required only for external mode |

Treat process variables as highest precedence, `.env` as a local fallback, and checked-in appsettings as non-secret defaults. Represent passwords and external connection strings as secret Aspire parameters.

Parse `Database__Provider` and `Database__Mode` as closed, case-insensitive enums and `Database__PublishOnStart` only as `true` or `false`; fail before creating resources on missing or invalid required values. Require a nonblank database name. In managed mode require the password through a secret parameter. In external mode reject a missing connection string and keep publication off unless its opt-in is explicitly `true`.

Use the current Aspire CLI to generate and validate `aspire.config.json`; treat its rooted location as the repository marker rather than hand-authoring a stale schema. Before accepting the configuration, verify `.env` is ignored and is not tracked by Git. `.env.example` must contain placeholders only.

## Project structure

Keep:

```text
aspire.config.json
.env.example
start.sh
src/
  api/
    Product.slnx
    Directory.Packages.props
    Product.WebApi/
    Product.AppHost/
    Product.ServiceDefaults/
    Product.DatabaseBootstrap/
      Dockerfile
      Dockerfile.dockerignore
  database/
```

Reference `Paradigm.Enterprise.Aspire.ServiceDefaults` from each hosted .NET service. Add `AddParadigmServiceDefaults()` before building the app and `MapParadigmServiceDefaultsEndpoints()` after middleware configuration. Keep readiness dependency-aware and liveness process-only.

Keep `start.sh` at this root and make it a thin, noninteractive Aspire wrapper after prerequisite checks. Its `start` command runs Aspire in the foreground; `stop` uses the explicit `src/api/<Product>.AppHost` project path so it cannot select another checkout's process. The script may install missing repository-local Paradigm and Aspire development tools before AppHost starts, but it must not install or inspect SQLCMD or SqlPackage. Install those database tools during the bootstrap image build, never from the running resource.

Use `/health` for readiness and `/alive` for liveness unless the existing solution has a documented compatible contract. Do not expose dependency details or configuration values in either response.

## Managed databases

Use `AddParadigmSqlServerDatabase`, `AddParadigmPostgreSqlDatabase`, `AddParadigmMySqlDatabase`, or `AddParadigmOracleDatabase` with managed options. These own the persistent container, data volume, connection-string resource, and consumer reference behavior. Attach the returned reference to projects with `WithParadigmInfrastructure`; do not override a managed connection string from `.env`. Use `External` mode only for an explicitly supplied connection string. MySQL and Oracle recipes provision their managed databases but do not add schema bootstrap libraries or publication jobs.

Keep Aspire resource names lowercase. Name or explicitly map the database connection resource so consumers bind the canonical `ConnectionStrings:DatabaseConnection` key; do not assume the physical database name produces that alias. Verify the generated `ConnectionStrings__...` environment variable in `aspire describe`.

For SQL Server, model this graph:

```text
sql server -> database -> database bootstrap -> API
```

The bootstrap must:

1. wait until the database accepts connections;
2. conservatively prove the database is empty: require no non-system objects in `sys.objects`, no user-defined entries in `sys.types`, and no user-owned schemas beyond the expected empty-database defaults; abort the import when the result is uncertain;
3. import `src/database/bootstrap/<Database>.bacpac` only when the database is empty and the file exists;
4. build the SDK-style SQL project during bootstrap image construction and require exactly the expected `<Project>.dacpac` in the image;
5. execute `scripts/prepredeployment/PrePreDeployment.sql` idempotently with a SQLCMD-compatible batch runner and fail on error;
6. generate the SqlPackage plan and publish the resulting DACPAC with the complete target connection string;
7. probe an expected schema object and exit nonzero on failure.

SqlPackage [imports a BACPAC into a new or empty database](https://learn.microsoft.com/en-us/sql/tools/sqlpackage/sqlpackage-import?view=sql-server-ver17); the bootstrap must enforce that precondition rather than using import as a reset mechanism.

Pin SqlPackage in the repository-owned bootstrap Dockerfile, install it during image construction, and keep it out of the host tool manifest. Install and verify SQLCMD 18 in the same image. Never install either tool at container runtime. Avoid disabling data-loss blocking by default; require explicit approval for a reviewed exceptional publish profile.

Compose the bootstrap with `AddSqlServerDatabaseBootstrap`, passing the managed database/server/password references exposed by the SQL Server helper, and make the API use `WaitForCompletion`. Give the finite container a clear contract: image-owned DACPAC/baseline/script paths, connection string from the Aspire reference, bounded connection retries and command timeouts, cancellation, structured secret-free logs, and nonzero exit for image verification/import/publish/probe failure. Default local readiness to a two-minute overall deadline and each import/publish process to a fifteen-minute deadline; make non-secret timeout overrides explicit and never retry forever. Select a stable required table or schema object from the database project as the post-publish probe; do not use "connection succeeded" as proof that publication succeeded.

Use the governed Dockerfile assets from this skill as the starting point. Pin the .NET SDK/runtime and SqlPackage versions, verify SQLCMD major version 18 during the image build, use a Dockerfile-specific ignore file, run the final image as a non-root user, and exclude `.env`, Git data, local artifacts, `bin`, and `obj` from the build context. Do not bind-mount the source checkout into the running bootstrap.

Pre-pre-deployment is not DACPAC `PreDeploy`: compile and verify the DACPAC first, then finish pre-pre before SqlPackage generates its plan. Use a SQLCMD-compatible executor with `GO`, reviewed include/variable behavior, bounded timeouts, cancellation, nonzero failure propagation, and secret-free logs; a naive `SqlCommand` over the complete file is invalid. Run it only when schema publication is enabled, including the explicit external-mode opt-in, and never use it to bypass unreviewed data-loss protection.

For PostgreSQL, compose the finite container with `AddPostgreSqlDatabaseBootstrap`, passing the managed database and server resources. It maps `Paradigm_ORM_ConnectionString` explicitly; `WithReference` alone only creates the conventional `ConnectionStrings__<resource-name>` variable. Pin the verified DbPublisher executable or container in repository-owned configuration. Because DbPublisher behavior varies by installed version, verify nonzero failure propagation and follow execution with a schema probe before marking the bootstrap complete.

## External databases

Use an Aspire connection-string resource instead of adding a local container. Default `Database__PublishOnStart` to `false`; require an explicit opt-in before the bootstrap can change the external database. Disable BACPAC import completely in this mode.

## Resource discipline

- Use stable lowercase resource names.
- Use `WaitFor` for long-lived dependencies and `WaitForCompletion` for finite bootstrap tasks.
- Remember that `WaitForCompletion` only governs local orchestration; deployment targets require their own reviewed job or init ordering.
- Expose only developer-facing endpoints that need browser access.
- Keep generated service references as the sole connection-string source for managed resources.
- Do not model email, cache, queue, or remote calls as transactionally atomic with database publication.
