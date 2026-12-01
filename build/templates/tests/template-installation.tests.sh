#!/usr/bin/env bash
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/../_common.sh"
[[ $# -eq 2 && "$1" == --template-package ]] || { echo 'Usage: bash build/templates/tests/template-installation.tests.sh --template-package <nupkg>' >&2; exit 2; }
package="$(absolute_file "$2")"
parent="$TEMPLATE_REPOSITORY_ROOT/artifacts/template-installation-tests"
mkdir -p "$parent"
fixture="$(mktemp -d "$parent/bash.XXXXXX")"
checkout="$fixture/local checkout" hive="$fixture/isolated hive" completed=false
cleanup() {
    if [[ "$completed" == true ]]; then safe_remove_tree "$fixture" "$parent"
    else printf 'Installation test work directory: %s\n' "$fixture"; fi
}
trap cleanup EXIT
for relative in templates/web-api/build/install-template.sh templates/web-api/Paradigm.Enterprise.Templates.WebApi.csproj build/Paradigm.Version.props; do
    mkdir -p "$checkout/$(dirname "$relative")"
    cp -- "$TEMPLATE_REPOSITORY_ROOT/$relative" "$checkout/$relative"
done
packages="$checkout/templates/web-api/artifacts/packages"
mkdir -p "$packages"
installer="$checkout/templates/web-api/build/install-template.sh"
version="$(bash "$TEMPLATE_REPOSITORY_ROOT/build/verify-version.sh" --print-version)"
version="${version//$'\r'/}"; core="${version%%-*}"
first="$core-installation.1" next="$core-installation.2"
set_local_package() {
    template_check PackageVariant "PARADIGM_TEMPLATE_ROOT=$(native_path "$checkout")" "PARADIGM_TEMPLATE_PACKAGE=$(native_path "$package")" \
        "PARADIGM_TEMPLATE_VARIANT_VERSION=$1" "PARADIGM_TEMPLATE_MARKER=$2"
}
install_package() { bash "$installer" --hive "$hive" >> "$fixture/installer.log" 2>&1 || { cat "$fixture/installer.log" >&2; return 1; }; }
assert_generation() {
    local scenario="$1" marker="$2" output="$fixture/$1"
    dotnet new --debug:custom-hive "$hive" paradigm-webapi --name InstallationValidation.Application --output "$output" --no-update-check >> "$fixture/generation.log" 2>&1
    [[ "$(cat "$output/installation-test.txt")" == "$marker" && -f "$output/InstallationValidation.Application.slnx" ]] || { echo "$scenario generated stale or missing content." >&2; return 1; }
    printf 'PASS: %s generates expected content.\n' "$scenario"
}
set_local_package "$first" initial
install_package; assert_generation first-install initial
install_package; assert_generation repeat-install initial
rm -- "$packages/Paradigm.Enterprise.Templates.WebApi.$first.nupkg"
if bash "$installer" --hive "$hive" >> "$fixture/installer.log" 2>&1; then echo 'Missing package must fail installation.' >&2; exit 1; fi
assert_generation missing-package-preserves-install initial
set_local_package "$first" rebuilt
install_package; assert_generation same-version-rebuild rebuilt
set_local_package "$next" upgraded
install_package; assert_generation upgrade upgraded
set_local_package "$first" downgraded
install_package; assert_generation downgrade downgraded
dotnet new --debug:custom-hive "$hive" uninstall Paradigm.Enterprise.Templates.WebApi >> "$fixture/installer.log" 2>&1
if dotnet new --debug:custom-hive "$hive" paradigm-webapi --name Removed.Application --output "$fixture/removed" --no-update-check >> "$fixture/generation.log" 2>&1; then
    echo 'Uninstalled template remains usable.' >&2; exit 1
fi
[[ ! -e "$fixture/removed" ]] || { echo 'Uninstalled template wrote output.' >&2; exit 1; }
echo 'PASS: removal makes the template unavailable.'
install_package; assert_generation install-after-removal downgraded
dotnet new --debug:custom-hive "$hive" uninstall Paradigm.Enterprise.Templates.WebApi >> "$fixture/installer.log" 2>&1
completed=true
