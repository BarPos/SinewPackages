# ods

Read OpenDocument spreadsheets (`.ods`, from LibreOffice Calc and others) with `read ods`.

A [Sinew](https://github.com/BarPos/Sinew) plugin: a small program that `sinew` starts when a script uses it.
Installing it asks for confirmation, as every plugin does.

## Use

```sh
sinew add ods
```

```sinew
use ods
sales = read ods "sales.ods"                                   # the first sheet
march = read ods "sales.ods" with { sheet: "March", range: "B3:F40" }
print(ods.sheets("sales.ods"))                                  # ["Summary", "March"]
```

| Option | Meaning |
| --- | --- |
| `sheet` | the sheet's name, or its number counting from 1 (default: the first) |
| `range` | the cells to read, such as `"B3:F40"` (default: everything filled) |
| `header` | `false` when the first row is data; the columns are then named A, B, C… |

Numbers, percentages and currency amounts become exact numbers, dates become dates (or date-times when
they hold a time), and TRUE/FALSE cells become bools. Column types can be declared as for CSV:
`read ods "sales.ods" as { revenue: dec(2) }`.

## Building

The plugin is a C# program built with Native AOT, one build per platform, into `bin/<platform>/`. The
plugins workflow of this repository builds all six platforms and packs the archive; to build one platform
by hand:

```sh
../../scripts/build_plugin.sh ods linux-x64
sinew test
```
