#!/usr/bin/env bash
set -euo pipefail
SCRIPT_DIRECTORY="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
API_DIRECTORY="$(cd "$SCRIPT_DIRECTORY/.." && pwd -P)"
source "$SCRIPT_DIRECTORY/_include.sh"

usage() {
    echo 'Usage: bash build/generate-code.sh [build] [format]'
    echo 'build: build the API solution before and after code generation.'
    echo 'format: format the API solution after generation.'
#if (HasClientPath)
    echo 'format also formats TypeScript, SCSS, and HTML in the configured client.'
#endif
    echo 'Set CONFIGURATION to override the default Release configuration.'
}

build=false format=false
for option in "$@"; do
    case "$option" in
        -h|--help|help) usage; exit 0 ;;
        build) build=true ;;
        format) format=true ;;
        *) error "Unknown option: $option"; usage >&2; exit 2 ;;
    esac
done
require_command dotnet
CONFIGURATION="${CONFIGURATION:-Release}"
SOLUTION="$API_DIRECTORY/Paradigm.Web.ApiTemplate.slnx"
CODE_GENERATOR_DIRECTORY="$API_DIRECTORY/Paradigm.Web.ApiTemplate.CodeGenerator"
[[ -f "$SOLUTION" && -f "$CODE_GENERATOR_DIRECTORY/Paradigm.Web.ApiTemplate.CodeGenerator.csproj" ]] || { error 'The generated solution or code-generator project is missing.'; exit 1; }

CLIENT_DIRECTORY=''
#if (HasClientPath)
CLIENT_DIRECTORY="$(client_directory "$API_DIRECTORY")"
[[ -n "$CLIENT_DIRECTORY" ]] || { error 'Configure the client path in build/_include.sh before running client tasks.'; exit 1; }
if [[ "$format" == true ]]; then require_command npx; fi
#endif
#if (IncludeClientProxies)
if [[ -n "$CLIENT_DIRECTORY" ]]; then require_command node; fi
if [[ -n "${SWAGGER_URL:-}" ]]; then export proxiesGenerator__swaggerUrl="$SWAGGER_URL"; fi
#endif

if [[ "$build" == true ]]; then
    header 'Building API solution'
    dotnet build "$SOLUTION" --configuration "$CONFIGURATION"
fi
header 'Generating API code'
(
    cd "$CODE_GENERATOR_DIRECTORY"
    dotnet run --configuration "$CONFIGURATION" --project ./Paradigm.Web.ApiTemplate.CodeGenerator.csproj --no-launch-profile
)

#if (IncludeClientProxies)
if [[ -n "$CLIENT_DIRECTORY" ]]; then
    header 'Post-processing TypeScript proxies'
    node "$(native_path "$SCRIPT_DIRECTORY/replace-ts-variables.js")" "$(native_path "$CLIENT_DIRECTORY")" "$(native_path "$CODE_GENERATOR_DIRECTORY/appsettings.json")"
fi
#else
# Optional proxies: configure the client path in build/_include.sh and the generator's proxy settings,
# enable ProxiesGenerator in Application.cs, and start the API through your root workflow.
# CLIENT_DIRECTORY="$(client_directory "$API_DIRECTORY")"
# node "$(native_path "$SCRIPT_DIRECTORY/replace-ts-variables.js")" "$(native_path "$CLIENT_DIRECTORY")" "$(native_path "$CODE_GENERATOR_DIRECTORY/appsettings.json")"
#endif

if [[ "$format" == true ]]; then
    header 'Formatting API solution'
    dotnet format "$SOLUTION" --no-restore
#if (HasClientPath)
    (
        cd "$CLIENT_DIRECTORY"
        npx --no-install prettier --write 'src/**/*.{ts,scss,html}'
    )
#else
    # Optional client formatting belongs here or in the repository-root wrapper:
    # (cd "$CLIENT_DIRECTORY" && npx --no-install prettier --write 'src/**/*.{ts,scss,html}')
#endif
fi
if [[ "$build" == true ]]; then
    header 'Checking generated API code'
    dotnet build "$SOLUTION" --configuration "$CONFIGURATION" --no-restore
fi
footer 'Code generation completed.'
