#!/usr/bin/env bash

C_DARK_GRAY='' C_LIGHT_RED='' C_LIGHT_GREEN='' C_YELLOW='' C_WHITE='' C_RESET=''
if [[ -t 1 && -z "${NO_COLOR:-}" ]]; then
    C_DARK_GRAY='\033[1;30m' C_LIGHT_RED='\033[1;31m' C_LIGHT_GREEN='\033[1;32m'
    C_YELLOW='\033[1;33m' C_WHITE='\033[1;37m' C_RESET='\033[0m'
fi

newline() { printf '\n'; }
header() { printf '\n%b%s%b\n' "$C_WHITE" "$1" "$C_RESET"; }
footer() { printf '\n%b%s%b\n' "$C_LIGHT_GREEN" "$1" "$C_RESET"; }
message() { printf '%b[%s]%b %s\n' "$C_DARK_GRAY" "$(date '+%Y-%m-%d %H:%M:%S')" "$C_RESET" "$1"; }
error() { printf '%bERROR: %s%b\n' "$C_LIGHT_RED" "$1" "$C_RESET" >&2; }
optional() { printf '[%s] ' "$1"; }
argument() { printf '%b%s%b %s %s' "$C_LIGHT_GREEN" "$1" "$C_RESET" "${2:-}" "${3:-}"; }

require_command() {
    command -v "$1" >/dev/null 2>&1 || { error "Required command '$1' was not found on PATH."; return 1; }
}

native_path() {
    if command -v cygpath >/dev/null 2>&1; then cygpath -m "$1"; else printf '%s\n' "$1"; fi
}

# The wizard sets this repository-relative path. The API is generated in src/api.
client_directory() {
    local api_directory="$1" relative='__CLIENT_PATH_BASH__' repository_directory resolved
    [[ "$relative" != *$'\n'* && "$relative" != *$'\r'* ]] || { error 'The client path must be a single line.'; return 1; }
    relative="${relative#"${relative%%[![:space:]]*}"}"
    relative="${relative%"${relative##*[![:space:]]}"}"
    [[ -n "$relative" && "$relative" != __CLIENT_* ]] || return 0
    relative="${relative//\\//}"
    case "$relative" in
        /*|*:*|..|../*|*/../*|*/..) error 'The client path must stay inside the repository.'; return 1 ;;
    esac
    repository_directory="$(cd "$api_directory/../.." && pwd -P)"
    [[ -d "$repository_directory/$relative" ]] || { error "Client directory not found: $repository_directory/$relative"; return 1; }
    resolved="$(cd "$repository_directory/$relative" && pwd -P)"
    case "$resolved/" in "$repository_directory/"?*) ;; *) error 'The client path must stay inside the repository.'; return 1 ;; esac
    case "$resolved/" in "$api_directory/"*) error 'The client directory must be separate from the API.'; return 1 ;; esac
    case "$api_directory/" in "$resolved/"*) error 'The client directory cannot contain the API.'; return 1 ;; esac
    printf '%s\n' "$resolved"
}

# Resolve and check each exact artifact directory before recursive removal.
remove_artifact_directory() {
    local scope="$1" target="$2" resolved
    [[ -e "$target" || -L "$target" ]] || return 0
    [[ -d "$target" && ! -L "$target" ]] || { error "Refusing to clean linked or non-directory artifact: $target"; return 1; }
    resolved="$(cd "$target" && pwd -P)"
    [[ "$resolved" == "$target" ]] || { error "Artifact path resolves elsewhere: $target"; return 1; }
    case "$resolved" in "$scope/"*) ;; *) error "Artifact is outside its project: $target"; return 1 ;; esac
    message "Removing $resolved"
    rm -rf -- "$resolved"
}
