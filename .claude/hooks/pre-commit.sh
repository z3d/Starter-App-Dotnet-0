#!/usr/bin/env bash
# Check whitespace, build and test before an agent's `git commit`, in the tree the commit lands in.
set -uo pipefail
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)

payload=$(cat 2>/dev/null || true)
read_field() {
  printf '%s' "$payload" | python3 -c 'import json,sys
try: d=json.load(sys.stdin)
except Exception: sys.exit(0)
v=d
for k in sys.argv[1].split("."): v=v.get(k,"") if isinstance(v,dict) else ""
print(v)' "$1" 2>/dev/null
}

command=$(read_field tool_input.command)
cwd=$(read_field cwd)
[ -n "$command" ] || command=$payload
[ -n "$cwd" ] || cwd=$PWD

bare=$(printf '%s' "$command" | python3 "$here/strip-quoted.py" 2>/dev/null) || bare=$command

git_opts='([[:space:]]+(-[cC][[:space:]]+[^[:space:]]+|--[a-z-]+(=[^[:space:]]+)?|-[pP]))*'
commit_re="(^|[^[:alnum:]_-])git${git_opts}[[:space:]]+commit([^[:alnum:]-]|\$)"
push_re="(^|[^[:alnum:]_-])git${git_opts}[[:space:]]+push([^[:alnum:]-]|\$)"
if printf '%s' "$bare" | grep -qE '(^|[[:space:]])(-c[[:space:]]+)?core\.hooksPath=|GIT_CONFIG_(COUNT|KEY_|PARAMETERS)' && printf '%s' "$bare" | grep -qE "$commit_re|$push_re"; then
  echo "pre-commit: overriding core.hooksPath on a commit or push skips the gates; run it without the override" >&2
  exit 2
fi
no_verify_re='(^|[[:space:]])--no-verify([[:space:]]|$)'
if printf '%s' "$bare" | grep -qE "$push_re" && printf '%s' "$bare" | grep -qE -- "$no_verify_re"; then
  echo "pre-commit: git push --no-verify skips the pre-push gate; push without it (a documentation-only push runs only the tests that read documentation)" >&2
  exit 2
fi
# The tree is every `cd <dir>` before the verb (commit or push), in order, then any `git -C <dir>` on it.
# A path the shell would expand (a variable, a glob) cannot be followed from here; the check then
# runs in the session's tree and says so.
enter() {
  local dir=$1
  dir=${dir//\"/}; dir=${dir//\'/}
  case "$dir" in *'$'*|*'`'*|*'*'*|*'?'*|''|-) return 1 ;; esac
  case "$dir" in /*) ;; "~"*) dir="$HOME${dir#\~}" ;; *) dir="$target/$dir" ;; esac
  [ -d "$dir" ] || return 1
  target=$(cd "$dir" && pwd)
}
tree_for() {
  local verb=$1 before dir c_dir resolved=1
  target=$cwd
  before=$(printf '%s' "$command" | sed -E "s/(^|[^[:alnum:]_-])git([[:space:]]+-[cC][[:space:]]+[^[:space:]]+)*[[:space:]]+${verb}.*//")
  while IFS= read -r dir; do
    [ -n "$dir" ] || continue
    enter "$dir" || { resolved=0; break; }
  done < <(printf '%s' "$before" | grep -oE '(^|[;&|(][[:space:]]*)(cd|pushd)[[:space:]]+("[^"]*"|'"'"'[^'"'"']*'"'"'|[^;&|[:space:]]+)' | sed -E 's/^[;&|(]*[[:space:]]*(cd|pushd)[[:space:]]+//')
  c_dir=$(printf '%s' "$command" | grep -oE "git([[:space:]]+-[cC][[:space:]]+[^[:space:]]+)+[[:space:]]+${verb}" | tail -1 | grep -oE -- '-C[[:space:]]+[^[:space:]]+' | tail -1 | sed -E 's/-C[[:space:]]+//')
  if [ -n "$c_dir" ]; then
    enter "$c_dir" || resolved=0
  fi
  if [ "$resolved" = 0 ]; then
    echo "pre-commit: could not follow the command's directory; checking $cwd instead" >&2
    target=$cwd
  fi
}
# A clone that was never built has no core.hooksPath, so git runs none of .githooks: no gate before a push.
require_hooks() {
  local root
  root=$(git -C "$target" rev-parse --show-toplevel 2>/dev/null) || return 0
  [ -f "$root/.githooks/pre-push" ] || return 0
  [ "$(git -C "$root" config core.hooksPath)" = ".githooks" ] && return 0
  echo "pre-commit: $root runs none of its .githooks (core.hooksPath is not set, as in a clone never built), so nothing would gate this; run 'git -C $root config core.hooksPath .githooks' (or dotnet build) and try again" >&2
  exit 2
}
if printf '%s' "$bare" | grep -qE "$push_re"; then
  tree_for push
  require_hooks
