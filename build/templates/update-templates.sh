#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIRECTORY="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
TARGET=UpdateTemplates
if [[ $# -gt 0 ]]; then
    if [[ $# -eq 1 && "$1" == --check ]]; then
        TARGET=CheckTemplates
    else
        echo "Usage: bash build/templates/update-templates.sh [--check]" >&2
        exit 2
    fi
fi
if ! command -v dotnet >/dev/null 2>&1; then
    echo "The .NET SDK (dotnet) is required to synchronize template versions." >&2
    exit 1
fi
exec dotnet msbuild "$SCRIPT_DIRECTORY/../Release.proj" -nologo -verbosity:minimal "-target:$TARGET"
