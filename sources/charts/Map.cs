using System.Globalization;
using System.Text.Json.Nodes;
using BarPos.Sinew.Sdk;

namespace SinewPlugins.Charts;

/// <summary>
/// <c>charts.map(geo: "regions.geojson")</c>: a choropleth, each region of a GeoJSON file shaded by its row's colour:
/// <c>chart(t, region: county, color: people) + charts.map(geo: "counties.geojson", key: "name")</c>.
/// Regions without a row are drawn grey.
/// </summary>
public sealed class MapMark : PanelMark
{
    public override string Name => "map";

    public override IReadOnlyList<string> Channels => ["region", "color?"];

    protected override string[] Options => ["geo", "key", "labels", "aspect"];

    private static readonly Dictionary<string, List<Feature>> Cache = new(StringComparer.Ordinal);

    private sealed record Feature(string Key, List<List<(double Lon, double Lat)>> Rings);

    protected override IReadOnlyList<MarkLayer> Draw(Input input, IReadOnlyDictionary<string, object?> options)
    {
        string path = options.GetValueOrDefault("geo") as string
            ?? throw new SinewPluginException("map() needs geo:, the path of a GeoJSON file with the regions, such as geo: \"regions.geojson\"");
        string key = options.GetValueOrDefault("key") as string ?? "name";
        bool showLabels = Flag(options, "labels", false);
        double aspect = Number(options, "aspect", 1.6, 0.2, 5);
        var features = Load(path, key);

        // an equirectangular projection, squeezed by the cosine of the middle latitude, fitted to the panel
        var points = features.SelectMany(f => f.Rings).SelectMany(r => r).ToList();
        if (points.Count == 0)
        {
            throw new SinewPluginException($"{path} has no polygons");
        }

        double minLon = points.Min(p => p.Lon), maxLon = points.Max(p => p.Lon);
        double minLat = points.Min(p => p.Lat), maxLat = points.Max(p => p.Lat);
        double squeeze = Math.Cos((minLat + maxLat) / 2 * Math.PI / 180);
        double width = Math.Max(1e-9, (maxLon - minLon) * squeeze), height = Math.Max(1e-9, maxLat - minLat);
        double scale = Math.Min(aspect / width, 1 / height);
        double offsetX = (aspect - (width * scale)) / 2, offsetY = (1 - (height * scale)) / 2;
        (double X, double Y) Project((double Lon, double Lat) p)
            => (((p.Lon - minLon) * squeeze * scale + offsetX) / aspect, (p.Lat - minLat) * scale + offsetY);

        var rowsByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int r = 0; r < input.Count; r++)
        {
            rowsByKey.TryAdd(Text(input.Get(r, "region")), r);
        }

        var unknown = rowsByKey.Keys.Where(k => !features.Any(f => string.Equals(f.Key, k, StringComparison.OrdinalIgnoreCase))).ToList();
        if (unknown.Count == rowsByKey.Count && unknown.Count > 0)
        {
            throw new SinewPluginException($"no region of {path} has a '{key}' like the table's, such as '{unknown[0]}'; its regions are {string.Join(", ", features.Take(5).Select(f => f.Key))}…; set key: to the property that matches");
        }

        var colored = new Output().Number("x").Number("y").Text("group").Like("region", input.Column("region"));
        if (input.Has("color"))
        {
            colored.Like("color", input.Column("color"));
        }

        var blank = new Output().Number("x").Number("y").Text("group").Text("region");
        var labels = new Output().Number("x").Number("y").Text("label");
        int id = 0;
        foreach (var feature in features)
        {
            bool has = rowsByKey.TryGetValue(feature.Key, out int row);
            foreach (var ring in feature.Rings)
            {
                string g = (id++).ToString(CultureInfo.InvariantCulture);
                foreach (var point in ring)
                {
                    var (x, y) = Project(point);
                    if (has)
                    {
                        object?[] cells = [D(x), D(y), g, input.Get(row, "region")];
                        colored.Row(input.Has("color") ? [.. cells, input.Get(row, "color")] : cells);
                    }
                    else
                    {
                        blank.Row(D(x), D(y), g, feature.Key);
                    }
                }
            }

            if (showLabels && feature.Rings.OrderByDescending(r => Math.Abs(Area(r))).FirstOrDefault() is { } largest)
            {
                var (x, y) = Project((largest.Average(p => p.Lon), largest.Average(p => p.Lat)));
                labels.Row(D(x), D(y), feature.Key);
            }
        }