fi
printf '%s' "$bare" | grep -qE "$commit_re" || exit 0
skip_requested=0
printf '%s' "$bare" | grep -oE "${commit_re}[^;&|]*" | grep -qE -- '(^|[[:space:]])(-n|--no-verify)([[:space:]]|$)' && skip_requested=1

tree_for commit
require_hooks
cd "$target" 2>/dev/null || exit 0
root=$(git rev-parse --show-toplevel 2>/dev/null) || exit 0
cd "$root" || exit 2

# Everything the commit could carry: staged, unstaged and untracked, since staging may happen later in the command.
if [ "$skip_requested" = 1 ]; then
  doc_only="$here/../../.githooks/doc-only"
  [ -x "$doc_only" ] || exit 0
  if { git diff --name-only HEAD 2>/dev/null; git diff --name-only --cached 2>/dev/null; git ls-files --others --exclude-standard; } | "$doc_only"; then
    exit 0
  fi
  echo "pre-commit: --no-verify is for a documentation-only commit, and this tree changes paths outside docs/ and *.md; commit without it" >&2
  exit 2
fi

[ -f tests/StarterApp.Tests/StarterApp.Tests.csproj ] || exit 0

# A documentation-only commit is held to the tests that read documentation, and nothing else.
doc_only="$here/../../.githooks/doc-only"
if [ -x "$doc_only" ] && { git diff --name-only HEAD 2>/dev/null; git diff --name-only --cached 2>/dev/null; git ls-files --others --exclude-standard; } | "$doc_only"; then
  [ -x "$here/../../.githooks/doc-checks" ] || exit 0
  echo "pre-commit: documentation only; running the tests that read it in $root" >&2
  "$here/../../.githooks/doc-checks" || exit 2
  exit 0
fi

# The format step is whitespace only, in the C# files the commit could carry: it needs no restore
# and no compile. Style and analyzer rules fail the build below. A changed .editorconfig, or more
# files than a Windows command line holds, checks every file.
every_file=0
changed=()
while IFS= read -r path; do
  case "$path" in
    .editorconfig|*/.editorconfig) every_file=1 ;;
    *.cs) [ -f "$path" ] && changed+=("$path") ;;
  esac
done < <({ git diff --name-only HEAD 2>/dev/null; git diff --name-only --cached 2>/dev/null; git ls-files --others --exclude-standard; } | sort -u)
[ "${#changed[@]}" -gt 50 ] && every_file=1

dotnet --version >/dev/null 2>&1 || { export DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$PATH"; }
echo "pre-commit: checking $root" >&2
[ -x "$here/../../.githooks/podman-socket-env" ] && eval "$("$here/../../.githooks/podman-socket-env")"
if [ "$every_file" = 1 ]; then
  dotnet format whitespace --folder --verify-no-changes --verbosity minimal || exit 2
elif [ "${#changed[@]}" -gt 0 ]; then
  dotnet format whitespace --folder --verify-no-changes --verbosity minimal --include "${changed[@]}" || exit 2
fi

restore=0
while IFS= read -r proj; do
  [ -f "$proj" ] || continue
  dir=$(dirname "$proj")
  assets="$dir/obj/project.assets.json"
  if [ ! -f "$assets" ]; then
    echo "pre-commit: $proj has never been restored here; restoring first" >&2
    restore=1
    break
  fi
  for input in "$proj" "$dir/packages.lock.json" Directory.Packages.props; do
    if [ -f "$input" ] && [ "$assets" -ot "$input" ]; then
      echo "pre-commit: $proj was restored before $input last changed; restoring first, or the build reports types it cannot find" >&2
      restore=1
      break 2
    fi
  done
done < <(git ls-files '*.csproj')
if [ "$restore" = 1 ]; then
  dotnet restore || exit 2
  # A restore with nothing to do leaves the file's date alone, and a clock behind an input's date would stamp it older.
  while IFS= read -r proj; do
    dir=$(dirname "$proj")
    assets="$dir/obj/project.assets.json"
    [ -f "$assets" ] || continue
    touch "$assets"
    for input in "$proj" "$dir/packages.lock.json" Directory.Packages.props; do
      [ -f "$input" ] && [ "$assets" -ot "$input" ] && touch -r "$input" "$assets"
    done
  done < <(git ls-files '*.csproj')
fi
dotnet build --no-restore \
  && dotnet test tests/StarterApp.Tests/StarterApp.Tests.csproj --no-build --filter "Category!=Integration" \
  || exit 2
