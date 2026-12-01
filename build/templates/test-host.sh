#!/usr/bin/env bash
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/_common.sh"
directory= project= docs=true
while [[ $# -gt 0 ]]; do
    case "$1" in
        --solution-directory) directory="${2:?Missing solution directory}"; shift 2 ;;
        --project-name) project="${2:?Missing project name}"; shift 2 ;;
        --api-docs) docs="${2:?Missing API documentation boolean}"; shift 2 ;;
        *) echo "Unknown option: $1" >&2; exit 2 ;;
    esac
done
[[ -n "$directory" && -n "$project" ]] || { echo '--solution-directory and --project-name are required.' >&2; exit 2; }
require_boolean --api-docs "$docs"
directory="$(cd "$directory" && pwd -P)"
template_check TestHost "PARADIGM_TEMPLATE_ROOT=$(native_path "$directory")" "PARADIGM_TEMPLATE_APPLICATION=$project" "PARADIGM_TEMPLATE_API_DOCS=$docs"
