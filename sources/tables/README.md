# tables

Publication-ready tables: titles, column spanners, number formats, colour rules, bars, sparklines, group
rows, totals, footnotes, icons and sources. It also has the data operations that Sinew's own verbs do not:
rollups, crosstabs, joins on similar names or the nearest date, finding duplicates, and transposing.
A styled table shows in the terminal, saves as HTML and Markdown,
and goes into reports. Plugins that write documents, such as PDF and Word writers, get it as a real
table, not a picture.

A [Sinew](https://github.com/BarPos/Sinew) plugin: a small program that `sinew` starts when a script uses it.
Installing it asks for confirmation, as every plugin does. It needs a Sinew with plugin contract 3.

## Use

```sh
sinew add tables
```

```sinew
use tables

unit zl = currency "PLN"
sales = read csv "sales.csv" as { total: zl dec(2) }

sales
  | tables.styled(title: "Paid revenue", subtitle: "January and February 2026")
  | tables.spanner("Totals", ["total", "orders"])
  | tables.label("region", "Region")
  | tables.format("share", "percent")
  | tables.footnote("Paid orders only.", "orders")
  | tables.source("CRM export")
  | tables.totals(["total", "orders"])
  | show
```

```text
Paid revenue
January and February 2026
──────────────────────────────────────────
                      Totals
               ────────────────────
Region  month        total  orders¹  share
──────────────────────────────────────────
North   Jan    1,250.50 zl       12    31%
North   Feb      980.00 zl        9    24%
South   Jan    2,210.25 zl       20    45%
South   Feb    1,875.00 zl       17    38%
East    Jan      640.00 zl        6    16%
──────────────────────────────────────────
Total          6,955.75 zl       64
──────────────────────────────────────────
¹ Paid orders only.
Source: CRM export
```

Every function takes a table, or a table already styled, as its first argument, so they chain with `|`.
Columns are named as text, such as `"total"`, or as a list, such as `["total", "orders"]`. A house style
is an ordinary function:

```sinew
fn house(t, title) = t | tables.styled(title: title) | tables.stripe() | tables.source("Finance team")
```

## Styling functions

| Function | What it does |
| --- | --- |
| `styled(t, title?, subtitle?)` | a title and subtitle above the table |
| `footnote(t, text, column?)` | a note under the table; with a column, its header gets a mark (¹, ², …) |
| `source(t, text)` | a source line under the notes |
| `label(t, column, text)` | the header text of a column |
| `spanner(t, text, columns)` | a label over neighbouring columns |
| `hide(t, columns)` | leaves columns out |
| `move(t, columns, after?)` | moves columns after another, or to the front |
| `format(t, columns, style, places?, pattern?)` | how numbers or dates are written (see [Formats](#formats)) |
| `group_rows(t, column, subtotals?)` | a heading row per value of the column; `subtotals:` `"sum"`, `"mean"`, `"median"`, `"min"`, `"max"` or `"count"` |
| `totals(t, columns?, function?, label?)` | a row at the bottom: the sum (or another function) of the number columns, or of the ones given |
| `stripe(t)` | shades every other row |
| `color(t, columns, scale?)` | colours number cells by value: `"blue"` (the default), `"green"`, `"red"`, `"orange"`, `"purple"`, `"gray"`, or `"diverging"` (red below zero, blue above) |
| `highlight(t, column, above?, below?, equals?, background?, color?, bold?, row?)` | colours the cells that match; `row: true` colours the whole row |
| `bold(t, column, above?, below?, equals?, row?)` | bold text where cells match |
| `bar(t, columns, color?)` | a bar in each cell, as long as its share of the largest value |
| `spark(t, columns)` | a sparkline from a column of lists of numbers |
| `icons(t, columns, set?, above?, below?, reverse?, only?)` | an icon before each value: `"arrows"` (▲ ▶ ▼, the default), `"lights"` (● ◐ ○), `"signs"` (✓ ! ✗) or `"stars"` (★★★☆☆) |
| `align(t, columns, side)` | `"left"`, `"right"` or `"center"` |
| `width(t, columns, characters)` | a fixed width; longer text wraps |
| `wrap(t, columns)` | wraps long text (at 30 characters in the terminal) |
| `paginate(t, rows)` | repeats the header every so many rows; pages in interactive HTML |
| `rows(t)` | the plain table back |

Colours are names (`"red"`, `"blue"`, `"yellow"`, `"green"`, …) or codes such as `"#ffcc00"`.

## Data functions

These take a plain table and give a plain table back, so Sinew's verbs work on the result, and so do the
styling functions:

```sinew
sales
  | tables.crosstab(rows: "region", cols: "month", values: "total", margins: true)
  | tables.styled(title: "Revenue by region and month")
  | show
```

| Function | What it does |
| --- | --- |
| `rollup(t, by, sum?, mean?, median?, min?, max?, count?, cube?, label?)` | groups by the columns, with subtotals per level and a grand total; `cube: true` adds every combination |
| `crosstab(t, rows, cols, values?, function?, percent?, margins?)` | a column per value of `cols`: counts, or `values` added up (or another function); `percent:` `"row"`, `"col"` or `"all"` gives shares, `margins: true` adds totals |
| `fuzzy_join(a, b, on, right_on?, threshold?, by?, all?, left?)` | joins rows whose texts are nearly the same, with a `score` column |
| `dedupe(t, on?, threshold?, by?, keep?, mark?)` | keeps one of the rows that are nearly the same, with `matches` and `score` columns; `mark: true` keeps them all and says which are duplicates |
| `asof_join(a, b, on, right_on?, by?, direction?, within?)` | joins each row to the one at the nearest earlier date or number |
| `transpose(t, names?, into?)` | turns rows into columns |
| `split_rows(t, column, separator?)` | one row per piece of a text such as `"red, blue"`, or per item of a list |

## Formats

| Style | Example | Places by default |
| --- | --- | --- |
| `"number"` | `1,250.5` | as the value has them (the column's `dec(n)` when it has one) |
| `"plain"` | `1250.5` | as the value has them |
| `"currency"` | `1,250.50 zl`, `$1,250.50` | 2 |
| `"percent"` | `31%` (from 0.31) | 0 |
| `"compact"` | `1.3K zl`, `4.2M` | 1 |
| `"scientific"` | `1.25e+03` | up to 2 |
| `"date"` | `pattern: "d MMM yyyy"` gives `5 Jan 2026` | |

Number columns show their unit (`zl`, `$`, `€`, `£`, `¥` go before the number), and their places from
`dec(n)`, without a `format`.

## Where it shows

| Where | What you get |
| --- | --- |
| `show` | a table with rules above and below the header and the body; colours and bars where the terminal shows colours (not when `NO_COLOR` is set) |
| `save "x.html"` | a page with the table and its own small style sheet |
| `save "x.html" with { interactive: true }` | the same, with sorting (click a header), search and paging; the script is only included then |
| `save "x.md"` | a plain Markdown table; spanners and colours are left out |
| reports | the table, in HTML and Markdown reports |
| document plugins | a rich table with spanners, cell colours, bold, number formats, notes and source |

## Building

The plugin is a C# program built with Native AOT, one build per platform, into `bin/<platform>/`. The
plugins workflow of this repository builds all six platforms and packs the archive; to build one platform
by hand:

```sh
../../scripts/build_plugin.sh tables linux-x64
sinew test
```
