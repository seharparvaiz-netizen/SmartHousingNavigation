using System;

namespace SmartHousing.BusinessLogic.Models
{
    public class RoadEdge
    {
        public int RoadId { get; set; }
        public int FromNodeId { get; set; }
        public int ToNodeId { get; set; }
        public string RoadName { get; set; } = string.Empty;
        public double DistanceMeters { get; set; }
        public double SpeedLimitKmh { get; set; }
        public double CongestionFactor { get; set; } = 1.0;
        public bool IsBlocked { get; set; }
        public bool IsTwoWay { get; set; } = true;

        public double TravelTimeMinutes => GetEffectiveTimeMinutes();

        public double GetEffectiveTimeMinutes()
        {
            double effectiveSpeed = Math.Max(5.0, SpeedLimitKmh / Math.Max(1.0, CongestionFactor));
            return (DistanceMeters / 1000.0) / effectiveSpeed * 60.0;
        }

        public RoadEdge() { }

        public RoadEdge(
            int roadId,
            int fromNodeId,
            int toNodeId,
            string roadName,
            double distanceMeters,
            double speedLimitKmh = 40.0,
            bool isBlocked = false,
            bool isTwoWay = true)
        {
            RoadId = roadId;
            FromNodeId = fromNodeId;
            ToNodeId = toNodeId;
            RoadName = roadName;
            DistanceMeters = distanceMeters;
            SpeedLimitKmh = speedLimitKmh;
            CongestionFactor = 1.0;
            IsBlocked = isBlocked;
            IsTwoWay = isTwoWay;
        }

        public override string ToString() => RoadName;
    }
}