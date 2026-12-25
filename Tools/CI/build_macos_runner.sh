#!/usr/bin/env bash
set -euo pipefail

# Keep each job's extracted CLI and its bundled dist/ together, including during concurrent builds.
stage=$(mktemp -d "$RUNNER_TEMP/game-ci.XXXXXXXX")
trap 'rm -rf "$stage"' EXIT
archive=game-ci-macos-arm64.tar.gz
curl --fail --location --silent --show-error --retry 3 \
  "https://github.com/game-ci/cli/releases/download/$UNITY_BUILDER_CLI_VERSION/$archive" \
  --output "$stage/$archive"
(
  cd "$stage"
  printf '%s  %s\n' "$UNITY_BUILDER_MAC_SHA256" "$archive" | shasum -a 256 -c -
  tar -xzf "$archive"
  # v0.1.77 ships a stale linker signature. Repair only the verified job-local executable.
  if ! codesign --verify --strict game-ci; then
    codesign --force --sign - game-ci
    codesign --verify --strict game-ci
  fi
)

cd "$GITHUB_WORKSPACE"
"$stage/game-ci" build "$CI_PROJECT_PATH" --targetPlatform="$TARGET_PLATFORM" \
  --engineVersion="$UNITY_VERSION" --versioningStrategy=Custom --buildName=MajdataPlay \
  --buildsPath="$CI_PROJECT_PATH/$CONFIGURATION" --skipActivation "$@"
