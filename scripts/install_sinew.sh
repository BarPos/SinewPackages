#!/usr/bin/env bash
# Installs the latest sinew release for one platform in CI and puts it on the PATH.
#
#   GH_TOKEN=… scripts/install_sinew.sh <platform>
#
# Uses gh with the workflow's token, so shared runners do not hit GitHub's limit for anonymous requests,
# and checks the archive against the release's SHA256SUMS.
set -euo pipefail

platform="$1"
dir="${RUNNER_TEMP:-$(mktemp -d)}/sinew"
rm -rf "$dir"
mkdir -p "$dir"
gh release download --repo BarPos/Sinew --pattern "sinew-*-$platform.zip" --pattern SHA256SUMS --dir "$dir"
cd "$dir"
archive="$(ls sinew-*-"$platform".zip)"
if command -v sha256sum >/dev/null 2>&1; then
  grep " $archive\$" SHA256SUMS | sha256sum -c -
else
  grep " $archive\$" SHA256SUMS | shasum -a 256 -c -
fi
if command -v unzip >/dev/null 2>&1; then
  unzip -q -o "$archive"
else
  # Git Bash on Windows runners has no unzip
  powershell -NoProfile -Command "Expand-Archive -Force -Path '$archive' -DestinationPath ."
fi
[ -f sinew ] && chmod +x sinew
if [ -n "${GITHUB_PATH:-}" ]; then
  if command -v cygpath >/dev/null 2>&1; then
    cygpath -w "$dir" >> "$GITHUB_PATH"   # Windows: the runner reads Windows paths
  else
    echo "$dir" >> "$GITHUB_PATH"
  fi
fi
"$dir/sinew" --version
