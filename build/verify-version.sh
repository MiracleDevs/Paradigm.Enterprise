#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIRECTORY="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
if [[ $# -gt 0 && "${1:-}" != --print-version ]]; then
    echo "Usage: bash build/verify-version.sh [--print-version]" >&2
    exit 2
fi
if [[ $# -gt 1 ]]; then
    echo "Usage: bash build/verify-version.sh [--print-version]" >&2
    exit 2
fi
if ! command -v dotnet >/dev/null 2>&1; then
    echo "The .NET SDK (dotnet) is required to verify release metadata." >&2
    exit 1
fi
if [[ "${1:-}" == --print-version ]]; then
    exec dotnet msbuild "$SCRIPT_DIRECTORY/Paradigm.Version.props" -nologo -getProperty:ParadigmEnterpriseVersion
fi
exec dotnet msbuild "$SCRIPT_DIRECTORY/Release.proj" -nologo -verbosity:minimal -target:VerifyVersion
