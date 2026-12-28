using System.Text.Json;
using SmartHousing.BusinessLogic.Models;
using SmartHousing.BusinessLogic.Services;
using SmartHousing.BusinessLogic.Structures;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowWebDev", policy =>
    {
        policy
            .WithOrigins("http://localhost:5173", "http://127.0.0.1:5173")
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

builder.Services.AddSingleton<LocationSearchService>();
builder.Services.AddSingleton<PathfinderService>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseCors("AllowWebDev");

string dataDir = ResolveDataDirectory(app.Environment.ContentRootPath, app.Logger);
var discoveredSchemes = DiscoverSchemes(dataDir, app.Logger);

app.Logger.LogInformation(
    "SmartHousing loaded {Count} scheme(s) from {DataDir}: {Schemes}",
    discoveredSchemes.Count,
    dataDir,
    string.Join(", ", discoveredSchemes.Select(s => $"{s.Id} ({s.GeoJsonFile})")));

app.MapGet("/api/schemes", () =>
{
    var schemes = DiscoverSchemes(dataDir, app.Logger);
    return Results.Ok(schemes.Select(s => new SchemeDto(s.Id, s.Name, s.GeoJsonFile)));
});

app.MapGet("/api/schemes/{schemeId}/geojson", (string schemeId) =>
{
    var scheme = ResolveScheme(schemeId, dataDir, app.Logger);
    if (scheme is null)
    {
        return Results.NotFound(new { error = $"Unknown scheme '{schemeId}'." });
    }

    var filePath = Path.Combine(dataDir, scheme.GeoJsonFile);
    if (!File.Exists(filePath))
    {
        return Results.NotFound(new { error = $"GeoJSON file not found for scheme '{schemeId}'." });
    }

    var json = File.ReadAllText(filePath);
    return Results.Text(json, "application/geo+json");
});

app.MapPost("/api/route", (
    RouteRequest request,
    LocationSearchService searchService,
    PathfinderService pathfinderService) =>
{
    var scheme = ResolveScheme(request.SchemeId, dataDir, app.Logger);
    var resolvedSchemeId = scheme?.Id ?? SlugifySchemeId(request.SchemeId);

    var originQuery = (request.Origin ?? string.Empty).Trim();
    var destinationQuery = (request.Destination ?? string.Empty).Trim();
    var stops = (request.Stops ?? Array.Empty<string>())
        .Select(s => (s ?? string.Empty).Trim())
        .Where(s => s.Length > 0)
        .ToArray();
    var blockedEdges = (request.BlockedEdges ?? Array.Empty<string>())
        .Select(e => (e ?? string.Empty).Trim())
        .Where(e => e.Length > 0)
        .ToArray();

    if (scheme is null || !File.Exists(Path.Combine(dataDir, scheme.GeoJsonFile)))
    {
        return Results.Ok(new RouteResponse(
            resolvedSchemeId,
            originQuery,
            destinationQuery,
            stops,
            request.EmergencyMode,
            blockedEdges,
            "SchemeNotFound",
            null,
            Array.Empty<string>(),
            Array.Empty<double[]>()));
    }

    var graph = BuildGraphFromGeoJson(Path.Combine(dataDir, scheme.GeoJsonFile), scheme.NumericId);

    // Apply requested road blocks unless emergency mode overrides them
    if (!request.EmergencyMode)
    {
        foreach (var edgeSpec in blockedEdges)
        {
            if (int.TryParse(edgeSpec, out int roadId))
            {
                graph.SetRoadBlockStatus(roadId, true);
            }
        }
    }

    var originNode = ResolveNode(graph, searchService, originQuery);
    var destinationNode = ResolveNode(graph, searchService, destinationQuery);

    if (originNode is null || destinationNode is null)
    {
        return Results.Ok(new RouteResponse(
            resolvedSchemeId,
            originQuery,
            destinationQuery,
            stops,
            request.EmergencyMode,
            blockedEdges,
            "LocationNotFound",
            null,
            Array.Empty<string>(),
            Array.Empty<double[]>()));
    }

    var stopNodes = new List<LocationNode>();
    foreach (var stopQuery in stops)
    {
        var stopNode = ResolveNode(graph, searchService, stopQuery);
        if (stopNode is null)
        {
            return Results.Ok(new RouteResponse(
                resolvedSchemeId,
                originQuery,
                destinationQuery,
                stops,
                request.EmergencyMode,
                blockedEdges,
                "LocationNotFound",
                null,
                Array.Empty<string>(),
                Array.Empty<double[]>()));
        }
        stopNodes.Add(stopNode);
    }

    bool useCongestionWeights = !request.EmergencyMode;

    List<int> pathNodeIds;
    double totalDistanceMeters;

    if (stopNodes.Count > 0)
    {
        var multi = graph.OptimizeMultiStopRoute(
            originNode.NodeId,
            stopNodes.Select(n => n.NodeId),
            destinationNode.NodeId,
            useCongestionWeights);

        if (!multi.IsFound || multi.PathNodeIds.Count == 0)
        {
            return Results.Ok(new RouteResponse(
                resolvedSchemeId,
                originQuery,
                destinationQuery,
                stops,
                request.EmergencyMode,
                blockedEdges,
                "PathNotFound",
                null,
                Array.Empty<string>(),
                Array.Empty<double[]>()));
        }

        pathNodeIds = multi.PathNodeIds;
        totalDistanceMeters = multi.TotalDistanceMeters;
    }
    else
    {
        var leg = graph.FindShortestPathAStar(
            originNode.NodeId,
            destinationNode.NodeId,
            useCongestionWeights);

        if (!leg.Found || leg.PathNodeIds.Count == 0)
        {
            return Results.Ok(new RouteResponse(
                resolvedSchemeId,
                originQuery,
                destinationQuery,
                stops,
                request.EmergencyMode,
                blockedEdges,
                "PathNotFound",
                null,
                Array.Empty<string>(),
                Array.Empty<double[]>()));
        }

        pathNodeIds = leg.PathNodeIds;
        totalDistanceMeters = leg.DistanceMeters;
    }

    var pathNodes = pathNodeIds.Select(id => id.ToString()).ToArray();
    var coordinates = pathNodeIds
        .Where(graph.Nodes.ContainsKey)
        .Select(id =>
        {
            var node = graph.Nodes[id];
            return new[] { node.X, node.Y };
        })
        .ToArray();

    return Results.Ok(new RouteResponse(
        resolvedSchemeId,
        originQuery,
        destinationQuery,
        stops,
        request.EmergencyMode,
        blockedEdges,
        "Ok",
        Math.Round(totalDistanceMeters, 2),
        pathNodes,
        coordinates));
});

app.Run();

static string ResolveDataDirectory(string contentRootPath, ILogger logger)
{
    var candidates = new[]
    {
        Path.GetFullPath(Path.Combine(contentRootPath, "..", "SmartHousing.ApplicationLayer", "Data")),
        Path.GetFullPath(Path.Combine(contentRootPath, "..", "SmartHousing.ApplicationLayer", "SmartHousing.ApplicationLayer", "Data")),
        Path.GetFullPath(Path.Combine(contentRootPath, "..", "Data")),
        Path.GetFullPath(Path.Combine(contentRootPath, "Data"))
    };

    string? bestCandidate = null;
    int bestCount = -1;

    foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
    {
        if (!Directory.Exists(candidate))
        {
            continue;
        }

        int count = Directory.EnumerateFiles(candidate, "*", SearchOption.TopDirectoryOnly)
    .Count(file =>
        file.EndsWith(".geojson", StringComparison.OrdinalIgnoreCase) ||
        file.EndsWith(".geojson (1)", StringComparison.OrdinalIgnoreCase));
        if (count > bestCount)
        {
            bestCount = count;
            bestCandidate = candidate;
        }
    }

    var selected = bestCandidate ?? candidates[0];
    logger.LogInformation(
        "SmartHousing Data directory: {DataDir} (Exists={Exists}, GeoJsonCount={Count})",
        selected,
        Directory.Exists(selected),
        Math.Max(bestCount, 0));

    return selected;
}

static List<SchemeInfo> DiscoverSchemes(string dataDir, ILogger logger)
{
    var schemes = new List<SchemeInfo>();

    if (Directory.Exists(dataDir))
    {
        var files = Directory.EnumerateFiles(dataDir, "*", SearchOption.TopDirectoryOnly)
    .Where(file =>
        file.EndsWith(".geojson", StringComparison.OrdinalIgnoreCase) ||
        file.EndsWith(".geojson (1)", StringComparison.OrdinalIgnoreCase))
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase);

        int numericId = 1;
        foreach (var file in files)
        {
            var fileName = Path.GetFileName(file);
            var (id, displayName) = MapSchemeMetadata(fileName);

            if (schemes.Any(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))
            {
                id = $"{id}-{numericId}";
            }

            schemes.Add(new SchemeInfo(id, displayName, fileName, numericId++));
        }
    }
    else
    {
        logger.LogWarning("SmartHousing Data directory does not exist: {DataDir}", dataDir);
    }

    if (schemes.Count == 0)
    {
        schemes.Add(new SchemeInfo("johar-town", "Johar Town", "johar_town.geojson", 1));
    }

    return schemes;
}

