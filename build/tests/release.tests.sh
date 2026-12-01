#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIRECTORY="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPOSITORY_ROOT="$(cd "$SCRIPT_DIRECTORY/../.." && pwd)"
mkdir -p "$REPOSITORY_ROOT/artifacts/release-tests"
FIXTURE="$(mktemp -d "$REPOSITORY_ROOT/artifacts/release-tests/fixture with spaces.XXXXXX")"

cleanup() {
    local resolved
    resolved="$(cd "$FIXTURE" && pwd -P)"
    case "$resolved" in
        "$REPOSITORY_ROOT/artifacts/release-tests/"*)
            if [[ -f "$resolved/build/IoFault.proj" ]]; then
                dotnet msbuild "$resolved/build/IoFault.proj" -nologo -verbosity:quiet -target:Unlock
            fi
            rm -rf -- "$resolved"
            ;;
        *) echo "Unsafe fixture cleanup path: $resolved" >&2; exit 1 ;;
    esac
}
trap cleanup EXIT

mkdir -p "$FIXTURE/build/templates" "$FIXTURE/.codex-plugin" "$FIXTURE/src" \
    "$FIXTURE/example" "$FIXTURE/templates/web-api/src/App"
cp "$REPOSITORY_ROOT/build/Release.proj" "$REPOSITORY_ROOT/build/ParadigmReleaseMetadata.cs" \
    "$REPOSITORY_ROOT/build/increment.version.sh" "$REPOSITORY_ROOT/build/set-version.sh" \
    "$REPOSITORY_ROOT/build/verify-version.sh" "$FIXTURE/build/"
cp "$REPOSITORY_ROOT/build/templates/update-templates.sh" "$FIXTURE/build/templates/"
cat > "$FIXTURE/build/Paradigm.Version.props" <<'EOF'
<Project><PropertyGroup><ParadigmEnterpriseVersion>1.1.2</ParadigmEnterpriseVersion></PropertyGroup></Project>
EOF
cat > "$FIXTURE/.codex-plugin/plugin.json" <<'EOF'
{
  "version": "1.1.2",
  "author": { "name": "Fixture" }
}
EOF
cat > "$FIXTURE/src/Directory.Packages.props" <<'EOF'
<Project><ItemGroup><PackageVersion Include="Shared" Version="2.0.0" /></ItemGroup></Project>
EOF
cat > "$FIXTURE/templates/web-api/src/Directory.Packages.props" <<'EOF'
<Project>
  <PropertyGroup>
    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
    <ParadigmEnterpriseVersion>1.1.2</ParadigmEnterpriseVersion>
  </PropertyGroup>
  <ItemGroup>
    <!--#if (SomeFeature) -->
    <PackageVersion Include="Shared" Version="1.0.0" />
    <!--#endif -->
    <PackageVersion Include="TemplateOnly" Version="9.0.0" />
    <PackageVersion Include="Paradigm.Enterprise.Domain" Version="$(ParadigmEnterpriseVersion)" />
  </ItemGroup>
</Project>
EOF
cat > "$FIXTURE/templates/web-api/src/App/App.csproj" <<'EOF'
<Project>
  <PropertyGroup><IsPackable>false</IsPackable><GeneratePackageOnBuild>false</GeneratePackageOnBuild></PropertyGroup>
  <ItemGroup><PackageReference Include="Shared" /><PackageReference Include="TemplateOnly" /><PackageReference Include="Paradigm.Enterprise.Domain" /></ItemGroup>
</Project>
EOF
cat > "$FIXTURE/CHANGELOG.md" <<'EOF'
# Changelog

Version `1.1.2`
Version `1.1.3`
Version `1.1.4-preview.1`
Version `1.1.5`
Version `1.1.6`
EOF

snapshot() {
    sha256sum "$FIXTURE/build/Paradigm.Version.props" "$FIXTURE/.codex-plugin/plugin.json" \
        "$FIXTURE/templates/web-api/src/Directory.Packages.props"
}
expect_failure() {
    local expected="$1"
    shift
    if "$@" > "$FIXTURE/failure.log" 2>&1; then
        echo "Expected failure: $*" >&2
        exit 1
    fi
    if ! grep -q -- "$expected" "$FIXTURE/failure.log"; then
        cat "$FIXTURE/failure.log" >&2
        exit 1
    fi
}
assert_unchanged() {
    [[ "$(snapshot)" == "$before" ]] || { echo "Failed operation changed release metadata." >&2; exit 1; }
}

# The scripts must not invoke either PowerShell executable, even if present.
pwsh() { echo "Unexpected PowerShell invocation" >&2; return 99; }
powershell() { echo "Unexpected PowerShell invocation" >&2; return 99; }
export -f pwsh powershell

before="$(snapshot)"
expect_failure 'Template version drift' bash "$FIXTURE/build/templates/update-templates.sh" --check
assert_unchanged
bash "$FIXTURE/build/templates/update-templates.sh"
grep -q 'Include="Shared" Version="2.0.0"' "$FIXTURE/templates/web-api/src/Directory.Packages.props"
grep -q 'Include="TemplateOnly" Version="9.0.0"' "$FIXTURE/templates/web-api/src/Directory.Packages.props"
grep -q '<!--#if (SomeFeature) -->' "$FIXTURE/templates/web-api/src/Directory.Packages.props"
before="$(snapshot)"
bash "$FIXTURE/build/templates/update-templates.sh"
assert_unchanged
echo 'PASS: read-only checks, shared synchronization, template-only pins, conditional comments, and idempotence.'

