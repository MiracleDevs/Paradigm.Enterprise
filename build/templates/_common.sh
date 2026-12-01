#!/usr/bin/env bash
# Shared primitives for Bash template checks; no PowerShell, Python, or jq.
TEMPLATE_TEST_DIRECTORY="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
TEMPLATE_REPOSITORY_ROOT="$(cd "$TEMPLATE_TEST_DIRECTORY/../.." && pwd -P)"

native_path() {
    if command -v cygpath >/dev/null 2>&1; then cygpath -m "$1"; else printf '%s\n' "$1"; fi
}

absolute_file() {
    (cd "$(dirname "$1")" && printf '%s/%s\n' "$(pwd -P)" "$(basename "$1")")
}

template_check() {
    local operation="$1"
    shift
    env "$@" dotnet msbuild "$TEMPLATE_TEST_DIRECTORY/Validation.proj" -nologo -verbosity:minimal \
        "-property:ValidationOperation=$operation" -target:Run
}

safe_remove_tree() {
    local target="$1" parent="$2" resolved
    [[ -d "$target" && ! -L "$target" ]] || { echo "Unsafe cleanup target: $target" >&2; return 1; }
    parent="$(cd "$parent" && pwd -P)"
    resolved="$(cd "$target" && pwd -P)"
    case "$resolved" in
        "$parent/"*) rm -rf -- "$resolved" ;;
        *) echo "Unsafe cleanup target: $resolved" >&2; return 1 ;;
    esac
}

require_boolean() {
    [[ "$2" == true || "$2" == false ]] || { echo "$1 must be true or false." >&2; return 2; }
}
