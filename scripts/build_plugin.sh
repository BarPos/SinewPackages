#!/usr/bin/env bash
# Builds C# plugins in sources/ with Native AOT for one platform, into sources/<plugin>/bin/<platform>/.
#
#   scripts/build_plugin.sh <plugin|all> <platform>
#   scripts/build_plugin.sh ods osx-arm64
#   scripts/build_plugin.sh all linux-x64
#
# Platforms: win-x64 win-arm64 linux-x64 linux-arm64 osx-x64 osx-arm64. Native AOT builds a platform on
# its own operating system, so the plugins workflow builds each one on a matching runner. A plugin with
# an executable bundle.sh runs it afterwards to add other programs to the build.
set -euo pipefail

if [ $# -ne 2 ]; then
  sed -n '2,9p' "$0" | sed 's/^# \{0,1\}//'
  exit 2
fi

plugin="$1"
platform="$2"
root="$(cd "$(dirname "$0")/.." && pwd)"

case "$platform" in
  win-x64|win-arm64|linux-x64|linux-arm64|osx-x64|osx-arm64) ;;
  *) echo "unknown platform: $platform" >&2; exit 2 ;;
esac

plugins=()
if [ "$plugin" = "all" ]; then
  for manifest in "$root"/sources/*/sinew.toml; do
    if grep -q '^\[plugin\]' "$manifest"; then
      plugins+=("$(basename "$(dirname "$manifest")")")
    fi
  done
else
  if ! grep -q '^\[plugin\]' "$root/sources/$plugin/sinew.toml" 2>/dev/null; then
    echo "sources/$plugin is not a plugin" >&2
    exit 2
  fi
  plugins=("$plugin")
fi

for name in "${plugins[@]}"; do
  folder="$root/sources/$name"
  echo "== $name ($platform)"
  rm -rf "$folder/bin/$platform"
  dotnet publish "$folder" --configuration Release --runtime "$platform" --output "$folder/bin/$platform" -p:DebugSymbols=false
  # only the program and the native libraries it loads go into the archive
  find "$folder/bin/$platform" -type f \( -name '*.pdb' -o -name '*.dbg' -o -name '*.dsym' -o -name '*.xml' \) -delete
  find "$folder/bin/$platform" -depth -type d -name '*.dSYM' -exec rm -rf {} +
  # a plugin can bring other programs along, such as the Typst that documents uses
  if [ -x "$folder/bundle.sh" ]; then
    "$folder/bundle.sh" "$platform" "$folder/bin/$platform"
  fi
done
