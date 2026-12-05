#!/usr/bin/env bash
# The build job's Release output, handed to the later jobs of the same run on the self-hosted runners
# (one machine, one filesystem) so they run their tests without compiling the solution again.
#
#   build-output.sh hand-over   # build job: copy the outputs to a folder for this commit and run
#   build-output.sh take        # later job, after checkout: copy them into this checkout, or say why not
#
# take writes taken=true|false to $GITHUB_OUTPUT, and the caller builds on false; neither mode fails the job.
set -uo pipefail

MODE="${1:-}"
WORKSPACE="${GITHUB_WORKSPACE:-$PWD}"
ROOT="${BUILD_OUTPUT_ROOT:-$HOME/ci-build-output}"
REPO_DIR="$ROOT/${GITHUB_REPOSITORY:-local}"
SHA="${GITHUB_SHA:-$(git -C "$WORKSPACE" rev-parse HEAD)}"
RUN="${GITHUB_RUN_ID:-local}"
FOLDER="$REPO_DIR/$SHA-$RUN"
KEEP="${BUILD_OUTPUT_KEEP:-3}"
MAX_AGE_MINUTES="${BUILD_OUTPUT_MAX_AGE_MINUTES:-1440}"

# The integration shards run the test DLL; web/e2e/run-e2e.sh starts the API and the migrator with --no-build.
OUTPUTS="tests/StarterApp.Tests/bin/Release/net10.0 src/StarterApp.Api/bin/Release/net10.0 src/StarterApp.DbMigrator/bin/Release/net10.0"
MANIFEST=tests/StarterApp.Tests/bin/Release/net10.0/MvcTestingAppManifest.json

say() { echo "build-output: $*"; }
output() { if [[ -n "${GITHUB_OUTPUT:-}" ]]; then echo "$1" >> "$GITHUB_OUTPUT"; fi; }

self_hosted() {
  [[ "${RUNNER_KIND:-}" == "self-hosted" ]] && return 0
  say "runner '${RUNNER_NAME:-local}' is ${RUNNER_KIND:-not a GitHub runner}, not self-hosted: $1"
  return 1
}

remove_taken() {
  local path
  for path in $OUTPUTS; do rm -rf "${WORKSPACE:?}/$path" "${WORKSPACE:?}/$path.taking"; done
}

prune() {
  find "$REPO_DIR" -mindepth 1 -maxdepth 1 -type d -name '*.partial-*' -mmin +120 -exec rm -rf {} + 2>/dev/null
  find "$REPO_DIR" -mindepth 1 -maxdepth 1 -type d ! -name '*.partial-*' ! -path "$FOLDER" -mmin +"$MAX_AGE_MINUTES" -exec rm -rf {} + 2>/dev/null
  local index=0 entry
  for entry in $(find "$REPO_DIR" -mindepth 1 -maxdepth 1 -type d ! -name '*.partial-*' -print0 2>/dev/null | xargs -0 -r ls -1dt 2>/dev/null); do
    index=$((index + 1))
    if (( index > KEEP )) && [[ "$entry" != "$FOLDER" ]]; then rm -rf "$entry"; fi
  done
  say "$(find "$REPO_DIR" -mindepth 1 -maxdepth 1 -type d | wc -l | tr -d ' ') folder(s) kept under $REPO_DIR, $(du -sh "$REPO_DIR" 2>/dev/null | cut -f1) in all"
}

hand_over() {
  self_hosted "nothing handed over; the later jobs build for themselves" || return 0
  local path partial="$FOLDER.partial-$$"
  for path in $OUTPUTS; do
    [[ -d "$WORKSPACE/$path" ]] || { say "::warning::$path was not built; nothing handed over"; return 0; }
  done
  mkdir -p "$REPO_DIR" && rm -rf "$partial" || { say "::warning::cannot write under $REPO_DIR; nothing handed over"; return 0; }
  for path in $OUTPUTS; do
    if ! { mkdir -p "$partial/$(dirname "$path")" && cp -a "$WORKSPACE/$path" "$partial/$path"; }; then
      say "::warning::copying $path failed; nothing handed over"; rm -rf "$partial"; return 0
    fi
  done
  printf 'sha=%s\nroot=%s\nrun=%s\nattempt=%s\nrunner=%s\n' "$SHA" "$WORKSPACE" "$RUN" "${GITHUB_RUN_ATTEMPT:-1}" "${RUNNER_NAME:-local}" > "$partial/built-from"
  # The rename is what makes the folder visible, so a later job never sees half of it.
  if ! { rm -rf "$FOLDER" && mv "$partial" "$FOLDER"; }; then
    say "::warning::could not move the output into place; nothing handed over"; rm -rf "$partial"; return 0
  fi
  say "handed over $(du -sh "$FOLDER" | cut -f1) for $SHA (run $RUN) at $FOLDER"
  prune
}

take() {
  output "taken=false"
  self_hosted "this job builds" || return 0
  if [[ ! -f "$FOLDER/built-from" ]]; then
    say "nothing at $FOLDER (the build job ran elsewhere, its hand-over failed, or it was pruned): this job builds"
    return 0
  fi
  local built_sha built_root head path
  built_sha=$(sed -n 's/^sha=//p' "$FOLDER/built-from")
  built_root=$(sed -n 's/^root=//p' "$FOLDER/built-from")
  head=$(git -C "$WORKSPACE" rev-parse HEAD 2>/dev/null)
  if [[ "$built_sha" != "$SHA" || "$head" != "$SHA" ]]; then
    say "the folder holds a build of '$built_sha' and this checkout is at '$head', not $SHA: this job builds"
    return 0
  fi
  for path in $OUTPUTS; do
    rm -rf "${WORKSPACE:?}/$path.taking"
    if ! { mkdir -p "$WORKSPACE/$(dirname "$path")" && cp -a "$FOLDER/$path" "$WORKSPACE/$path.taking" \
           && rm -rf "${WORKSPACE:?}/$path" && mv "$WORKSPACE/$path.taking" "$WORKSPACE/$path"; }; then
      say "copying $path from $FOLDER failed: this job builds"; remove_taken; return 0
    fi
  done
  rewrite_manifest "$built_root" || { remove_taken; return 0; }
  output "taken=true"
  say "took the build of $SHA that run $RUN made in $built_root (from $FOLDER): this job does not build"
}

# The manifest holds the API's content root under the builder's checkout: here another runner's folder,
# which can hold another commit or be mid-checkout. It must name this checkout.
rewrite_manifest() {
  local from="$1" file="$WORKSPACE/$MANIFEST"
  [[ -f "$file" ]] || { say "$MANIFEST is not in the handed-over output: this job builds"; return 1; }
  if ! FROM="$from" TO="$WORKSPACE" perl -pi -e 's/\Q$ENV{FROM}\E/$ENV{TO}/g; ($f, $t) = map { s{/}{\\/}gr } @ENV{qw(FROM TO)}; s/\Q$f\E/$t/g' "$file"; then
    say "could not rewrite $MANIFEST: this job builds"; return 1
  fi
  if [[ "$from" != "$WORKSPACE" ]] && grep -qF -e "$from" -e "${from//\//\\/}" "$file"; then
    say "$MANIFEST still names $from after the rewrite: this job builds"; return 1
  fi
  say "$MANIFEST names this checkout ($WORKSPACE), not the builder's ($from)"
}

case "$MODE" in
  hand-over) hand_over ;;
  take) take ;;
  *) echo "usage: $0 hand-over|take" >&2; exit 2 ;;
esac
exit 0
