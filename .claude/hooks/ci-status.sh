#!/usr/bin/env bash
# SessionStart: names any workflow whose latest run on the default branch failed or never started,
# and GitHub's own reason when it refused to start the jobs (billing, spending limit). Silent when
# CI is green, and when gh is missing, signed out or offline. CI_STATUS_CHECK=0 turns it off.
set -uo pipefail

[ "${CI_STATUS_CHECK:-1}" = 0 ] && exit 0
LIMIT="${CI_STATUS_TIMEOUT:-8}"
export GH_PROMPT_DISABLED=1 NO_COLOR=1 GIT_OPTIONAL_LOCKS=0

cat >/dev/null 2>&1 || true
command -v gh >/dev/null 2>&1 || exit 0
command -v python3 >/dev/null 2>&1 || exit 0
cd "${CLAUDE_PROJECT_DIR:-$PWD}" 2>/dev/null || exit 0

# Any host gh can reach, not only github.com: https://host/owner/repo, ssh://git@host/owner/repo, git@host:owner/repo.
read -r host slug < <(git remote get-url origin 2>/dev/null | sed -nE 's#^(https?://([^@/]*@)?|ssh://([^@/]*@)?|[^@/:]+@)([^/:]+)(:[0-9]+)?[:/]+([^/]+/[^/]+)$#\4 \6#p' | sed 's/\.git$//')
[ -n "${host:-}" ] && [ -n "${slug:-}" ] || exit 0
repo="$host/$slug"
branch=$(git symbolic-ref --short refs/remotes/origin/HEAD 2>/dev/null | sed 's#^origin/##')
branch=${branch:-main}

bounded() { perl -e 'alarm shift; exec @ARGV' "$LIMIT" "$@" 2>/dev/null; }

# One query per workflow: a nightly run is soon pushed out of any shared "latest N" window by per-push runs.
names=$(bounded gh workflow list -R "$repo" --json name,state --jq '.[] | select(.state == "active") | .name') || exit 0
[ -n "$names" ] || exit 0
parts=$(mktemp -d) || exit 0
n=0
while IFS= read -r name; do
  n=$((n + 1))
  bounded gh run list -R "$repo" --branch "$branch" --workflow "$name" --status completed --limit 1 \
    --json databaseId,workflowName,status,conclusion,createdAt,url >"$parts/$n" &
done < <(printf '%s\n' "$names")
wait
runs=$(python3 -c 'import json,sys,glob
out=[]
for f in glob.glob(sys.argv[1]+"/*"):
    try: out+=json.load(open(f))
    except Exception: pass
print(json.dumps(out))' "$parts")
rm -rf "$parts"

bad=$(printf '%s' "$runs" | python3 -c '
import json, sys
latest = {}
for r in json.load(sys.stdin):
    if r["workflowName"] not in latest or r["createdAt"] > latest[r["workflowName"]]["createdAt"]:
        latest[r["workflowName"]] = r
for r in sorted(latest.values(), key=lambda r: r["createdAt"], reverse=True):
    if r["status"] == "completed" and r["conclusion"] in ("failure", "startup_failure", "timed_out", "action_required"):
        print("\t".join([str(r["databaseId"]), r["workflowName"], r["conclusion"], r["createdAt"][:10], r["url"]]))
' 2>/dev/null) || exit 0
[ -n "$bad" ] || exit 0

views=$(mktemp -d) || exit 0
trap 'rm -rf "$views"' EXIT
while IFS=$'\t' read -r id _; do
  [ -n "$id" ] && { bounded gh run view "$id" -R "$repo" </dev/null >"$views/$id" & }
done < <(printf '%s\n' "$bad")
wait

list=""
refused_any=0
failed_any=0
while IFS=$'\t' read -r id name conclusion day url; do
  [ -n "$id" ] || continue
  reason=$(grep -m1 -E 'job was not started|spending limit|account payments|billing' "$views/$id" | sed -E 's/^[[:space:]]*X[[:space:]]+//')
  if [ -n "$reason" ]; then
    refused_any=1
    list+="  ${name}: GitHub never started the jobs on ${day} (\"${reason}\"), ${url}"$'\n'
  else
    failed_any=1
    list+="  ${name}: ${conclusion} on ${day}, ${url}"$'\n'
  fi
done < <(printf '%s\n' "$bad")

msg="CI on ${branch} of ${slug} is not green. The latest run of each of these workflows failed:"$'\n'"${list%$'\n'}"
if [ "$refused_any" = 1 ]; then
  msg+=$'\n'"Where GitHub never started the jobs, CI is off for this repository until the account's billing is fixed, so nothing pushed is being checked. Tell the person first; only they can fix it."
fi
if [ "$failed_any" = 1 ]; then
  msg+=$'\n'"Read why the others failed before starting other work (gh run view <id> -R ${repo} --log-failed), and tell the person if it is not yours to fix."
fi
python3 -c 'import json,sys; r=sys.argv[1]; print(json.dumps({"systemMessage": r, "hookSpecificOutput": {"hookEventName": "SessionStart", "additionalContext": r}}))' "$msg"
exit 0
