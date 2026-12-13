# SinewPackages

The package registry for [Sinew](https://github.com/BarPos/Sinew). `sinew add`, `sinew install` and `sinew upgrade` read it over HTTPS.

## Layout

```text
packages/
  <name>/package.toml      one entry per package: what it is, and every published version
sources/
  <name>/                  the source of first-party packages published from this repository
```

A `package.toml` names the package and lists its versions. Each version has the address of its release archive and the archive's SHA-256, which `sinew` checks before it unpacks anything:

```toml
name        = "money-tools"
description = "VAT, net and gross amounts, and percentage change"
kind        = "sinew"          # a Sinew package, or "plugin" for a C# plugin
licence     = "MIT"

[[versions]]
version = "0.1.0"
url     = "https://github.com/BarPos/SinewPackages/releases/download/money-tools-0.1.0/money-tools-0.1.0.zip"
sha256  = "…"
dependencies = { other-package = "^1.2" }   # when it has any
sdk     = 1                                  # plugins: the plugin contract they need
```

## Publishing a version

1. Raise `version` in the package's `sinew.toml`.
2. Run `sinew pack --registry <this repository>` in the package folder. It checks the package, builds a reproducible archive in `.sinew/build/`, and adds the `[[versions]]` entry to `packages/<name>/package.toml`.
3. Upload the archive to the address in the entry. For packages published from this repository that is a release named `<name>-<version>`:
   `gh release create money-tools-0.1.0 sources/money-tools/.sinew/build/money-tools-0.1.0.zip --repo BarPos/SinewPackages`
4. Commit the entry and open a pull request. The check workflow downloads every archive and compares its SHA-256 with the entry.

Published versions never change. To withdraw one, add `yanked = true` to it: lockfiles that already pin it keep working, and new installs skip it.

## Packages

| Package | What it does |
| --- | --- |
| [money-tools](sources/money-tools) | VAT, net and gross amounts, and percentage change |
