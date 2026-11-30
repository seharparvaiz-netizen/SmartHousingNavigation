using System.Collections.Generic;
using System.Linq;
using SmartHousing.BusinessLogic.Models;
using SmartHousing.BusinessLogic.Structures;

namespace SmartHousing.BusinessLogic.Services
{
    public class NodeCoverageInfo
    {
        public LocationNode Node { get; set; } = null!;
        public double ArrivalMinutes { get; set; }
        public bool IsReachable => ArrivalMinutes < double.MaxValue;
        public string ZoneLabel => !IsReachable ? "UNREACHABLE"
                                 : ArrivalMinutes <= 1.0 ? "Immediate (<= 1 min)"
                                 : ArrivalMinutes <= 2.0 ? "Moderate (1 - 2 min)"
                                 : "Delayed (> 2 min)";
    }

    public class ResilienceService
    {
        public List<LocationNode> GetIsolatedNodes(WeightedGraph graph, LocationNode originNode)
        {
            var isolated = new List<LocationNode>();
            if (graph.Nodes.Count == 0) return isolated;

            var visited = new HashSet<int>();
            var queue = new Queue<int>();

            visited.Add(originNode.NodeId);
            queue.Enqueue(originNode.NodeId);

            while (queue.Count > 0)
            {
                int currentId = queue.Dequeue();

                foreach (var edge in graph.GetAvailableEdges(currentId))
                {
                    if (!visited.Contains(edge.ToNodeId))
                    {
                        visited.Add(edge.ToNodeId);
                        queue.Enqueue(edge.ToNodeId);
                    }
                }
            }

            foreach (var node in graph.Nodes.Values)
            {
                if (!visited.Contains(node.NodeId))
                {
                    isolated.Add(node);
                }
            }

            return isolated;
        }

        public List<(RoadEdge Road, List<LocationNode> AffectedNodes)> FindCriticalRoads(WeightedGraph graph)
        {
            var criticalList = new List<(RoadEdge, List<LocationNode>)>();
            var origin = graph.Nodes.Values.FirstOrDefault();
            if (origin == null) return criticalList;

            var baselineIsolated = GetIsolatedNodes(graph, origin).Select(n => n.NodeId).ToHashSet();

            foreach (var road in graph.GetAllUniqueRoads())
            {
                if (road.IsBlocked) continue;

                graph.SetRoadBlockStatus(road.RoadId, true);
                var nowIsolated = GetIsolatedNodes(graph, origin);
                graph.SetRoadBlockStatus(road.RoadId, false);

                var newlyCutOff = nowIsolated.Where(n => !baselineIsolated.Contains(n.NodeId)).ToList();
                if (newlyCutOff.Count > 0)
                {
                    criticalList.Add((road, newlyCutOff));
                }
            }

            return criticalList;
        }

        // Dijkstra outward expansion by effective travel time to compute emergency response zones
        public List<NodeCoverageInfo> AnalyzeEmergencyCoverage(WeightedGraph graph, LocationNode dispatchHub)
        {
            var results = new List<NodeCoverageInfo>();
            if (graph.Nodes.Count == 0) return results;

            var arrivalTime = new Dictionary<int, double>();
            var pq = new MinPriorityQueue<int>();

            foreach (var nodeId in graph.Nodes.Keys)
            {
                arrivalTime[nodeId] = double.MaxValue;
            }

            arrivalTime[dispatchHub.NodeId] = 0;
            pq.Enqueue(dispatchHub.NodeId, 0);

            while (pq.Count > 0)
            {
                int currentId = pq.Dequeue();

                foreach (var edge in graph.GetAvailableEdges(currentId))
                {
                    double candidateMinutes = arrivalTime[currentId] + edge.GetEffectiveTimeMinutes();
                    if (candidateMinutes < arrivalTime[edge.ToNodeId])
                    {
                        arrivalTime[edge.ToNodeId] = candidateMinutes;
                        pq.Enqueue(edge.ToNodeId, candidateMinutes);
                    }
                }
            }

            foreach (var node in graph.Nodes.Values)
            {
                results.Add(new NodeCoverageInfo
                {
                    Node = node,
                    ArrivalMinutes = arrivalTime[node.NodeId]
                });
            }

            return results.OrderBy(r => r.ArrivalMinutes).ToList();
        }
    }
}