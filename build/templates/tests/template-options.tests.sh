#!/usr/bin/env bash
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/../_common.sh"
package= config= cache= framework= work= scripts_only=false
while [[ $# -gt 0 ]]; do
    case "$1" in
        --template-package) package="${2:?Missing template package}"; shift 2 ;;
        --nuget-config) config="${2:?Missing NuGet configuration}"; shift 2 ;;
        --package-cache) cache="${2:?Missing package cache}"; shift 2 ;;
        --framework-packages) framework="${2:?Missing local framework feed}"; shift 2 ;;
        --work-directory) work="${2:?Missing work directory}"; shift 2 ;;
        --scripts-only) scripts_only=true; shift ;;
        *) echo "Unknown option: $1" >&2; exit 2 ;;
    esac
done
[[ -n "$package" && -n "$config" && -n "$cache" && -n "$framework" ]] || { echo '--template-package, --nuget-config, --package-cache, and --framework-packages are required.' >&2; exit 2; }
package="$(absolute_file "$package")" config="$(absolute_file "$config")"
mkdir -p "$cache" "$TEMPLATE_REPOSITORY_ROOT/artifacts/template-options-tests"
cache="$(cd "$cache" && pwd -P)" framework="$(cd "$framework" && pwd -P)"
if [[ -z "$work" ]]; then work="$(mktemp -d "$TEMPLATE_REPOSITORY_ROOT/artifacts/template-options-tests/bash.XXXXXX")"; else mkdir -p "$work"; fi
work="$(cd "$work" && pwd -P)"

# Exercise generated helpers in disposable repositories, with dotnet/npx replaced by bounded stubs.
test_build_scripts() {
    local source_root="$1" scenario="$2" generator="$3" client_path="$4" docs="$5" include_aspire="$6"
    local fixture="$work/script checks/$scenario" api fake trace node_command='' client='' proxy=''
    api="$fixture/src/api" fake="$fixture/fake-bin" trace="$fixture/commands.log"
    mkdir -p "$api" "$fake"
    cp -R -- "$source_root/build" "$api/build"
    cp -- "$source_root/$PARADIGM_TEMPLATE_APPLICATION.slnx" "$api/"
    if command -v node >/dev/null 2>&1; then node_command="$(command -v node)"; fi
    cat > "$fake/dotnet" <<'SH'
#!/usr/bin/env bash
printf 'dotnet:%s' "$PWD" >> "$SCRIPT_TEST_TRACE"
printf ' <%s>' "$@" >> "$SCRIPT_TEST_TRACE"
printf '\n' >> "$SCRIPT_TEST_TRACE"
[[ "${SCRIPT_TEST_FAIL:-0}" == 0 ]] || exit 41
if [[ "${1:-}" == --list-sdks ]]; then printf '%s [fixture]\n' "${SCRIPT_TEST_SDK:-10.0.100}"; fi
if [[ "${1:-}" == tool ]]; then exit "${SCRIPT_TEST_TOOL_FAIL:-0}"; fi
if [[ "${1:-}" == run && -n "${SCRIPT_TEST_PROXY:-}" ]]; then
    mkdir -p "$(dirname "$SCRIPT_TEST_PROXY")"
    printf 'export interface Example {\n    value: string | undefined;\n    values: Array<string> | undefined;\n}\nlet unchanged: string | undefined;\n' > "$SCRIPT_TEST_PROXY"
fi
SH
    cat > "$fake/docker" <<'SH'
#!/usr/bin/env bash
printf 'docker:%s <%s>\n' "$PWD" "$*" >> "$SCRIPT_TEST_TRACE"
exit "${SCRIPT_TEST_DOCKER_FAIL:-0}"
SH
    cat > "$fake/mkcert" <<'SH'
#!/usr/bin/env bash
printf 'mkcert:%s' "$PWD" >> "$SCRIPT_TEST_TRACE"
printf ' <%s>' "$@" >> "$SCRIPT_TEST_TRACE"
printf '\n' >> "$SCRIPT_TEST_TRACE"
if [[ "${1:-}" == -install ]]; then exit "${SCRIPT_TEST_TRUST_FAIL:-0}"; fi
[[ "${SCRIPT_TEST_CERT_FAIL:-0}" == 0 ]] || exit 43
certificate='' key=''
while [[ $# -gt 0 ]]; do
    case "$1" in
        -cert-file) certificate="$2"; shift 2 ;;
        -key-file) key="$2"; shift 2 ;;
        *) shift ;;
    esac
