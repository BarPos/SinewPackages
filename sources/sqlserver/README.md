# sqlserver

Query Microsoft SQL Server and Azure SQL databases with `read sql`.

A [Sinew](https://github.com/BarPos/Sinew) plugin: a small program that `sinew` starts when a script uses it.
Installing it asks for confirmation, as every plugin does.

## Use

```sh
sinew add sqlserver
```

```toml
# sinew.toml
[databases]
sales = "sqlserver://reports:${SALES_PASSWORD}@sql.example.com:1433/Sales?encrypt=true"
local = "sqlserver://localhost/Sales?trustServerCertificate=true"   # no user: Windows sign-in
```

```sinew
use sqlserver
orders = read sql sales "select OrderId, Total, Placed from dbo.Orders where Placed >= @since" with { since: @2026-01-01 }
```

| Connection | Meaning |
| --- | --- |
| `sqlserver://user:${PASSWORD}@host:1433/database` | a URL; options after `?` are SqlClient settings, such as `encrypt`, `trustServerCertificate`, `authentication` |
| `sqlserver://host/database?instance=SQLEXPRESS` | a named instance |
| `sqlserver://host/database` | no user: Integrated Security (Windows or Kerberos sign-in) |
| `mssql://…` | the same |
| `sqlserver:Server=…;Database=…;…` | SqlClient's own connection string |

Parameters after `with` are written `@name`. A `date` column becomes a Sinew date; `datetime` and
`datetime2` become date-times.

## Building

The plugin is a C# program built with Native AOT, one build per platform, into `bin/<platform>/`. The
plugins workflow of this repository builds all six platforms and packs the archive; to build one platform
by hand:

```sh
../../scripts/build_plugin.sh sqlserver linux-x64
sinew test
```

`sinew test` runs the tests that need no server. With a server, `SQLSERVER_URL=… sinew test integration` runs the rest;
CI runs them against a database in a container.
