#!/usr/bin/env bash
# Puts Typst next to the documents plugin's program: scripts/build_plugin.sh runs this after publishing.
#
#   bundle.sh <platform> <output folder>
#
# The archive comes from Typst's GitHub releases and must match the SHA-256 in typst.lock. A download is
# kept in .build/typst/ so building again does not fetch it again.
set -euo pipefail

platform="$1"
out="$2"
here="$(cd "$(dirname "$0")" && pwd)"
version="$(sed -n 's/^version = //p' "$here/typst.lock")"
read -r asset sha < <(awk -v p="$platform" '$1 == p { print $2, $3 }' "$here/typst.lock")
if [ -z "${asset:-}" ]; then
  echo "typst.lock has no Typst for $platform" >&2
  exit 1
fi

cache="$here/.build/typst"
mkdir -p "$cache"
archive="$cache/$asset"
if [ ! -f "$archive" ]; then
  curl --fail --location --silent --show-error --retry 3 --output "$archive.part" \
    "https://github.com/typst/typst/releases/download/v$version/$asset"
  mv "$archive.part" "$archive"
fi

if command -v sha256sum > /dev/null; then
  actual="$(sha256sum "$archive" | cut -d' ' -f1)"
else
  actual="$(shasum -a 256 "$archive" | cut -d' ' -f1)"
fi
if [ "$actual" != "$sha" ]; then
  rm -f "$archive"
  echo "$asset does not match typst.lock (got $actual)" >&2
  exit 1
fi

work="$cache/unpack-$platform"
rm -rf "$work"
mkdir -p "$work"
case "$asset" in
  *.zip)
    if command -v unzip > /dev/null; then
      unzip -q "$archive" -d "$work"
    else
      # Git Bash on Windows runners has no unzip
      pwsh -NoProfile -Command "Expand-Archive -LiteralPath '$(cygpath -w "$archive" 2>/dev/null || echo "$archive")' -DestinationPath '$(cygpath -w "$work" 2>/dev/null || echo "$work")'"
    fi
    ;;
  *) tar -xJf "$archive" -C "$work" ;;
esac

folder="$work/${asset%%.*}"
program="typst"
[ -f "$folder/typst.exe" ] && program="typst.exe"
cp "$folder/$program" "$out/$program"
chmod +x "$out/$program"
# Typst is Apache-2.0: its licence and notice travel with it
cp "$folder/LICENSE" "$out/typst-LICENSE.txt"
cp "$folder/NOTICE" "$out/typst-NOTICE.txt"
rm -rf "$work"
echo "bundled Typst $version for $platform"
