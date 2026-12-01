#!/usr/bin/env bash
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/../_common.sh"
package= config= cache= framework= work=
while [[ $# -gt 0 ]]; do
    case "$1" in
        --template-package) package="${2:?Missing template package}"; shift 2 ;;
        --nuget-config) config="${2:?Missing NuGet configuration}"; shift 2 ;;
        --package-cache) cache="${2:?Missing package cache}"; shift 2 ;;
        --framework-packages) framework="${2:?Missing local framework feed}"; shift 2 ;;
        --work-directory) work="${2:?Missing work directory}"; shift 2 ;;
        *) echo "Unknown option: $1" >&2; exit 2 ;;
    esac
done
[[ -n "$package" && -n "$config" && -n "$cache" && -n "$framework" ]] || { echo '--template-package, --nuget-config, --package-cache, and --framework-packages are required.' >&2; exit 2; }
package="$(absolute_file "$package")" config="$(absolute_file "$config")"
mkdir -p "$cache" "$TEMPLATE_REPOSITORY_ROOT/artifacts/template-options-tests"
cache="$(cd "$cache" && pwd -P)" framework="$(cd "$framework" && pwd -P)"
if [[ -z "$work" ]]; then work="$(mktemp -d "$TEMPLATE_REPOSITORY_ROOT/artifacts/template-options-tests/bash.XXXXXX")"; else mkdir -p "$work"; fi
work="$(cd "$work" && pwd -P)"
export PARADIGM_TEMPLATE_PACKAGE="$(native_path "$package")" PARADIGM_TEMPLATE_PACKAGE_CACHE="$(native_path "$cache")"
export PARADIGM_TEMPLATE_FRAMEWORK_PACKAGES="$(native_path "$framework")" PARADIGM_TEMPLATE_APPLICATION=WizardValidation.Application
dotnet new --debug:custom-hive "$work/hive" install "$package"
run_scenario() {
    local name="$1" engine="$2" aspire="$3" redis="$4" storage="$5" docs="$6" generator="$7" insights="$8"
    local root="$work/$name" solution
    export PARADIGM_TEMPLATE_DATABASE="$engine" PARADIGM_TEMPLATE_ASPIRE="$aspire" PARADIGM_TEMPLATE_REDIS="$redis" PARADIGM_TEMPLATE_STORAGE="$storage"
    export PARADIGM_TEMPLATE_API_DOCS="$docs" PARADIGM_TEMPLATE_CODE_GENERATOR="$generator" PARADIGM_TEMPLATE_APPLICATION_INSIGHTS="$insights"
    local arguments=(new --debug:custom-hive "$work/hive" paradigm-webapi --name "$PARADIGM_TEMPLATE_APPLICATION" --output "$root" \
        --database "$engine" --aspire "$aspire" --redis "$redis" --storage "$storage" --api-docs "$docs" --code-generator "$generator" --application-insights "$insights")
    dotnet "${arguments[@]}" --dry-run > "$work/$name.preview.log"
    [[ ! -e "$root" ]] || { echo 'Preview wrote the output directory.' >&2; exit 1; }
    dotnet "${arguments[@]}"
    template_check CheckGenerated "PARADIGM_TEMPLATE_ROOT=$(native_path "$root")"
    solution="$root/$PARADIGM_TEMPLATE_APPLICATION.slnx"
    dotnet restore "$solution" --configfile "$config" --packages "$cache" --disable-parallel --disable-build-servers --verbosity quiet
    dotnet build "$solution" --configuration Release --no-restore --disable-build-servers --maxcpucount:1 --warnaserror --verbosity quiet
    template_check CheckRestored "PARADIGM_TEMPLATE_ROOT=$(native_path "$root")"
    if [[ "$aspire" == true || "$redis" == true || "$storage" == true ]]; then
        bash "$TEMPLATE_TEST_DIRECTORY/test-apphost.sh" --solution-directory "$root" --project-name "$PARADIGM_TEMPLATE_APPLICATION" --database "$engine" --redis "$redis" --storage "$storage"
    fi
    if [[ "$name" == sqlserver-aspire || "$name" == redis-storage ]]; then
        bash "$TEMPLATE_TEST_DIRECTORY/test-host.sh" --solution-directory "$root" --project-name "$PARADIGM_TEMPLATE_APPLICATION" --api-docs "$docs"
    fi
    printf 'PASS: %s selected files/packages, build, local package hashes, and resource manifest.\n' "$name"
}
for engine in sqlserver postgresql mysql oracle; do
    run_scenario "$engine-minimal" "$engine" false false false false false false
    run_scenario "$engine-aspire" "$engine" true false false true true true
done
run_scenario redis-storage postgresql false true true false true false
run_scenario redis-only mysql false true false true false false
run_scenario storage-only oracle false false true false false false
printf 'Template option matrix passed: 11 combinations. Artifacts: %s\n' "$work"
