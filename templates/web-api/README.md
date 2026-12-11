# Paradigm Web API template

The Web API template lives in `templates/web-api` in Paradigm.Enterprise. It was
imported from MiracleDevs/Paradigm.Web.ApiTemplate at commit
`2039145fec1d6a59712c6195fa561b4b349c93b7` with its original [MIT license](LICENSE).

The template uses the native .NET template engine. It creates the solution,
projects, and a solution-root `Directory.Packages.props` together. This replaces
the legacy Visual Studio project-group ZIP; open the generated `.slnx` in Visual
Studio after creating the solution.

## Install a published template

Install the .NET 10 SDK, then install the latest available stable template package
from NuGet.org:

```bash
dotnet new install Paradigm.Enterprise.Templates.WebApi
```

Omitting a version selects the latest stable published release and updates an
older installed template package. Installation requires the .NET SDK and access
to the package feed. Use the maintainer flow below for an unreleased checkout.
See [dotnet new install](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-new-install)
for package-source options.

## Create a solution

From the application's repository root, review the file inventory before creating
the solution under `src/api`:

```powershell
dotnet new paradigm-webapi --name Company.Product --output ./src/api --dry-run
dotnet new paradigm-webapi --name Company.Product --output ./src/api
dotnet restore ./src/api/Company.Product.slnx
dotnet build ./src/api/Company.Product.slnx
```

The default generated solution has eight projects, the six canonical solution folders,
and `Directory.Packages.props` and `aspire.config.json` listed under
`00.SolutionItems`. `03.Hosts` contains the Web API and Aspire AppHost. The source template
uses concrete names; the template engine replaces them in paths and file contents.

## Choose database and features

The same template options drive Visual Studio project creation, the terminal
wizard, and `dotnet new` automation. In Visual Studio, select **Paradigm Web API**
in **Create a new project**, then choose the database and features on the
additional-information page. The package includes `ide.host.json` to expose these
choices to Visual Studio's native template host; no separate VSIX is required.

| Option | Choices/default | Generated behavior |
| --- | --- | --- |
| `--database` | `sqlserver` (default), `postgresql`, `mysql`, `oracle` | Select the Data adapter, API context provider, and managed Aspire database. |
| `--aspire` | `true` | Include AppHost, its solution entry, packages, and `aspire.config.json`. |
| `--redis` | `false` | Include a managed Redis resource and inject `RedisCacheConnection` into the API. Includes Aspire. |
| `--storage` | `false` | Include Azurite blob storage and inject `BlobStorageConnection` into the API. Includes Aspire. |
| `--api-docs` | `true` | Include Development-only Scalar, OpenAPI, and Swagger endpoints and TypeScript proxy generation. |
| `--application-insights` | `true` | Include the Application Insights package and telemetry registration. |
| `--code-generator` | `true` | Include the code-generator project and its solution entry and packages. |
| `--client-path` | Empty | Optional repository-relative client directory, such as `src/client`. Enable client cleanup/formatting; proxy generation also requires API documentation and code generation. |

Boolean options accept `true` or `false`. Unselected features are omitted from the
generated files, project references, and central package entries. Selecting Redis
or storage includes Aspire even if `--aspire false` is supplied. These options
provision infrastructure and supply connection strings; application-specific
caching and blob operations remain application responsibilities.

For an interactive terminal wizard, install the matching `Paradigm.Enterprise.Cli`
tool as well as this template package, then run:

```powershell
dotnet tool run paradigm new
```

The wizard asks for the solution name, output directory (default `src/api`),
database, and features, shows a file preview and resolved selections, and asks
for confirmation before generation. It reads choices and defaults embedded from
this template's metadata. It uses the installed template and never installs or
upgrades template packages automatically.

For automation, use either interface explicitly:

```powershell
dotnet new paradigm-webapi --name Company.Product --output ./src/api --database postgresql --aspire true --redis true --storage false
dotnet tool run paradigm new --name Company.Product --output ./src/api --database oracle --aspire false --code-generator false --no-interactive --dry-run
```

