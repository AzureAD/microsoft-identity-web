#!/usr/bin/env bash
# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT License.

set -euo pipefail
sample_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
config="$sample_dir/appsettings.json"
native_console="$sample_dir/build/IdWebNativeConsole"
if [[ -f "$sample_dir/build/Release/IdWebNativeConsole.exe" ]]; then
    native_console="$sample_dir/build/Release/IdWebNativeConsole.exe"
fi
if (($# != 2)) || [[ "$1" != --certificate-path ]]; then
    printf 'Usage: bash run-all.sh --certificate-path <passwordless PFX>\n' >&2
    exit 1
fi
certificate_path="$2"
if [[ ! -f "$certificate_path" ]]; then printf 'Certificate file is missing.\n' >&2; exit 1; fi
frontend_client_id='a599ce88-0a5f-4a6e-beca-e67d3fc427f4'
api_scope='api://a021aff4-57ad-453a-bae8-e4192e5860f3/access_as_user'
redirect_uri='http://localhost:3110/signin-oidc'
if [[ ! -f "$config" || ! -x "$native_console" ]]; then
    printf 'Configuration or built native console is missing.\n' >&2
    exit 1
fi
dotnet build "$sample_dir/CredentialsAcquirer/CredentialsAcquirer.csproj" \
    --configuration Release --framework net10.0 --verbosity quiet >&2
acquirer="$sample_dir/CredentialsAcquirer/bin/Release/net10.0/CredentialsAcquirer.dll"
helper_args=(--config "$config" --certificate-path "$certificate_path"
    --frontend-client-id "$frontend_client_id" --api-scope "$api_scope"
    --redirect-uri "$redirect_uri"
    --scope 'https://graph.microsoft.com/.default')
native_args=(--config "$config"
    --client-id '4ebc2cfc-14bf-4c88-9678-26543ec1c59d'
    --tenant 'id4slab1.onmicrosoft.com' --scope 'https://graph.microsoft.com/.default'
    --client-claims '{"custom_claim_one":"value_one","custom_claim_two":"value_two"}')
get_credential() {
    local value
    value="$(dotnet "$acquirer" "$1" "${helper_args[@]}")" || return
    value="${value%$'\r'}"
    if [[ -z "$value" || "$value" == *$'\n'* || "$value" == *$'\r'* ]]; then
        printf 'CredentialsAcquirer returned an invalid value for %s.\n' "$1" >&2
        return 1
    fi
    printf '%s' "$value"
}
user_token="$(get_credential --user-token)"
native_args+=(--user-token "$user_token")
certificate="$(get_credential --certificate)"
client_assertion="$(get_credential --client-assertion)"
native_args+=(--certificate "$certificate" --assertion "$client_assertion")
"$native_console" "${native_args[@]}"
