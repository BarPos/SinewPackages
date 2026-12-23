using BarPos.Sinew.Sdk;

namespace SinewPlugins.Charts;

/// <summary>
/// More chart marks. Each one works out its statistics or layout here and hands Sinew ordinary layers, which
/// Sinew draws with its own scales, colours, themes and small multiples: <c>chart(t, x: region, y: sales) + charts.box()</c>.
/// </summary>
public sealed class Plugin : ISinewPlugin
{
    public string Name => "charts";

    public void Register(IPluginRegistry registry)
    {
        registry.AddMark(new BoxMark());
        registry.AddMark(new ViolinMark());
        registry.AddMark(new DensityMark());
        registry.AddMark(new SmoothMark());
        registry.AddMark(new BandMark());
        registry.AddMark(new CandlesMark(bars: false));
        registry.AddMark(new CandlesMark(bars: true));
        registry.AddMark(new WaterfallMark());
        registry.AddMark(new LollipopMark());
        registry.AddMark(new DumbbellMark());
        registry.AddMark(new BulletMark());
        registry.AddMark(new GanttMark());
        registry.AddMark(new CalendarMark());
        registry.AddMark(new TreemapMark());
        registry.AddMark(new SunburstMark());
        registry.AddMark(new SankeyMark());
        registry.AddMark(new FunnelMark());
        registry.AddMark(new RadarMark());
        registry.AddMark(new MapMark());
        ChartFunctions.Register(registry);
        Interactive.Register(registry);

        // show t as treemap, and the like: the table's columns are picked for the mark's channels, left to right
        registry.AddShow(new ShowName("treemap", "nested rectangles sized by a number") { Mark = "treemap", Channels = ["color:category?", "label:category", "size:number"] });
        registry.AddShow(new ShowName("sunburst", "rings of slices sized by a number") { Mark = "sunburst", Channels = ["color:category?", "label:category", "size:number"] });
        registry.AddShow(new ShowName("sankey", "flows from sources to targets") { Mark = "sankey", Channels = ["source:category", "target:category", "size:number"] });
        registry.AddShow(new ShowName("funnel", "stages narrowing with their number") { Mark = "funnel", Channels = ["x:category", "y:number"] });
        registry.AddShow(new ShowName("radar", "one spoke per category, one outline per colour") { Mark = "radar", Channels = ["x:category", "y:number", "color:category?"] });
        registry.AddShow(new ShowName("calendar", "one square per day, shaded by a number") { Mark = "calendar", Channels = ["x:date", "color:number"] });
        registry.AddShow(new ShowName("gantt", "tasks as bars from start to end") { Mark = "gantt", Channels = ["y:category", "x:date", "x2:date", "color:category?"] });
        registry.AddShow(new ShowName("box", "box plots of a number by category") { Mark = "box", Channels = ["x:category", "y:number"] });
        registry.AddShow(new ShowName("violin", "the shape of a number by category") { Mark = "violin", Channels = ["x:category", "y:number"] });
        registry.AddShow(new ShowName("waterfall", "how a total builds up from changes") { Mark = "waterfall", Channels = ["x:category", "y:number"] });
    }
}
