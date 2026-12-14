# fixed-width

Read fixed-width text files, such as bank, payroll and mainframe exports, with `read fwf`.

A [Sinew](https://github.com/BarPos/Sinew) plugin: a small program that `sinew` starts when a script uses it.
Installing it asks for confirmation, as every plugin does.

## Use

```sh
sinew add fixed-width
```

```sinew
use fixed_width
bank = read fwf "bank.txt" with { skip: 1 }                     # columns found from the blank gutters
bank = read fwf "bank.txt" with { widths: [10, 8, 12], names: ["account", "amount", "booked"] }
bank = read fwf "bank.txt" with { columns: { account: "1-10", amount: "11-18", booked: "19-30" } }
```

| Option | Meaning |
| --- | --- |
| `widths` | the width of each column, in characters |
| `names` | names for the columns given by `widths` (otherwise the first line holds them) |
| `columns` | a record of name → positions, counted from 1 and inclusive, such as `"11-18"` |
| `header` | whether the first line holds the names (default: yes, unless `names` or `columns` are given) |
| `skip` | lines to skip before the table, such as a title |
| `decimal` | `","` when numbers are written 12,50 |
| `encoding` | the file's encoding, such as `"windows-1250"` (default UTF-8) |

Without `widths` or `columns`, a column ends where a blank gutter runs down every line. Cells are
trimmed, and types are guessed as for CSV, so zero-padded codes such as `00042` stay text.

## Building

The plugin is a C# program built with Native AOT, one build per platform, into `bin/<platform>/`. The
plugins workflow of this repository builds all six platforms and packs the archive; to build one platform
by hand:

```sh
../../scripts/build_plugin.sh fixed-width linux-x64
sinew test
```
