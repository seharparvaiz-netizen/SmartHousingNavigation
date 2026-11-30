using System;

namespace SmartHousing.BusinessLogic.Models
{
    public class LocationNode
    {
        public int NodeId { get; set; }
        public int SchemeId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty; // House, Block, Facility, Intersection
        public double X { get; set; } // Longitude
        public double Y { get; set; } // Latitude

        public LocationNode() { }

        public LocationNode(int nodeId, int schemeId, string name, string category, double x, double y)
        {
            NodeId = nodeId;
            SchemeId = schemeId;
            Name = name;
            Category = category;
            X = x;
            Y = y;
        }

        // Real-world Haversine GPS distance in meters (Used for A* Heuristic)
        public double GetRealWorldDistanceMetersTo(LocationNode target)
        {
            const double EarthRadiusMeters = 6371000.0;
            double lat1Rad = this.Y * (Math.PI / 180.0);
            double lat2Rad = target.Y * (Math.PI / 180.0);
            double deltaLat = (target.Y - this.Y) * (Math.PI / 180.0);
            double deltaLon = (target.X - this.X) * (Math.PI / 180.0);

            double a = Math.Sin(deltaLat / 2) * Math.Sin(deltaLat / 2) +
                       Math.Cos(lat1Rad) * Math.Cos(lat2Rad) *
                       Math.Sin(deltaLon / 2) * Math.Sin(deltaLon / 2);

            double c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
            return EarthRadiusMeters * c;
        }

        public override string ToString() => $"{Name} ({Category})";
    }
}