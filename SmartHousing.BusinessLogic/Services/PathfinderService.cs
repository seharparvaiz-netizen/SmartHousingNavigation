using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using SmartHousing.BusinessLogic.Models;
using SmartHousing.BusinessLogic.Structures;

namespace SmartHousing.BusinessLogic.Services
{
    public class PathfinderService
    {
        public RouteResult FindShortestPath(WeightedGraph graph, LocationNode start, LocationNode end, bool useAStar = true, bool rushHour = false)
        {
            var sw = Stopwatch.StartNew();
            var result = new RouteResult
            {
                AlgorithmUsed = useAStar
                    ? (rushHour ? "A* Informed Search (Rush Hour)" : "A* Informed Search")
                    : (rushHour ? "Dijkstra Shortest Path (Rush Hour)" : "Dijkstra Shortest Path")
            };

            if (start == null || end == null || !graph.Nodes.ContainsKey(start.NodeId) || !graph.Nodes.ContainsKey(end.NodeId))
            {
                sw.Stop();
                result.ExecutionTimeMs = sw.Elapsed.TotalMilliseconds;
                return result;
            }

            if (start.NodeId == end.NodeId)
            {
                sw.Stop();
                result.IsRouteAvailable = true;
                result.PathNodes.Add(start);
                result.TurnByTurnDirections.Add($"You are already at {start.Name}.");
                result.ExecutionTimeMs = sw.Elapsed.TotalMilliseconds;
                return result;
            }

            var gScore = new Dictionary<int, double>();
            var cameFrom = new Dictionary<int, (int PrevNodeId, RoadEdge Edge)>();
            var visited = new HashSet<int>();
            var pq = new MinPriorityQueue<int>();

            foreach (var nodeId in graph.Nodes.Keys)
                gScore[nodeId] = double.PositiveInfinity;

            gScore[start.NodeId] = 0;
            double initialH = useAStar ? Heuristic(start, end, rushHour) : 0;
            pq.Enqueue(start.NodeId, initialH);

            int exploredCount = 0;

            while (pq.Count > 0)
            {
                int currentId = pq.Dequeue();
                if (visited.Contains(currentId)) continue;

                visited.Add(currentId);
                exploredCount++;

                if (currentId == end.NodeId)
                {
                    sw.Stop();
                    return BuildRouteResult(graph, start, end, cameFrom, result.AlgorithmUsed, exploredCount, sw.Elapsed.TotalMilliseconds);
                }

                var currentNode = graph.Nodes[currentId];
                foreach (var edge in graph.GetOutgoingRoads(currentId))
                {
                    if (edge.IsBlocked) continue;

                    int neighborId = edge.ToNodeId;
                    if (visited.Contains(neighborId)) continue;

                    double edgeCost = rushHour ? edge.TravelTimeMinutes : edge.DistanceMeters;
                    double tentativeG = gScore[currentId] + edgeCost;

                    if (tentativeG < gScore[neighborId])
                    {
                        gScore[neighborId] = tentativeG;
                        cameFrom[neighborId] = (currentId, edge);

                        double h = useAStar ? Heuristic(graph.Nodes[neighborId], end, rushHour) : 0;
                        pq.Enqueue(neighborId, tentativeG + h);
                    }
                }
            }

            sw.Stop();
            result.IsRouteAvailable = false;
            result.NodesExplored = exploredCount;
            result.ExecutionTimeMs = sw.Elapsed.TotalMilliseconds;
            return result;
        }

        public RouteResult FindNearestByCategory(WeightedGraph graph, LocationNode start, string targetCategory, bool rushHour = false)
        {
            var sw = Stopwatch.StartNew();
            var candidates = graph.Nodes.Values
                .Where(n => n.NodeId != start.NodeId && n.Category.Equals(targetCategory, StringComparison.OrdinalIgnoreCase))
                .ToList();

            RouteResult? bestRoute = null;
            int totalExplored = 0;

            foreach (var facility in candidates)
            {
                var candidateRoute = FindShortestPath(graph, start, facility, useAStar: true, rushHour: rushHour);
                totalExplored += candidateRoute.NodesExplored;

                if (candidateRoute.IsRouteAvailable)
                {
                    double currentMetric = rushHour ? candidateRoute.EstimatedTimeMinutes : candidateRoute.TotalDistanceMeters;
                    double bestMetric = bestRoute == null
                        ? double.PositiveInfinity
                        : (rushHour ? bestRoute.EstimatedTimeMinutes : bestRoute.TotalDistanceMeters);

                    if (currentMetric < bestMetric)
                        bestRoute = candidateRoute;
                }
            }

            sw.Stop();
            if (bestRoute == null)
            {
                return new RouteResult
                {
                    IsRouteAvailable = false,
                    AlgorithmUsed = $"Nearest {targetCategory} Search",
                    NodesExplored = totalExplored,
                    ExecutionTimeMs = sw.Elapsed.TotalMilliseconds
                };
            }

            bestRoute.AlgorithmUsed = $"Nearest {targetCategory} ({bestRoute.PathNodes.Last().Name})";
            bestRoute.NodesExplored = totalExplored;
            bestRoute.ExecutionTimeMs = sw.Elapsed.TotalMilliseconds;
            return bestRoute;
        }

