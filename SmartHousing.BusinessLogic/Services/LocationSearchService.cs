using System.Linq;
using SmartHousing.BusinessLogic.Models;
using SmartHousing.BusinessLogic.Structures;

namespace SmartHousing.BusinessLogic.Services
{
    public class LocationSearchService
    {
        public LocationNode? FindLocation(WeightedGraph graph, string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return null;
            string key = query.Trim().ToLower();

            if (graph.LocationNameIndex.TryGetValue(key, out int nodeId) &&
                graph.Nodes.TryGetValue(nodeId, out var exactNode))
            {
                return exactNode;
            }

            return graph.Nodes.Values.FirstOrDefault(n => n.Name.ToLower().Contains(key));
        }
    }
}