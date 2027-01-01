#!/usr/bin/env bash
#
# DAST runner for the StarterApp API using OWASP ZAP.
#
# Boots a throwaway PostgreSQL + dev Keycloak, runs DbUp migrations, exports the
# OpenAPI document from a short Development start, starts the API as Testing
# validating tokens from the Keycloak realm, mints a
# dast-user-01 access token, then runs the ZAP Automation Framework plan in
# dast/automation.yaml against it. Fails the build if any alert at or above the
# configured risk threshold is found.
#
# Usage:
#   dast/run-dast.sh                     # full self-contained run (boots DB + API)
#   FAIL_RISK=High dast/run-dast.sh      # only fail on High-risk alerts
#   TARGET_URL=http://localhost:5164 SKIP_BOOT=1 dast/run-dast.sh
#                                        # scan an already-running instance
#                                        # (OPENAPI_FILE=<path> when it does not serve
#                                        # /openapi/v1.json, as only Development does)
#
# Requirements: Docker or Podman, .NET 10 SDK, jq (also used for token parsing; python3 is not required).
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"

# --- configuration ------------------------------------------------------------
API_PORT="${API_PORT:-5164}"
TARGET_URL="${TARGET_URL:-http://localhost:${API_PORT}}"
SKIP_BOOT="${SKIP_BOOT:-0}"               # 1 = scan an existing instance, skip DB/API boot
ZAP_IMAGE="${ZAP_IMAGE:-ghcr.io/zaproxy/zaproxy:stable}"
PG_IMAGE="${PG_IMAGE:-postgres:16-alpine}"
PG_PORT="${PG_PORT:-15432}"               # below the Linux ephemeral range (32768-60999), where an outbound socket can already hold the port
PG_DB="starterapp_dast"
FAIL_RISK="${FAIL_RISK:-Medium}"          # Fail the run on alerts >= this risk (High|Medium|Low)
SKIP_SEED="${SKIP_SEED:-0}"               # 1 = skip the owner-scoped data seed
# Minimum-coverage floor: the number of URLs the scan must discover (parsed from
# the ZAP openapi/spider job summaries, not from alert instances). If ZAP
# hangs/OOMs/half-runs or never reaches the app, discovery is ~0, so this floor
# (plus the ZAP exit-code guard below) turns a dead/throttled scan into a hard
# failure. It is the DAST analogue of the k6 gate's K6_MIN_LIST_ROWS volume floor.
DAST_MIN_URLS="${DAST_MIN_URLS:-5}"
IDP_PORT="${IDP_PORT:-18081}"             # dev Keycloak host port (perf runner uses 18080)
RUN_ID="dast-$$"
PG_CONTAINER="${RUN_ID}-pg"
IDP_CONTAINER="${RUN_ID}-idp"
source "$REPO_ROOT/scripts/lib/dev-idp.sh"
source "$SCRIPT_DIR/lib/plan.sh"
CONN="Host=localhost;Port=${PG_PORT};Database=${PG_DB};Username=postgres;Password=postgres"
# The API signs in as its own login, which the migrator creates; it cannot switch row-level security off.
APP_DB_PASSWORD="${APP_DB_PASSWORD:-api-local-password}"
APP_CONN="Host=localhost;Port=${PG_PORT};Database=${PG_DB};Username=starterapp_api;Password=${APP_DB_PASSWORD}"

API_PID=""
API_LOG="$SCRIPT_DIR/reports/api.log"
OPENAPI_DOC="$SCRIPT_DIR/reports/openapi.json"

# Container CLI: prefer docker, fall back to podman (identical CLI surface for the
# subcommands used here; podman >= 4.1 honours --add-host host-gateway, which keeps
# host.docker.internal resolving inside the ZAP container). Override with CONTAINER_CLI=.
CONTAINER_CLI="${CONTAINER_CLI:-}"
if [[ -z "$CONTAINER_CLI" ]]; then
  if command -v docker >/dev/null 2>&1; then CONTAINER_CLI=docker; else CONTAINER_CLI=podman; fi
fi

log()  { printf '\033[1;34m[dast]\033[0m %s\n' "$*"; }
warn() { printf '\033[1;33m[dast]\033[0m %s\n' "$*"; }
err()  { printf '\033[1;31m[dast]\033[0m %s\n' "$*" >&2; }

