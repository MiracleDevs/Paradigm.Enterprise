#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIRECTORY="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
if [[ $# -ne 2 ]]; then
    echo "Usage: bash build/increment.version.sh <old-version> <new-version>" >&2
    echo "Add the new release's CHANGELOG.md entry before running this command." >&2
    exit 2
fi
exec bash "$SCRIPT_DIRECTORY/set-version.sh" "$2" "$1"
