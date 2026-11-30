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
        public static WeightedGraph LoadFromGeoJson(string filePath, int schemeId = 3)
        {
            var graph = new WeightedGraph();
            if (!File.Exists(filePath)) return graph;

            string json = File.ReadAllText(filePath);
            using JsonDocument doc = JsonDocument.Parse(json);

            if (!doc.RootElement.TryGetProperty("features", out JsonElement features))
                return graph;

            var coordToNode = new Dictionary<string, LocationNode>();
            var namedPoints = new List<(string Name, string Category, double Lon, double Lat)>();
            int nextNodeId = schemeId * 10000 + 1;
            int nextRoadId = schemeId * 10000 + 1;

            string[] blocks =
            {
                "Block A", "Block B", "Block C", "Block D",
                "Block E", "Block F", "Block G1", "Block G2",
                "Block H1", "Block H2", "Block J1", "Block J2"
            };

            LocationNode GetOrCreateVertex(double lon, double lat)
            {
                string key = $"{Math.Round(lon, 6)}_{Math.Round(lat, 6)}";
                if (coordToNode.TryGetValue(key, out var existing))
                    return existing;

                int localNum = nextNodeId % 10000;
                int sectorIndex = Math.Abs((int)Math.Round((lon * 1000) + (lat * 1000))) % blocks.Length;
                string blockName = blocks[sectorIndex];
                string defaultLabel = $"House {localNum}, {blockName}";

                var node = new LocationNode(
                    nextNodeId,
                    schemeId,
                    defaultLabel,
                    "Residence",
                    lon,
                    lat);

                coordToNode[key] = node;
                graph.AddVertex(node);
                nextNodeId++;
                return node;
            }

            foreach (JsonElement feature in features.EnumerateArray())
            {
                if (!feature.TryGetProperty("geometry", out JsonElement geom)) continue;
                string geomType = geom.GetProperty("type").GetString() ?? "";

                JsonElement props = feature.TryGetProperty("properties", out var p) ? p : default;

                if (geomType == "LineString")
                {
                    string roadName = GetStringProp(props, "name");
                    string highway = GetStringProp(props, "highway");
                    if (string.IsNullOrWhiteSpace(roadName))
                        roadName = $"Johar {Capitalize(highway)} Street";

                    bool isOneWay = GetStringProp(props, "oneway").Equals("yes", StringComparison.OrdinalIgnoreCase);
                    double speedKmh = highway switch
                    {
                        "secondary" => 50,
                        "tertiary" => 40,
                        _ => 30
                    };

                    var coords = geom.GetProperty("coordinates").EnumerateArray().ToList();
                    for (int i = 0; i < coords.Count - 1; i++)
                    {
                        double lon1 = coords[i][0].GetDouble();
                        double lat1 = coords[i][1].GetDouble();
                        double lon2 = coords[i + 1][0].GetDouble();
                        double lat2 = coords[i + 1][1].GetDouble();

                        var fromNode = GetOrCreateVertex(lon1, lat1);
                        var toNode = GetOrCreateVertex(lon2, lat2);

                        if (fromNode.NodeId == toNode.NodeId) continue;

                        double distMeters = Math.Max(5.0, fromNode.GetRealWorldDistanceMetersTo(toNode));
                        var edge = new RoadEdge(
                            nextRoadId++,
                            fromNode.NodeId,
                            toNode.NodeId,
                            roadName,
                            distMeters,
                            speedKmh,
                            isBlocked: false,
                            isTwoWay: !isOneWay);

                        graph.AddEdge(edge);
                    }
                }
                else if (geomType == "Point")
                {
                    string name = GetStringProp(props, "name");
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    string amenity = GetStringProp(props, "amenity");
                    string leisure = GetStringProp(props, "leisure");
                    string tourism = GetStringProp(props, "tourism");
                    string category = (!string.IsNullOrEmpty(amenity) || !string.IsNullOrEmpty(leisure) || !string.IsNullOrEmpty(tourism))
                        ? "Facility"
                        : "Intersection";

                    var coordArr = geom.GetProperty("coordinates");
                    double lon = coordArr[0].GetDouble();
                    double lat = coordArr[1].GetDouble();
                    namedPoints.Add((name, category, lon, lat));
                }
            }

            // Major Johar Town Landmarks (Hospitals, Hotels, Universities, Mosques, Restaurants)
            var majorLandmarks = new List<(string Name, string Category, double Lon, double Lat)>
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

            namedPoints.AddRange(majorLandmarks);

            foreach (var poi in namedPoints)
            {
                if (graph.Nodes.Count == 0) break;

                var probe = new LocationNode(0, schemeId, poi.Name, poi.Category, poi.Lon, poi.Lat);
                LocationNode? nearest = graph.Nodes.Values
                    .OrderBy(n => n.GetRealWorldDistanceMetersTo(probe))
                    .FirstOrDefault();

                if (nearest != null)
                {
                    double distToRoad = nearest.GetRealWorldDistanceMetersTo(probe);
                    if (distToRoad <= 200)
                    {
                        // Snap directly onto the existing road junction if close
                        nearest.Name = poi.Name;
                        nearest.Category = poi.Category;
                        graph.LocationNameIndex[poi.Name.Trim().ToLower()] = nearest.NodeId;
                    }
                    else
                    {
                        // Create the landmark at its real GPS spot and link it to the nearest Johar Town road
                        var poiNode = new LocationNode(nextNodeId++, schemeId, poi.Name, poi.Category, poi.Lon, poi.Lat);
                        graph.AddVertex(poiNode);
                        graph.AddEdge(new RoadEdge(
                            nextRoadId++,
                            poiNode.NodeId,
                            nearest.NodeId,
                            $"{poi.Name} Access Road",
                            Math.Max(50.0, distToRoad),
                            40.0,
                            isBlocked: false,
                            isTwoWay: true));
                    }
                }
            }

            return graph;
        }

        private static string GetStringProp(JsonElement props, string key)
        {
            if (props.ValueKind == JsonValueKind.Object &&
                props.TryGetProperty(key, out JsonElement val) &&
                val.ValueKind == JsonValueKind.String)
            {
                return val.GetString() ?? string.Empty;
            }
            return string.Empty;
        }

        private static string Capitalize(string text)
        {
            if (string.IsNullOrEmpty(text)) return "Local";
            return char.ToUpper(text[0]) + text.Substring(1).Replace('_', ' ');
        }
    }
}