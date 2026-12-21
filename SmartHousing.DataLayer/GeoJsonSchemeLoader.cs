
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SmartHousing.BusinessLogic.Models;
using SmartHousing.BusinessLogic.Structures;

namespace SmartHousing.DataLayer
{
    public static class GeoJsonSchemeLoader
    {
        public static WeightedGraph LoadFromGeoJson(
            string filePath,
            int schemeId = 3,
            string schemeName = "Johar Town")
        {
            var graph = new WeightedGraph();

            if (!File.Exists(filePath))
                return graph;

            string json = File.ReadAllText(filePath);

            using JsonDocument doc = JsonDocument.Parse(json);

            if (!doc.RootElement.TryGetProperty(
                "features", out JsonElement features))
                return graph;

            var nodes = new Dictionary<string, LocationNode>();

            var points = new List<(
                string Name,
                string Cat,
                double Lon,
                double Lat)>();

            int nodeId = schemeId * 10000 + 1;
            int roadId = schemeId * 10000 + 1;

            string[] blocks =
            {
                "Block A", "Block B", "Block C", "Block D",
                "Block E", "Block F", "Block G1", "Block G2",
                "Block H1", "Block H2", "Block J1", "Block J2"
            };

            // =====================================
            // 1. CREATE OR GET ROAD NODE
            // =====================================

            LocationNode GetNode(double lon, double lat)
            {
                string key =
                    $"{Math.Round(lon, 6)}_{Math.Round(lat, 6)}";

                if (nodes.TryGetValue(key, out var found))
                    return found;

                int num = nodeId % 10000;

                int idx = Math.Abs(
                    (int)Math.Round((lon * 1000) + (lat * 1000))
                ) % blocks.Length;

                string label = $"House {num}, {blocks[idx]}";

                var n = new LocationNode(
                    nodeId,
                    schemeId,
                    label,
                    "Residence",
                    lon,
                    lat
                );

                nodes[key] = n;

                graph.AddVertex(n);

                nodeId++;

                return n;
            }

            // =====================================
            // 2. PROCESS ROAD COORDINATES
            // =====================================

            void AddRoadCoordinates(
                JsonElement coordinates,
                string rName,
                double speed,
                bool oneWay)
            {
                var coords = coordinates
                    .EnumerateArray()
                    .ToList();

                for (int i = 0; i < coords.Count - 1; i++)
                {
                    double lon1 = coords[i][0].GetDouble();
                    double lat1 = coords[i][1].GetDouble();

                    double lon2 = coords[i + 1][0].GetDouble();
                    double lat2 = coords[i + 1][1].GetDouble();

                    var n1 = GetNode(lon1, lat1);
                    var n2 = GetNode(lon2, lat2);

                    if (n1.NodeId == n2.NodeId)
                        continue;

                    double dist = Math.Max(
                        5.0,
                        n1.GetRealWorldDistanceMetersTo(n2)
                    );

                    var edge = new RoadEdge(
                        roadId++,
                        n1.NodeId,
                        n2.NodeId,
                        rName,
                        dist,
                        speed,
                        false,
                        !oneWay
                    );

                    graph.AddEdge(edge);
                }
            }

            // =====================================
            // 3. READ GEOJSON FEATURES
            // =====================================

            foreach (JsonElement f in features.EnumerateArray())
            {
                if (!f.TryGetProperty(
                    "geometry", out JsonElement g))
                    continue;

                if (g.ValueKind != JsonValueKind.Object)
                    continue;

                string gType =
                    g.GetProperty("type").GetString() ?? "";

                JsonElement p =
                    f.TryGetProperty("properties", out var pr)
                    ? pr
                    : default;

                // =================================
                // LINESTRING + MULTILINESTRING
                // =================================

                if (gType == "LineString" ||
                    gType == "MultiLineString")
                {
                    string rName = GetProp(p, "name");

                    string hwy = GetProp(p, "highway");

                    if (string.IsNullOrWhiteSpace(rName))
                    {
                        rName =
                            $"{schemeName} {Cap(hwy)} Street";
                    }

                    bool oneWay = GetProp(p, "oneway")
                        .Equals(
                            "yes",
                            StringComparison.OrdinalIgnoreCase
                        );

                    double speed = hwy switch
                    {
                        "secondary" => 50,
                        "tertiary" => 40,
                        _ => 30
                    };

                    // LINESTRING

                    if (gType == "LineString")
                    {
                        AddRoadCoordinates(
                            g.GetProperty("coordinates"),
                            rName,
                            speed,
                            oneWay
                        );
                    }

                    // MULTILINESTRING

                    else
                    {
                        foreach (
                            var line in g.GetProperty("coordinates")
                                .EnumerateArray())
                        {
                            AddRoadCoordinates(
                                line,
                                rName,
                                speed,
                                oneWay
                            );
                        }
                    }
                }

                // =================================
                // POINT FEATURES
                // =================================

                else if (gType == "Point")
                {
                    string name = GetProp(p, "name");

                    if (string.IsNullOrWhiteSpace(name))
                        continue;

                    string amen = GetProp(p, "amenity");
                    string leis = GetProp(p, "leisure");
                    string tour = GetProp(p, "tourism");

                    string cat =
                        (!string.IsNullOrEmpty(amen) ||
                         !string.IsNullOrEmpty(leis) ||
                         !string.IsNullOrEmpty(tour))
                        ? "Facility"
                        : "Intersection";

                    var c = g.GetProperty("coordinates");

                    points.Add((
                        name,
                        cat,
                        c[0].GetDouble(),
                        c[1].GetDouble()
                    ));
                }
            }

            // =====================================
            // 4. JOHAR TOWN LANDMARKS
            // =====================================

            if (schemeName.Equals(
                "Johar Town",
                StringComparison.OrdinalIgnoreCase))
            {
                var landmarks = new List<(
                    string Name, string Cat, double Lon, double Lat)>
                {
                    ("Doctors Hospital & Medical Center", "Facility", 74.2839, 31.4811),
                    ("Jinnah Hospital Lahore", "Facility", 74.2966, 31.4847),
                    ("Mughal Eye Hospital Johar Town", "Facility", 74.2738, 31.4748),
                    ("Hotel Tulip Inn Johar Town", "Facility", 74.2801, 31.4754),
                    ("Hotel Medallion", "Facility", 74.2676, 31.4718),
                    ("Hotel Days INN Lahore", "Facility", 74.2698, 31.4682),
                    ("Hotel Golden Tree", "Facility", 74.2807, 31.4683),
                    ("Hotel Crown Lahore", "Facility", 74.2778, 31.4622),
                    ("THH Hostel & Hotel Johar Town", "Facility", 74.2815, 31.4646),
                    ("Khan Shinwari Hujra", "Facility", 74.2943, 31.4730),
                    ("Johnny & Jugnu Johar Town", "Facility", 74.2921, 31.4699),
                    ("University of Central Punjab (UCP)", "Facility", 74.2683, 31.4469),
                    ("University of Education", "Facility", 74.2974, 31.4623),
                    ("Jamia Masjid Khokhar Chowk", "Facility", 74.2749, 31.4739),
                    ("Jamia Masjid Block G1", "Facility", 74.2762, 31.4712),
                    ("Emporium Mall Johar Town", "Facility", 74.2658, 31.4673),
                    ("Allah Hoo Chowk", "Intersection", 74.2858, 31.4706),
                    ("Shadiwal Chowk", "Intersection", 74.2775, 31.4785)
                };

                points.AddRange(landmarks);
            }

            // =====================================
            // 5. LAKE CITY LANDMARKS
            // =====================================

            else if (schemeName.Contains(
                "Lake City",
                StringComparison.OrdinalIgnoreCase))
            {
                var landmarks = new List<(
                    string Name, string Cat, double Lon, double Lat)>
                {
                    ("Lake City Golf & Country Club", "Facility", 74.2535, 31.3765),
                    ("Lake City Main Boulevard Gate", "Intersection", 74.2608, 31.3842),
                    ("Lake City Commercial Hub", "Facility", 74.2562, 31.3790)
                };

                points.AddRange(landmarks);
            }

            // =====================================
            // 6. BAHRIA TOWN LANDMARKS
            // =====================================

            else if (schemeName.Contains(
                "Bahria",
                StringComparison.OrdinalIgnoreCase))
            {
                var landmarks = new List<(
                    string Name, string Cat, double Lon, double Lat)>
                {
                    ("Bahria Town Grand Mosque", "Facility", 74.1852, 31.3654),
                    ("Eiffel Tower Replica Bahria Town", "Facility", 74.1795, 31.3678),
                    ("Bahria Town Main Entrance", "Intersection", 74.2054, 31.3752)
                };

                points.AddRange(landmarks);
            }

            // =====================================
            // 7. CREATE SEPARATE FACILITY NODES
            // =====================================

            foreach (var pt in points)
            {
                if (graph.Nodes.Count == 0)
                    break;

                var probe = new LocationNode(
                    0,
                    schemeId,
                    pt.Name,
                    pt.Cat,
                    pt.Lon,
                    pt.Lat
                );

                LocationNode? near = graph.Nodes.Values
                    .OrderBy(
                        x => x.GetRealWorldDistanceMetersTo(probe)
                    )
                    .FirstOrDefault();

                if (near == null)
                    continue;

                double d =
                    near.GetRealWorldDistanceMetersTo(probe);

                // Create a separate node for every facility
                var pNode = new LocationNode(
                    nodeId++,
                    schemeId,
                    pt.Name,
                    pt.Cat,
                    pt.Lon,
                    pt.Lat
                );

                graph.AddVertex(pNode);

                // Connect facility to nearest road node
                graph.AddEdge(new RoadEdge(
                    roadId++,
                    pNode.NodeId,
                    near.NodeId,
                    $"{pt.Name} Access Road",
                    Math.Max(5.0, d),
                    40.0,
                    false,
                    true
                ));

                graph.LocationNameIndex[
                    pt.Name.Trim().ToLowerInvariant()
                ] = pNode.NodeId;
            }

            // =====================================
            // 8. RETURN COMPLETE GRAPH
            // =====================================

            return graph;
        }

        // =====================================
        // 9. READ GEOJSON PROPERTIES
        // =====================================

        private static string GetProp(
            JsonElement props,
            string key)
        {
            if (props.ValueKind == JsonValueKind.Object &&
                props.TryGetProperty(key, out JsonElement val) &&
                val.ValueKind == JsonValueKind.String)
            {
                return val.GetString() ?? string.Empty;
            }

            return string.Empty;
        }

        // =====================================
        // 10. FORMAT ROAD NAMES
        // =====================================

        private static string Cap(string text)
        {
            if (string.IsNullOrEmpty(text))
                return "Local";

            return char.ToUpper(text[0]) +
                   text.Substring(1).Replace('_', ' ');
        }
    }
}

