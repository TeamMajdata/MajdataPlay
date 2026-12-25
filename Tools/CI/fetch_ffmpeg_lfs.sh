#!/usr/bin/env bash
set -euo pipefail

# GitHub-hosted runners ship git-lfs. The self-hosted macOS runners do not always
# have Homebrew's bin directory on the service PATH, so add it before checking
# for git-lfs.
for prefix in /opt/homebrew /usr/local; do
  if [[ -x "$prefix/bin/brew" || -x "$prefix/bin/git-lfs" ]]; then
    export PATH="$prefix/bin:$PATH"
  fi
done

if ! command -v git-lfs >/dev/null 2>&1; then
  if ! command -v brew >/dev/null 2>&1; then
    echo "::error::git-lfs is not installed and Homebrew is unavailable."
    exit 1
  fi

  brew_prefix="$(brew --prefix)"
  export PATH="$brew_prefix/bin:$PATH"
  echo "git-lfs is missing; installing it with Homebrew."
  # The three Mac runners share one Homebrew installation. A concurrent install
  # can be rejected while another runner is already installing git-lfs, so wait
  # for that installation to finish before giving up.
  HOMEBREW_NO_AUTO_UPDATE=1 brew install git-lfs || true
  for _ in {1..24}; do
    if command -v git-lfs >/dev/null 2>&1; then
      break
    fi
    sleep 5
  done
fi

if ! command -v git-lfs >/dev/null 2>&1; then
  echo "::error::git-lfs could not be installed with Homebrew."
  exit 1
fi

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
plugin="$repo_root/Assets/Plugins/MajdataPlay/FFmpeg"
git -C "$plugin" lfs install --local
git -C "$plugin" lfs pull
if git -C "$plugin" lfs ls-files | grep ' - '; then
  echo "::error::Git LFS pointers remain in $plugin"
  exit 1
fi
