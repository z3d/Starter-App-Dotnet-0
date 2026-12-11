#!/usr/bin/env bash
# Derives a throwaway project, Trial, from this checkout the way .claude/skills/derivation/SKILL.md tells an
# agent to, then runs the derived-project rules on it, so a template change that breaks the derivation fails
# here rather than in the next real one. Each step below is named as in the skill's "Order of work" (a test holds
# the names to it), and a step the script has to do that the skill does not say is a fault in the skill.
#
# Mechanised: the copy, the template commit record, the rename (paths, text, the spaced name, the re-recorded
# migration lines, the lock files) and the four decision files, written as decided by "Trial Owner", a stand-in.
# Recorded, not mechanised: the first module (the pinned Billing exemplar promoted into src/), the pruning and the
# rewritten teaching material are prose and design, so they are replayed from scripts/derivation/trial/: one patch
# each, made against the renamed tree, and the list of files the pruning deletes. When the template changes a file
# they touch, the patch stops applying and this script fails at that step: re-walk the step by the skill and
# record it again (--keep --until <step>, then `git apply --3way` the old patch, settle it, and --record).
#
# Usage: scripts/derivation/trial-derivation.sh [--full] [--keep] [--until <step>] [--record] [<scratch folder>]
#   <scratch folder>  where the derived tree is built (default: $RUNNER_TEMP/trial-derivation, or a new mktemp -d);
#                     never inside this repository; an earlier run's folder is replaced
#   --full            also run every test project (integration tests need a container engine) and the web checks
#   --keep            leave the scratch folder in place
#   --until <step>    stop after the step whose name starts with <step> (implies --keep), e.g. --until Put
#   --record          write the three patches and the deletion list made from a kept, finished tree into
#                     <scratch folder>/recorded/, for a maintainer to copy into scripts/derivation/trial/
set -euo pipefail

repo=$(cd "$(dirname "$0")/../.." && pwd)
recorded="$repo/scripts/derivation/trial"
full=0 keep=0 until="" record=0 target=""
while [ $# -gt 0 ]; do
  case "$1" in
    --full) full=1 ;;
    --keep) keep=1 ;;
    --until) until="$2"; keep=1; shift ;;
    --record) record=1; keep=1 ;;
    -h|--help) sed -n '2,24p' "$0"; exit 0 ;;
    -*) echo "trial-derivation: unknown option $1" >&2; exit 2 ;;
    *) target="$1" ;;
  esac
  shift
done

if [ -z "$target" ]; then
  if [ -n "${RUNNER_TEMP:-}" ]; then target="$RUNNER_TEMP/trial-derivation"; else target="$(mktemp -d)/trial-derivation"; fi
