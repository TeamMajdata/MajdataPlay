#!/usr/bin/env bash
# Builds the SQLite library of com.gilzoide.sqlite-net for OpenHarmony (arm64), which the package does not ship.
# Usage: build_sqlite.sh [SQLITE_SOURCE]
#   SQLITE_SOURCE  sqlite3.c, or a directory that contains it: the unpacked package or a prepared project copy whose
#                  packages the editor has resolved. Without it, the pinned tag is cloned to a temporary directory.
# Environment: OHOS_SDK (the directory that contains "native"), or DEVECO_HOME (DevEco-Studio.app).
set -euo pipefail

fail() {
  echo "build_sqlite: $*" >&2
  exit 1
}

package_url="https://github.com/gilzoide/unity-sqlite-net.git"
package_version="1.3.2"
library="libgilzoide-sqlite-net.so"
tools="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
output="$(cd "$tools/../.." && pwd -P)/Assets/Plugins/OpenHarmony/SQLite"

sdk="${OHOS_SDK:-}"
if [[ -z "$sdk" ]]; then
  for app in "${DEVECO_HOME:-}" /Applications/DevEco-Studio.app "$HOME/Applications/DevEco-Studio.app"; do
    if [[ -n "$app" && -d "$app/Contents/sdk/default/openharmony/native" ]]; then
      sdk="$app/Contents/sdk/default/openharmony"
      break
    fi
  done
fi
[[ -n "$sdk" ]] || fail "no OpenHarmony SDK found; install DevEco Studio or set OHOS_SDK"
clang="$sdk/native/llvm/bin/clang"
[[ -x "$clang" ]] || fail "$clang does not exist"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

origin="${1:-}"
if [[ -z "$origin" ]]; then
  git clone --quiet --depth 1 --branch "$package_version" "$package_url" "$work/package"
  origin="$work/package"
fi
if [[ -d "$origin" ]]; then
  sources="$(find "$origin/Library/PackageCache" "$origin/Plugins" -path '*sqlite-amalgamation/sqlite3.c' 2>/dev/null || true)"
  [[ -n "$sources" && "$sources" != *$'\n'* ]] || fail "expected one sqlite-amalgamation/sqlite3.c in $origin"
  origin="$sources"
fi
[[ -f "$origin" ]] || fail "$origin does not exist"

# The package compiles SQLite with the options of its own header, so no definition is repeated here.
"$clang" --target=aarch64-linux-ohos --sysroot="$sdk/native/sysroot" \
  -O3 -DNDEBUG -fPIC -shared -Wl,-Bsymbolic -Wl,-z,max-page-size=16384 -Wl,-soname,"$library" \
  -o "$work/$library" "$origin" -lm
"$sdk/native/llvm/bin/llvm-strip" --strip-unneeded "$work/$library"
symbols="$("$sdk/native/llvm/bin/llvm-nm" -D --defined-only "$work/$library")"
[[ "$symbols" == *" sqlite3_open_v2"* ]] || fail "$library does not export sqlite3_open_v2"

mkdir -p "$output/arm64-v8a"
cp "$work/$library" "$output/arm64-v8a/$library"
# The importer settings live beside this script because Unity deletes a .meta file whose asset does not exist.
cp "$tools/SQLite/SQLite.meta" "$output.meta"
cp "$tools/SQLite/arm64-v8a.meta" "$output/arm64-v8a.meta"
cp "$tools/SQLite/$library.meta" "$output/arm64-v8a/$library.meta"
echo "Built $output/arm64-v8a/$library"