cleanup() {
  local code=$?
  if [[ -n "$API_PID" ]] && kill -0 "$API_PID" 2>/dev/null; then
    log "Stopping API (pid $API_PID)"
    kill "$API_PID" 2>/dev/null || true
    wait "$API_PID" 2>/dev/null || true
  fi
  if [[ "$SKIP_BOOT" != "1" ]]; then
    log "Removing PostgreSQL container"
    "$CONTAINER_CLI" rm -f "$PG_CONTAINER" >/dev/null 2>&1 || true
    "$CONTAINER_CLI" rm -f "$IDP_CONTAINER" >/dev/null 2>&1 || true
  fi
  exit "$code"
}
trap cleanup EXIT INT TERM

# --- preflight ----------------------------------------------------------------
for tool in "$CONTAINER_CLI" jq; do
  command -v "$tool" >/dev/null 2>&1 || { err "Required tool '$tool' not found on PATH."; exit 2; }
done

TARGET_URLS="$(dast_target_urls "$TARGET_URL")" || {
  err "TARGET_URL must be an HTTP(S) base URL with a valid port and no credentials, query or fragment."
  exit 2
}
TARGET_URL="$(jq -r .host <<< "$TARGET_URLS")"
ZAP_BASE_URL="$(jq -r .scanner <<< "$TARGET_URLS")"

# --- boot the target ----------------------------------------------------------
if [[ "$SKIP_BOOT" != "1" ]]; then
  command -v dotnet >/dev/null 2>&1 || { err "Required tool 'dotnet' not found on PATH."; exit 2; }

  # Built before anything starts, with the compiler shown: `dotnet run` would compile silently inside the readiness wait.
  log "Building the migrator and the API (Release)"
  dotnet build "$REPO_ROOT/src/StarterApp.DbMigrator" -c Release || { err "dotnet build of src/StarterApp.DbMigrator failed; nothing was started."; exit 1; }
  dotnet build "$REPO_ROOT/src/StarterApp.Api" -c Release || { err "dotnet build of src/StarterApp.Api failed; nothing was started."; exit 1; }

  log "Starting PostgreSQL ($PG_IMAGE) on port $PG_PORT"
  "$CONTAINER_CLI" run -d --name "$PG_CONTAINER" \
    -e POSTGRES_PASSWORD=postgres \
    -e POSTGRES_DB="$PG_DB" \
    -p "${PG_PORT}:5432" \
    "$PG_IMAGE" >/dev/null

  log "Waiting for PostgreSQL to accept connections"
  for _ in $(seq 1 30); do
    if "$CONTAINER_CLI" exec "$PG_CONTAINER" pg_isready -U postgres -d "$PG_DB" >/dev/null 2>&1; then break; fi
    sleep 1
  done

  log "Starting dev Keycloak on port $IDP_PORT (committed starterapp realm)"
  idp_start "$IDP_CONTAINER" "$IDP_PORT" "$REPO_ROOT" \
    || { err "Keycloak did not become ready."; exit 1; }

  log "Running database migrations (DbMigrator)"
  ConnectionStrings__database="$CONN" DatabaseLogins__Api__Name=starterapp_api DatabaseLogins__Api__Password="$APP_DB_PASSWORD" \
    dotnet run --project "$REPO_ROOT/src/StarterApp.DbMigrator" -c Release --no-build

  if [[ "$SKIP_SEED" != "1" ]]; then
    # Seed owner-scoped rows for the scanned identity (dast-user-01) plus a
    # second owner (dast-user-02) used by the cross-owner IDOR probe. An empty DB
    # makes every by-id/list probe return 404/empty, blinding response-differential
    # injection detection (see dast/seed/dast-seed.sql).
    log "Seeding owner-scoped DAST data (dast/seed/dast-seed.sql)"
    "$CONTAINER_CLI" exec -i "$PG_CONTAINER" psql -v ON_ERROR_STOP=1 -U postgres -d "$PG_DB" \
      < "$SCRIPT_DIR/seed/dast-seed.sql"
  else
    log "SKIP_SEED=1 — running without the owner-scoped data seed"
  fi

  # Bind all interfaces (0.0.0.0), not just loopback: ZAP runs inside a Docker
  # container and reaches the API via host.docker.internal (the bridge gateway,
  # e.g. 172.17.0.1 on Linux runners). A localhost-only bind answers the host
  # readiness probe but refuses the container's connection. The readiness curl
  # still uses TARGET_URL (localhost), which 0.0.0.0 also serves.
  # Lift the per-identity rate limit. The replacer in automation.yaml injects a
  # SINGLE identity (dast-user-01) on every request, so the whole ~20-min active
  # scan shares one per-identity bucket. At the default RateLimiting:PermitLimit=100
  # per 60s window, everything after ~100 requests is 429'd before reaching a
  # handler, gutting active-scan coverage. The k6 perf gate lifts it the same way
  # (tests/k6/run-perf.sh) for the same single-identity reason.
  start_api() {
    : > "$API_LOG"
    ASPNETCORE_ENVIRONMENT="$1" \
    ASPNETCORE_URLS="http://0.0.0.0:${API_PORT}" \
    ConnectionStrings__database="$APP_CONN" \
    Identity__Authority="http://localhost:${IDP_PORT}/realms/starterapp" \
    Identity__RequireHttpsMetadata=false \
    RateLimiting__PermitLimit=1000000 \
      bash -c 'cd "$1" && exec dotnet bin/Release/net10.0/StarterApp.Api.dll' _ "$REPO_ROOT/src/StarterApp.Api" \
      >"$API_LOG" 2>&1 &
    API_PID=$!

    log "Waiting for API readiness at ${TARGET_URL}/health/readiness"
    local ready=0
    for _ in $(seq 1 60); do
      if curl -fsS "${TARGET_URL}/health/readiness" >/dev/null 2>&1 || curl -fsS "${TARGET_URL}/health/liveness" >/dev/null 2>&1; then
        ready=1; break
      fi
      if ! kill -0 "$API_PID" 2>/dev/null; then err "API process exited early. Tail of $API_LOG:"; tail -n 40 "$API_LOG" >&2; exit 1; fi
      sleep 2
    done
    [[ "$ready" == "1" ]] || { err "API did not become ready. Tail of $API_LOG:"; tail -n 40 "$API_LOG" >&2; exit 1; }
  }
  # The API runs as its own process (not under `dotnet run`), so this PID is the one holding the port.
  stop_api() {
    kill "$API_PID" 2>/dev/null || true
    wait "$API_PID" 2>/dev/null || true
    API_PID=""
    for _ in $(seq 1 30); do
      curl -fsS "${TARGET_URL}/health/liveness" >/dev/null 2>&1 || return 0
      sleep 1
    done
    err "Something still answers on ${TARGET_URL} after the API stopped."; exit 1
  }

  # Only Development serves the OpenAPI document, so a short Development start exports
  # it, and the scan itself runs as Testing: the headers and error text a deployed
  # environment sends, not the looser Development ones.
  log "Exporting the OpenAPI document from a Development start on port $API_PORT"
  start_api Development
  curl -fsS "${TARGET_URL}/openapi/v1.json" -o "$OPENAPI_DOC" \
    || { err "Could not fetch ${TARGET_URL}/openapi/v1.json from the Development start."; exit 1; }
  stop_api

  log "Starting API on port $API_PORT (Testing, validating tokens from the dev Keycloak)"
  start_api Testing
  log "API is ready."