        var layers = new List<MarkLayer>();
        if (blank.Count > 0)
        {
            layers.Add(PanelLayer("shape", blank, new() { ["x"] = "x", ["y"] = "y", ["group"] = "group" }, new() { ["color"] = "#dddddd", ["opacity"] = 1m }));
        }

        var encodings = new Dictionary<string, string> { ["x"] = "x", ["y"] = "y", ["group"] = "group" };
        if (input.Has("color"))
        {
            encodings["color"] = "color";
        }

        if (colored.Count > 0)
        {
            layers.Add(PanelLayer("shape", colored, encodings, new() { ["opacity"] = 0.9m }));
        }

        if (labels.Count > 0)
        {
            layers.Add(PanelLayer("text", labels, new() { ["x"] = "x", ["y"] = "y", ["label"] = "label" }));
        }

        return layers;
    }

    private static double Area(List<(double Lon, double Lat)> ring)
    {
        double sum = 0;
        for (int i = 0; i < ring.Count; i++)
        {
            var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
            sum += (a.Lon * b.Lat) - (b.Lon * a.Lat);
        }

        return sum / 2;
    }

    private static List<Feature> Load(string path, string key)
    {
        string cacheKey = Path.GetFullPath(path) + "\u001f" + key;
        if (Cache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SinewPluginException($"cannot read {path}: {ex.Message}");
        }
        catch (System.Text.Json.JsonException ex)
        {
            throw new SinewPluginException($"{path} is not GeoJSON: {ex.Message}");
        }

        var features = new List<Feature>();
        var items = (string?)root?["type"] == "FeatureCollection" ? root!["features"] as JsonArray ?? [] : new JsonArray(root?.DeepClone());
        int index = 0;
        foreach (var item in items)
        {
            index++;
            var properties = item?["properties"] as JsonObject;
            string name = properties?[key] switch
            {
                null => properties is not null && properties.Count > 0 && index == 1 && !properties.ContainsKey(key)
                    ? throw new SinewPluginException($"the regions in {path} have no property '{key}'; they have {string.Join(", ", properties.Select(p => p.Key))}; set key: to one of them")
                    : index.ToString(CultureInfo.InvariantCulture),
                JsonValue value => value.ToString(),
                var other => other.ToJsonString(),
            };
            var geometry = item?["geometry"];
            var rings = new List<List<(double, double)>>();
            switch ((string?)geometry?["type"])
            {
                case "Polygon":
                    AddPolygon(rings, geometry!["coordinates"] as JsonArray);
                    break;
                case "MultiPolygon":
                    foreach (var polygon in geometry!["coordinates"] as JsonArray ?? [])
                    {
                        AddPolygon(rings, polygon as JsonArray);
                    }

                    break;
            }

            if (rings.Count > 0)
            {
                features.Add(new Feature(name, rings));
            }
        }

        Cache[cacheKey] = features;
        return features;
    }

    /// <summary>The outer ring of a polygon; holes are left out.</summary>
    private static void AddPolygon(List<List<(double, double)>> rings, JsonArray? polygon)
    {
        if (polygon is not { Count: > 0 } || polygon[0] is not JsonArray outer)
        {
            return;
        }

        var ring = new List<(double, double)>();
        foreach (var point in outer)
        {
            if (point is JsonArray { Count: >= 2 } p)
            {
                ring.Add(((double)p[0]!, (double)p[1]!));
            }
        }

        if (ring.Count >= 3)
        {
            rings.Add(ring);
        }
    }
}
