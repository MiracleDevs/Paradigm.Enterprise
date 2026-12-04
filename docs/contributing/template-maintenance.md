# Maintain the Web API template

The [Web API template](https://github.com/MiracleDevs/Paradigm.Enterprise/tree/main/templates/web-api)
lives in `templates/web-api`. Its canonical source is a normal buildable solution
under `src`, with central package versions in `src/Directory.Packages.props` and
native template metadata in `src/.template.config/template.json`.

The native template engine creates solution-root files as well as projects. This
allows `Directory.Packages.props` to be generated before the first restore.
Project files contain versionless package references; update package versions in
the central file and keep every Paradigm reference tied to its
`ParadigmEnterpriseVersion` property.

## Build the package

From the Paradigm.Enterprise repository root:

```powershell
dotnet pack templates/web-api/Paradigm.Enterprise.Templates.WebApi.csproj --configuration Release --output templates/web-api/artifacts/packages
```

The Bash wrapper supports `--no-install` for packaging and `--install-only` for
installation of an existing package. The old synchronization step and Visual
Studio ZIP installation have been replaced by native NuGet template packaging.
The package includes the source template and excludes build artifacts and IDE
state. Packaging inherits the framework version and rejects central-version drift.

## Synchronize release versions

After writing the release notes in `CHANGELOG.md`, run
`bash build/set-version.sh <new-version>`. It updates
the shared release version, plugin metadata, and template central versions. A
failed synchronization restores the original version metadata.

For shared dependency changes, run `bash build/templates/update-templates.sh`. Its `--check`
mode detects drift without writing files. The synchronizer takes the release
version from `build/Paradigm.Version.props` and shared package versions from
`src/Directory.Packages.props`. Template-only pins remain owned by the template.
Shared entries must have unambiguous, unconditional literal versions for automatic
synchronization. All template Paradigm references use `$(ParadigmEnterpriseVersion)`.

`bash build/verify-version.sh`, direct template packaging, PR quality checks, and tagged
releases enforce synchronization. The release workflow includes the validated
template package in the same NuGet artifact as the framework packages.

Release preparation and template packaging require only the .NET SDK; the shell
entry points use Bash. `build/Release.proj` compiles the shared metadata task with
the SDK's built-in Roslyn task factory, validates XML and JSON with platform
libraries, and performs no restore. Bash is the single shell entry point.
Run `bash build/tests/release.tests.sh`
to check stable/prerelease bumps, failure safety, version and changelog guards,
dependency synchronization, CRLF metadata, and paths with spaces without PowerShell.

## Validate generation

Build and pack the framework, then run the maintained Bash validation pipeline:

```bash
dotnet pack src/Paradigm.Enterprise.slnx --configuration Release --output artifacts
bash build/templates/verify-templates.sh --framework-packages artifacts --package-output-directory artifacts
bash build/templates/tests/template-maintenance.tests.sh
```

The entire template suite needs Bash and the .NET SDK. It does not invoke
PowerShell or require Python, jq, curl, or zip utilities. Bash owns the command
sequence and cleanup; `build/templates/Validation.proj` uses SDK-compiled checks
for XML/JSON, package inventories and hashes, bounded local HTTP probes, and
AppHost manifest checks. PR quality, publishing, and dependency-audit workflows
use the same Bash entry points.

The pipeline builds the authoring source and installs the packed native template
into an isolated hive. It exercises a dry run, generates a named solution, checks
the package payload, root CPM file, versionless references, canonical folders and
solution items, and builds the generated solution. Each resolved Paradigm package
must match the version and exact package bytes built by the current checkout.
The generated API must serve Scalar and OpenAPI in Development and disable its
documentation routes in Production.

Application projects must explicitly disable `IsPackable` and
`GeneratePackageOnBuild`. Validation builds and packs both the authoring and
generated solutions and rejects any emitted `.nupkg` or `.snupkg`. Only the
dedicated template packaging project produces a NuGet package.

The generated app restores into a fresh cache with Paradigm packages restricted
to the supplied local feed. This prevents a previously cached package of the same
version from hiding a compatibility failure. Successful runs remove their scratch
directory; `--keep-work-directory` retains it, and failures always preserve it.

Validation also exercises fourteen database/feature/client-path combinations, checks that
disabled files and packages are absent, and verifies exact local framework
package hashes for each generated solution. Installation tests use private
fixture package versions and isolated hives to cover repeat installation,
same-version rebuilds, upgrades, downgrades, removal, reinstallation, and keeping
an installed template usable when a local package is missing.

The option matrix also executes generated Bash helpers against disposable
repositories and bounded command stubs, covering paths with spaces, failure exit
codes, optional client tasks, and cleanup boundaries. Node.js additionally checks
the TypeScript postprocessor in both CommonJS and ES module repositories when
available. Use `--scripts-only` with `build/templates/tests/template-options.tests.sh`
to run generation and helper checks without rebuilding every solution.
The same matrix checks the optional `build/start.sh` functions with command stubs
and verifies that `_include.sh` does not expose startup functions:
.NET/Docker prerequisites, repository-local tool restoration, explicit AppHost
selection, argument forwarding, and certificate creation/reuse/failure handling.
These checks neither start Docker resources nor install a local certificate CA.

Restore and build the generated solution as well as the authoring source. When
checking an unpublished framework version, restore against packages packed from
the same framework checkout. Compare resolved package versions before and after
packaging to verify CPM discovery and preserve dependency compatibility.

Add a local connection string, reverse engineer a minimal database selection,
build generated interfaces, and run the host. Check Scalar and OpenAPI routes in
Development and their absence in Production. Install the Paradigm CLI through a
local manifest and exercise generation modes after their input assemblies exist.

Review host defaults before publishing a template version. CORS, Scalar/OpenAPI
documentation, authentication scaffolding, health output, JSON reflection
settings, and middleware order are application policy.
