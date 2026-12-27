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

## Publishing a plugin

C# plugins in `sources/` are built by the plugins workflow, which publishes each one with Native AOT on all six platforms, runs its `tests/` with the latest `sinew`, and runs the database plugins' `integration/` tests against MySQL, SQL Server and Oracle in containers. To release a plugin version:

1. Raise `version` in the plugin's `sinew.toml`.
2. Run the plugins workflow by hand with the plugin's name (Actions → plugins → Run workflow). Its last job packs the archive from the six builds and adds the `[[versions]]` entry.
3. `scripts/publish_plugin.sh <plugin> <run-id>` downloads both, creates the release `<plugin>-<version>` with the archive, and copies the entry into `packages/<plugin>/package.toml`.
4. Commit the entry and open a pull request.

To build one platform locally: `scripts/build_plugin.sh <plugin> <platform>`, then `sinew test` in the plugin's folder. The plugins share `sources/Directory.Build.props` and the helpers in `sources/plugin-common/`.

## Packages

| Package | Kind | What it does |
| --- | --- | --- |
| [money-tools](sources/money-tools) | Sinew | VAT, net and gross amounts, and percentage change |
| [sqlserver](sources/sqlserver) | plugin | `read sql` on Microsoft SQL Server and Azure SQL |
| [mysql](sources/mysql) | plugin | `read sql` on MySQL and MariaDB |
| [oracle](sources/oracle) | plugin | `read sql` on Oracle |
| [duckdb](sources/duckdb) | plugin | `read sql` on DuckDB files, and Parquet, CSV and JSON files through DuckDB |
| [ods](sources/ods) | plugin | `read ods`: OpenDocument spreadsheets |
| [xml](sources/xml) | plugin | `read xml`: repeated XML elements as rows |
| [fixed-width](sources/fixed-width) | plugin | `read fwf`: fixed-width text files |
| [dbf](sources/dbf) | plugin | `read dbf`: dBase and FoxPro tables |
| [stata](sources/stata) | plugin | `read dta`: Stata data files |
| [spss](sources/spss) | plugin | `read sav`: SPSS .sav and .zsav files |
| [tables](sources/tables) | plugin | publication-ready tables: titles, spanners, number formats, colour rules, icons, totals and footnotes; rollups, crosstabs, fuzzy and as-of joins |
| [charts](sources/charts) | plugin | more charts: box plots, violins, ridgelines, trends, candles, waterfalls, bullets, gantt, calendars, treemaps, sunbursts, sankeys, funnels, radar charts and maps; annotate, highlight, theme, animate and interactive charts |
| [documents](sources/documents) | plugin | reports and notebooks as PDF (with Typst), Word, RTF, OpenDocument, EPUB, LaTeX, HTML and Typst, with maths, references, citations, invoices and mail merge |

The database plugins need a `sinew` that knows plugin contract 2; tables and documents need contract 3, and charts 0.2 contract 4.
