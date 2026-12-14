# duckdb

Query [DuckDB](https://duckdb.org) database files with `read sql`, and use DuckDB's SQL to query Parquet, CSV and JSON files.

A [Sinew](https://github.com/BarPos/Sinew) plugin: a small program that `sinew` starts when a script uses it.
Installing it asks for confirmation, as every plugin does.

## Use

```sh
sinew add duckdb
```

```sinew
use duckdb
orders = read sql "duckdb:data/shop.duckdb" "select * from orders where placed >= $since" with { since: @2026-01-01 }
lake = read sql "duckdb::memory:" "select region, sum(amount) as total from 'data/*.parquet' group by region"
```

In `sinew.toml`, name the database once; the path is relative to `sinew.toml`:

```toml
[databases]
shop = "duckdb:data/shop.duckdb"
```

| Connection | Opens |
| --- | --- |
| `duckdb:path/to/file.duckdb` | a database file, read-only; relative paths start from the folder sinew runs in |
| `duckdb::memory:` | an empty in-memory database, for querying files |
| `duckdb:Data Source=…;…` | DuckDB.NET's own connection string |

Parameters after `with` are written `$name` in the query. DuckDB ships as a native library in each
platform's build, so this plugin is larger than the others (about 30 MB to download per platform).

## Building

The plugin is a C# program built with Native AOT, one build per platform, into `bin/<platform>/`. The
plugins workflow of this repository builds all six platforms and packs the archive; to build one platform
by hand:

```sh
../../scripts/build_plugin.sh duckdb linux-x64
sinew test
```