else
  log "SKIP_BOOT=1 — scanning existing instance at $TARGET_URL"
  if [[ -n "${OPENAPI_FILE:-}" ]]; then
    cp "$OPENAPI_FILE" "$OPENAPI_DOC"
  else
    curl -fsS "${TARGET_URL}/openapi/v1.json" -o "$OPENAPI_DOC" \
      || { err "${TARGET_URL}/openapi/v1.json is not served (only Development serves it); set OPENAPI_FILE."; exit 2; }
  fi
fi

# Every route the API serves must sit under a path the plan's context includes, or
# the scan skips it and still passes. The context includes /api/ and /health.
unscanned=$(jq -r '.paths // {} | keys[] | select(test("^/(api/|health)") | not)' "$OPENAPI_DOC") \
  || { err "$OPENAPI_DOC is not an OpenAPI document."; exit 1; }
if [[ -n "$unscanned" ]]; then
  err "These routes are outside the scan's include paths, so ZAP would not reach them:"
  err "$unscanned"
  err "Add a path to the context in dast/automation.yaml and dast/lib/plan.sh."
  exit 1
fi
api_routes=$(jq '[.paths // {} | keys[] | select(startswith("/api/"))] | length' "$OPENAPI_DOC")
[[ "$api_routes" -gt 0 ]] || { err "$OPENAPI_DOC lists no /api/ route; the scan would reach nothing."; exit 1; }
log "OpenAPI document lists $api_routes /api/ route(s), all inside the scan's include paths"

