#!/usr/bin/env bash
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/_common.sh"

framework_feed= package_output="$TEMPLATE_REPOSITORY_ROOT/templates/web-api/artifacts/packages" keep=false
while [[ $# -gt 0 ]]; do
    case "$1" in
        --framework-packages) framework_feed="${2:?--framework-packages requires a directory}"; shift 2 ;;
        --package-output-directory) package_output="${2:?--package-output-directory requires a directory}"; shift 2 ;;
        --keep-work-directory) keep=true; shift ;;
        --help) echo 'Usage: bash build/templates/verify-templates.sh --framework-packages <directory> [--package-output-directory <directory>] [--keep-work-directory]'; exit 0 ;;
        *) echo "Unknown option: $1" >&2; exit 2 ;;
    esac
done
[[ -n "$framework_feed" ]] || { echo '--framework-packages is required.' >&2; exit 2; }
framework_feed="$(cd "$framework_feed" && pwd -P)"
mkdir -p "$package_output" "$TEMPLATE_REPOSITORY_ROOT/artifacts/template-validation"
package_output="$(cd "$package_output" && pwd -P)"
work_parent="$TEMPLATE_REPOSITORY_ROOT/artifacts/template-validation"
work="$(mktemp -d "$work_parent/bash.XXXXXX")"
completed=false
cleanup() {
    if [[ "$completed" == true && "$keep" == false ]]; then safe_remove_tree "$work" "$work_parent"
    else printf 'Template validation work directory: %s\n' "$work"; fi
}
trap cleanup EXIT

bash "$TEMPLATE_TEST_DIRECTORY/update-templates.sh" --check
version="$(bash "$TEMPLATE_REPOSITORY_ROOT/build/verify-version.sh" --print-version)"
version="${version//$'\r'/}"
global_cache="$(dotnet nuget locals global-packages --list --force-english-output)"
global_cache="${global_cache#global-packages: }"
global_cache="${global_cache//$'\r'/}"
export PARADIGM_TEMPLATE_VERSION="$version"
export PARADIGM_TEMPLATE_SOURCE_ROOT="$(native_path "$TEMPLATE_REPOSITORY_ROOT/templates/web-api/src")"
export PARADIGM_TEMPLATE_FRAMEWORK_PACKAGES="$(native_path "$framework_feed")"
export PARADIGM_TEMPLATE_PACKAGE_CACHE="$(native_path "$work/packages")"
export PARADIGM_TEMPLATE_APPLICATION=TemplateValidation.Application
export PARADIGM_TEMPLATE_DATABASE=sqlserver PARADIGM_TEMPLATE_ASPIRE=true PARADIGM_TEMPLATE_REDIS=false PARADIGM_TEMPLATE_STORAGE=false
export PARADIGM_TEMPLATE_API_DOCS=true PARADIGM_TEMPLATE_CODE_GENERATOR=true PARADIGM_TEMPLATE_APPLICATION_INSIGHTS=true
template_check Prepare "PARADIGM_TEMPLATE_ROOT=$(native_path "$work")" "PARADIGM_TEMPLATE_GLOBAL_CACHE=$global_cache"
metadata=()
while IFS= read -r line; do
    line="${line%$'\r'}"
    metadata+=("$line")
done < "$work/metadata.txt"
source_name="${metadata[0]}" short_name="${metadata[1]}" source_solution="${metadata[2]}" package_id="${metadata[3]}"
restore=(--configfile "$work/NuGet.Config" --packages "$work/packages" --disable-parallel --disable-build-servers)

dotnet restore "$work/authoring/$source_solution" "${restore[@]}"
dotnet build "$work/authoring/$source_solution" --configuration Release --no-restore --disable-build-servers --maxcpucount:1 --warnaserror
dotnet pack "$work/authoring/$source_solution" --configuration Release --no-build --no-restore --disable-build-servers --maxcpucount:1
template_check CheckNoPackages "PARADIGM_TEMPLATE_ROOT=$(native_path "$work/authoring")"
dotnet pack "$TEMPLATE_REPOSITORY_ROOT/templates/web-api/Paradigm.Enterprise.Templates.WebApi.csproj" --configuration Release --output "$work/package" --disable-build-servers
package="$work/package/$package_id.$version.nupkg"
export PARADIGM_TEMPLATE_PACKAGE="$(native_path "$package")"
template_check CheckPackage
bash "$TEMPLATE_TEST_DIRECTORY/tests/template-installation.tests.sh" --template-package "$package"
dotnet new --debug:custom-hive "$work/hive" install "$package"
generated="$work/generated/src/api"
dotnet new --debug:custom-hive "$work/hive" "$short_name" --name "$PARADIGM_TEMPLATE_APPLICATION" --output "$generated" --dry-run > "$work/preview.log"
[[ ! -e "$generated" ]] || { echo 'Template dry run wrote the output directory.' >&2; exit 1; }
dotnet new --debug:custom-hive "$work/hive" "$short_name" --name "$PARADIGM_TEMPLATE_APPLICATION" --output "$generated"
template_check CheckGenerated "PARADIGM_TEMPLATE_ROOT=$(native_path "$generated")"
solution="$generated/${source_solution//$source_name/$PARADIGM_TEMPLATE_APPLICATION}"
dotnet restore "$solution" "${restore[@]}"
dotnet build "$solution" --configuration Release --no-restore --disable-build-servers --maxcpucount:1 --warnaserror
dotnet pack "$solution" --configuration Release --no-build --no-restore --disable-build-servers --maxcpucount:1
template_check CheckNoPackages "PARADIGM_TEMPLATE_ROOT=$(native_path "$generated")"
template_check CheckRestored "PARADIGM_TEMPLATE_ROOT=$(native_path "$generated")"
bash "$TEMPLATE_TEST_DIRECTORY/test-host.sh" --solution-directory "$generated" --project-name "$PARADIGM_TEMPLATE_APPLICATION"
bash "$TEMPLATE_TEST_DIRECTORY/test-apphost.sh" --solution-directory "$generated" --project-name "$PARADIGM_TEMPLATE_APPLICATION"
bash "$TEMPLATE_TEST_DIRECTORY/tests/template-options.tests.sh" --template-package "$package" --nuget-config "$work/NuGet.Config" \
    --package-cache "$work/packages" --framework-packages "$framework_feed" --work-directory "$work/options"
cp -- "$package" "$package_output/$(basename "$package")"
completed=true
printf 'Template %s %s validated: source/package, installation lifecycle, generation, CPM, exact local framework packages, API routes, AppHost manifests, and all feature combinations.\n' "$package_id" "$version"
printf 'Validated package: %s/%s\n' "$package_output" "$(basename "$package")"