        public RouteResult FindMultiStopRoute(WeightedGraph graph, LocationNode start, List<LocationNode> stops, bool useAStar = true, bool rushHour = false)
        {
            var sw = Stopwatch.StartNew();
            var combined = new RouteResult
            {
                AlgorithmUsed = $"Multi-Stop Optimized Tour ({(useAStar ? "A*" : "Dijkstra")})"
            };

            if (start == null || stops == null || stops.Count == 0)
            {
                sw.Stop();
                combined.ExecutionTimeMs = sw.Elapsed.TotalMilliseconds;
                return combined;
            }

            var remaining = new List<LocationNode>(stops);
            var current = start;
            combined.PathNodes.Add(start);
            int legNumber = 1;

            while (remaining.Count > 0)
            {
                RouteResult? bestLeg = null;
                LocationNode? bestNextStop = null;

                foreach (var candidate in remaining)
                {
                    var leg = FindShortestPath(graph, current, candidate, useAStar, rushHour);
                    combined.NodesExplored += leg.NodesExplored;

                    if (leg.IsRouteAvailable)
                    {
                        double metric = rushHour ? leg.EstimatedTimeMinutes : leg.TotalDistanceMeters;
                        double bestMetric = bestLeg == null
                            ? double.PositiveInfinity
                            : (rushHour ? bestLeg.EstimatedTimeMinutes : bestLeg.TotalDistanceMeters);

                        if (metric < bestMetric)
                        {
                            bestLeg = leg;
                            bestNextStop = candidate;
                        }
                    }
                }

                if (bestLeg == null || bestNextStop == null)
                {
                    sw.Stop();
                    combined.IsRouteAvailable = false;
                    combined.ExecutionTimeMs = sw.Elapsed.TotalMilliseconds;
                    return combined;
                }

                combined.TotalDistanceMeters += bestLeg.TotalDistanceMeters;
                combined.EstimatedTimeMinutes += bestLeg.EstimatedTimeMinutes;
                combined.TurnByTurnDirections.Add($"--- Stop {legNumber}: {current.Name} -> {bestNextStop.Name} ---");
                combined.TurnByTurnDirections.AddRange(bestLeg.TurnByTurnDirections);

                for (int i = 1; i < bestLeg.PathNodes.Count; i++)
                    combined.PathNodes.Add(bestLeg.PathNodes[i]);

                remaining.Remove(bestNextStop);
                current = bestNextStop;
                legNumber++;
            }

            sw.Stop();
            combined.IsRouteAvailable = true;
            combined.ExecutionTimeMs = sw.Elapsed.TotalMilliseconds;
            return combined;
        }

        private double Heuristic(LocationNode a, LocationNode b, bool rushHour)
        {
            double distMeters = a.GetRealWorldDistanceMetersTo(b);
            if (!rushHour) return distMeters;

            // Admissible time lower bound (minutes) assuming max 60 km/h (1000 m/min)
            return distMeters / 1000.0;
        }

        private RouteResult BuildRouteResult(
            WeightedGraph graph,
            LocationNode start,
            LocationNode end,
            Dictionary<int, (int PrevNodeId, RoadEdge Edge)> cameFrom,
            string algorithmName,
            int exploredCount,
            double elapsedMs)
        {
            var result = new RouteResult
            {
                IsRouteAvailable = true,
                AlgorithmUsed = algorithmName,
                NodesExplored = exploredCount,
                ExecutionTimeMs = elapsedMs
            };

            var nodes = new List<LocationNode>();
            var edges = new List<RoadEdge>();

            int curr = end.NodeId;
            while (curr != start.NodeId && cameFrom.ContainsKey(curr))
            {
                nodes.Add(graph.Nodes[curr]);
                var step = cameFrom[curr];
                edges.Add(step.Edge);
                curr = step.PrevNodeId;
            }
            nodes.Add(start);

            nodes.Reverse();
            edges.Reverse();

            result.PathNodes = nodes;

            for (int i = 0; i < edges.Count; i++)
            {
                var edge = edges[i];
                var fromNode = nodes[i];
                var toNode = nodes[i + 1];

                result.TotalDistanceMeters += edge.DistanceMeters;
                result.EstimatedTimeMinutes += edge.TravelTimeMinutes;

                string trafficNote = edge.CongestionFactor >= 2.0 ? " [Heavy Traffic]" : "";
                result.TurnByTurnDirections.Add(
                    $"{i + 1}. Take {edge.RoadName} from {fromNode.Name} to {toNode.Name} ({edge.DistanceMeters:F0} m, {edge.TravelTimeMinutes:F1} min){trafficNote}");
            }

            return result;
        }
    }
}