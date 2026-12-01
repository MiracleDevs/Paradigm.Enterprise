#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIRECTORY="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
if [[ $# -lt 1 || $# -gt 2 || "${1:-}" == --help ]]; then
    echo "Usage: bash build/set-version.sh <new-version> [expected-current-version]"
    echo "Add the new release's CHANGELOG.md entry before running this command."
    [[ "${1:-}" == --help ]] && exit 0
    exit 2
fi
VERSION_PATTERN='^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?$'
if [[ ! "$1" =~ $VERSION_PATTERN || ( $# -eq 2 && ! "$2" =~ $VERSION_PATTERN ) ]]; then
    echo "Release versions must use major.minor.patch with an optional SemVer prerelease suffix." >&2
    exit 2
fi
if ! command -v dotnet >/dev/null 2>&1; then
    echo "The .NET SDK (dotnet) is required to update release metadata." >&2
    exit 1
fi

exec dotnet msbuild "$SCRIPT_DIRECTORY/Release.proj" -nologo -verbosity:minimal \
    -target:SetVersion "-property:ReleaseVersion=$1" "-property:ExpectedReleaseVersion=${2:-}"