# --- run ZAP ------------------------------------------------------------------
log "Running OWASP ZAP ($ZAP_IMAGE)"
rm -f "$SCRIPT_DIR/reports/dast-report.json" "$SCRIPT_DIR/reports/dast-report.html" "$SCRIPT_DIR/reports/zap-autorun.log" "$SCRIPT_DIR/reports/zap.log"
chmod -R a+rwX "$SCRIPT_DIR/reports" 2>/dev/null || true

# Mint the scanned identity's access token. dast-user-01's sub/tid match the
# owner columns in dast/seed/dast-seed.sql. SKIP_BOOT callers supply DAST_TOKEN
# themselves (mint one against the target's IdP).
if [[ -z "${DAST_TOKEN:-}" ]]; then
  if [[ "$SKIP_BOOT" == "1" ]]; then
    err "SKIP_BOOT=1 requires DAST_TOKEN (mint one against the target's IdP)."
    exit 2
  fi
  log "Minting dast-user-01 access token from the dev Keycloak"
  DAST_TOKEN="$(idp_token "http://localhost:${IDP_PORT}" "dast-user-01" "dast-password")" \
    || { err "Token request failed."; exit 1; }
fi

# Render the validated container URL and token as correctly escaped YAML scalars.
# The rendered plan stays under the git-ignored reports directory.
RENDERED_PLAN="$SCRIPT_DIR/reports/automation.rendered.yaml"
dast_render_plan "$ZAP_BASE_URL" "$SCRIPT_DIR/automation.yaml" > "$RENDERED_PLAN"

# --add-host makes host.docker.internal resolve to the host on Linux too.
# Capture ZAP's exit code instead of swallowing it with `|| true`. ZAP autorun
# exit codes: 0 = success / no plan failures, 1 = at least one FAIL (the plan
# sets parameters.failOnError: true, so a job error surfaces here), 2 = at least
# one WARN, 3 = command-line error. A hang/OOM/crash inside the container also
# yields a non-zero/non-2 code. We must briefly disable `set -e` around the run
# so the non-zero code is captured rather than aborting the script before the
# guards below can produce a clear message.
# Tee ZAP's stdout to a log so the coverage gate below can read the Automation
# Framework job summaries ("Job openapi added N URLs", "Job spider found N URLs").
# PIPESTATUS[0] preserves the container CLI's exit code through the pipe.
ZAP_LOG="$SCRIPT_DIR/reports/zap-autorun.log"
set +e
"$CONTAINER_CLI" run --rm \
  --add-host=host.docker.internal:host-gateway \
  -v "$SCRIPT_DIR:/zap/wrk:rw" \
  "$ZAP_IMAGE" \
  sh -c 'zap.sh -cmd -autorun /zap/wrk/reports/automation.rendered.yaml; code=$?; cp ~/.ZAP/zap.log /zap/wrk/reports/zap.log; exit $code' 2>&1 | tee "$ZAP_LOG"
ZAP_EXIT=${PIPESTATUS[0]}
set -e

# Treat anything other than 0 (clean) or 2 (WARN — e.g. non-failing passive
# warnings) as a hard infrastructure/plan failure. The normal "alerts found"
# path still exits 0 from ZAP (alerts are reported, not plan failures), so the
# JSON gate below remains the authority on findings. This catches the dead/
# throttled/half-run scenario that a trailing `|| true` would have passed green.
if [[ "$ZAP_EXIT" != "0" && "$ZAP_EXIT" != "2" ]]; then
  err "ZAP exited with code $ZAP_EXIT (expected 0 or 2). The scan likely failed to run, hung, or crashed — not a clean 0-alert result."
  exit 1
fi

REPORT_JSON="$SCRIPT_DIR/reports/dast-report.json"
[[ -f "$REPORT_JSON" ]] || { err "ZAP produced no JSON report at $REPORT_JSON."; exit 1; }

