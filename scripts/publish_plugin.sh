#!/usr/bin/env bash
# Publishes a plugin version that the plugins workflow packed, from a clone of this repository.
#
#   scripts/publish_plugin.sh <plugin> <run-id>
#
# Run the plugins workflow by hand with the plugin's name first (Actions → plugins → Run workflow). It
# builds every platform, tests them, packs the archives and adds the [[versions]] entry. This script
# downloads them, uploads every archive (the combined one and one per platform) as the release
# <plugin>-<version>, and leaves the changed packages/<plugin>/package.toml for you to commit (signed)
# and push in a pull request.
set -euo pipefail

if [ $# -ne 2 ]; then
  sed -n '2,10p' "$0" | sed 's/^# \{0,1\}//'
  exit 2
fi

plugin="$1"
run="$2"
root="$(cd "$(dirname "$0")/.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

gh run download "$run" --repo BarPos/SinewPackages --name "release-$plugin" --dir "$work"
version="$(sed -n 's/^version *= *"\(.*\)"/\1/p' "$work/package.toml" | tail -n 1)"
archives=("$work"/*.zip)
test -f "$work/$plugin-$version.zip" || { echo "no $plugin-$version.zip in the run's files" >&2; exit 1; }
mkdir -p "$root/packages/$plugin"
cp "$work/package.toml" "$root/packages/$plugin/package.toml"
gh release create "$plugin-$version" "${archives[@]}" --repo BarPos/SinewPackages --title "$plugin $version" --notes "The $plugin plugin, version $version. Install it with: sinew add $plugin"
echo "Released $plugin $version. Commit packages/$plugin/package.toml and open a pull request."
