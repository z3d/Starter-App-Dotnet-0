# Shared helpers for the dev Keycloak IdP: booting it in throwaway-stack scripts
# (tests/k6/run-perf.sh, dast/run-dast.sh), running it beside a standalone API
# (scripts/dev/keycloak.sh), and minting access tokens from it.
#
# The realm is the same committed file the Aspire AppHost imports
# (dev/StarterApp.AppHost/Realms/starterapp-realm.json), so scripted stacks and
# the local dev loop validate against identical claims: username-as-sub,
# tenant_id attribute -> tid, hardcoded amr incl. mfa, audience starterapp-api.
#
# Image digest matches the AppHost pin — bump both together.

DEV_IDP_IMAGE="quay.io/keycloak/keycloak:26.4@sha256:9409c59bdfb65dbffa20b11e6f18b8abb9281d480c7ca402f51ed3d5977e6007"
DEV_IDP_REALM="starterapp"
DEV_IDP_CLIENT_ID="starterapp-dev"
DEV_IDP_CLIENT_SECRET="local-dev-client-secret-not-a-secret"
DEV_IDP_SCOPES="customers:read customers:write orders:read orders:write products:read products:write settings:read settings:write assistant:use"

# idp_engine_platform
# Prints the container engine's own platform, such as linux/arm64. Podman and Docker name the field differently.
idp_engine_platform() {
  local cli="${CONTAINER_CLI:-docker}" platform
  platform=$("$cli" version --format '{{.Server.OsArch}}' 2>/dev/null) \
    || platform=$("$cli" version --format '{{.Server.Os}}/{{.Server.Arch}}' 2>/dev/null) \
    || return 0
  printf '%s' "$platform"
}

# idp_start <container-name> <host-port> <repo-root>
# Boots Keycloak with the committed realm imported and waits for the realm
# endpoint to answer; if it does not, prints the container's state and the end
# of its log, so slow can be told from stopped. Honors the caller's CONTAINER_CLI (run-dast.sh selects
# docker or podman; run-perf.sh is docker-only), defaulting to docker. Caller
# owns container cleanup ($CONTAINER_CLI rm -f <name>).
# The platform is passed because the pin covers several: building the published image for another one
# leaves that one cached under the pin, and a plain run would then emulate it.
idp_start() {
  local container="$1" port="$2" repo_root="$3" platform
  platform=$(idp_engine_platform)

  "${CONTAINER_CLI:-docker}" run -d --name "$container" ${platform:+--platform "$platform"} \
    -e KC_BOOTSTRAP_ADMIN_USERNAME=admin \
    -e KC_BOOTSTRAP_ADMIN_PASSWORD=admin \
    -v "${repo_root}/dev/StarterApp.AppHost/Realms:/opt/keycloak/data/import:ro" \
    -p "${port}:8080" \
    "$DEV_IDP_IMAGE" start-dev --import-realm >/dev/null
  idp_wait "http://localhost:${port}" && return 0
  echo "Keycloak ($container) did not answer within ${IDP_WAIT_SECONDS:-120}s; its state and the end of its log:" >&2
  "${CONTAINER_CLI:-docker}" ps -a --filter "name=^${container}$" --format '{{.Status}}' >&2 || true
  "${CONTAINER_CLI:-docker}" logs --tail 40 "$container" >&2 || true
  return 1
}

# idp_wait <idp-base-url>
# Waits IDP_WAIT_SECONDS (default 120) for the realm endpoint to answer.
idp_wait() {
  local base_url="$1" deadline=$((SECONDS + ${IDP_WAIT_SECONDS:-120}))
  until curl -fsS "${base_url}/realms/${DEV_IDP_REALM}" >/dev/null 2>&1; do
    (( SECONDS < deadline )) || return 1
    sleep 2
  done
}

# idp_json_string_field <field>
# Prints a top-level string field from JSON on stdin. Prefers jq, then a python3 that is
# proven runnable (Windows ships a Store execution-alias stub named python3 that resolves
# under `command -v` but cannot run), then a sed extraction — so no caller needs Python.
idp_json_string_field() {
  local field="$1"
  if command -v jq >/dev/null 2>&1; then
    jq -r --arg f "$field" '.[$f] // empty'
  elif python3 -c "print()" >/dev/null 2>&1; then
    python3 -c 'import json,sys; print(json.load(sys.stdin).get(sys.argv[1], ""))' "$field"
  else
    sed -n "s/.*\"${field}\":\"\([^\"]*\)\".*/\1/p" | head -1
  fi
}

# idp_token <idp-base-url> <username> <password> [scopes]
# Prints an access token minted via the password grant. Scopes default to the
# full resource-scope set (they are optional client scopes in the realm, so
# they must be requested explicitly).
idp_token() {
  local base_url="$1" username="$2" password="$3" scopes="${4:-$DEV_IDP_SCOPES}"

  curl -fsS "${base_url}/realms/${DEV_IDP_REALM}/protocol/openid-connect/token" \
    --data-urlencode "grant_type=password" \
    --data-urlencode "client_id=${DEV_IDP_CLIENT_ID}" \
    --data-urlencode "client_secret=${DEV_IDP_CLIENT_SECRET}" \
    --data-urlencode "username=${username}" \
    --data-urlencode "password=${password}" \
    --data-urlencode "scope=${scopes}" \
  | idp_json_string_field access_token
}
