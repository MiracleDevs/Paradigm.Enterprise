#!/usr/bin/env bash
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/_common.sh"
directory= project= database=sqlserver redis=false storage=false
while [[ $# -gt 0 ]]; do
    case "$1" in
        --solution-directory) directory="${2:?Missing solution directory}"; shift 2 ;;
        --project-name) project="${2:?Missing project name}"; shift 2 ;;
        --database) database="${2:?Missing database engine}"; shift 2 ;;
        --redis) redis="${2:?Missing Redis boolean}"; shift 2 ;;
        --storage) storage="${2:?Missing storage boolean}"; shift 2 ;;
        *) echo "Unknown option: $1" >&2; exit 2 ;;
    esac
done
[[ -n "$directory" && -n "$project" ]] || { echo '--solution-directory and --project-name are required.' >&2; exit 2; }
case "$database" in sqlserver|postgresql|mysql|oracle) ;; *) echo 'Unsupported database engine.' >&2; exit 2 ;; esac
require_boolean --redis "$redis"
require_boolean --storage "$storage"
directory="$(cd "$directory" && pwd -P)"
template_check TestAppHost "PARADIGM_TEMPLATE_ROOT=$(native_path "$directory")" "PARADIGM_TEMPLATE_APPLICATION=$project" \
    "PARADIGM_TEMPLATE_DATABASE=$database" "PARADIGM_TEMPLATE_REDIS=$redis" "PARADIGM_TEMPLATE_STORAGE=$storage"
