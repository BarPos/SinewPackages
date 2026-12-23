using System.Text;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Charts;

/// <summary>
/// <c>charts.interactive(c)</c>: the chart as a web page piece with tooltips, zoom and pan, and play controls when
/// it is animated. Saved as .html it carries its own small script; saved as .svg it is the plain chart.
/// </summary>
public static class Interactive
{
    public const string Kind = "interactive_chart";

    public static void Register(IPluginRegistry registry)
    {
        registry.AddFunction(new PluginFunction("interactive", ["chart", "zoom?", "tooltips?"], Make));
        registry.AddPresenter(new Presenter());
    }

    private static object? Make(IReadOnlyList<object?> arguments)
    {
        var chart = arguments.Count > 0 ? arguments[0] as SinewChart : null;
        if (chart is null)
        {
            throw new SinewPluginException("interactive needs a chart, such as chart(t, x: month, y: sales) + line() | charts.interactive()");
        }

        bool Flag(int index, string name) => (arguments.Count > index ? arguments[index] : null) switch
        {
            null => true,
            bool b => b,
            _ => throw new SinewPluginException($"{name} must be true or false"),
        };

        var data = new Dictionary<string, object?>
        {
            ["svg"] = Encoding.UTF8.GetString(chart.Picture.Data),
            ["width"] = (decimal)chart.Width,
            ["height"] = (decimal)chart.Height,
            ["title"] = chart.Title,
            ["zoom"] = Flag(1, "zoom"),
            ["tooltips"] = Flag(2, "tooltips"),
        };
        return new SinewObject(Kind, data);
    }

    private sealed class Presenter : IPresenter
    {
        public string Kind => Interactive.Kind;

        public IReadOnlyList<string> Formats => ["html", "svg", "terminal", "markdown"];

        public object? Present(SinewObject value, string format, IReadOnlyDictionary<string, object?> options)
        {
            var data = value.Data as IReadOnlyDictionary<string, object?> ?? throw new SinewPluginException("this interactive chart has lost its picture");
            string svg = data.GetValueOrDefault("svg") as string ?? "";
            double width = Values.ToDouble(data.GetValueOrDefault("width")) ?? 640;
            double height = Values.ToDouble(data.GetValueOrDefault("height")) ?? 400;
            string title = data.GetValueOrDefault("title") as string ?? "chart";
            return format switch
            {
                "svg" => SinewPicture.FromSvg(svg, width, height, title),
                "terminal" => $"interactive chart: {title} ({width:0} × {height:0}); save it as .html to use it",
                _ => Html(svg, data.GetValueOrDefault("zoom") is not false, data.GetValueOrDefault("tooltips") is not false),
            };
        }
    }

    /// <summary>The chart's SVG in a block with a small script of its own; nothing is fetched from elsewhere.</summary>
    public static string Html(string svg, bool zoom, bool tooltips)
    {
        int start = svg.IndexOf("<svg", StringComparison.Ordinal);
        string inline = start >= 0 ? svg[start..] : svg;
        bool animated = inline.Contains("<animate", StringComparison.Ordinal);
        var sb = new StringBuilder();
        sb.Append("<div class=\"sinew-interactive\" data-zoom=\"").Append(zoom ? "1" : "0").Append("\" data-tooltips=\"").Append(tooltips ? "1" : "0").Append("\" style=\"position:relative;display:inline-block;max-width:100%\">\n");
        sb.Append(inline.TrimEnd()).Append('\n');
        sb.Append("<div class=\"sinew-tools\" style=\"display:flex;gap:6px;align-items:center;font:12px system-ui,sans-serif;margin-top:4px\">");
        if (animated)
        {
            sb.Append("<button type=\"button\" data-act=\"play\">Pause</button><input type=\"range\" data-act=\"seek\" min=\"0\" max=\"1000\" value=\"0\" style=\"flex:1\">");
        }

        if (zoom)
        {
            sb.Append("<button type=\"button\" data-act=\"reset\">Reset zoom</button>");
        }

        sb.Append("<button type=\"button\" data-act=\"save\">Save SVG</button></div>\n");
        sb.Append("<script>\n").Append(Script).Append("</script>\n</div>\n");
        return sb.ToString();
    }

