# spss

Read SPSS `.sav` and `.zsav` data files with `read sav`, value labels included.

A [Sinew](https://github.com/BarPos/Sinew) plugin: a small program that `sinew` starts when a script uses it.
Installing it asks for confirmation, as every plugin does.

## Use

```sh
sinew add spss
```

```sinew
use spss
survey = read sav "survey.sav"                                  # labelled values as their labels
codes = read sav "survey.sav" with { labels: false }            # the numbers behind them
print(spss.labels("survey.sav"))                                # variable labels
```

Uncompressed, row-compressed and zlib-compressed (`.zsav`) files are read. Numbers are exact numbers,
date formats (DATE, ADATE, EDATE, SDATE, …) become dates and DATETIME becomes date-times. System-missing
values and the user-missing values the file defines are missing. Long variable names and strings longer
than 255 bytes are kept whole. Text uses the encoding the file names; `with { encoding: "…" }` overrides it.

## Building

The plugin is a C# program built with Native AOT, one build per platform, into `bin/<platform>/`. The
plugins workflow of this repository builds all six platforms and packs the archive; to build one platform
by hand:

```sh
../../scripts/build_plugin.sh spss linux-x64
sinew test
```
