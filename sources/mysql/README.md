# mysql

Query MySQL and MariaDB databases with `read sql`.

A [Sinew](https://github.com/BarPos/Sinew) plugin: a small program that `sinew` starts when a script uses it.
Installing it asks for confirmation, as every plugin does.

## Use

```sh
sinew add mysql
```

```toml
# sinew.toml
[databases]
shop = "mysql://reports:${SHOP_PASSWORD}@db.example.com:3306/shop"
```

```sinew
use mysql
orders = read sql shop "select id, total, placed from orders where placed >= @since" with { since: @2026-01-01 }
```

| Connection | Meaning |
| --- | --- |
| `mysql://user:${PASSWORD}@host:3306/database?sslmode=required` | a URL; options after `?` are MySqlConnector settings |
| `mariadb://…` | the same, for MariaDB |
| `mysql:Server=db;Database=shop;User ID=app;Password=${PASSWORD}` | MySqlConnector's own form |

Parameters after `with` are written `@name`. Passwords belong in `.env`, never in a script.

## Building

The plugin is a C# program built with Native AOT, one build per platform, into `bin/<platform>/`. The
plugins workflow of this repository builds all six platforms and packs the archive; to build one platform
by hand:

```sh
../../scripts/build_plugin.sh mysql linux-x64
sinew test
```

`sinew test` runs the tests that need no server. With a server, `MYSQL_URL=… sinew test integration` runs the rest;
CI runs them against a database in a container.