static SchemeInfo? ResolveScheme(string schemeId, string dataDir, ILogger logger)
{
    var schemes = DiscoverSchemes(dataDir, logger);
    var normalized = SlugifySchemeId(schemeId);

    return schemes.FirstOrDefault(s =>
               s.Id.Equals(schemeId, StringComparison.OrdinalIgnoreCase) ||
               s.Id.Equals(normalized, StringComparison.OrdinalIgnoreCase) ||
               Path.GetFileNameWithoutExtension(s.GeoJsonFile)
                   .Equals(schemeId, StringComparison.OrdinalIgnoreCase));
}

static (string Id, string Name) MapSchemeMetadata(string fileName)
{
    var baseName = Path.GetFileNameWithoutExtension(fileName);
    return fileName.ToLowerInvariant() switch
    {
        "johar_town.geojson" => ("johar-town", "Johar Town"),
        "export (5).geojson (1)" => ("valencia-town", "Valencia Town"),
        "export (2).geojson (1)" => ("wapda-town", "WAPDA Town"),
        "export (3).geojson" => ("lake-city", "Lake City"),
        "export (4).geojson" => ("bahria-town", "Bahria Town"),
        _ => (SlugifySchemeId(baseName), ToDisplayName(baseName))
    };
}

static string SlugifySchemeId(string value)
{
    var chars = value.ToLowerInvariant()
        .Select(c => char.IsLetterOrDigit(c) ? c : '-')
        .ToArray();
    var slug = new string(chars);
    while (slug.Contains("--", StringComparison.Ordinal))
    {
        slug = slug.Replace("--", "-", StringComparison.Ordinal);
    }
    return slug.Trim('-');
}