# Coverage floor. Measure the URLs the scan actually *discovered*, not the URIs
# that happened to produce an alert: a hardened app can be fully crawled yet alert
# on only a handful of URLs, so counting alert-instance URIs conflates "clean app"
# with "scan reached nothing". The Automation Framework logs an authoritative
# per-job discovery count to stdout (captured in $ZAP_LOG): the openapi job emits
# "added N URLs" and the spider job emits "found N URLs". Both are printed only
# once ZAP has reached the target; a dead/throttled scan yields ~0 from both. We
# take the larger of the two as the coverage signal. This is the DAST analogue of
# the k6 gate's K6_MIN_LIST_ROWS volume floor.
openapi_urls=$(grep -oiE 'Job openapi added [0-9]+ URLs' "$ZAP_LOG" 2>/dev/null | grep -oE '[0-9]+' | tail -1)
spider_urls=$(grep -oiE 'Job spider found [0-9]+ URLs' "$ZAP_LOG" 2>/dev/null | grep -oE '[0-9]+' | tail -1)
openapi_urls=${openapi_urls:-0}
spider_urls=${spider_urls:-0}
SCANNED_URLS=$(( openapi_urls > spider_urls ? openapi_urls : spider_urls ))
log "URLs discovered by scan: openapi=$openapi_urls spider=$spider_urls (floor: $DAST_MIN_URLS)"
if [[ "$SCANNED_URLS" -lt "$DAST_MIN_URLS" ]]; then
  err "DAST FAILED: scan discovered only $SCANNED_URLS URL(s), below the floor of $DAST_MIN_URLS."
  err "The scan likely did not reach the app (boot failure, wrong port, or fully rate-limited). Inspect dast/reports/api.log and dast/reports/zap-autorun.log."
  exit 1
fi

# A pass says only what the scan had time to try. ZAP's own log, not its stdout, names each
# attack that automation.yaml's time limits stopped. It warns and does not fail the run.
warn() { if [[ "${GITHUB_ACTIONS:-}" == true ]]; then echo "::warning title=DAST scan incomplete::$*"; else err "WARNING: $*"; fi; }
CUT_SHORT=$(dast_cut_short "$SCRIPT_DIR/reports/zap.log") || CUT_SHORT="unknown, because ZAP left no log of its attacks"
if [[ -n "$CUT_SHORT" ]]; then
  warn "The scan ran out of time, so it did not try everything. Cut short: $CUT_SHORT. Raise maxRuleDurationInMins or maxScanDurationInMins in dast/automation.yaml."
else
  log "Every attack ran to its end within the time limits."
fi

# --- evaluate the gate --------------------------------------------------------
# ZAP riskcode: 3=High, 2=Medium, 1=Low, 0=Informational.
# ZAP confidence: 0=False Positive, 1=Low, 2=Medium, 3=High, 4=Confirmed.
# An alert suppressed via an `alertFilter` (newRisk: "False Positive") keeps its
# original riskcode but gets confidence "0" and zero instances. The gate must
# honour that classification, so we exclude confidence 0 and any 0-instance alert
# (a real finding always carries at least one instance; dast/lib/gate.jq says which
# instances count, and why a PII instance inside a random traceId does not). This keeps narrowly
# scoped false-positive suppressions (see automation.yaml) from failing the build
# while still failing on any genuine alert at or above the threshold.
case "$FAIL_RISK" in
  High)   THRESHOLD=3 ;;
  Medium) THRESHOLD=2 ;;
  Low)    THRESHOLD=1 ;;
  *) err "Invalid FAIL_RISK '$FAIL_RISK' (expected High|Medium|Low)"; exit 2 ;;
esac

