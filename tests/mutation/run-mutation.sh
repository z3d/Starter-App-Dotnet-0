#!/usr/bin/env bash
# Mutation testing with Stryker.NET over the code the unit tests are meant to guard: the sample
# domain and the shared kernel. Slow, so it runs on a schedule and by hand, never in the pre-push
# gate. A derived project adds its own money and compliance projects to PROJECTS, or names its
# modules in MODULES.
#
# Usage: tests/mutation/run-mutation.sh            # every project below, then the modules if any
#        PROJECTS="StarterApp.SharedKernel.csproj" tests/mutation/run-mutation.sh
#        PROJECTS="" MODULES="Payments Claims" tests/mutation/run-mutation.sh
# Reports: tests/mutation/reports/<name>/ (HTML and JSON); the score of each is printed at the end.
# Fails when one has nothing to score (a wrong name or filter would otherwise pass), or scores under BREAK_AT (80; 10 Dec 2026: SharedKernel 100%, Domain 90%), after every one has run.
set -euo pipefail

root=$(cd "$(dirname "$0")/../.." && pwd)
cd "$root"
PROJECTS="${PROJECTS-StarterApp.SharedKernel.csproj StarterApp.Domain.csproj}"
# The unit tests only: the database-backed tests add minutes per mutant and guard other code. A product names every folder
# where the tests of these projects sit: a run that leaves them out scores low with most mutants "not covered by any test",
# which is the filter's fault and not the tests'.
FILTER="${FILTER:-FullyQualifiedName~StarterApp.Tests.Domain}"
# For a product whose domain code sits in modules inside StarterApp.Application (Modules/<name>/Domain): the modules whose
# Domain folders are mutated, each with its own tests (Tests.Modules.<name>) and the fuzz tests. None here. One left out is
# listed with the reason in ModulesNotMutated, or MutationScopeConventionTests fails.
MODULES="${MODULES-}"
# The files of a module that work out an amount outside its Domain folder, by their paths from Modules/: "Claims/Contracts/ShareOfClaim.cs".
# They are mutated in the same run, with the tests of their module.
CALCULATIONS="${CALCULATIONS-}"
# Every module named in either, whose tests are run whichever of them are mutated: a score is the same in one run or in parts.
TESTS_OF="${TESTS_OF-}"
BREAK_AT="${BREAK_AT:-80}"

dotnet tool restore >/dev/null
summary=""
below=""
nothing=""

# A fault in a value set once, when its class loads, is seen only if nothing had loaded the class before, which differs from
# run to run: not scored. The report still lists it.
record() {
  local name=$1 report score percent
  report=$(find "$root/tests/mutation/reports/$name" -name 'mutation-report.json' | head -1)
  score=$(jq -r '[.files[].mutants[] | select(.static != true)] as $m
    | ($m | map(select(.status == "Killed" or .status == "Timeout")) | length) as $killed
    | ($m | map(select(.status == "Survived" or .status == "NoCoverage")) | length) as $alive
    | if ($killed + $alive) == 0 then "n/a" else (100 * $killed / ($killed + $alive) | floor | tostring) + "%" end
    + " (\($killed) killed, \($alive) survived or not covered)"' "$report")
  summary+="$name: $score"$'\n'
  if [[ "$score" == n/a* ]]; then nothing+="$name "; fi
  percent=${score%%%*}
  if [[ "$percent" =~ ^[0-9]+$ ]] && (( percent < BREAK_AT )); then below+="$name "; fi
}

# Run beside the test project: at the solution root Stryker switches to solution mode and refuses a test project.
cd "$root/tests/StarterApp.Tests"
for project in $PROJECTS; do
  name=${project%.csproj}
  rm -rf "$root/tests/mutation/reports/$name"
  dotnet stryker \
    --test-runner mtp \
    --project "$project" \
    --test-case-filter "$FILTER" \
    --reporter html --reporter json --reporter progress \
    --output "$root/tests/mutation/reports/$name" \
    --break-at 0
  record "$name"
done

# Such a product's tests may reach StarterApp.Application only through the API project, and Stryker follows direct
# references only: so this run is from the solution, which finds it. Stryker compiles every file with its mutants and scores
# only the named modules' Domain folders and the named calculations. It does not read .editorconfig, so a diagnostic silenced only there fails its
# compile: silence it with a NoWarn in the project file, listed with its reason in HousekeepingConventionTests.AllowedNoWarn
# (a pragma in production code is refused by ProductionCode_MustNotSuppressAnalyzers).
if [ -n "$MODULES$CALCULATIONS" ]; then
  cd "$root"
  mutate=()
  filter="FullyQualifiedName~StarterApp.Tests.Fuzzing"
  for module in $MODULES; do
    mutate+=(--mutate "**/Modules/$module/Domain/*.cs")
  done
  for file in $CALCULATIONS; do
    mutate+=(--mutate "**/Modules/$file")
  done
  for module in $(printf '%s\n' $TESTS_OF $MODULES $CALCULATIONS | sed 's|/.*||' | sort -u); do
    filter+="|FullyQualifiedName~StarterApp.Tests.Modules.$module"
  done
  rm -rf "$root/tests/mutation/reports/Modules"
  dotnet stryker \
    --test-runner mtp \
    --solution StarterApp.slnx \
    --project StarterApp.Application.csproj \
    "${mutate[@]}" \
    --test-case-filter "$filter" \
    --reporter html --reporter json --reporter progress \
    --output "$root/tests/mutation/reports/Modules" \
    --break-at 0
  record Modules
fi

printf '\nMutation scores\n%s' "$summary"
if [ -z "$summary" ] || [ -n "$nothing" ]; then
  echo "Nothing was measured in: ${nothing:-PROJECTS, MODULES and CALCULATIONS are all empty}"
  exit 1
fi
if [ -n "$below" ]; then
  echo "Below the ${BREAK_AT}% floor: $below"
  exit 1
fi