static string ToDisplayName(string rawName)
{
    var cleaned = rawName.Replace('_', ' ').Replace('-', ' ').Trim();
    if (string.IsNullOrWhiteSpace(cleaned))
    {
        return rawName;
    }

    var parts = cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    return string.Join(' ', parts.Select(p =>
        p.Length == 1 ? p.ToUpperInvariant() : char.ToUpperInvariant(p[0]) + p[1..]));
}

static WeightedGraph BuildGraphFromGeoJson(string filePath, int schemeId)
{
    var graph = new WeightedGraph();
    using var doc = JsonDocument.Parse(File.ReadAllText(filePath));
    var root = doc.RootElement;

    if (!root.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Array)
    {
        return graph;
    }

    var coordToNode = new Dictionary<string, LocationNode>(StringComparer.Ordinal);
    int nextNodeId = 1;
    int nextRoadId = 1;

    LocationNode GetOrAddNode(double lon, double lat, string? roadName)
    {
        var key = $"{Math.Round(lon, 6):F6},{Math.Round(lat, 6):F6}";
        if (!coordToNode.TryGetValue(key, out var node))
        {
            var id = nextNodeId++;
            var name = string.IsNullOrWhiteSpace(roadName) ? $"Node {id}" : roadName.Trim();
            var category = string.IsNullOrWhiteSpace(roadName) ? "Intersection" : "Road";
            node = new LocationNode(id, schemeId, name, category, lon, lat);
            coordToNode[key] = node;
            graph.AddVertex(node);
        }
        else if (!string.IsNullOrWhiteSpace(roadName) && node.Name.StartsWith("Node ", StringComparison.Ordinal))
        {
            node.Name = roadName.Trim();
            graph.LocationNameIndex[node.Name.Trim().ToLowerInvariant()] = node.NodeId;
        }
        return node;
    }

    foreach (var feature in features.EnumerateArray())
    {
        if (!feature.TryGetProperty("geometry", out var geometry) || geometry.ValueKind != JsonValueKind.Object)
        {
            continue;
        }

        string? roadName = null;
        if (feature.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object)
        {
            if (props.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
            {
                roadName = nameProp.GetString();
            }
        }

        var geomType = geometry.TryGetProperty("type", out var typeProp) ? typeProp.GetString() : null;
        if (!geometry.TryGetProperty("coordinates", out var coords) || coords.ValueKind != JsonValueKind.Array)
        {
            continue;
        }

        if (geomType == "LineString")
        {
            AddLineStringEdges(graph, coords, roadName, ref nextRoadId, GetOrAddNode);
        }
        else if (geomType == "MultiLineString")
        {
            foreach (var line in coords.EnumerateArray())
            {
                AddLineStringEdges(graph, line, roadName, ref nextRoadId, GetOrAddNode);
            }
        }
    }

    return graph;
}

static void AddLineStringEdges(
    WeightedGraph graph,
    JsonElement lineCoords,
    string? roadName,
    ref int nextRoadId,
    Func<double, double, string?, LocationNode> getOrAddNode)
{
    var points = new List<(double Lon, double Lat)>();
    foreach (var pt in lineCoords.EnumerateArray())
    {
        if (pt.ValueKind == JsonValueKind.Array && pt.GetArrayLength() >= 2)
        {
            points.Add((pt[0].GetDouble(), pt[1].GetDouble()));
        }
    }

    for (int i = 0; i < points.Count - 1; i++)
    {
        var a = getOrAddNode(points[i].Lon, points[i].Lat, roadName);
        var b = getOrAddNode(points[i + 1].Lon, points[i + 1].Lat, roadName);
        if (a.NodeId == b.NodeId) continue;

        double distMeters = a.GetRealWorldDistanceMetersTo(b);
        var edge = new RoadEdge(
            roadId: nextRoadId++,
            fromNodeId: a.NodeId,
            toNodeId: b.NodeId,
            roadName: roadName ?? string.Empty,
            distanceMeters: distMeters,
            speedLimitKmh: 40.0,
            isBlocked: false,
            isTwoWay: true);

        graph.AddEdge(edge);
    }
}

static LocationNode? ResolveNode(WeightedGraph graph, LocationSearchService searchService, string query)
{
    if (string.IsNullOrWhiteSpace(query))
    {
        return null;
    }

    if (int.TryParse(query, out int id) && graph.Nodes.TryGetValue(id, out var byId))
    {
        return byId;
    }

    var normalized = query.Trim().ToLowerInvariant();
    if (graph.LocationNameIndex.TryGetValue(normalized, out int indexedId) &&
        graph.Nodes.TryGetValue(indexedId, out var indexedNode))
    {
        return indexedNode;
    }

    var matched = searchService.FindLocation(graph, query);
    if (matched is not null)
    {
        return matched;
    }

    return graph.Nodes.Values.FirstOrDefault(n =>
        n.Name.Equals(query, StringComparison.OrdinalIgnoreCase) ||
        n.Name.Contains(query, StringComparison.OrdinalIgnoreCase));
}

record SchemeInfo(string Id, string Name, string GeoJsonFile, int NumericId);

record SchemeDto(string Id, string Name, string GeoJsonFile);

record RouteRequest(
    string SchemeId,
    string Origin,
    string Destination,
    string[]? Stops = null,
    bool EmergencyMode = false,
    string[]? BlockedEdges = null);

record RouteResponse(
    string SchemeId,
    string Origin,
    string Destination,
    string[] Stops,
    bool EmergencyMode,
    string[] BlockedEdges,
    string Status,
    double? DistanceMeters,
    string[] PathNodes,
    double[][] Coordinates);