#!/usr/bin/env bash
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/../_common.sh"
bash "$TEMPLATE_REPOSITORY_ROOT/build/tests/release.tests.sh"
parent="$TEMPLATE_REPOSITORY_ROOT/artifacts/template-maintenance-tests"
mkdir -p "$parent"
fixture="$(mktemp -d "$parent/bash.XXXXXX")" completed=false
cleanup() {
    if [[ "$completed" == true ]]; then safe_remove_tree "$fixture" "$parent"
    else printf 'Maintenance test work directory: %s\n' "$fixture"; fi
}
trap cleanup EXIT
mkdir -p "$fixture/inventory"
template_check TestInventory "PARADIGM_TEMPLATE_ROOT=$(native_path "$fixture/inventory")"
for relative in build/Release.proj build/ParadigmReleaseMetadata.cs build/Paradigm.Version.props src/Directory.Packages.props \
    templates/web-api/Paradigm.Enterprise.Templates.WebApi.csproj templates/web-api/README.md templates/web-api/LICENSE; do
    mkdir -p "$fixture/$(dirname "$relative")"
    cp -- "$TEMPLATE_REPOSITORY_ROOT/$relative" "$fixture/$relative"
done
source_root="$TEMPLATE_REPOSITORY_ROOT/templates/web-api/src"
while IFS= read -r -d '' file; do
    relative="${file#"$source_root/"}"
    mkdir -p "$fixture/templates/web-api/src/$(dirname "$relative")"
    cp -- "$file" "$fixture/templates/web-api/src/$relative"
done < <(find "$source_root" -type d \( -iname bin -o -iname obj -o -name .vs \) -prune -o -type f ! -name '*.user' ! -name '*.suo' -print0)
central="$fixture/templates/web-api/src/Directory.Packages.props"
sed 's/<ParadigmEnterpriseVersion>[^<]*</<ParadigmEnterpriseVersion>0.0.0</' "$central" > "$fixture/drifted.props"
cp -- "$fixture/drifted.props" "$central"
if dotnet pack "$fixture/templates/web-api/Paradigm.Enterprise.Templates.WebApi.csproj" --output "$fixture/package-output" --disable-build-servers > "$fixture/pack.log" 2>&1; then
    echo 'Direct packaging must reject central-version drift.' >&2; exit 1
fi
grep -q 'Template version drift' "$fixture/pack.log" || { cat "$fixture/pack.log" >&2; exit 1; }
[[ -z "$(find "$fixture/package-output" -name '*.nupkg' -print -quit 2>/dev/null)" ]] || { echo 'Packing emitted a package despite version drift.' >&2; exit 1; }
echo 'PASS: direct dotnet pack rejects stale central versions without emitting a package.'
completed=true
