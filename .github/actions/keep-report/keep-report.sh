#!/usr/bin/env bash
# A job's report kept on the self-hosted machine instead of in GitHub's artifact storage.
#
#   REPORT_NAME=dast-reports REPORT_PATHS=$'dast/reports/a.html\ndast/reports/b.json' keep-report.sh
#
# Copies each listed file or folder that exists, keeping its path under the workspace, to
# $REPORT_ROOT/<owner>/<repo>/<name>/<run>-<attempt>/ (default ~/ci-reports), then removes that
# report's run folders older than RETENTION_DAYS. Fails only when nothing was found and
# IF_NO_FILES_FOUND is error, as actions/upload-artifact does.
set -uo pipefail

WORKSPACE="${GITHUB_WORKSPACE:-$PWD}"
ROOT="${REPORT_ROOT:-$HOME/ci-reports}"
NAME_DIR="$ROOT/${GITHUB_REPOSITORY:-local}/${REPORT_NAME:?REPORT_NAME is required}"
DEST="$NAME_DIR/${GITHUB_RUN_ID:-local}-${GITHUB_RUN_ATTEMPT:-1}"
DAYS="${RETENTION_DAYS:-7}"
ON_NONE="${IF_NO_FILES_FOUND:-warn}"

say() { echo "keep-report: $*"; }

[[ "$DAYS" =~ ^[0-9]+$ ]] || { say "retention-days '$DAYS' is not a whole number; keeping 7"; DAYS=7; }

kept=0
cd "$WORKSPACE" || exit 1
while IFS= read -r entry; do
  entry="${entry#"${entry%%[![:space:]]*}"}"; entry="${entry%"${entry##*[![:space:]]}"}"
  [[ -z "$entry" ]] && continue
  if [[ "$entry" == /* || "$entry" == *..* ]]; then say "skipped '$entry': only paths inside the workspace are kept"; continue; fi
  shopt -s nullglob globstar
  matches=( $entry )
  shopt -u nullglob globstar
  for match in "${matches[@]}"; do
    [[ -e "$match" ]] || continue
    mkdir -p "$DEST" && cp -a --parents "$match" "$DEST/" && kept=$((kept + 1))
  done
done <<< "${REPORT_PATHS:-}"

if (( kept == 0 )); then
  case "$ON_NONE" in
    error) say "no files found for '$REPORT_NAME'"; exit 1 ;;
    ignore) ;;
    *) echo "::warning::keep-report: no files found for '$REPORT_NAME'" ;;
  esac
else
  say "kept '$REPORT_NAME' ($(du -sh "$DEST" 2>/dev/null | cut -f1)) on ${RUNNER_NAME:-this machine} at $DEST"
  if [[ -n "${GITHUB_STEP_SUMMARY:-}" ]]; then
    echo "Report \`$REPORT_NAME\` kept on the runner's machine (${RUNNER_NAME:-unknown}) at \`$DEST\` for $DAYS day(s)." >> "$GITHUB_STEP_SUMMARY"
  fi
fi

find "$NAME_DIR" -mindepth 1 -maxdepth 1 -type d ! -path "$DEST" -mtime +"$DAYS" -exec rm -rf {} + 2>/dev/null
exit 0
