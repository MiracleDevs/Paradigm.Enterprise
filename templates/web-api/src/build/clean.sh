#!/usr/bin/env bash
set -euo pipefail
SCRIPT_DIRECTORY="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
API_DIRECTORY="$(cd "$SCRIPT_DIRECTORY/.." && pwd -P)"
source "$SCRIPT_DIRECTORY/_include.sh"

usage() {
    echo 'Usage: bash build/clean.sh [api]'
#if (HasClientPath)
    echo '       bash build/clean.sh client|all'
    echo 'client cleans node_modules and dist in the configured client directory; all also cleans the API.'
#endif
    echo 'api (the default) removes bin and obj beside API solution project files.'
}

case "${1:-api}" in -h|--help|help) usage; exit 0 ;; esac
[[ $# -le 1 ]] || { usage >&2; exit 2; }
target="${1:-api}"
case "$target" in
    api) ;;
#if (HasClientPath)
    client|all) ;;
#endif
    *) error "Unsupported clean target: $target"; usage >&2; exit 2 ;;
esac
[[ -f "$API_DIRECTORY/Paradigm.Web.ApiTemplate.slnx" ]] || { error 'Run this script from the generated API build folder.'; exit 1; }
require_command find

#if (HasClientPath)
if [[ "$target" == client || "$target" == all ]]; then
    CLIENT_DIRECTORY="$(client_directory "$API_DIRECTORY")"
    [[ -n "$CLIENT_DIRECTORY" ]] || { error 'Configure the client path in build/_include.sh before cleaning the client.'; exit 1; }
fi
#endif

if [[ "$target" == api || "$target" == all ]]; then
    header 'Cleaning API build artifacts'
    project_list="$(mktemp "${TMPDIR:-/tmp}/paradigm-clean.XXXXXX")"
    trap 'rm -f -- "$project_list"' EXIT
    find "$API_DIRECTORY" -type d \( -name .git -o -name bin -o -name obj -o -name node_modules \) -prune -o -type f -name '*.csproj' -print0 > "$project_list"
    while IFS= read -r -d '' project; do
        project_directory="$(cd "$(dirname "$project")" && pwd -P)"
        case "$project_directory/" in "$API_DIRECTORY/"*) ;; *) error "Project is outside the API directory: $project"; exit 1 ;; esac
        remove_artifact_directory "$project_directory" "$project_directory/bin"
        remove_artifact_directory "$project_directory" "$project_directory/obj"
    done < "$project_list"
fi
#if (HasClientPath)
if [[ "$target" == client || "$target" == all ]]; then
    header 'Cleaning client build artifacts'
    remove_artifact_directory "$CLIENT_DIRECTORY" "$CLIENT_DIRECTORY/node_modules"
    remove_artifact_directory "$CLIENT_DIRECTORY" "$CLIENT_DIRECTORY/dist"
fi
#endif
footer 'Cleanup completed.'
