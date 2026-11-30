using SmartHousing.BusinessLogic.Models;
using SmartHousing.BusinessLogic.Structures;

namespace SmartHousing.BusinessLogic.Services
{
    public static class InMemorySchemeProvider
    {
        public static WeightedGraph LoadScheme(int schemeId)
        {
            var g = new WeightedGraph();

            if (schemeId == 1) // Model Town Lahore (Real GPS Coordinates)
            {
                g.AddVertex(new LocationNode(1, 1, "Kuchery Gate North", "Facility", 74.3258, 31.4945));
                g.AddVertex(new LocationNode(2, 1, "Block A Central Chowk", "Intersection", 74.3245, 31.4902));
                g.AddVertex(new LocationNode(3, 1, "House 42 Block A", "House", 74.3210, 31.4912));
                g.AddVertex(new LocationNode(4, 1, "Ittefaq Hospital Block H", "Facility", 74.3340, 31.4885));
                g.AddVertex(new LocationNode(5, 1, "Circular Road North", "Intersection", 74.3262, 31.4865));
                g.AddVertex(new LocationNode(6, 1, "Central Park Ring", "Facility", 74.3262, 31.4838));
                g.AddVertex(new LocationNode(7, 1, "Block C Market", "Facility", 74.3195, 31.4835));
                g.AddVertex(new LocationNode(8, 1, "House 118 Block C", "House", 74.3160, 31.4830));
                g.AddVertex(new LocationNode(9, 1, "Block G Link Entry", "Intersection", 74.3325, 31.4835));
                g.AddVertex(new LocationNode(10, 1, "Model Town Club", "Facility", 74.3260, 31.4805));
                g.AddVertex(new LocationNode(11, 1, "Block D Roundabout", "Intersection", 74.3215, 31.4775));
                g.AddVertex(new LocationNode(12, 1, "Block E Market", "Facility", 74.3305, 31.4775));

                g.AddEdge(new RoadEdge(1, 1, 2, "Main Kuchery Road", 510, 50, false));
                g.AddEdge(new RoadEdge(2, 2, 3, "Block A Street 4", 360, 30, false));
                g.AddEdge(new RoadEdge(3, 2, 5, "North Radial Ave", 440, 40, false));
                g.AddEdge(new RoadEdge(4, 5, 4, "Hospital Avenue", 780, 60, false));
                g.AddEdge(new RoadEdge(5, 5, 6, "Park North Approach", 310, 40, false));
                g.AddEdge(new RoadEdge(6, 5, 7, "Circular Road West", 720, 50, false));
                g.AddEdge(new RoadEdge(7, 5, 9, "Circular Road East", 690, 50, false));
                g.AddEdge(new RoadEdge(8, 7, 8, "Block C Street 11", 340, 30, false));
                g.AddEdge(new RoadEdge(9, 7, 11, "West Circular Road", 680, 50, false));
                g.AddEdge(new RoadEdge(10, 9, 4, "Link Road Extension", 570, 50, false));
                g.AddEdge(new RoadEdge(11, 9, 12, "East Circular Road", 690, 50, false));
                g.AddEdge(new RoadEdge(12, 6, 10, "Park South Approach", 370, 40, false));
                g.AddEdge(new RoadEdge(13, 10, 11, "South West Radial", 540, 40, false));
                g.AddEdge(new RoadEdge(14, 10, 12, "South East Radial", 530, 40, false));
                g.AddEdge(new RoadEdge(15, 11, 12, "South Circular Road", 860, 50, false));
            }
            else // DHA Phase 6 Lahore
            {
                g.AddVertex(new LocationNode(14, 2, "Phase 6 Main Blvd Entry", "Intersection", 74.4320, 31.4690));
                g.AddVertex(new LocationNode(15, 2, "CCA 1 Commercial Market", "Facility", 74.4410, 31.4715));
                g.AddVertex(new LocationNode(16, 2, "Sector A Mosque Chowk", "Intersection", 74.4385, 31.4640));
                g.AddVertex(new LocationNode(17, 2, "House 210 Sector A", "House", 74.4350, 31.4605));
                g.AddVertex(new LocationNode(18, 2, "DHA Medical Center", "Facility", 74.4495, 31.4680));
                g.AddVertex(new LocationNode(19, 2, "Raya Fairways Sector C", "Facility", 74.4565, 31.4730));

                g.AddEdge(new RoadEdge(16, 14, 15, "Main Blvd West", 920, 60, false));
                g.AddEdge(new RoadEdge(17, 14, 16, "Sector A Main Ave", 830, 50, false));
                g.AddEdge(new RoadEdge(18, 16, 17, "Street 14 Sector A", 510, 30, false));
                g.AddEdge(new RoadEdge(19, 15, 18, "Main Blvd Central", 890, 60, false));
                g.AddEdge(new RoadEdge(20, 16, 18, "Central Link Ave", 1120, 50, false));
                g.AddEdge(new RoadEdge(21, 18, 19, "Raya Golf Course Road", 860, 50, false));
            }

            return g;
        }
    }
}