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
    }
}