done
printf 'fixture certificate\n' > "$certificate"
printf 'fixture key\n' > "$key"
SH
    cat > "$fake/node" <<'SH'
#!/usr/bin/env bash
printf 'node:%s\n' "$PWD" >> "$SCRIPT_TEST_TRACE"
[[ "${SCRIPT_TEST_ALLOW_NODE:-false}" == true ]] || exit 91
if [[ -n "${SCRIPT_TEST_NODE:-}" ]]; then exec "$SCRIPT_TEST_NODE" "$@"; fi
SH
    cat > "$fake/npx" <<'SH'
#!/usr/bin/env bash
printf 'npx:%s' "$PWD" >> "$SCRIPT_TEST_TRACE"
printf ' <%s>' "$@" >> "$SCRIPT_TEST_TRACE"
printf '\n' >> "$SCRIPT_TEST_TRACE"
SH
    chmod +x "$fake/dotnet" "$fake/node" "$fake/npx" "$fake/docker" "$fake/mkcert"
    if [[ -n "$client_path" ]]; then client="$fixture/$client_path"; mkdir -p "$client"; fi
    if [[ "$generator" == true ]]; then
        mkdir -p "$api/$PARADIGM_TEMPLATE_APPLICATION.CodeGenerator"
        cp -- "$source_root/$PARADIGM_TEMPLATE_APPLICATION.CodeGenerator/appsettings.json" "$api/$PARADIGM_TEMPLATE_APPLICATION.CodeGenerator/"
        printf '<Project />\n' > "$api/$PARADIGM_TEMPLATE_APPLICATION.CodeGenerator/$PARADIGM_TEMPLATE_APPLICATION.CodeGenerator.csproj"
        local allow_node=false
        if [[ -n "$client_path" && "$docs" == true ]]; then
            allow_node=true
            proxy="$client/src/app/services/http/clients/api-proxies-angular.ts"
        fi
        env PATH="$fake:$PATH" SCRIPT_TEST_TRACE="$trace" SCRIPT_TEST_PROXY="$proxy" SCRIPT_TEST_ALLOW_NODE="$allow_node" SCRIPT_TEST_NODE="$node_command" \
            bash "$api/build/generate-code.sh" build format > "$fixture/generation.log" 2>&1
        [[ "$(grep -c '^dotnet:' "$trace")" == 4 ]] || { cat "$trace" >&2; return 1; }
        grep -F "dotnet:$api/$PARADIGM_TEMPLATE_APPLICATION.CodeGenerator <run>" "$trace" >/dev/null
        if [[ "$allow_node" == true ]]; then
            grep -q '^node:' "$trace"
            if [[ -n "$node_command" ]]; then
                grep -F 'value?: string;' "$proxy" >/dev/null
                grep -F 'values?: Array<string>;' "$proxy" >/dev/null
                grep -F 'let unchanged: string | undefined;' "$proxy" >/dev/null
                cp -- "$proxy" "$fixture/first.ts"
                printf '{"type":"module"}\n' > "$fixture/package.json"
                "$node_command" "$(native_path "$api/build/replace-ts-variables.js")" "$(native_path "$client")" "$(native_path "$api/$PARADIGM_TEMPLATE_APPLICATION.CodeGenerator/appsettings.json")" > "$fixture/esm.log"
                cmp -- "$proxy" "$fixture/first.ts"
            else
                echo 'SKIP: TypeScript transformation runtime checks require Node.js.'
            fi
        else
            ! grep -q '^node:' "$trace" || { echo 'Backend generation unexpectedly invoked Node.js.' >&2; return 1; }
        fi
        if [[ -n "$client_path" ]]; then grep -F "npx:$client" "$trace" >/dev/null; fi
        : > "$trace"
        local status=0
        env PATH="$fake:$PATH" SCRIPT_TEST_TRACE="$trace" SCRIPT_TEST_FAIL=1 SCRIPT_TEST_ALLOW_NODE="$allow_node" \
            bash "$api/build/generate-code.sh" > "$fixture/failure.log" 2>&1 || status=$?
        [[ "$status" == 41 && "$(grep -c '^dotnet:' "$trace")" == 1 ]] || { echo 'Generation failure did not stop the script.' >&2; return 1; }
        ! grep -q '^node:' "$trace"
    fi

    local project="$api/project with spaces"
    mkdir -p "$project/bin" "$project/obj" "$api/unrelated/bin" "$fixture/outside/bin"
    printf '<Project />\n' > "$project/Fixture.csproj"
    printf keep > "$project/Source.cs"
    printf keep > "$api/unrelated/bin/keep"
    printf keep > "$fixture/outside/bin/keep"
    bash "$api/build/clean.sh" api > "$fixture/cleanup.log"
    [[ ! -e "$project/bin" && ! -e "$project/obj" && -f "$project/Source.cs" && -f "$api/unrelated/bin/keep" && -f "$fixture/outside/bin/keep" ]]
    if [[ -n "$client_path" ]]; then
        mkdir -p "$client/node_modules" "$client/dist"
        printf keep > "$client/source.ts"
        bash "$api/build/clean.sh" client >> "$fixture/cleanup.log"
        [[ ! -e "$client/node_modules" && ! -e "$client/dist" && -f "$client/source.ts" ]]
    fi
    if [[ -n "$node_command" ]]; then
        "$node_command" --input-type=commonjs -e 'require("node:fs").symlinkSync(process.argv[1], process.argv[2], process.platform === "win32" ? "junction" : "dir")' "$fixture/outside/bin" "$project/bin"
        if bash "$api/build/clean.sh" api >> "$fixture/cleanup.log" 2>&1; then echo 'Cleanup accepted a linked artifact directory.' >&2; return 1; fi
        [[ -f "$fixture/outside/bin/keep" ]]
    fi
    test_start_helpers "$api" "$fixture" "$fake" "$trace" "$include_aspire" "$client_path"
    printf 'PASS: %s generated scripts, startup helpers, failure propagation, spaces, client opt-in, and bounded cleanup.\n' "$scenario"
}