    // The script finds the block it sits in, so a page can hold several charts.
    private const string Script = """
(function () {
  var box = document.currentScript.parentElement;
  var svg = box.querySelector('svg');
  if (!svg) return;
  var w = svg.viewBox.baseVal.width, h = svg.viewBox.baseVal.height;
  svg.style.maxWidth = '100%'; svg.style.height = 'auto';
  var view = { x: 0, y: 0, w: w, h: h };
  function apply() { svg.setAttribute('viewBox', view.x + ' ' + view.y + ' ' + view.w + ' ' + view.h); }
  function point(e) { var r = svg.getBoundingClientRect(); return { x: view.x + (e.clientX - r.left) / r.width * view.w, y: view.y + (e.clientY - r.top) / r.height * view.h }; }

  if (box.dataset.tooltips === '1') {
    var tip = document.createElement('div');
    tip.style.cssText = 'position:absolute;pointer-events:none;background:rgba(20,20,20,.9);color:#fff;font:12px system-ui,sans-serif;padding:4px 7px;border-radius:4px;white-space:pre;display:none;z-index:1';
    box.appendChild(tip);
    svg.querySelectorAll('title').forEach(function (t) {
      var el = t.parentElement;
      if (el === svg) return;
      el.dataset.tip = t.textContent; t.remove();
      el.addEventListener('mouseenter', function () { tip.textContent = el.dataset.tip; tip.style.display = 'block'; el.style.opacity = '0.75'; });
      el.addEventListener('mouseleave', function () { tip.style.display = 'none'; el.style.opacity = ''; });
    });
    box.addEventListener('mousemove', function (e) { var r = box.getBoundingClientRect(); tip.style.left = (e.clientX - r.left + 12) + 'px'; tip.style.top = (e.clientY - r.top + 12) + 'px'; });
  }

  if (box.dataset.zoom === '1') {
    svg.addEventListener('wheel', function (e) {
      e.preventDefault();
      var p = point(e), k = e.deltaY < 0 ? 0.85 : 1 / 0.85;
      var nw = Math.min(w, view.w * k), nh = Math.min(h, view.h * k);
      view.x = Math.max(0, Math.min(w - nw, p.x - (p.x - view.x) * nw / view.w));
      view.y = Math.max(0, Math.min(h - nh, p.y - (p.y - view.y) * nh / view.h));
      view.w = nw; view.h = nh; apply();
    }, { passive: false });
    var drag = null;
    svg.addEventListener('mousedown', function (e) { drag = { x: e.clientX, y: e.clientY, vx: view.x, vy: view.y }; });
    window.addEventListener('mouseup', function () { drag = null; });
    window.addEventListener('mousemove', function (e) {
      if (!drag) return;
      var r = svg.getBoundingClientRect();
      view.x = Math.max(0, Math.min(w - view.w, drag.vx - (e.clientX - drag.x) / r.width * view.w));
      view.y = Math.max(0, Math.min(h - view.h, drag.vy - (e.clientY - drag.y) / r.height * view.h));
      apply();
    });
    svg.addEventListener('dblclick', function () { view = { x: 0, y: 0, w: w, h: h }; apply(); });
  }

  box.querySelectorAll('button, input').forEach(function (b) {
    var act = b.dataset.act;
    if (act === 'reset') b.onclick = function () { view = { x: 0, y: 0, w: w, h: h }; apply(); };
    if (act === 'save') b.onclick = function () {
      var a = document.createElement('a');
      a.href = URL.createObjectURL(new Blob([new XMLSerializer().serializeToString(svg)], { type: 'image/svg+xml' }));
      a.download = 'chart.svg'; a.click();
    };
    if (act === 'play') b.onclick = function () {
      if (svg.animationsPaused()) { svg.unpauseAnimations(); b.textContent = 'Pause'; } else { svg.pauseAnimations(); b.textContent = 'Play'; }
    };
    if (act === 'seek') {
      var anim = svg.querySelector('animate');
      var dur = anim ? parseFloat(anim.getAttribute('dur')) : 0;
      b.oninput = function () { svg.pauseAnimations(); svg.setCurrentTime(b.value / 1000 * dur); var p = box.querySelector('[data-act=play]'); if (p) p.textContent = 'Play'; };
      setInterval(function () { if (!svg.animationsPaused() && dur) b.value = (svg.getCurrentTime() % dur) / dur * 1000; }, 100);
    }
  });
})();

""";
}
