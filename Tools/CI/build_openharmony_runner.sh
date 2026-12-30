#!/usr/bin/env bash
set -euo pipefail
umask 077

# The checkout is disposable. Only its sibling Tuanjie project keeps a Library.
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
project="${GITHUB_WORKSPACE:?}/projects/Tuanjie-2022.3.62t21"
output="$GITHUB_WORKSPACE/out/OpenHarmony"
editor="${TUANJIE_EDITOR:-/Applications/Tuanjie/Tuanjie.app/Contents/MacOS/Tuanjie}"
export DEVECO_HOME="${DEVECO_HOME:-/Applications/DevEco-Studio.app}"
export PATH="/opt/homebrew/bin:/usr/local/bin:$PATH"

if [[ ! -x "$editor" ]]; then
  echo "::error::Set TUANJIE_EDITOR to the Tuanjie 2022.3.62t21 executable." >&2
  exit 1
fi
if [[ ! -d "$DEVECO_HOME/Contents" ]]; then
  echo "::error::Set DEVECO_HOME to the DevEco Studio application." >&2
  exit 1
fi

# The engine logs arguments and modifies npm settings. Keep both local to this job.
unset OHOS_KEYSTORE OHOS_KEYSTORE_PASSWORD OHOS_KEY_ALIAS OHOS_KEY_PASSWORD OHOS_PROFILE OHOS_CERTIFICATE
export NPM_CONFIG_USERCONFIG="${RUNNER_TEMP:?}/openharmony.npmrc"
mkdir -p "$output"
# The runner removes this directory after the job, including any engine side files.
stage=$(mktemp -d "$RUNNER_TEMP/openharmony.XXXXXXXX")

python3 -B Tools/Tuanjie/prepare_project.py "$project"
# Match only this attempt's error. The editor may fail before opening its log.
log="$output/editor.log"
: > "$log"
"$editor" -batchmode -quit -nographics \
  -projectPath "$project" -buildTarget OpenHarmony \
  -executeMethod MajdataPlay.Editor.OpenHarmonyBuild.Build \
  -outputPath "$stage/MajdataPlay.hap" -logFile "$log" || {
    status=$?
    if grep -Fq "No valid Unity Editor license found" "$log"; then
      echo "::error::Activate Tuanjie 2022.3.62t21 for the runner account, then rerun the HAP job." >&2
    else
      echo "::error::Tuanjie exited with code $status. See out/OpenHarmony/editor.log on the runner." >&2
    fi
    exit "$status"
  }

# A failed build must never pass by reusing a previous package.
python3 -B Tools/CI/verify_openharmony_hap.py "$stage/MajdataPlay.hap"
mv -f "$stage/MajdataPlay.hap" "$output/MajdataPlay.hap"
echo "Verified HAP retained on the runner at out/OpenHarmony/MajdataPlay.hap"
