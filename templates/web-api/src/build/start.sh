#!/usr/bin/env bash

# Source this file from the repository-root startup wrapper; actions require explicit calls.
source "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)/_include.sh"

api_directory() {
    (cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd -P)
}

repository_directory() {
    local directory
    directory="$(api_directory)" || return
    (cd "$directory/../.." && pwd -P)
}

# Validate only the prerequisites of the selected template features.
require_prerequisites() {
    local sdk_list sdk_version sdk_location found_sdk=false
    require_command dotnet || return
    sdk_list="$(dotnet --list-sdks)" || return
    while read -r sdk_version sdk_location; do
        if [[ "$sdk_version" == 10.* ]]; then found_sdk=true; break; fi
    done <<< "$sdk_list"
    [[ "$found_sdk" == true ]] || { error 'A .NET 10 SDK is required.'; return 1; }
#if (IncludeAspire)
    require_command docker || return
    docker info >/dev/null 2>&1 || { error 'Docker is not running or cannot be reached.'; return 1; }
    local root manifest
    root="$(repository_directory)" || return
    manifest="$(local_tool_manifest "$root")" || return
    (cd "$root" && dotnet tool restore --tool-manifest "$(native_path "$manifest")")
#endif
}

#if (IncludeAspire)
local_tool_manifest() {
    local root="$1" candidate
    for candidate in "$root/.config/dotnet-tools.json" "$root/dotnet-tools.json"; do
        if [[ -f "$candidate" ]]; then printf '%s\n' "$candidate"; return 0; fi
    done
    error 'A repository-local .NET tool manifest containing Aspire.Cli is required. Create it with dotnet new tool-manifest and dotnet tool install Aspire.Cli.'
    return 1
}

# Invoke explicitly from a repository-root wrapper; never during API startup.
run_aspire_with_app_host() {
    [[ $# -gt 0 ]] || { error 'Pass an Aspire command, such as run or stop.'; return 2; }
    require_command dotnet || return
    local root host
    root="$(repository_directory)" || return
    local_tool_manifest "$root" >/dev/null || return
    host="${APP_HOST_PATH:-$(api_directory)/Paradigm.Web.ApiTemplate.AppHost/Paradigm.Web.ApiTemplate.AppHost.csproj}"
    host="${host//\\//}"
    case "$host" in /*|[A-Za-z]:/*) ;; *) host="$root/$host" ;; esac
    [[ -f "$host" ]] || { error "The AppHost path does not exist: $host"; return 1; }
    (cd "$root" && dotnet tool run aspire -- "$@" --apphost "$(native_path "$host")")
}
#endif

#if (HasClientPath)
# Explicit opt-in: mkcert installs its local CA and prepares repository-root .certs.
ensure_local_client_certificate() (
    local root mkcert_path candidate certificates
    root="$(repository_directory)" || return
    mkcert_path="$(command -v mkcert || true)"
    if [[ -z "$mkcert_path" && -n "${USERPROFILE:-}" ]]; then
        for candidate in "${USERPROFILE//\\//}"/AppData/Local/Microsoft/WinGet/Packages/FiloSottile.mkcert_*/mkcert.exe; do
            if [[ -x "$candidate" ]]; then mkcert_path="$candidate"; break; fi
        done
    fi
    [[ -n "$mkcert_path" ]] || { error 'mkcert is required for client HTTPS. Install it for your platform and retry.'; return 1; }
    "$mkcert_path" -install || return
    certificates="$root/.certs"
    if [[ -f "$certificates/localhost.pem" && -f "$certificates/localhost-key.pem" ]]; then return 0; fi
    umask 077
    mkdir -p "$certificates" || return
    "$mkcert_path" -cert-file "$(native_path "$certificates/localhost.pem")" \
        -key-file "$(native_path "$certificates/localhost-key.pem")" localhost 127.0.0.1 ::1
)
#endif