Redirected input and JSON output disable prompting. `paradigm new` requires
`--name` in those modes; `--dry-run` previews without writing files. Generation
delegates conflict detection to `dotnet new` and never uses `--force`.

SQL Server-specific sample exception matchers are omitted for other engines.
The optional code-generator project supplies JSON contexts, stored-procedure
parameter and result mappers for the selected database, and TypeScript clients
when API documentation and a client path are selected. Its mapper generator selects the appropriate
SqlClient, Npgsql, MySQL, or Oracle mapper bases and factories automatically.
SQL Server table-valued parameters remain supported; provider-specific shapes
that cannot be inferred require explicit custom mappers. Unsupported routine
shapes are rejected before mapper files are written, and errors propagate to the
process. The equivalent CLI command is
`paradigm generate mappers --database-provider sqlserver|postgresql|mysql|oracle`.

Every application project explicitly sets `IsPackable=false` and
`GeneratePackageOnBuild=false`. Building or packing the generated solution emits
no NuGet packages. The dedicated `Paradigm.Enterprise.Templates.WebApi.csproj`
packages the template itself; it is outside the generated application solution.

## Generated build scripts

When the API is generated into `src/api`, its helper scripts are generated into
`src/api/build`. Bash scripts use LF line endings
and resolve paths from their own location, so repository-root wrappers can call
them from any working directory:

```bash
bash src/api/build/clean.sh api
bash src/api/build/generate-code.sh build
bash src/api/build/generate-code.sh build format
```

`_include.sh` contains shared logging and path helpers. `clean.sh` removes only `bin`
and `obj` beside API project files. `generate-code.sh` builds/runs the generated
code-generator project; `build` also checks the generated code with a final
solution build, and `format` runs `dotnet format`. `CONFIGURATION` defaults to
`Release`. The generator and TypeScript post-processing scripts are omitted when
the code-generator feature is disabled. Cleanup and code generation do not start
or stop an API, AppHost, or unrelated .NET process; repository-root scripts own
the broader workflow and explicitly call the startup helpers when needed.
The template only copies these developer tools into the generated solution.
Neither API startup nor normal solution builds invoke them automatically.

`build/start.sh` contains the functions for a repository-owned startup script
and sources `_include.sh` for its shared utilities:

- `require_prerequisites` checks for an installed .NET 10 SDK. With Aspire selected,
  it also checks Docker and its daemon, then restores the existing repository-local
  .NET tool manifest. The manifest must include `Aspire.Cli`; tool installation and
  version selection remain owned by the repository. Missing prerequisites fail
  with an actionable message.
- `run_aspire_with_app_host` is included when Aspire is selected (also through
  Redis or storage). It forwards the supplied CLI command and arguments through
  `dotnet tool run aspire`, from the repository root, targeting the generated
  AppHost explicitly. `APP_HOST_PATH` can override that path with an absolute or
  repository-relative path.
