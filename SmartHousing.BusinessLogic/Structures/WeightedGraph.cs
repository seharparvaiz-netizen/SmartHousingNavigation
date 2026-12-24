using System;
using System.Collections.Generic;
using System.Linq;
using SmartHousing.BusinessLogic.Models;

namespace SmartHousing.BusinessLogic.Structures
{
    public class MultiStopRouteResult
    {
        public bool IsFound { get; set; }
        public string Message { get; set; } = string.Empty;
        public List<int> OrderedStopNodeIds { get; set; } = new List<int>();
        public List<int> PathNodeIds { get; set; } = new List<int>();
        public double TotalDistanceMeters { get; set; }
        public double TotalWeightedCost { get; set; }
        public int NodesExpanded { get; set; }
    }

    public class WeightedGraph
    {
        public Dictionary<int, LocationNode> Nodes { get; } = new Dictionary<int, LocationNode>();
        public Dictionary<int, List<RoadEdge>> AdjacencyList { get; } = new Dictionary<int, List<RoadEdge>>();
        public Dictionary<string, int> LocationNameIndex { get; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public void AddVertex(LocationNode node)
        {
            Nodes[node.NodeId] = node;
            if (!AdjacencyList.ContainsKey(node.NodeId))
            {
                AdjacencyList[node.NodeId] = new List<RoadEdge>();
            }
            if (!string.IsNullOrWhiteSpace(node.Name))
            {
                LocationNameIndex[node.Name.Trim().ToLower()] = node.NodeId;
            }
        }

        public void AddEdge(RoadEdge edge)
        {
            if (!AdjacencyList.ContainsKey(edge.FromNodeId))
                AdjacencyList[edge.FromNodeId] = new List<RoadEdge>();
            if (!AdjacencyList.ContainsKey(edge.ToNodeId))
                AdjacencyList[edge.ToNodeId] = new List<RoadEdge>();

            AdjacencyList[edge.FromNodeId].Add(edge);

            if (edge.IsTwoWay)
            {
                var reverseEdge = new RoadEdge(
                    edge.RoadId,
                    edge.ToNodeId,
                    edge.FromNodeId,
                    edge.RoadName,
                    edge.DistanceMeters,
                    edge.SpeedLimitKmh,
                    edge.IsBlocked,
                    isTwoWay: true)
                {
                    CongestionFactor = edge.CongestionFactor
                };
                AdjacencyList[edge.ToNodeId].Add(reverseEdge);
            }
        }

        public List<RoadEdge> GetOutgoingRoads(int nodeId)
        {
            if (AdjacencyList.TryGetValue(nodeId, out var edges))
                return edges;
            return new List<RoadEdge>();
        }

        public IEnumerable<RoadEdge> GetAvailableEdges(int nodeId)
        {
            if (AdjacencyList.TryGetValue(nodeId, out var edges))
                return edges.Where(e => !e.IsBlocked);
            return Enumerable.Empty<RoadEdge>();
        }

        public List<RoadEdge> GetAllUniqueRoads()
        {
            var seen = new HashSet<int>();
            var unique = new List<RoadEdge>();
            foreach (var list in AdjacencyList.Values)
            {
                foreach (var edge in list)
                {
                    if (seen.Add(edge.RoadId))
                    {
                        unique.Add(edge);
                    }
                }
            }
            return unique;
        }

        public void SetRoadBlockStatus(int roadId, bool isBlocked)
        {
            foreach (var list in AdjacencyList.Values)
            {
                foreach (var edge in list)
                {
                    if (edge.RoadId == roadId)
                    {
                        edge.IsBlocked = isBlocked;
                    }
                }
            }
        }

        public void ApplyRushHourTraffic(bool rushHourActive)
        {
            foreach (var list in AdjacencyList.Values)
            {
                foreach (var edge in list)
                {
                    if (!rushHourActive)
                    {
                        edge.CongestionFactor = 1.0;
                    }
                    else
                    {
                        bool isMainArtery = edge.RoadName.Contains("Main", StringComparison.OrdinalIgnoreCase)
                                         || edge.RoadName.Contains("Boulevard", StringComparison.OrdinalIgnoreCase)
                                         || edge.RoadName.Contains("Circular", StringComparison.OrdinalIgnoreCase)
                                         || edge.RoadName.Contains("Abdul Haq", StringComparison.OrdinalIgnoreCase)
                                         || edge.SpeedLimitKmh >= 45;
                        edge.CongestionFactor = isMainArtery ? 2.5 : 1.3;
                    }
                }
            }
        }

        /// <summary>
        /// Computes a single-pair shortest path using A* over available (non-blocked) edges.
        /// Uses travel cost (distance * congestionFactor) when useCongestionWeights is true.
        /// </summary>
        public (bool Found, List<int> PathNodeIds, double DistanceMeters, double WeightedCost, int Expanded)
            FindShortestPathAStar(int startNodeId, int goalNodeId, bool useCongestionWeights = true)
        {
            if (!Nodes.ContainsKey(startNodeId) || !Nodes.ContainsKey(goalNodeId))
                return (false, new List<int>(), 0, double.PositiveInfinity, 0);

            if (startNodeId == goalNodeId)
                return (true, new List<int> { startNodeId }, 0, 0, 0);

            var openSet = new PriorityQueue<int, double>();
            var cameFrom = new Dictionary<int, int>();
            var edgeUsed = new Dictionary<int, RoadEdge>();
            var gScore = new Dictionary<int, double> { [startNodeId] = 0 };
            var closed = new HashSet<int>();
            int expanded = 0;

            openSet.Enqueue(startNodeId, HeuristicMeters(startNodeId, goalNodeId));

            while (openSet.Count > 0)
            {
                int current = openSet.Dequeue();
                if (!closed.Add(current))
                    continue;

                expanded++;

                if (current == goalNodeId)
                {
                    var path = ReconstructPath(cameFrom, current);
                    double totalDist = 0;
                    for (int i = 0; i < path.Count - 1; i++)
                    {
                        if (edgeUsed.TryGetValue(path[i + 1], out var e))
                            totalDist += e.DistanceMeters;
                    }
                    return (true, path, totalDist, gScore[goalNodeId], expanded);
                }

                double currentG = gScore[current];

                foreach (var edge in GetAvailableEdges(current))
                {
                    int neighbor = edge.ToNodeId;
                    if (closed.Contains(neighbor) || !Nodes.ContainsKey(neighbor))
                        continue;

                    double factor = useCongestionWeights ? Math.Max(0.1, edge.CongestionFactor) : 1.0;
                    double stepCost = edge.DistanceMeters * factor;
                    double tentativeG = currentG + stepCost;

                    if (!gScore.TryGetValue(neighbor, out double existingG) || tentativeG < existingG)
                    {
                        cameFrom[neighbor] = current;
                        edgeUsed[neighbor] = edge;
                        gScore[neighbor] = tentativeG;
                        double fScore = tentativeG + HeuristicMeters(neighbor, goalNodeId);
                        openSet.Enqueue(neighbor, fScore);
                    }
                }
            }

            return (false, new List<int>(), 0, double.PositiveInfinity, expanded);
        }

        /// <summary>
        /// Optimizes visit order across intermediate stops using cached A* leg costs,
        /// applies 2-opt improvement on the stop sequence, and stitches the full path.
        /// </summary>
        public MultiStopRouteResult OptimizeMultiStopRoute(
            int startNodeId,
            IEnumerable<int> intermediateStopNodeIds,
            int? fixedEndNodeId = null,
            bool useCongestionWeights = true)
        {
            var stops = intermediateStopNodeIds
                .Where(id => id != startNodeId && (!fixedEndNodeId.HasValue || id != fixedEndNodeId.Value))
                .Distinct()
                .Where(id => Nodes.ContainsKey(id))
                .ToList();

            if (stops.Count == 0)
            {
                return new MultiStopRouteResult
                {
                    IsFound = false,
                    Message = "Select at least one valid intermediate stop to optimize."
                };
            }

            var legCache = new Dictionary<(int From, int To), (bool Found, List<int> Path, double Dist, double Cost, int Expanded)>();

            (bool Found, List<int> Path, double Dist, double Cost, int Expanded) GetLeg(int from, int to)
            {
                var key = (from, to);
                if (!legCache.TryGetValue(key, out var leg))
                {
                    leg = FindShortestPathAStar(from, to, useCongestionWeights);
                    legCache[key] = leg;
                }
                return leg;
            }

            // 1. Greedy Nearest-Neighbor construction
            var orderedStops = new List<int>();
            var remaining = new HashSet<int>(stops);
            int current = startNodeId;

            while (remaining.Count > 0)
            {
                int? bestNext = null;
                double bestCost = double.PositiveInfinity;

                foreach (var candidate in remaining)
                {
                    var leg = GetLeg(current, candidate);
                    if (leg.Found && leg.Cost < bestCost)
                    {
                        bestCost = leg.Cost;
                        bestNext = candidate;
                    }
                }

                if (!bestNext.HasValue)
                {
                    return new MultiStopRouteResult
                    {
                        IsFound = false,
                        Message = $"No reachable path from node {current} to remaining stops (check road blocks)."
                    };
                }

                orderedStops.Add(bestNext.Value);
                remaining.Remove(bestNext.Value);
                current = bestNext.Value;
            }

            // 2. 2-opt local improvement on intermediate stop order
            double SequenceCost(List<int> middleStops)
            {
                var seq = BuildSequence(startNodeId, middleStops, fixedEndNodeId);
                double sum = 0;
                for (int i = 0; i < seq.Count - 1; i++)
                {
                    var leg = GetLeg(seq[i], seq[i + 1]);
                    if (!leg.Found) return double.PositiveInfinity;
                    sum += leg.Cost;
                }
                return sum;
            }

            bool improved = true;
            double bestSequenceCost = SequenceCost(orderedStops);
            while (improved && orderedStops.Count >= 3)
            {
                improved = false;
                for (int i = 0; i < orderedStops.Count - 1; i++)
                {
                    for (int j = i + 1; j < orderedStops.Count; j++)
                    {
                        var candidate = new List<int>(orderedStops);
                        candidate.Reverse(i, j - i + 1);
                        double candidateCost = SequenceCost(candidate);
                        if (candidateCost + 1e-6 < bestSequenceCost)
                        {
                            orderedStops = candidate;
                            bestSequenceCost = candidateCost;
                            improved = true;
                        }
                    }
                }
            }

            // 3. Stitch full path without duplicating shared junction nodes
            var fullStopOrder = BuildSequence(startNodeId, orderedStops, fixedEndNodeId);
            var stitchedPath = new List<int>();
            double totalDist = 0;
            double totalCost = 0;
            int totalExpanded = 0;

            for (int i = 0; i < fullStopOrder.Count - 1; i++)
            {
                var leg = GetLeg(fullStopOrder[i], fullStopOrder[i + 1]);
                if (!leg.Found || leg.Path.Count == 0)
                {
                    return new MultiStopRouteResult
                    {
                        IsFound = false,
                        Message = $"Failed to connect stop {fullStopOrder[i]} to {fullStopOrder[i + 1]}."
                    };
                }

                if (stitchedPath.Count == 0)
                    stitchedPath.AddRange(leg.Path);
                else
                    stitchedPath.AddRange(leg.Path.Skip(1));

                totalDist += leg.Dist;
                totalCost += leg.Cost;
                totalExpanded += leg.Expanded;
            }

            return new MultiStopRouteResult
            {
                IsFound = true,
                OrderedStopNodeIds = fullStopOrder,
                PathNodeIds = stitchedPath,
                TotalDistanceMeters = totalDist,
                TotalWeightedCost = totalCost,
                NodesExpanded = totalExpanded,
                Message = $"Optimized {fullStopOrder.Count} stops ({totalDist / 1000.0:F2} km)."
            };
        }

        private static List<int> BuildSequence(int startNodeId, List<int> middleStops, int? fixedEndNodeId)
        {
            var seq = new List<int> { startNodeId };
            seq.AddRange(middleStops);
            if (fixedEndNodeId.HasValue && fixedEndNodeId.Value != startNodeId)
                seq.Add(fixedEndNodeId.Value);
            return seq;
        }

        private double HeuristicMeters(int fromId, int toId)
        {
            if (!Nodes.TryGetValue(fromId, out var a) || !Nodes.TryGetValue(toId, out var b))
                return 0;

            // Equirectangular approximation (accurate at city scale in Lahore)
            const double metersPerDegLat = 111320.0;
            double avgLatRad = ((a.Y + b.Y) * 0.5) * Math.PI / 180.0;
            double metersPerDegLon = metersPerDegLat * Math.Cos(avgLatRad);

            double dx = (a.X - b.X) * metersPerDegLon;
            double dy = (a.Y - b.Y) * metersPerDegLat;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static List<int> ReconstructPath(Dictionary<int, int> cameFrom, int current)
        {
            var path = new List<int> { current };
            while (cameFrom.TryGetValue(current, out int prev))
            {
                current = prev;
                path.Add(current);
            }
            path.Reverse();
            return path;
        }
    }
}