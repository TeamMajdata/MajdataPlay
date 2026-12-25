#!/usr/bin/env bash
# Copies the project to a directory of its own and converts the copy for the Tuanjie editor.
# Usage: prepare_project.sh OUTPUT_DIRECTORY
# Run it again to update an existing copy; the Library of the copy is kept.
set -euo pipefail

fail() {
  echo "prepare_project: $*" >&2
  exit 1
}

[[ $# -eq 1 && -n "$1" ]] || fail "usage: prepare_project.sh OUTPUT_DIRECTORY"

tools="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
source_root="$(cd "$tools/../.." && pwd -P)"
project_directories=(Assets Packages ProjectSettings ThirdParty)
marker=".tuanjie-copy"

parent="$(dirname "$1")"
[[ -d "$parent" ]] || fail "$parent does not exist"
output="$(cd "$parent" && pwd -P)/$(basename "$1")"

# The OpenHarmony build tools reject every other character, and a path that ends in a period.
[[ "$output" =~ ^[A-Za-z0-9._/-]+$ && "$output" != *. ]] \
  || fail "the path may contain only letters, digits, '.', '_' and '-', and may not end in a period: $output"
case "$output/" in
  "$source_root"/*) fail "the copy must be outside the repository: $output" ;;
esac
case "$source_root/" in
  "$output"/*) fail "the copy must not contain the repository: $output" ;;
esac

# Files that are not in the repository are deleted from the copy, so never touch a directory of someone else.
if [[ -e "$output" && ! -f "$output/$marker" ]]; then
  [[ -d "$output" && -z "$(ls -A "$output")" ]] || fail "$output exists and is not a copy made by this script"
fi
if [[ -e "$output/Temp/UnityLockfile" ]] && command -v lsof >/dev/null 2>&1 \
  && lsof "$output/Temp/UnityLockfile" >/dev/null 2>&1; then
  fail "$output is open in an editor; close it first"
fi

while read -r _ path; do
  [[ -e "$source_root/$path/.git" ]] \
    || fail "submodule $path is missing; run: git submodule update --init --recursive"
done < <(git config -f "$source_root/.gitmodules" --get-regexp '^submodule\..*\.path$')

if [[ ! -e "$output" || -z "$(ls -A "$output")" ]]; then
  echo "Creating $output"
  mkdir -p "$output"
  : > "$output/$marker"
  for directory in "${project_directories[@]}"; do
    # Clone the files where the file system can share their blocks. rsync below completes a failed clone.
    if [[ "$(uname)" == Darwin ]]; then
      cp -cRp "$source_root/$directory" "$output/" 2>/dev/null || true
    else
      cp -Rp --reflink=auto "$source_root/$directory" "$output/" || true
    fi
  done
else
  echo "Updating $output"
fi

for directory in "${project_directories[@]}"; do
  mkdir -p "$output/$directory"
  # The lock file belongs to the other manifest; the one that Tuanjie writes stays in the copy.
  rsync -a --delete --exclude='.git' --exclude='.github' --exclude='.DS_Store' --exclude='/packages-lock.json' \
    "$source_root/$directory/" "$output/$directory/"
done
# --exclude also protects excluded files of the first clone from --delete.
find "$output/Assets" "$output/ThirdParty" \( -name .git -o -name .github \) -prune -exec rm -rf {} +
if [[ ! -d "$output/Library" ]]; then
  rm -f "$output/Packages/packages-lock.json"
fi

echo "Converting the copy to Tuanjie"
python3 -I "$tools/convert_project.py" "$output"

if [[ ! -f "$output/Assets/Plugins/OpenHarmony/SQLite/arm64-v8a/libgilzoide-sqlite-net.so" ]]; then
  echo "warning: the SQLite library for OpenHarmony is missing, so the game cannot open its databases." >&2
  echo "warning: run Tools/Tuanjie/build_sqlite.sh once the OpenHarmony SDK is installed, then this script again." >&2
fi
echo "Prepared $output"
