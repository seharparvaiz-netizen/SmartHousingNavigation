using System.Collections.Generic;

namespace SmartHousing.BusinessLogic.Models
{
    public class RouteResult
    {
        public bool IsRouteAvailable { get; set; }
        public List<LocationNode> PathNodes { get; set; } = new List<LocationNode>();
        public List<string> TurnByTurnDirections { get; set; } = new List<string>();
        public double TotalDistanceMeters { get; set; }
        public double EstimatedTimeMinutes { get; set; }
        public string AlgorithmUsed { get; set; } = string.Empty;
        public int NodesExplored { get; set; }
        public double ExecutionTimeMs { get; set; }
    }

    public class LocationValidationResult
    {
        public bool IsValid { get; set; }
        public LocationNode? MatchedNode { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;
        public List<LocationNode> SuggestedLocations { get; set; } = new List<LocationNode>();
    }
}