log "Alert summary (HTML: dast/reports/dast-report.html):"
TRACE_ID_ONLY=$(jq -L "$SCRIPT_DIR/lib" '
  include "gate";
  [.site[]?.alerts[]? | select(.pluginid == "10062") | (.instances // [])[] | select(trace_id_only)] | length
' "$REPORT_JSON" 2>/dev/null || echo 0)
[[ "$TRACE_ID_ONLY" == 0 ]] || log "  PII Disclosure instances inside a problem response's traceId, not counted: $TRACE_ID_ONLY"
jq -L "$SCRIPT_DIR/lib" -r '
  include "gate";
  [.site[]?.alerts[]? | select(real)]
  | group_by(.riskcode)
  | map({risk: (.[0].riskdesc // "?"), count: length})[]
  | "  \(.risk): \(.count)"
' "$REPORT_JSON" 2>/dev/null || true

BREACHING=$(jq -L "$SCRIPT_DIR/lib" --argjson t "$THRESHOLD" '
  include "gate";
  [.site[]?.alerts[]? | select((.riskcode | tonumber) >= $t and real)] | length
' "$REPORT_JSON")

echo
if [[ "$BREACHING" -gt 0 ]]; then
  err "DAST FAILED: $BREACHING alert(s) at or above risk '$FAIL_RISK'."
  jq -L "$SCRIPT_DIR/lib" -r --argjson t "$THRESHOLD" '
    include "gate";
    .site[]?.alerts[]? | select((.riskcode | tonumber) >= $t and real)
    | "  [\(.riskdesc)] \(.name) — \(finding_instances | length) instance(s)",
      (finding_instances[:10][] | "    \(.method) \(.uri) \(.param | tojson) attack \(.attack // "" | .[:200] | tojson)")
  ' "$REPORT_JSON"
  exit 1
fi

log "DAST PASSED: no alerts at or above risk '$FAIL_RISK'."

# --- cross-owner IDOR / owner-scope regression probe --------------------------
# The ZAP scan injects a SINGLE fully-authorized identity (dast-user-01), so a
# handler that dropped its IOwnerOnlyPolicy check is structurally invisible to it
# — every request it makes is in-scope by construction. This scripted probe fills
# that gap directly: dast-seed.sql planted rows at fixed, known ids for owner-02 (another
# tenant) and owner-03 (owner-01's tenant, another owner); here we ask for them while
# presenting OWNER-01's identity (the same token automation.yaml injects) and assert the
# API hides or forbids them.
#
# Expected:
#   * GET by-id, either owner            -> 404 (read hidden as not-found)
#   * GET list-by-fk, other tenant       -> 200 with an empty data array
#   * DELETE, other tenant               -> 404 and the row still present (the database's
#                                           tenant policy hides it; no 403 to confirm the id)
#   * DELETE, same tenant, other owner   -> 403 (owner policy rejects on a loaded row)
# Any other outcome (200 with the row, a 2xx delete, a missing row) is a leak -> fail.
#
# Only runs in the boot+seed path: SKIP_BOOT means we don't know the target's
# data, and SKIP_SEED means the owner-02 fixtures are absent.
if [[ "$SKIP_BOOT" != "1" && "$SKIP_SEED" != "1" ]]; then
  echo
  log "Running cross-owner IDOR probe (owner-01 identity vs owner-02 and owner-03 resources)"

  # Owner-02 fixtures (fixed ids from dast/seed/dast-seed.sql).
  XO_CUSTOMER_ID=900001
  XO_PRODUCT_ID=900001
  XO_ORDER_GUID="00000000-0000-0000-0000-0000dad70002"
  # Owner-03 fixtures: owner-01's own tenant, another owner.
  SO_CUSTOMER_ID=900002
  SO_PRODUCT_ID=900002

  # Owner-01 identity — the same dast-user-01 token the ZAP replacer injects.
  idem_headers=(
    -H "Authorization: Bearer ${DAST_TOKEN}"
  )

  idor_fail=0

  # Returns the HTTP status code for a request as owner-01.
  xo_status() {
    local method="$1" path="$2"
    curl -s -o /dev/null -w '%{http_code}' -X "$method" "${idem_headers[@]}" "${TARGET_URL}${path}"
  }
  # Return body and status together; the final line is curl metadata, not JSON.
  xo_response() {
    local path="$1"
    curl -sS -w '\n%{http_code}' "${idem_headers[@]}" "${TARGET_URL}${path}"
  }

  # 1. Cross-owner GET customer by id -> must be 404 (read hidden).
  code=$(xo_status GET "/api/v1/customers/${XO_CUSTOMER_ID}")
  if [[ "$code" == "404" ]]; then
    log "  OK customer/${XO_CUSTOMER_ID} -> 404 (hidden)"
  else
    err "  IDOR customer/${XO_CUSTOMER_ID} -> $code (expected 404 — owner-02's customer leaked to owner-01)"
    idor_fail=1
  fi

  # 2. Cross-owner GET product by id -> must be 404 (read hidden).
  code=$(xo_status GET "/api/v1/products/${XO_PRODUCT_ID}")
  if [[ "$code" == "404" ]]; then
    log "  OK product/${XO_PRODUCT_ID} -> 404 (hidden)"
  else
    err "  IDOR product/${XO_PRODUCT_ID} -> $code (expected 404 — owner-02's product leaked to owner-01)"
    idor_fail=1
  fi

  # 3. Cross-owner GET order by id -> must be 404 (read hidden).
  code=$(xo_status GET "/api/v1/orders/${XO_ORDER_GUID}")
  if [[ "$code" == "404" ]]; then
    log "  OK orders/${XO_ORDER_GUID} -> 404 (hidden)"
  else
    err "  IDOR orders/${XO_ORDER_GUID} -> $code (expected 404 — owner-02's order leaked to owner-01)"
    idor_fail=1
  fi

  # 4. Cross-owner list orders-by-customer (owner-02's customer id) -> 200 with an
  #    empty data array. The list path filters by owner, so the foreign customer's
  #    orders must never appear. A non-empty data array is a leak.
  response=$(xo_response "/api/v1/orders/customer/${XO_CUSTOMER_ID}")
  code="${response##*$'\n'}"
  body="${response%$'\n'*}"
  if [[ "$code" == "200" ]] && printf '%s' "$body" | jq -e '
    type == "object" and (.data | type == "array" and length == 0)
  ' >/dev/null 2>&1; then
    log "  OK orders/customer/${XO_CUSTOMER_ID} -> 200 with empty list (owner-filtered)"
  else
    err "  IDOR probe orders/customer/${XO_CUSTOMER_ID} -> HTTP $code (expected 200 with an empty data array)"
    idor_fail=1
  fi

  # 5-6. DELETE of another TENANT's row -> must be 404, and the row must still be there.
  #      The database's tenant policy hides the row from this connection, so the handler
  #      finds nothing: another tenant's row is indistinguishable from a missing id (a 403
  #      would confirm the id exists). The row count is read as the database owner, which
  #      the policy does not bind.
  xo_rows() {
    local table="$1" id="$2"
    "$CONTAINER_CLI" exec "$PG_CONTAINER" psql -U postgres -d "$PG_DB" -tAc \
      "SELECT count(*) FROM ${table} WHERE id = ${id}" | tr -d '[:space:]'
  }
  for target in "customers:${XO_CUSTOMER_ID}" "products:${XO_PRODUCT_ID}"; do
    table="${target%%:*}"; id="${target##*:}"
    code=$(xo_status DELETE "/api/v1/${table}/${id}")
    rows=$(xo_rows "$table" "$id")
    if [[ "$code" == "404" && "$rows" == "1" ]]; then
      log "  OK DELETE ${table}/${id} (other tenant) -> 404, row still present"
    else
      err "  IDOR DELETE ${table}/${id} (other tenant) -> $code with ${rows:-?} row(s) left (expected 404 and 1 — cross-tenant mutation not blocked)"
      idor_fail=1
    fi
  done

  # 7. GET of a row in the SAME tenant held by another owner -> must be 404 (owner-filtered read).
  code=$(xo_status GET "/api/v1/customers/${SO_CUSTOMER_ID}")
  if [[ "$code" == "404" ]]; then
    log "  OK customers/${SO_CUSTOMER_ID} (same tenant, other owner) -> 404 (hidden)"
  else
    err "  IDOR customers/${SO_CUSTOMER_ID} (same tenant, other owner) -> $code (expected 404 — owner-03's customer leaked to owner-01)"
    idor_fail=1
  fi

  # 8-9. DELETE of a row in the SAME tenant held by another owner -> must be 403. The tenant
  #      policy lets the row load; IOwnerOnlyPolicy.Authorize then throws
  #      ForbiddenAccessException (mapped to 403). A 2xx here means the mutation went through.
  for target in "customers:${SO_CUSTOMER_ID}" "products:${SO_PRODUCT_ID}"; do
    table="${target%%:*}"; id="${target##*:}"
    code=$(xo_status DELETE "/api/v1/${table}/${id}")
    if [[ "$code" == "403" ]]; then
      log "  OK DELETE ${table}/${id} (same tenant, other owner) -> 403 (forbidden)"
    else
      err "  IDOR DELETE ${table}/${id} (same tenant, other owner) -> $code (expected 403 — cross-owner mutation not blocked)"
      idor_fail=1
    fi
  done

  echo
  if [[ "$idor_fail" != "0" ]]; then
    err "DAST FAILED: cross-owner IDOR probe detected an owner-scope regression (see above)."
    exit 1
  fi
  log "IDOR PROBE PASSED: owner-02 and owner-03 resources stay hidden/forbidden under owner-01 identity."
else
  log "Skipping cross-owner IDOR probe (requires the boot+seed path; SKIP_BOOT/SKIP_SEED set)."
fi
