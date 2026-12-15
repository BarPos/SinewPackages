# oracle

Query Oracle databases with `read sql`.

A [Sinew](https://github.com/BarPos/Sinew) plugin: a small program that `sinew` starts when a script uses it.
Installing it asks for confirmation, as every plugin does.

## Use

```sh
sinew add oracle
```

```toml
# sinew.toml
[databases]
erp = "oracle://reports:${ERP_PASSWORD}@db.example.com:1521/ERPPDB"
```

```sinew
use oracle
invoices = read sql erp "select invoice_no, amount, issued from invoices where issued >= :since" with { since: @2026-01-01 }
```

| Connection | Meaning |
| --- | --- |
| `oracle://user:${PASSWORD}@host:1521/service_name` | a URL (EZConnect); options after `?` are ODP.NET settings |
| `oracle:User Id=…;Password=${PASSWORD};Data Source=…` | ODP.NET's own connection string, also for TNS names |

Parameters after `with` are written `:name`. Oracle returns unquoted column names in capitals; they
become lower case (`TOTAL` is `total`), while quoted names with lower-case letters keep their case. Oracle `DATE` values hold a time of day, so they become
date-times; `NUMBER` values are exact numbers.

## Building

The plugin is a C# program built with Native AOT, one build per platform, into `bin/<platform>/`. The
plugins workflow of this repository builds all six platforms and packs the archive; to build one platform
by hand:

```sh
../../scripts/build_plugin.sh oracle linux-x64
sinew test
```

`sinew test` runs the tests that need no server. With a server, `ORACLE_URL=… sinew test integration` runs the rest;
CI runs them against a database in a container.
