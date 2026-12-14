# dbf

Read dBase, Clipper, FoxPro and Visual FoxPro `.dbf` tables with `read dbf`.

A [Sinew](https://github.com/BarPos/Sinew) plugin: a small program that `sinew` starts when a script uses it.
Installing it asks for confirmation, as every plugin does.

## Use

```sh
sinew add dbf
```

```sinew
use dbf
customers = read dbf "customers.dbf"
everything = read dbf "customers.dbf" with { deleted: true, encoding: "cp852" }
```

| Option | Meaning |
| --- | --- |
| `deleted` | `true` keeps rows marked deleted and adds a `deleted` column |
| `encoding` | the code page of the text, when the file does not name it or names it wrongly |

Field names become lower case. Character, numeric, float, date, logical, integer, currency, double and
datetime fields are read; memo fields come from the `.dbt` or `.fpt` file next to the table, and binary
memos show their size.

## Building

The plugin is a C# program built with Native AOT, one build per platform, into `bin/<platform>/`. The
plugins workflow of this repository builds all six platforms and packs the archive; to build one platform
by hand:

```sh
../../scripts/build_plugin.sh dbf linux-x64
sinew test
```
