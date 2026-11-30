using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SmartHousing.BusinessLogic.Models;

namespace SmartHousing.BusinessLogic.Services
{
    public class TripHistoryEntry
    {
        public DateTime Timestamp { get; set; }
        public string SchemeName { get; set; } = string.Empty;
        public string StartName { get; set; } = string.Empty;
        public string EndName { get; set; } = string.Empty;
        public RouteResult Route { get; set; } = new RouteResult();
    }

    public class NavigationHistoryService
    {
        private readonly Stack<TripHistoryEntry> _historyStack = new Stack<TripHistoryEntry>();
        public int Count => _historyStack.Count;

        public void RecordTrip(string schemeName, LocationNode start, LocationNode end, RouteResult route)
        {
            if (!route.IsRouteAvailable || route.PathNodes.Count == 0) return;

            _historyStack.Push(new TripHistoryEntry
            {
                Timestamp = DateTime.Now,
                SchemeName = schemeName,
                StartName = start.Name,
                EndName = end.Name,
                Route = route
            });
        }

        public TripHistoryEntry? PopPreviousTrip()
        {
            if (_historyStack.Count <= 1) return null;
            _historyStack.Pop(); // Discard current active trip
            return _historyStack.Peek(); // Return the trip right before it
        }

        public void Clear() => _historyStack.Clear();

        public string ExportReportToFile(string filePath)
        {
            if (_historyStack.Count == 0)
            {
                throw new InvalidOperationException("No routes in history to export.");
            }

            var sb = new StringBuilder();
            sb.AppendLine("=================================================================");
            sb.AppendLine("   SMART HOUSING SOCIETY NAVIGATION & RESILIENCE - TRIP REPORT   ");
            sb.AppendLine($"   Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine("=================================================================");
            sb.AppendLine();

            int tripNum = 1;
            foreach (var entry in _historyStack.Reverse())
            {
                sb.AppendLine($"Trip #{tripNum} [{entry.Timestamp:HH:mm:ss}] - {entry.SchemeName}");
                sb.AppendLine($"  Algorithm : {entry.Route.AlgorithmUsed}");
                sb.AppendLine($"  Route     : {entry.StartName} -> {entry.EndName}");
                sb.AppendLine($"  Distance  : {entry.Route.TotalDistanceMeters:F0} meters | Est. Time: {entry.Route.EstimatedTimeMinutes:F1} min");
                sb.AppendLine($"  Benchmark : {entry.Route.NodesExplored} nodes explored in {entry.Route.ExecutionTimeMs:F3} ms");
                sb.AppendLine("  Directions:");
                foreach (var step in entry.Route.TurnByTurnDirections)
                {
                    sb.AppendLine($"    {step}");
                }
                sb.AppendLine("-----------------------------------------------------------------");
                tripNum++;
            }

            File.WriteAllText(filePath, sb.ToString());
            return filePath;
        }
    }
}