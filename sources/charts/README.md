# charts

More chart marks for Sinew: box plots, violins, densities, smoothed trends with confidence bands, shaded
bands, candlesticks and OHLC bars, waterfalls, lollipops and dumbbells.

A [Sinew](https://github.com/BarPos/Sinew) plugin: a small program that `sinew` starts when a script uses it.
Installing it asks for confirmation, as every plugin does. It needs a Sinew with plugin contract 3.

The plugin works out the statistics; Sinew draws the result with its own scales, colours, light and dark
themes and small multiples, so these charts look like the built-in ones and save as SVG, PNG and HTML and
show in the terminal.

## Use

```sh
sinew add charts
```

```sinew
use charts

scores = read csv "scores.csv"
chart(scores, x: team, y: score) + charts.box() | title "Scores by team"
chart(scores, x: team, y: score) + charts.violin() + charts.box(width: 0.15, outliers: false)
chart(scores, x: month, y: score) + points() + charts.smooth(method: "loess")
chart(prices, x: day, open: open, high: high, low: low, close: close) + charts.candles()
```

Marks add to a chart with `+`, as `line()` and `points()` do. Channels such as `x:` can be given in
`chart(…)` or in the mark; `color:` splits a mark by a column, and `facet by` works as for any chart.

## Marks

| Mark | Channels | Draws | Options |
| --- | --- | --- | --- |
| `box()` | x (categories), y, color | quartiles as a box, the median as a line, whiskers to the furthest values within 1.5 box heights, and outliers | `whisker: 1.5`, `outliers: true`, `width: 0.7` |
| `violin()` | x (categories), y, color | each category's values as a mirrored density, with the median | `adjust: 1` (smoothing), `width: 0.8`, `median: true` |
| `density()` | x, color | a smooth curve of how values spread | `adjust: 1`, `fill: false` |
| `smooth()` | x, y, color | a fitted trend with its 95% confidence band | `method: "linear"` or `"loess"`, `span: 0.75` (loess), `band: true` |
| `band()` | x, ymin, ymax, color | a shaded range, such as a forecast interval | `opacity: 0.25` |
| `candles()` | x, open, high, low, close | candlesticks: green when the close is above the open, red below | `up:`, `down:` (colours), `width: 0.7` |
| `ohlc()` | x, open, high, low, close | OHLC bars: a tick left at the open and right at the close | `up:`, `down:`, `width: 0.7` |
| `waterfall()` | x (categories), y (changes) | how a total builds up from changes, with a total bar | `total: true` (or its label), `start: 0`, `up:`, `down:` |
| `lollipop()` | x, y, color | a stem from zero to each value with a dot; horizontal when y holds the categories | |
| `dumbbell()` | x, x2, y (categories) | two values per category joined by a line, such as before and after | `from:`, `to:` (colours) |

Densities use a Gaussian kernel with Silverman's bandwidth (times `adjust`). The linear fit is least
squares with a t-based 95% band of the mean; loess is a local linear fit with tricube weights over the
nearest `span` of the points, with an approximate band.

## Building

The plugin is a C# program built with Native AOT, one build per platform, into `bin/<platform>/`. The
plugins workflow of this repository builds all six platforms and packs the archive; to build one platform
by hand:

```sh
../../scripts/build_plugin.sh charts linux-x64
sinew test
```