fi
mkdir -p "$(dirname "$target")"
target="$(cd "$(dirname "$target")" && pwd)/$(basename "$target")"
case "$target/" in
  "$repo"/*) echo "trial-derivation: $target is inside the repository; pick a folder outside it" >&2; exit 2 ;;
esac

export PATH="$HOME/.dotnet:$PATH"
App=Trial app=trial APP=TRIAL
template_commit=$(git -C "$repo" rev-parse HEAD)
today=$(date -u +%Y-%m-%d)
current="setting up"
started=$SECONDS

commit_step() {
  git -C "$target" add -A >/dev/null
  git -C "$target" -c user.name=trial-derivation -c user.email=trial-derivation@example.invalid commit -q --no-verify --allow-empty -m "$1"
  git -C "$target" tag -f "$2" >/dev/null
}

step() {
  current="$1"
  echo "== $1 ($((SECONDS - started))s)"
}

stop_here() {
  if [ -n "$until" ] && [[ "$current" == "$until"* ]]; then
    echo "trial-derivation: stopped after \"$current\" as asked; the tree is in $target"
    exit 0
  fi
}

on_exit() {
  local status=$?
  if [ $status -ne 0 ]; then
    echo "trial-derivation: FAILED at step \"$current\" (exit $status) after $((SECONDS - started))s; the tree is in $target" >&2
  fi
  if [ $keep -eq 0 ] && [ $status -eq 0 ] && [ -d "$target" ]; then
    rm -rf "$target"
  fi
}
trap on_exit EXIT

if [ $record -eq 1 ]; then
  current="recording the first module, the pruning and the teaching material"
  git -C "$target" rev-parse -q --verify decided >/dev/null || { echo "trial-derivation: $target holds no derivation to record" >&2; exit 2; }
  out="$target/recorded"
  rm -rf "$out" && mkdir -p "$out"
  git -C "$target" add -A >/dev/null
  git -C "$target" diff --cached --no-renames --name-only --diff-filter=D decided -- . ':!recorded' > "$out/deleted.txt"
  git -C "$target" diff --cached --binary --no-renames --diff-filter=d decided -- \
    'src/*/Modules/**' 'src/*.DbMigrator/Scripts/**' 'tests/*/Conventions/ModuleRegistry.cs' 'src/*.Application/Infrastructure/ApplicationServiceExtensions.cs' \
    > "$out/1-first-module.patch"
  git -C "$target" diff --cached --binary --no-renames --diff-filter=d decided -- '.claude/**' 'docs/exemplars/**' > "$out/3-teaching-material.patch"
  git -C "$target" diff --cached --binary --no-renames --diff-filter=d decided -- . ':!recorded' \
    ':!src/*/Modules/**' ':!src/*.DbMigrator/Scripts/**' ':!tests/*/Conventions/ModuleRegistry.cs' ':!src/*.Application/Infrastructure/ApplicationServiceExtensions.cs' \
    ':!.claude/**' ':!docs/exemplars/**' > "$out/2-prune.patch"
  git -C "$target" reset -q
  echo "trial-derivation: recorded into $out; copy its files to scripts/derivation/trial/"
  exit 0
fi

if [ -e "$target" ] && [ ! -e "$target/.trial-derivation" ] && [ -n "$(ls -A "$target" 2>/dev/null)" ]; then
  echo "trial-derivation: $target exists and was not made by this script; pick an empty folder" >&2
  exit 2
fi
rm -rf "$target"

step "Copy the template at a known commit and write docs/template-commit.txt"
mkdir -p "$target"
git -C "$repo" archive "$template_commit" | tar -x -C "$target"
git -C "$target" init -q -b main
printf '%s\n' "derived from template commit $template_commit by scripts/derivation/trial-derivation.sh" > "$target/.trial-derivation"
printf 'derived-from: %s\nlast-taken: %s\n' "$template_commit" "$template_commit" > "$target/docs/template-commit.txt"
commit_step "Template at $template_commit, with the template commit record" copied
stop_here

step "Rename StarterApp, starterapp and STARTERAPP_ everywhere but frozen history"
frozen='^(docs/DECISIONS\.md|docs/ARCHITECTURE_REVIEW\.md|docs/reviews/|docs/tracker/done/)'
cd "$target"
git grep -lIzE 'StarterApp|starterapp|STARTERAPP|Starter App' -- . ':!docs/DECISIONS.md' ':!docs/ARCHITECTURE_REVIEW.md' ':!docs/reviews' ':!docs/tracker/done' |
  xargs -0 sed -i.bak -e "s/StarterApp/$App/g" -e "s/starterapp/$app/g" -e "s/STARTERAPP/$APP/g" -e "s/Starter App/$App/g"
find . -name '*.bak' -not -path './.git/*' -delete
git ls-files | grep -E 'StarterApp|starterapp|STARTERAPP' | grep -Ev "$frozen" | while IFS= read -r path; do
  renamed=$(printf '%s' "$path" | sed -e "s/StarterApp/$App/g" -e "s/starterapp/$app/g" -e "s/STARTERAPP/$APP/g")
  mkdir -p "$(dirname "$renamed")"
  mv "$path" "$renamed"
done
find . -type d -empty -not -path './.git/*' -delete
ledger="src/$App.DbMigrator/Scripts/applied.sha256"
for script in src/$App.DbMigrator/Scripts/*.sql; do
  name=$(basename "$script")
  sum=$(sed $'1s/^\xEF\xBB\xBF//' "$script" | tr -d '\r' | shasum -a 256 | cut -d' ' -f1)
  grep -q "  $name\$" "$ledger" && ! grep -q "^$sum  $name\$" "$ledger" || continue
  sed -i.bak "s/^[0-9a-f]\{64\}  $name\$/$sum  $name/" "$ledger" && rm -f "$ledger.bak"
done
dotnet restore --force-evaluate >/dev/null
dotnet format >/dev/null
dotnet build -v q -nologo >/dev/null
dotnet test "tests/$App.Tests" --no-build -v q --filter "FullyQualifiedName~DerivationRecordsConventionTests|FullyQualifiedName~AppliedMigrationConventionTests"
commit_step "Renamed to $App" renamed
stop_here

step "Put the four questions to the person and record each answer in docs/decisions"
for topic in identity-provider secret-store payload-archive session-storage; do
  cat > "docs/decisions/$today-$topic.md" <<EOF
# The template's default $topic, taken for the trial derivation

- **Date:** $today
- **Decided by:** Trial Owner (a stand-in name for the scripted trial derivation; no real person decided this)
- **Status:** Accepted

The template's default, as \`.claude/skills/derivation/SKILL.md\` describes it under "The four questions", taken for a trial derivation that is never deployed. Chosen against deciding anything else, because the trial exists only to prove the derivation path.

Why. The trial tree is built, tested and deleted; nothing in it serves a person or holds their data.

**Re-add trigger:** any use of this tree beyond the trial, which must put the question to a real person.
EOF
done
commit_step "The four decisions, by a stand-in" decided
stop_here

apply_recorded() {
  local patch="$recorded/$1"
  git apply --binary --whitespace=nowarn "$patch" || {
    echo "trial-derivation: $1 no longer applies to the renamed tree: the template changed a file it touches. Re-walk this step by the skill and record it again (see the header)." >&2
    return 1
  }
}

step "Write the first module with the module-authoring skill"
apply_recorded 1-first-module.patch
commit_step "The first module, Billing, from the pinned exemplar" module
stop_here

step "Prune in the same change, by docs/DERIVATION-PRUNING.md"
if [ -s "$recorded/deleted.txt" ]; then
  grep -v '^\.claude/\|^docs/exemplars/' "$recorded/deleted.txt" | git rm -q -r --ignore-unmatch --pathspec-from-file=- >/dev/null
fi
apply_recorded 2-prune.patch
commit_step "Pruned by docs/DERIVATION-PRUNING.md" pruned
stop_here

step "Rewrite the teaching material onto the project's own code"
if [ -s "$recorded/deleted.txt" ]; then
  { grep '^\.claude/\|^docs/exemplars/' "$recorded/deleted.txt" || true; } | git rm -q -r --ignore-unmatch --pathspec-from-file=- >/dev/null
fi
apply_recorded 3-teaching-material.patch
commit_step "Teaching material rewritten onto the module" taught
stop_here

current="checking the derived tree: format, build and the derived-project rules"
echo "== $current ($((SECONDS - started))s)"
dotnet restore >/dev/null
dotnet format --verify-no-changes
dotnet build -v q -nologo
# The fast suite holds the derived-project rules (ModuleConventionTests, DerivationConventionTests,
# DerivationRecordsConventionTests, TeachingMaterialConventionTests) and the consistency cohorts; none may be skipped here.
dotnet test "tests/$App.Tests" --no-build --filter "Category!=Integration" --logger "console;verbosity=normal" > .fast.log 2>&1 || { grep -E '^ +Failed |Error Message|^(Passed|Failed)!' -A3 .fast.log; exit 1; }
grep -E '^ *(Total tests|Passed|Failed|Skipped):' .fast.log
echo "derived-project facts run: $(grep -cE '^ +Passed .*\.(DerivedProject_|ModulesWithNoData_|EveryModule_|TypesOutsideAModule_|ModuleDbContexts_|ApplicationDbContext_MustNot|SqlLiterals_|ContractTypes_|ModuleIntegrationEvents_)' .fast.log)"
if grep -E '^ +Skipped .*\.(DerivationConventionTests|ModuleConventionTests|DerivationRecordsConventionTests)\.' .fast.log; then
  echo "trial-derivation: a derived-project rule was skipped in the derived tree" >&2
  exit 1
fi
grep -E '^ +Skipped ' .fast.log || true

if [ $full -eq 1 ]; then
  current="checking the derived tree: every test project and the web checks"
  echo "== $current ($((SECONDS - started))s)"
  if [ -x "$repo/.githooks/podman-socket-env" ]; then
    eval "$("$repo/.githooks/podman-socket-env")"
  fi
  dotnet test "tests/$App.Tests" --no-build
  dotnet test "tests/$App.AppHost.Tests" --no-build
  (cd web && npm ci --no-audit --no-fund >/dev/null && npm run format:check && npm run lint && npm run typecheck && npm test)
fi

echo "trial-derivation: the derived tree passed in $((SECONDS - started))s"
