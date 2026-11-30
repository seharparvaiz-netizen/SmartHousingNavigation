using System;
using System.Collections.Generic;
using System.Linq;
using SmartHousing.BusinessLogic.Models;

namespace SmartHousing.BusinessLogic.Structures
{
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
    }
}