- `ensure_local_client_certificate` is included when a client path is selected.
  Explicit invocation uses [mkcert](https://github.com/FiloSottile/mkcert) to install
  its local development CA and create `.certs/localhost.pem` and
  `.certs/localhost-key.pem` at the repository root. An existing certificate/key
  pair is reused. mkcert must be installed separately; PATH and the Windows WinGet
  installation location are supported. Keep `.certs/` out of source control.

For example, a repository-root wrapper for an Aspire-enabled solution can use:

```bash
#!/usr/bin/env bash
set -euo pipefail
repository_root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
source "$repository_root/src/api/build/start.sh"
require_prerequisites
# When a client path is selected, opt into client HTTPS explicitly:
if [[ "${CLIENT_HTTPS:-false}" == true ]]; then
    ensure_local_client_certificate
fi
run_aspire_with_app_host run "$@"
```

Sourcing `build/start.sh` performs no prerequisite checks, tool restoration,
certificate installation, or Aspire startup. Each action requires an explicit
function call. The template does not generate a repository-root `start.sh`.

Leave **Client application path** empty in Visual Studio or the terminal wizard
for backend-only generation. Proxy invocation, TypeScript post-processing, and
client formatting remain commented examples, and Node.js is not required.

To opt into client tasks, set the path relative to the **repository root**, with
the API under `src/api`, for example:

```bash
dotnet new paradigm-webapi --name Company.Product --output ./src/api --client-path src/client
```

The same `--client-path` option is available through `paradigm new`. Paths with
spaces must be quoted. The wizard writes the proxy paths directly into the
code-generator's `appsettings.json`, relative to that project directory, and sets
the script's client directory in `build/_include.sh`. No separate client-path
file is generated. For a different API layout, adjust those relative paths and
the scripts' repository-root resolution. The client must already exist when
running client tasks.

With a client path, `clean.sh client` removes that client's `node_modules` and
`dist`, and `clean.sh all` also cleans API artifacts. Formatting uses the client's
existing local Prettier through `npx --no-install`. If API documentation and the
code generator are enabled, proxy generation and post-processing are enabled too.
Start the API through your repository workflow before running generation. Set
`SWAGGER_URL` when its Swagger endpoint differs from the default
`https://localhost:7020/swagger/v1/swagger.json`.

Both `proxiesGenerator.outputFile` and `extensionCode` in the code-generator's
`appsettings.json` resolve relative to the code-generator project directory.
For `--client-path src/client`, the wizard sets them to
`../../../src/client/src/app/services/http/clients/api-proxies-angular.ts` and
`../../../src/client/src/app/services/http/clients/base-client.ts` respectively.
The existing `clientBaseClass: "BaseClient"` and `useGetBaseUrlMethod: true`
defaults remain. Supply the base-client extension before generating proxies.
`replace-ts-variables.js` reads this same output setting and converts property
declarations ending in `| undefined` into optional TypeScript properties.

To enable proxies later, configure the client path in `build/_include.sh` and the proxy settings,
and uncomment the proxy invocation in `Application.cs` and the corresponding
script hooks. Proxy support requires the API-documentation feature. Keep
repository-specific deployment, frontend startup, and other orchestration in the
root scripts, which can delegate to these generated helpers.

## Central Package Management

All package versions are owned by the generated solution's root
`Directory.Packages.props`. Project files contain versionless `PackageReference`
items and preserve their analyzer and asset metadata. Update the central file to
change package versions. Its `ParadigmEnterpriseVersion` property keeps all
Paradigm package versions aligned.

The application targets .NET 10; the interface generator targets .NET Standard
2.0. The template source can
also be restored and built directly through `src/Paradigm.Web.ApiTemplate.slnx`.

## Maintainers: build and install from source

| Path | Contents |
| --- | --- |
| `src/` | Buildable template solution and its central package versions |
| `src/.template.config/` | Native .NET template metadata and icon |
| `Paradigm.Enterprise.Templates.WebApi.csproj` | NuGet template packaging project |
| `build/` | Package build and local installation scripts |

Use the .NET 10 SDK and Bash (Git Bash on Windows). From the
Paradigm.Enterprise repository root, build and install the local package:

```bash
bash templates/web-api/build/build-template.sh
```

Use `--no-install` to build only, or `--install-only` to install an existing
package. For packaging without Bash:

```powershell
dotnet pack templates/web-api/Paradigm.Enterprise.Templates.WebApi.csproj --configuration Release --output templates/web-api/artifacts/packages
```

The package version follows `build/Paradigm.Version.props`. Packaging checks that
the template's central versions are aligned before creating the package.
The local installer checks that the package exists, explicitly uninstalls the
registered `Paradigm.Enterprise.Templates.WebApi` package if present, then installs
the local build. It supports repeated installation, same-version rebuilds, and
replacement of another installed version without using `--force`.

For template development, installation directly from `templates/web-api/src` is
also supported by `dotnet new install`. Uninstall a folder-based registration
using that same source path before switching to the packaged template.

## Release maintenance

After adding the new release's changelog entry, run
`bash build/set-version.sh <new-version>`. It updates framework and
plugin metadata and synchronizes the template's central versions. The existing
`bash build/increment.version.sh <old-version> <new-version>` entry point uses the
same SDK-based metadata checks. Release preparation, template packaging, and full
integration validation use Bash and the .NET SDK without PowerShell, Python, or
jq. Bash is the single shell entry point for these operations.

For dependency changes without a release-version change:

```bash
bash build/templates/update-templates.sh
bash build/templates/update-templates.sh --check
bash build/verify-version.sh
```

Synchronization copies shared package versions from `src/Directory.Packages.props`,
aligns all Paradigm references through `ParadigmEnterpriseVersion`, and preserves
template-only package pins. To validate against packages built from this checkout:

```bash
dotnet pack src/Paradigm.Enterprise.slnx --configuration Release --output artifacts
bash build/templates/verify-templates.sh --framework-packages artifacts
bash build/templates/tests/template-maintenance.tests.sh
```

The full Bash validation suite builds the source and a freshly generated solution,
checks package contents and CPM discovery, verifies exact local framework package hashes, and
checks the Development and Production documentation routes. Installation tests
exercise the local installer through repeat installation, same-version content
replacement, upgrades, downgrades, removal, and reinstallation. They also check
that a missing local package preserves the installed template. Validation uses
isolated template hives and a package cache. Add `--keep-work-directory` to retain a
successful run's generated solution; failed runs retain their work directory
automatically.

## Aspire orchestration

The generated AppHost uses the Aspire 17 project model: `Microsoft.NET.Sdk` with
explicit `Aspire.Hosting.AppHost` and `Aspire.Hosting.Dotnet` references. It adds
the API with `AddDotnetProject` using its project path and HTTPS launch profile.
The API project reference retains solution build ordering without referencing
the API output assembly from the AppHost.

When selected, the AppHost starts one Web API and the selected managed database with a persistent
data volume. It supplies `ConnectionStrings__SampleConnection`, matching the API's
existing context registration. Configure the SQL Server password through user
secrets or the `Database__Password` environment variable; no password is included
in the template. The default database name is `appdb`, valid across all four engines, and can
be overridden with `Database__Name`.

From the generated solution directory (`src/api`):

```powershell
dotnet user-secrets set "Database:Password" "<local-sql-server-password>" --project Company.Product.AppHost
dotnet run --project Company.Product.AppHost --launch-profile https
```

Docker must be running. The generated solution-root `aspire.config.json` lets the
Paradigm builder locate configuration when launched from this directory or its
AppHost subdirectory. If orchestration is configured at the repository root later,
move this file there and update `appHost.path` to
`src/api/Company.Product.AppHost/Company.Product.AppHost.csproj`. The builder also
loads an optional `.env` beside that configuration file; keep `.env` out of source
control and use placeholders in any `.env.example`.

Redis and blob storage are active only when selected during generation. The web
client, SQL Server database explorer, storage explorer (when storage is included),
and Playwright execution/report command remain commented examples in `AppHost.cs`.
The client and Playwright examples use the configured client path when supplied;
otherwise, set their client directory manually before enabling them.
Enable the corresponding resource and its API reference/wait together when needed.

The custom SQL Server Dockerfile, database bootstrap, reset command, and API
bootstrap completion wait are also commented out because their Dockerfiles and
database artifacts are absent. The SQL Server container can start, but schema
publication requires adding those assets and enabling that section. The database
reset extension is retained for that workflow. `Database:PublishOnStart` defaults
to `false` until publishing is configured.

## API documentation

In Development, Scalar serves the API reference at `/scalar/v1`, using the
OpenAPI document at `/openapi/v1.json`. Swashbuckle also exposes
`/swagger/v1/swagger.json` for client generation. These documentation endpoints
are enabled only in Development.