test_start_helpers() {
    local api="$1" fixture="$2" fake="$3" trace="$4" include_aspire="$5" client_path="$6" host
    local runner=(env PATH="$fake:$PATH" SCRIPT_TEST_TRACE="$trace")
    : > "$trace"
    "${runner[@]}" bash -c 'source "$1"; [[ ! -s "$SCRIPT_TEST_TRACE" ]] && ! declare -F require_prerequisites && ! declare -F run_aspire_with_app_host && ! declare -F ensure_local_client_certificate' -- "$api/build/_include.sh"
    "${runner[@]}" bash -c 'source "$1"; [[ ! -s "$SCRIPT_TEST_TRACE" ]]' -- "$api/build/start.sh"
    if [[ "$include_aspire" == true ]]; then
        mkdir -p "$fixture/.config" "$api/$PARADIGM_TEMPLATE_APPLICATION.AppHost"
        printf '{"version":1,"isRoot":true,"tools":{}}\n' > "$fixture/.config/dotnet-tools.json"
        host="$api/$PARADIGM_TEMPLATE_APPLICATION.AppHost/$PARADIGM_TEMPLATE_APPLICATION.AppHost.csproj"
        printf '<Project />\n' > "$host"
    fi
    "${runner[@]}" bash -c 'set -e; source "$1"; previous="$PWD"; require_prerequisites; [[ "$PWD" == "$previous" ]]' -- "$api/build/start.sh" > "$fixture/prerequisites.log" 2>&1
    grep -F '<--list-sdks>' "$trace" >/dev/null
    if "${runner[@]}" SCRIPT_TEST_SDK=9.0.100 bash -c 'source "$1"; require_prerequisites' -- "$api/build/start.sh" >> "$fixture/prerequisites.log" 2>&1; then
        echo 'Prerequisites accepted a missing .NET 10 SDK.' >&2; return 1
    fi
    if [[ "$include_aspire" == true ]]; then
        grep -F "docker:" "$trace" >/dev/null
        grep -F "dotnet:$fixture <tool> <restore> <--tool-manifest> <$(native_path "$fixture/.config/dotnet-tools.json")>" "$trace" >/dev/null
        if "${runner[@]}" SCRIPT_TEST_DOCKER_FAIL=1 bash -c 'source "$1"; require_prerequisites' -- "$api/build/start.sh" >> "$fixture/prerequisites.log" 2>&1; then
            echo 'Prerequisites accepted an unavailable Docker daemon.' >&2; return 1
        fi
        if "${runner[@]}" SCRIPT_TEST_TOOL_FAIL=42 bash -c 'source "$1"; require_prerequisites' -- "$api/build/start.sh" >> "$fixture/prerequisites.log" 2>&1; then
            echo 'Prerequisites ignored a tool restore failure.' >&2; return 1
        fi
        : > "$trace"
        "${runner[@]}" bash -c 'set -e; source "$1"; previous="$PWD"; run_aspire_with_app_host run --launch-profile "profile with spaces"; [[ "$PWD" == "$previous" ]]' -- "$api/build/start.sh" > "$fixture/aspire.log" 2>&1
        grep -F "dotnet:$fixture <tool> <run> <aspire> <--> <run> <--launch-profile> <profile with spaces> <--apphost> <$(native_path "$host")>" "$trace" >/dev/null
        mkdir -p "$fixture/another host"
        printf '<Project />\n' > "$fixture/another host/Custom.csproj"
        "${runner[@]}" APP_HOST_PATH='another host/Custom.csproj' bash -c 'source "$1"; run_aspire_with_app_host stop' -- "$api/build/start.sh" >> "$fixture/aspire.log" 2>&1
        grep -F "<--apphost> <$(native_path "$fixture/another host/Custom.csproj")>" "$trace" >/dev/null
        if "${runner[@]}" APP_HOST_PATH=missing.csproj bash -c 'source "$1"; run_aspire_with_app_host run' -- "$api/build/start.sh" >> "$fixture/aspire.log" 2>&1; then
            echo 'Aspire accepted a missing AppHost.' >&2; return 1
        fi
        if "${runner[@]}" SCRIPT_TEST_TOOL_FAIL=42 bash -c 'source "$1"; run_aspire_with_app_host run' -- "$api/build/start.sh" >> "$fixture/aspire.log" 2>&1; then
            echo 'Aspire ignored the CLI failure.' >&2; return 1
        fi
        rm -- "$fixture/.config/dotnet-tools.json"
        if "${runner[@]}" bash -c 'source "$1"; require_prerequisites' -- "$api/build/start.sh" >> "$fixture/prerequisites.log" 2>&1; then
            echo 'Prerequisites accepted a missing repository-local tool manifest.' >&2; return 1
        fi
    else
        ! grep -qE '^(docker:|.*<tool>)' "$trace"
        "${runner[@]}" bash -c 'source "$1"; ! declare -F run_aspire_with_app_host' -- "$api/build/start.sh"
    fi
    if [[ -n "$client_path" ]]; then
        : > "$trace"
        "${runner[@]}" bash -c 'source "$1"; before="$(umask)"; ensure_local_client_certificate && [[ "$(umask)" == "$before" ]]' -- "$api/build/start.sh" > "$fixture/certificate.log" 2>&1
        [[ -f "$fixture/.certs/localhost.pem" && -f "$fixture/.certs/localhost-key.pem" ]]
        grep -F '<localhost> <127.0.0.1> <::1>' "$trace" >/dev/null
        "${runner[@]}" SCRIPT_TEST_CERT_FAIL=1 bash -c 'source "$1"; ensure_local_client_certificate' -- "$api/build/start.sh" >> "$fixture/certificate.log" 2>&1
        [[ "$(grep -c '<-cert-file>' "$trace")" == 1 ]]
        if "${runner[@]}" SCRIPT_TEST_TRUST_FAIL=1 bash -c 'source "$1"; ensure_local_client_certificate' -- "$api/build/start.sh" >> "$fixture/certificate.log" 2>&1; then
            echo 'Certificate setup ignored a CA installation failure.' >&2; return 1
        fi
    else
        "${runner[@]}" bash -c 'source "$1"; ! declare -F ensure_local_client_certificate' -- "$api/build/start.sh"
    fi
}
export PARADIGM_TEMPLATE_PACKAGE="$(native_path "$package")" PARADIGM_TEMPLATE_PACKAGE_CACHE="$(native_path "$cache")"
export PARADIGM_TEMPLATE_FRAMEWORK_PACKAGES="$(native_path "$framework")" PARADIGM_TEMPLATE_APPLICATION=WizardValidation.Application
dotnet new --debug:custom-hive "$work/hive" install "$package"
run_scenario() {
    local name="$1" engine="$2" aspire="$3" redis="$4" storage="$5" docs="$6" generator="$7" insights="$8" client_path="${9:-}"
    local root="$work/$name/src/api" solution
    export PARADIGM_TEMPLATE_DATABASE="$engine" PARADIGM_TEMPLATE_ASPIRE="$aspire" PARADIGM_TEMPLATE_REDIS="$redis" PARADIGM_TEMPLATE_STORAGE="$storage"
    export PARADIGM_TEMPLATE_API_DOCS="$docs" PARADIGM_TEMPLATE_CODE_GENERATOR="$generator" PARADIGM_TEMPLATE_APPLICATION_INSIGHTS="$insights"
    export PARADIGM_TEMPLATE_CLIENT_PATH="$client_path"
    local arguments=(new --debug:custom-hive "$work/hive" paradigm-webapi --name "$PARADIGM_TEMPLATE_APPLICATION" --output "$root" \
        --database "$engine" --aspire "$aspire" --redis "$redis" --storage "$storage" --api-docs "$docs" --code-generator "$generator" --application-insights "$insights")
    if [[ -n "$client_path" ]]; then arguments+=(--client-path "$client_path"); fi
    dotnet "${arguments[@]}" --dry-run > "$work/$name.preview.log"
    [[ ! -e "$root" ]] || { echo 'Preview wrote the output directory.' >&2; exit 1; }
    dotnet "${arguments[@]}"
    template_check CheckGenerated "PARADIGM_TEMPLATE_ROOT=$(native_path "$root")"
    for script in "$root/build/"*.sh; do bash -n "$script"; done
    local include_aspire=false
    if [[ "$aspire" == true || "$redis" == true || "$storage" == true ]]; then include_aspire=true; fi
    test_build_scripts "$root" "$name" "$generator" "$client_path" "$docs" "$include_aspire"
    if [[ "$scripts_only" == true ]]; then return 0; fi
    solution="$root/$PARADIGM_TEMPLATE_APPLICATION.slnx"
    dotnet restore "$solution" --configfile "$config" --packages "$cache" --disable-parallel --disable-build-servers --verbosity quiet
    dotnet build "$solution" --configuration Release --no-restore --disable-build-servers --maxcpucount:1 --warnaserror --verbosity quiet
    template_check CheckRestored "PARADIGM_TEMPLATE_ROOT=$(native_path "$root")"
    if [[ "$aspire" == true || "$redis" == true || "$storage" == true ]]; then
        bash "$TEMPLATE_TEST_DIRECTORY/test-apphost.sh" --solution-directory "$root" --project-name "$PARADIGM_TEMPLATE_APPLICATION" --database "$engine" --redis "$redis" --storage "$storage"
    fi
    if [[ "$name" == client ]]; then
        [[ ! -d "$root/../../$client_path" ]] || { echo 'The API startup check requires the configured client directory to be absent.' >&2; exit 1; }
    fi
    if [[ "$name" == sqlserver-aspire || "$name" == redis-storage || "$name" == client ]]; then
        bash "$TEMPLATE_TEST_DIRECTORY/test-host.sh" --solution-directory "$root" --project-name "$PARADIGM_TEMPLATE_APPLICATION" --api-docs "$docs"
    fi
    printf 'PASS: %s selected files/packages, build, local package hashes, and resource manifest.\n' "$name"
}
for engine in sqlserver postgresql mysql oracle; do
    run_scenario "$engine-minimal" "$engine" false false false false false false
    run_scenario "$engine-aspire" "$engine" true false false true true true
done
run_scenario redis-storage postgresql false true true false true false
run_scenario redis-only mysql false true false true false false
run_scenario storage-only oracle false false true false false false
run_scenario client sqlserver false false false true true false "src/client's with spaces"
run_scenario client-no-docs postgresql false false false false true false 'src/client'
run_scenario client-no-generator mysql false false false true false false 'src/client'
printf 'Template option matrix passed: 14 combinations. Artifacts: %s\n' "$work"