expect_failure 'Expected version' bash "$FIXTURE/build/increment.version.sh" 0.0.0 1.1.3
assert_unchanged
expect_failure 'changelog entry' bash "$FIXTURE/build/increment.version.sh" 1.1.2 2.0.0
assert_unchanged
expect_failure 'leading zeroes' bash "$FIXTURE/build/increment.version.sh" 1.1.2 1.1.3-preview.01
assert_unchanged
expect_failure 'major.minor.patch' bash "$FIXTURE/build/increment.version.sh" 1.1.2 '1.1.3;ReleaseRepositoryRoot=elsewhere'
assert_unchanged
bash "$FIXTURE/build/increment.version.sh" 1.1.2 1.1.3
grep -q '<ParadigmEnterpriseVersion>1.1.3</ParadigmEnterpriseVersion>' "$FIXTURE/build/Paradigm.Version.props"
grep -q '"version": "1.1.3"' "$FIXTURE/.codex-plugin/plugin.json"
bash "$FIXTURE/build/increment.version.sh" 1.1.3 1.1.4-preview.1
bash "$FIXTURE/build/verify-version.sh"
echo 'PASS: stable/prerelease bumps, expected-version and changelog guards, and argument-injection rejection.'

before="$(snapshot)"
cp "$FIXTURE/templates/web-api/src/App/App.csproj" "$FIXTURE/original.csproj"
sed 's/Include="Shared"/Include="Shared" VersionOverride="0.0.1"/' "$FIXTURE/original.csproj" > "$FIXTURE/templates/web-api/src/App/App.csproj"
expect_failure 'must be versionless' bash "$FIXTURE/build/increment.version.sh" 1.1.4-preview.1 1.1.5
assert_unchanged
cp "$FIXTURE/original.csproj" "$FIXTURE/templates/web-api/src/App/App.csproj"
sed 's/<IsPackable>false/<IsPackable>true/' "$FIXTURE/original.csproj" > "$FIXTURE/templates/web-api/src/App/App.csproj"
expect_failure 'must disable NuGet packaging' bash "$FIXTURE/build/templates/update-templates.sh" --check
cp "$FIXTURE/original.csproj" "$FIXTURE/templates/web-api/src/App/App.csproj"
echo '<Project><PropertyGroup><Version>9.9.9</Version></PropertyGroup></Project>' > "$FIXTURE/src/Invalid.csproj"
expect_failure 'must inherit ParadigmEnterpriseVersion' bash "$FIXTURE/build/verify-version.sh"
rm -- "$FIXTURE/src/Invalid.csproj"
echo '<Project><ItemGroup><PackageReference Include="Paradigm.Enterprise.Domain" Version="9.9.9" /></ItemGroup></Project>' > "$FIXTURE/example/Invalid.csproj"
expect_failure 'example Paradigm package references' bash "$FIXTURE/build/verify-version.sh"
rm -- "$FIXTURE/example/Invalid.csproj"
assert_unchanged
echo 'PASS: invalid template references, application packaging, source versions, and example versions are rejected.'

# A Git Bash checkout must preserve CRLF metadata while keeping shell files LF.
for metadata in "$FIXTURE/build/Paradigm.Version.props" "$FIXTURE/.codex-plugin/plugin.json" "$FIXTURE/templates/web-api/src/Directory.Packages.props"; do
    sed 's/$/\r/' "$metadata" > "$FIXTURE/crlf.tmp"
    cp "$FIXTURE/crlf.tmp" "$metadata"
done
bash "$FIXTURE/build/increment.version.sh" 1.1.4-preview.1 1.1.5
while IFS= read -r line; do
    [[ "$line" == *$'\r' ]] || { echo 'CRLF template metadata was not preserved.' >&2; exit 1; }
done < "$FIXTURE/templates/web-api/src/Directory.Packages.props"
echo 'PASS: paths with spaces, CRLF metadata, and release preparation without PowerShell.'

# Deny the third write to verify rollback after release/plugin metadata change.
cat > "$FIXTURE/build/IoFault.proj" <<'EOF'
<Project>
  <UsingTask TaskName="FixtureFileAccess" TaskFactory="RoslynCodeTaskFactory" AssemblyFile="$(MSBuildToolsPath)/Microsoft.Build.Tasks.Core.dll">
    <ParameterGroup><ReadOnly ParameterType="System.Boolean" /></ParameterGroup>
    <Task><Code Type="Fragment" Language="cs"><![CDATA[
      var directory = System.IO.Path.GetDirectoryName(BuildEngine.ProjectFileOfTaskNode);
      var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(directory, "../templates/web-api/src/Directory.Packages.props"));
      var attributes = System.IO.File.GetAttributes(path);
      System.IO.File.SetAttributes(path, ReadOnly ? attributes | System.IO.FileAttributes.ReadOnly : attributes & ~System.IO.FileAttributes.ReadOnly);
    ]]></Code></Task>
  </UsingTask>
  <Target Name="Lock"><FixtureFileAccess ReadOnly="true" /></Target>
  <Target Name="Unlock"><FixtureFileAccess ReadOnly="false" /></Target>
</Project>
EOF
before="$(snapshot)"
dotnet msbuild "$FIXTURE/build/IoFault.proj" -nologo -verbosity:quiet -target:Lock
expect_failure 'denied' bash "$FIXTURE/build/increment.version.sh" 1.1.5 1.1.6
dotnet msbuild "$FIXTURE/build/IoFault.proj" -nologo -verbosity:quiet -target:Unlock
assert_unchanged
echo 'PASS: a metadata write failure rolls back the release and plugin changes byte-for-byte.'
