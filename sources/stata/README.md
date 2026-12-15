# stata

Read Stata `.dta` data files with `read dta`, value labels included.

A [Sinew](https://github.com/BarPos/Sinew) plugin: a small program that `sinew` starts when a script uses it.
Installing it asks for confirmation, as every plugin does.

## Use

```sh
sinew add stata
```

```sinew
use stata
survey = read dta "survey.dta"                                  # labelled values as their labels
codes = read dta "survey.dta" with { labels: false }            # the numbers behind them
print(stata.labels("survey.dta"))                               # variable labels: {age: "Age in years"}
```

Formats 113 to 119 are read (Stata 8 to Stata 18), including `strL` long strings. byte, int and long
variables are exact numbers, float and double variables are floats, `%td` variables are dates and `%tc`
variables date-times. Stata's missing values (`.` and `.a` to `.z`) are missing. Text in files from Stata
13 and before is read as Windows-1252 unless `with { encoding: "…" }` says otherwise.

## Building

The plugin is a C# program built with Native AOT, one build per platform, into `bin/<platform>/`. The
plugins workflow of this repository builds all six platforms and packs the archive; to build one platform
by hand:

```sh
../../scripts/build_plugin.sh stata linux-x64
sinew test
```
