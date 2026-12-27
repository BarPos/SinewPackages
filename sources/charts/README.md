# charts

More charts for Sinew: box plots, violins, densities and ridgelines, smoothed trends with confidence bands,
shaded bands, candlesticks and OHLC bars, waterfalls, lollipops, dumbbells, bullet charts, gantt charts,
calendars, treemaps, sunbursts, sankey flows, funnels, radar charts and maps. Functions annotate, highlight,
restyle and animate charts, and make them interactive in web pages.

A [Sinew](https://github.com/BarPos/Sinew) plugin: a small program that `sinew` starts when a script uses it.
Installing it asks for confirmation, as every plugin does. It needs a Sinew with plugin contract 4.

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
| `density()` | x, y (categories), color | a smooth curve of how values spread; with y, one ridge per category (ridgelines) | `adjust: 1`, `fill: false`, `ridge: false`, `overlap: 1.5` |
| `smooth()` | x, y, color | a fitted trend with its 95% confidence band | `method: "linear"` or `"loess"`, `span: 0.75` (loess), `band: true` |
| `band()` | x, ymin, ymax, color | a shaded range, such as a forecast interval | `opacity: 0.25` |
| `candles()` | x, open, high, low, close | candlesticks: green when the close is above the open, red below | `up:`, `down:` (colours), `width: 0.7` |
| `ohlc()` | x, open, high, low, close | OHLC bars: a tick left at the open and right at the close | `up:`, `down:`, `width: 0.7` |
| `waterfall()` | x (categories), y (changes) | how a total builds up from changes, with a total bar | `total: true` (or its label), `start: 0`, `up:`, `down:` |
| `lollipop()` | x, y, color | a stem from zero to each value with a dot; horizontal when y holds the categories | |
| `dumbbell()` | x, x2, y (categories) | two values per category joined by a line, such as before and after | `from:`, `to:` (colours) |
| `bullet()` | x, y (categories), target | a value as a thin bar over shaded ranges, with a tick at its target | `ranges: [50, 75, 100]` (each row gets 60%, 85% and 110% of its value or target when left out), `color:` |
| `gantt()` | x (start), x2 (end), y (tasks), color | tasks as bars from start to end | `height: 0.6` |
| `calendar()` | x (dates), color (a number) | one square per day, weeks across and weekdays down | `start: "monday"` or `"sunday"` |
| `treemap()` | label, size, color | nested rectangles sized by a number; the colours are the outer level | `aspect: 1.6`, `gap: 0.004` |
| `sunburst()` | label, size, color | rings of slices: the colours inside, the labels outside | `hole: 0.25` |
| `sankey()` | source, target, size | flows between nodes, as bands as wide as the amount | `gap: 0.04`, `node: 0.02` |
| `funnel()` | x (stages), y | stages as centred bars narrowing with their number, with each one's share of the first | `percent: true` |
| `radar()` | x (spokes), y, color | one spoke per category, one outline per colour | `max:`, `rings: 4`, `fill: true` |
| `map()` | region, color | a choropleth: each region of a GeoJSON file shaded by its row; regions without a row are grey | `geo:` (the file, required), `key: "name"` (the property that matches region), `labels: false`, `aspect: 1.6` |

Treemaps, sunbursts, sankeys, funnels, radar charts and maps draw without axes. A map's `geo:` path is
relative to the folder `sinew` runs in. Holes in polygons are not drawn.

## Functions

Chart functions come after a chart with `|`:

```sinew
trend = chart(scores, x: month, y: score, color: team) + line()
trend | charts.annotate(3, 90, "new coach")
trend | charts.highlight("North") | charts.theme("minimal") | charts.legend("bottom")
trend | charts.axis("y", format: "percent")
chart(sales, x: region, y: amount) + bars() | charts.animate("year") | save "sales.svg"
trend | charts.interactive() | save "trend.html"
```

| Function | Does |
| --- | --- |
| `annotate(x, y, text)` | a note at a point, with a dot under it |
| `highlight(values)` | keeps the rows whose x, y, colour or label is one of the values (one value or a list), and greys the rest |
| `palette(colors, ramp:)` | the series colours: a palette's name (`okabe-ito`, `bright`, `muted`, `pastel`, `gray`) or a list of colours; `ramp:` sets the colours of number scales (`viridis`, `blues`, `greens`, `heat`, `diverging`, or a list) |
| `theme(name)` | `minimal` (no gridlines), `paper`, `night`, `contrast` or `print` |
| `legend(position)` | `"top"`, `"bottom"` or `"none"` |
| `axis(axis, format:, prefix:, suffix:, places:)` | how `"x"`, `"y"` or `"both"` axes read: `format` is `number`, `plain`, `percent`, `compact` or `currency` |
| `animate(by, seconds:)` | one frame per value of a column, on the same axes, each shown for `seconds` (1). SVG and HTML play the frames in a loop; PNG and the terminal show the last |
| `interactive(zoom:, tooltips:)` | the chart for web pages: tooltips on hover, zoom with the wheel, pan by dragging (double-click resets), and play controls when animated. It carries its own small script, only in pages that use it; saved as .svg it is the plain chart |

## Show names

`show t as <name>` draws a table with one of these, picking its columns left to right: `treemap` and
`sunburst` (an optional text column for the colours, a text column for the labels, a number), `sankey` (two
text columns and a number), `funnel` (a text column and a number), `radar` (a text column, a number and an
optional text column for the colours), `calendar` (a date and a number), `gantt` (a text column, two dates and
an optional text column), and `box`, `violin` and `waterfall` (a text column and a number).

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
