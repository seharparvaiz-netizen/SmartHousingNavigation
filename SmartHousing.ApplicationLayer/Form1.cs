using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using SmartHousing.BusinessLogic.Models;
using SmartHousing.BusinessLogic.Services;
using SmartHousing.BusinessLogic.Structures;
using SmartHousing.DataLayer;

namespace SmartHousing.ApplicationLayer
{
    public partial class Form1 : Form
    {
        private ComboBox cmbScheme = null!;
        private TextBox txtStartLocation = null!;
        private TextBox txtDestination = null!;
        private ComboBox cmbAlgorithm = null!;
        private ComboBox cmbTrafficMode = null!;
        private ComboBox cmbRoadsToBlock = null!;
        private Button btnFindRoute = null!;
        private Button btnFindNearestFacility = null!;
        private Button btnAddStop = null!;
        private Button btnPlanMultiStop = null!;
        private Button btnToggleClosure = null!;
        private Button btnAnalyzeBottlenecks = null!;
        private Button btnEmergencyCoverage = null!;
        private Button btnPreviousRoute = null!;
        private Button btnExportReport = null!;
        private Panel mapCanvas = null!;
        private ListBox lstDirections = null!;
        private Label lblStatus = null!;

        private readonly LocationSearchService _searchService = new LocationSearchService();
        private readonly PathfinderService _pathfinderService = new PathfinderService();
        private readonly ResilienceService _resilienceService = new ResilienceService();
        private readonly NavigationHistoryService _historyService = new NavigationHistoryService();

        private WeightedGraph _currentGraph = new WeightedGraph();
        private LocationNode? _selectedStartNode;
        private LocationNode? _selectedEndNode;
        private List<LocationNode> _multiStopQueue = new List<LocationNode>();
        private List<LocationNode> _activePath = new List<LocationNode>();
        private HashSet<int> _criticalRoadIds = new HashSet<int>();
        private double _minLon, _maxLon, _minLat, _maxLat;
        private Dictionary<int, NodeCoverageInfo> _coverageMap = new Dictionary<int, NodeCoverageInfo>();

        // Zoom & Pan State
        private float _zoom = 1.0f;
        private PointF _panOffset = PointF.Empty;
        private bool _isPanning = false;
        private Point _lastMousePos;
        private Point _mouseDownPos;

        public Form1()
        {
            InitializeComponent();
            Text = "Smart Housing Society Navigation & Resilience Analyzer";
            Size = new Size(1240, 870);
            StartPosition = FormStartPosition.CenterScreen;

            SetupDashboardControls();
            cmbScheme.SelectedIndex = 0;
        }

        private void SetupDashboardControls()
        {
            Panel sidebar = new Panel
            {
                Dock = DockStyle.Left,
                Width = 370,
                BackColor = Color.FromArgb(245, 247, 250),
                Padding = new Padding(15)
            };

            Label lblTitle = new Label
            {
                Text = "Smart Housing Nav",
                Font = new Font("Segoe UI", 14, FontStyle.Bold),
                Dock = DockStyle.Top,
                Height = 36
            };

            cmbScheme = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
            cmbScheme.Items.Add("1 - Model Town Society (Lahore)");
            cmbScheme.Items.Add("2 - DHA Phase 6 (Lahore)");
            cmbScheme.Items.Add("3 - Johar Town (Lahore - GeoJSON)");
            cmbScheme.Items.Add("4 - Valencia Town (Lahore - GeoJSON)");
            cmbScheme.Items.Add("5 - WAPDA Town (Lahore - GeoJSON)");
            cmbScheme.Items.Add("6 - Lake City (Lahore - GeoJSON)");
            cmbScheme.Items.Add("7 - Bahria Town (Lahore - GeoJSON)");
            cmbScheme.SelectedIndexChanged += CmbScheme_SelectedIndexChanged;

            txtStartLocation = new TextBox
            {
                PlaceholderText = "Start / Dispatch Hub (or click map)",
                Dock = DockStyle.Top,
                TextAlign = HorizontalAlignment.Left,
                RightToLeft = RightToLeft.No,
                AutoCompleteMode = AutoCompleteMode.SuggestAppend,
                AutoCompleteSource = AutoCompleteSource.CustomSource
            };

            txtDestination = new TextBox
            {
                PlaceholderText = "Destination / Next Stop",
                Dock = DockStyle.Top,
                TextAlign = HorizontalAlignment.Left,
                RightToLeft = RightToLeft.No,
                AutoCompleteMode = AutoCompleteMode.SuggestAppend,
                AutoCompleteSource = AutoCompleteSource.CustomSource
            };

            cmbAlgorithm = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
            cmbAlgorithm.Items.Add("Dijkstra Shortest Path");
            cmbAlgorithm.Items.Add("A* AI Informed Search");
            cmbAlgorithm.SelectedIndex = 1;

            cmbTrafficMode = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
            cmbTrafficMode.Items.Add("Shortest Distance (Off-Peak Traffic)");
            cmbTrafficMode.Items.Add("Fastest Time (Rush Hour Traffic)");
            cmbTrafficMode.SelectedIndex = 0;
            cmbTrafficMode.SelectedIndexChanged += CmbTrafficMode_SelectedIndexChanged;

            btnFindRoute = new Button
            {
                Text = "Find Shortest Route",
                Dock = DockStyle.Top,
                Height = 33,
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnFindRoute.Click += BtnFindRoute_Click;

            btnFindNearestFacility = new Button
            {
                Text = "Find Nearest Facility",
                Dock = DockStyle.Top,
                Height = 31,
                BackColor = Color.FromArgb(13, 148, 136),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnFindNearestFacility.Click += BtnFindNearestFacility_Click;

            Panel multiStopRow = new Panel { Dock = DockStyle.Top, Height = 31 };
            btnAddStop = new Button
            {
                Text = "+ Add Stop",
                Dock = DockStyle.Left,
                Width = 115,
                BackColor = Color.FromArgb(109, 40, 217),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnAddStop.Click += BtnAddStop_Click;

            btnPlanMultiStop = new Button
            {
                Text = "Optimize Multi-Stop (0)",
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(88, 28, 135),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnPlanMultiStop.Click += BtnPlanMultiStop_Click;
            multiStopRow.Controls.Add(btnPlanMultiStop);
            multiStopRow.Controls.Add(new Panel { Dock = DockStyle.Left, Width = 6 });
            multiStopRow.Controls.Add(btnAddStop);

            cmbRoadsToBlock = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };

            btnToggleClosure = new Button
            {
                Text = "Toggle Road Block",
                Dock = DockStyle.Top,
                Height = 31,
                BackColor = Color.FromArgb(220, 38, 38),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnToggleClosure.Click += BtnToggleClosure_Click;

            Panel resilienceRow = new Panel { Dock = DockStyle.Top, Height = 32 };
            btnAnalyzeBottlenecks = new Button
            {
                Text = "Bottlenecks",
                Dock = DockStyle.Left,
                Width = 135,
                BackColor = Color.FromArgb(217, 119, 6),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnAnalyzeBottlenecks.Click += BtnAnalyzeBottlenecks_Click;

            btnEmergencyCoverage = new Button
            {
                Text = "Emergency Zones",
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(190, 24, 93),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnEmergencyCoverage.Click += BtnEmergencyCoverage_Click;
            resilienceRow.Controls.Add(btnEmergencyCoverage);
            resilienceRow.Controls.Add(new Panel { Dock = DockStyle.Left, Width = 6 });
            resilienceRow.Controls.Add(btnAnalyzeBottlenecks);

            Panel historyRow = new Panel { Dock = DockStyle.Bottom, Height = 31 };
            btnPreviousRoute = new Button
            {
                Text = "< Undo Route (0)",
                Dock = DockStyle.Left,
                Width = 155,
                BackColor = Color.FromArgb(71, 85, 105),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnPreviousRoute.Click += BtnPreviousRoute_Click;

            btnExportReport = new Button
            {
                Text = "Export Report",
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(15, 23, 42),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnExportReport.Click += BtnExportReport_Click;
            historyRow.Controls.Add(btnExportReport);
            historyRow.Controls.Add(new Panel { Dock = DockStyle.Left, Width = 6 });
            historyRow.Controls.Add(btnPreviousRoute);

            lstDirections = new ListBox
            {
                Dock = DockStyle.Bottom,
                Height = 105,
                Font = new Font("Segoe UI", 8.5f),
                HorizontalScrollbar = true
            };

            lblStatus = new Label
            {
                Text = "Status: Ready.",
                Dock = DockStyle.Bottom,
                Height = 100,
                Font = new Font("Segoe UI", 9)
            };

            sidebar.Controls.Add(historyRow);
            sidebar.Controls.Add(new Panel { Height = 6, Dock = DockStyle.Bottom });
            sidebar.Controls.Add(lstDirections);
            sidebar.Controls.Add(new Panel { Height = 6, Dock = DockStyle.Bottom });
            sidebar.Controls.Add(lblStatus);

            sidebar.Controls.Add(resilienceRow);
            sidebar.Controls.Add(new Panel { Height = 5, Dock = DockStyle.Top });
            sidebar.Controls.Add(btnToggleClosure);
            sidebar.Controls.Add(new Panel { Height = 5, Dock = DockStyle.Top });
            sidebar.Controls.Add(cmbRoadsToBlock);
            sidebar.Controls.Add(new Panel { Height = 8, Dock = DockStyle.Top });
            sidebar.Controls.Add(multiStopRow);
            sidebar.Controls.Add(new Panel { Height = 5, Dock = DockStyle.Top });
            sidebar.Controls.Add(btnFindNearestFacility);
            sidebar.Controls.Add(new Panel { Height = 5, Dock = DockStyle.Top });
            sidebar.Controls.Add(btnFindRoute);
            sidebar.Controls.Add(new Panel { Height = 6, Dock = DockStyle.Top });
            sidebar.Controls.Add(cmbTrafficMode);
            sidebar.Controls.Add(new Panel { Height = 6, Dock = DockStyle.Top });
            sidebar.Controls.Add(cmbAlgorithm);
            sidebar.Controls.Add(new Panel { Height = 6, Dock = DockStyle.Top });
            sidebar.Controls.Add(txtDestination);
            sidebar.Controls.Add(new Panel { Height = 6, Dock = DockStyle.Top });
            sidebar.Controls.Add(txtStartLocation);
            sidebar.Controls.Add(new Panel { Height = 8, Dock = DockStyle.Top });
            sidebar.Controls.Add(cmbScheme);
            sidebar.Controls.Add(lblTitle);

            mapCanvas = new DoubleBufferedPanel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(250, 251, 253) };
            mapCanvas.Paint += MapCanvas_Paint;
            mapCanvas.MouseWheel += MapCanvas_MouseWheel;
            mapCanvas.MouseDown += MapCanvas_MouseDown;
            mapCanvas.MouseMove += MapCanvas_MouseMove;
            mapCanvas.MouseUp += MapCanvas_MouseUp;
            mapCanvas.MouseDoubleClick += MapCanvas_MouseDoubleClick;
            mapCanvas.Resize += (s, e) => mapCanvas.Invalidate();

            Controls.Add(mapCanvas);
            Controls.Add(sidebar);
        }

        private class DoubleBufferedPanel : Panel
        {
            public DoubleBufferedPanel()
            {
                DoubleBuffered = true;
                ResizeRedraw = true;
            }
        }

        private void ResetViewport()
        {
            _zoom = 1.0f;
            _panOffset = PointF.Empty;
        }

        private void MapCanvas_MouseWheel(object? sender, MouseEventArgs e)
        {
            float oldZoom = _zoom;
            float factor = e.Delta > 0 ? 1.25f : 0.8f;
            _zoom = Math.Clamp(_zoom * factor, 0.6f, 15.0f);

            float scaleRatio = _zoom / oldZoom;
            _panOffset.X = e.X - (e.X - _panOffset.X) * scaleRatio;
            _panOffset.Y = e.Y - (e.Y - _panOffset.Y) * scaleRatio;

            mapCanvas.Invalidate();
        }

        private void MapCanvas_MouseDown(object? sender, MouseEventArgs e)
        {
            mapCanvas.Focus();
            _mouseDownPos = e.Location;
            _lastMousePos = e.Location;
            if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Right)
            {
                _isPanning = true;
            }
        }

        private void MapCanvas_MouseMove(object? sender, MouseEventArgs e)
        {
            if (_isPanning)
            {
                _panOffset.X += e.X - _lastMousePos.X;
                _panOffset.Y += e.Y - _lastMousePos.Y;
                _lastMousePos = e.Location;
                mapCanvas.Invalidate();
            }
        }

        private void MapCanvas_MouseUp(object? sender, MouseEventArgs e)
        {
            _isPanning = false;
            double dragDist = Math.Sqrt(Math.Pow(e.X - _mouseDownPos.X, 2) + Math.Pow(e.Y - _mouseDownPos.Y, 2));

            if (e.Button == MouseButtons.Left && dragDist < 5.0)
            {
                HandleNodeClick(e.Location);
            }
        }

        private void MapCanvas_MouseDoubleClick(object? sender, MouseEventArgs e)
        {
            ResetViewport();
            mapCanvas.Invalidate();
        }

        private bool IsRushHourMode => cmbTrafficMode != null && cmbTrafficMode.SelectedIndex == 1;

        private void CmbScheme_SelectedIndexChanged(object? sender, EventArgs e)
        {
            int schemeId = cmbScheme.SelectedIndex + 1;

            if (schemeId >= 3)
            {
                string fileName = schemeId switch
                {
                    3 => "johar_town.geojson",
                    4 => "export (5).geojson (1)",
                    5 => "export (2).geojson (1)",
                    6 => "export (3).geojson",
                    7 => "export (4).geojson",
                    _ => ""
                };

                string geoPath = Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory,
                    "Data",
                    fileName
                );

                string schemeName = schemeId switch
                {
                    4 => "Valencia Town",
                    5 => "WAPDA Town",
                    6 => "Lake City",
                    7 => "Bahria Town",
                    _ => "Johar Town"
                };

                if (!File.Exists(geoPath))
                {
                    _currentGraph = new WeightedGraph();
                    lblStatus.Text = $"GeoJSON file not found for {schemeName}:\n{geoPath}";
                    mapCanvas.Invalidate();
                    return;
                }

                _currentGraph = GeoJsonSchemeLoader.LoadFromGeoJson(geoPath, schemeId, schemeName);
            }
            else
            {
                _currentGraph = InMemorySchemeProvider.LoadScheme(schemeId);
            }

            _currentGraph.ApplyRushHourTraffic(IsRushHourMode);
            if (_currentGraph.Nodes.Count > 0)
            {
                _minLon = _currentGraph.Nodes.Values.Min(n => n.X);
                _maxLon = _currentGraph.Nodes.Values.Max(n => n.X);
                _minLat = _currentGraph.Nodes.Values.Min(n => n.Y);
                _maxLat = _currentGraph.Nodes.Values.Max(n => n.Y);
            }

            ResetViewport();
            _selectedStartNode = null;
            _selectedEndNode = null;
            _multiStopQueue.Clear();
            _activePath.Clear();
            _criticalRoadIds.Clear();
            _coverageMap.Clear();
            _historyService.Clear();
            txtStartLocation.Clear();
            txtDestination.Clear();
            lstDirections.Items.Clear();

            UpdateMultiStopButtonLabel();
            UpdateHistoryButtonLabel();

            PopulateRoadDropdown();
            PopulateLocationAutocomplete();
            mapCanvas.Invalidate();

            lblStatus.Text = $"Loaded Scheme {schemeId}: {_currentGraph.Nodes.Count} locations, {_currentGraph.GetAllUniqueRoads().Count} roads.\nScroll wheel to zoom, drag to pan, double-click to reset.";
        }

        private void CmbTrafficMode_SelectedIndexChanged(object? sender, EventArgs e)
        {
            bool rushHour = IsRushHourMode;
            _currentGraph.ApplyRushHourTraffic(rushHour);
            _coverageMap.Clear();

            if (_selectedStartNode != null && _multiStopQueue.Count > 0)
            {
                bool useAStar = cmbAlgorithm.SelectedIndex == 1;
                var updatedTour = _pathfinderService.FindMultiStopRoute(_currentGraph, _selectedStartNode, _multiStopQueue, useAStar, rushHour);
                DisplayRouteResult(updatedTour, recordInHistory: false);
            }
            else if (_selectedStartNode != null && _selectedEndNode != null)
            {
                bool useAStar = cmbAlgorithm.SelectedIndex == 1;
                var updated = _pathfinderService.FindShortestPath(_currentGraph, _selectedStartNode, _selectedEndNode, useAStar, rushHour);
                DisplayRouteResult(updated, recordInHistory: false);
            }
            else
            {
                lblStatus.Text = rushHour
                    ? "Traffic Mode: RUSH HOUR active (main & circular roads congested in coral)."
                    : "Traffic Mode: OFF-PEAK active (free-flow speeds restored).";
                mapCanvas.Invalidate();
            }
        }

        private void UpdateMultiStopButtonLabel()
        {
            btnPlanMultiStop.Text = $"Optimize Multi-Stop ({_multiStopQueue.Count})";
        }

        private void UpdateHistoryButtonLabel()
        {
            btnPreviousRoute.Text = $"< Undo Route ({_historyService.Count})";
        }

        private void PopulateRoadDropdown()
        {
            cmbRoadsToBlock.Items.Clear();
            foreach (var road in _currentGraph.GetAllUniqueRoads())
            {
                cmbRoadsToBlock.Items.Add(road);
            }
            cmbRoadsToBlock.DisplayMember = "RoadName";
            if (cmbRoadsToBlock.Items.Count > 0) cmbRoadsToBlock.SelectedIndex = 0;
        }

        private void PopulateLocationAutocomplete()
        {
            var suggestions = new AutoCompleteStringCollection();
            foreach (var node in _currentGraph.Nodes.Values)
            {
                if (!string.IsNullOrWhiteSpace(node.Name))
                    suggestions.Add(node.Name);
            }
            txtStartLocation.AutoCompleteCustomSource = suggestions;
            txtDestination.AutoCompleteCustomSource = suggestions;
        }

        private void HandleNodeClick(Point clickPt)
        {
            LocationNode? closest = null;
            double bestDist = 15.0;

            foreach (var node in _currentGraph.Nodes.Values)
            {
                PointF pt = ConvertGpsToScreenPoint(node, mapCanvas.Width, mapCanvas.Height);
                double d = Math.Sqrt(Math.Pow(clickPt.X - pt.X, 2) + Math.Pow(clickPt.Y - pt.Y, 2));
                if (d < bestDist)
                {
                    bestDist = d;
                    closest = node;
                }
            }

            if (closest == null) return;

            if (_selectedStartNode == null || (_selectedStartNode != null && _selectedEndNode != null && _multiStopQueue.Count == 0))
            {
                _selectedStartNode = closest;
                _selectedEndNode = null;
                _multiStopQueue.Clear();
                UpdateMultiStopButtonLabel();
                _activePath.Clear();
                _coverageMap.Clear();
                lstDirections.Items.Clear();
                txtStartLocation.Text = closest.Name;
                txtDestination.Clear();
                lblStatus.Text = $"Selected Start: {closest.Name} ({closest.Category}).\nClick Destination, 'Nearest Facility', or 'Emergency Zones'.";
            }
            else if (_selectedStartNode != null && closest.NodeId != _selectedStartNode.NodeId)
            {
                txtDestination.Text = closest.Name;

                if (_multiStopQueue.Count > 0)
                {
                    lblStatus.Text = $"Selected next stop: {closest.Name}. Click '+ Add Stop' to queue it.";
                }
                else
                {
                    _selectedEndNode = closest;
                    BtnFindRoute_Click(null, EventArgs.Empty);
                }
            }
            mapCanvas.Invalidate();
        }

        private void BtnFindRoute_Click(object? sender, EventArgs e)
        {
            _selectedStartNode = _searchService.FindLocation(_currentGraph, txtStartLocation.Text);
            if (_selectedStartNode == null)
            {
                MessageBox.Show($"Start location '{txtStartLocation.Text}' not found!", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            _selectedEndNode = _searchService.FindLocation(_currentGraph, txtDestination.Text);
            if (_selectedEndNode == null)
            {
                MessageBox.Show($"Destination '{txtDestination.Text}' not found!", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            _multiStopQueue.Clear();
            _coverageMap.Clear();
            UpdateMultiStopButtonLabel();
            bool useAStar = cmbAlgorithm.SelectedIndex == 1;
            var route = _pathfinderService.FindShortestPath(_currentGraph, _selectedStartNode, _selectedEndNode, useAStar, IsRushHourMode);

            DisplayRouteResult(route, recordInHistory: true);
        }

        private void BtnFindNearestFacility_Click(object? sender, EventArgs e)
        {
            _selectedStartNode = _searchService.FindLocation(_currentGraph, txtStartLocation.Text);
            if (_selectedStartNode == null)
            {
                MessageBox.Show("Please enter or click a valid Start location first!", "Missing Start", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _multiStopQueue.Clear();
            _coverageMap.Clear();
            UpdateMultiStopButtonLabel();
            var route = _pathfinderService.FindNearestByCategory(_currentGraph, _selectedStartNode, "Facility", IsRushHourMode);
            if (route.IsRouteAvailable && route.PathNodes.Count > 0)
            {
                _selectedEndNode = route.PathNodes.Last();
                txtDestination.Text = _selectedEndNode.Name;
            }

            DisplayRouteResult(route, recordInHistory: true);
        }

        private void BtnAddStop_Click(object? sender, EventArgs e)
        {
            _selectedStartNode = _searchService.FindLocation(_currentGraph, txtStartLocation.Text);
            if (_selectedStartNode == null)
            {
                MessageBox.Show("Enter or click a valid Start location first!", "Missing Start", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var stopNode = _searchService.FindLocation(_currentGraph, txtDestination.Text);
            if (stopNode == null)
            {
                MessageBox.Show($"Stop location '{txtDestination.Text}' not found!", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (stopNode.NodeId == _selectedStartNode.NodeId)
            {
                MessageBox.Show("Stop cannot be the same as the Start location.", "Invalid Stop", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!_multiStopQueue.Any(n => n.NodeId == stopNode.NodeId))
            {
                _multiStopQueue.Add(stopNode);
            }

            // Keep previously queued stops and prevent HandleNodeClick from resetting the tour
            _selectedEndNode = null;
            txtDestination.Clear();

            UpdateMultiStopButtonLabel();
            lblStatus.Text = $"Queued {_multiStopQueue.Count} stop(s): {string.Join(" -> ", _multiStopQueue.Select(s => s.Name))}\nAdd more stops or click 'Optimize Multi-Stop'.";
            mapCanvas.Invalidate();
        }

        private void BtnPlanMultiStop_Click(object? sender, EventArgs e)
        {
            _selectedStartNode = _searchService.FindLocation(_currentGraph, txtStartLocation.Text);
            if (_selectedStartNode == null)
            {
                MessageBox.Show("Enter or click a valid Start location first!", "Missing Start", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (_multiStopQueue.Count == 0)
            {
                MessageBox.Show("Type a destination and click '+ Add Stop' at least once first!", "No Stops Queued", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _coverageMap.Clear();
            bool useAStar = cmbAlgorithm.SelectedIndex == 1;
            var route = _pathfinderService.FindMultiStopRoute(_currentGraph, _selectedStartNode, _multiStopQueue, useAStar, IsRushHourMode);
            if (route.IsRouteAvailable && route.PathNodes.Count > 0)
            {
                _selectedEndNode = route.PathNodes.Last();
            }

            DisplayRouteResult(route, recordInHistory: true);
        }

        private void BtnPreviousRoute_Click(object? sender, EventArgs e)
        {
            var previous = _historyService.PopPreviousTrip();
            UpdateHistoryButtonLabel();

            if (previous == null || previous.Route.PathNodes.Count == 0)
            {
                MessageBox.Show("No earlier route in the history stack to restore.", "History Stack", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _coverageMap.Clear();
            _multiStopQueue.Clear();
            UpdateMultiStopButtonLabel();
            _selectedStartNode = previous.Route.PathNodes.First();
            _selectedEndNode = previous.Route.PathNodes.Last();
            txtStartLocation.Text = _selectedStartNode.Name;
            txtDestination.Text = _selectedEndNode.Name;

            DisplayRouteResult(previous.Route, recordInHistory: false);
            lblStatus.Text = $"[Restored from Stack] {previous.StartName} -> {previous.EndName}\n" + lblStatus.Text;
        }

        private void BtnExportReport_Click(object? sender, EventArgs e)
        {
            if (_historyService.Count == 0)
            {
                MessageBox.Show("Compute at least one route first before exporting a report.", "Empty History", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using SaveFileDialog sfd = new SaveFileDialog
            {
                Filter = "Text Report (*.txt)|*.txt",
                FileName = $"SmartHousing_TripReport_{DateTime.Now:yyyyMMdd_HHmm}.txt"
            };

            if (sfd.ShowDialog() == DialogResult.OK)
            {
                string savedPath = _historyService.ExportReportToFile(sfd.FileName);
                lblStatus.Text = $"Report exported successfully:\n{savedPath}";
                MessageBox.Show($"Trip report saved to:\n{savedPath}", "Export Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void BtnAnalyzeBottlenecks_Click(object? sender, EventArgs e)
        {
            _coverageMap.Clear();
            _activePath.Clear();
            var critical = _resilienceService.FindCriticalRoads(_currentGraph);
            _criticalRoadIds = critical.Select(c => c.Road.RoadId).ToHashSet();
            lstDirections.Items.Clear();

            if (critical.Count == 0)
            {
                lblStatus.Text = "Bottleneck Scan: 0 single points of failure.\nEvery road has an alternate detour!";
            }
            else
            {
                lblStatus.Text = $"Bottleneck Scan: Found {critical.Count} critical road(s) highlighted in AMBER.\nBlocking any amber road isolates nodes below:";
                foreach (var item in critical)
                {
                    string isolatedNames = string.Join(", ", item.AffectedNodes.Select(n => n.Name));
                    lstDirections.Items.Add($"[CRITICAL] {item.Road.RoadName} -> Isolates: {isolatedNames}");
                }
            }

            mapCanvas.Invalidate();
        }

        private void BtnEmergencyCoverage_Click(object? sender, EventArgs e)
        {
            LocationNode? hub = _searchService.FindLocation(_currentGraph, txtStartLocation.Text)
                             ?? _currentGraph.Nodes.Values.FirstOrDefault(n => n.Category == "Facility")
                             ?? _currentGraph.Nodes.Values.FirstOrDefault();

            if (hub == null) return;

            _selectedStartNode = hub;
            _selectedEndNode = null;
            _activePath.Clear();
            _criticalRoadIds.Clear();
            txtStartLocation.Text = hub.Name;

            var coverageList = _resilienceService.AnalyzeEmergencyCoverage(_currentGraph, hub);
            _coverageMap = coverageList.ToDictionary(c => c.Node.NodeId, c => c);

            int within2Min = coverageList.Count(c => c.IsReachable && c.ArrivalMinutes <= 2.0);
            double readinessPct = (within2Min * 100.0) / Math.Max(1, coverageList.Count);

            lstDirections.Items.Clear();
            foreach (var item in coverageList)
            {
                string eta = item.IsReachable ? $"{item.ArrivalMinutes:F2} min" : "BLOCKED";
                lstDirections.Items.Add($"{item.Node.Name}: {eta} [{item.ZoneLabel}]");
            }

            lblStatus.Text = $"Emergency Hub: {hub.Name}\n" +
                             $"2-Min Readiness Score: {readinessPct:F0}% ({within2Min}/{coverageList.Count} nodes)\n" +
                             $"Halos: Green <=1m | Amber <=2m | Red >2m";
            mapCanvas.Invalidate();
        }

        private void DisplayRouteResult(RouteResult route, bool recordInHistory)
        {
            lstDirections.Items.Clear();
            if (!route.IsRouteAvailable)
            {
                _activePath.Clear();
                lblStatus.Text = $"No available route found.\nExplored: {route.NodesExplored} nodes ({route.ExecutionTimeMs:F2} ms)";
                MessageBox.Show("No reachable route found with current road closures.", "Route Unavailable", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                mapCanvas.Invalidate();
                return;
            }

            _activePath = route.PathNodes;
            foreach (var step in route.TurnByTurnDirections)
            {
                lstDirections.Items.Add(step);
            }

            if (recordInHistory && _selectedStartNode != null && _selectedEndNode != null)
            {
                _historyService.RecordTrip(cmbScheme.Text, _selectedStartNode, _selectedEndNode, route);
                UpdateHistoryButtonLabel();
            }

            lblStatus.Text = $"Algorithm: {route.AlgorithmUsed}\n" +
                             $"Distance: {route.TotalDistanceMeters:F0} m | Time: {route.EstimatedTimeMinutes:F1} min\n" +
                             $"Explored: {route.NodesExplored} nodes | Speed: {route.ExecutionTimeMs:F3} ms";
            mapCanvas.Invalidate();
        }

        private void BtnToggleClosure_Click(object? sender, EventArgs e)
        {
            if (cmbRoadsToBlock.SelectedItem is RoadEdge selectedRoad)
            {
                bool newBlockState = !selectedRoad.IsBlocked;
                _currentGraph.SetRoadBlockStatus(selectedRoad.RoadId, newBlockState);
                _criticalRoadIds.Clear();
                _coverageMap.Clear();
                string msg = $"Road '{selectedRoad.RoadName}' is now {(newBlockState ? "BLOCKED" : "OPEN")}.";

                LocationNode? checkOrigin = _selectedStartNode ?? _currentGraph.Nodes.Values.FirstOrDefault();
                if (checkOrigin != null)
                {
                    var isolated = _resilienceService.GetIsolatedNodes(_currentGraph, checkOrigin);
                    msg += isolated.Count == 0
                        ? "\nResilience: All locations remain reachable."
                        : $"\nIsolated ({isolated.Count}): {string.Join(", ", isolated.Select(n => n.Name))}";
                }

                if (_selectedStartNode != null && _multiStopQueue.Count > 0)
                {
                    bool useAStar = cmbAlgorithm.SelectedIndex == 1;
                    var updatedTour = _pathfinderService.FindMultiStopRoute(_currentGraph, _selectedStartNode, _multiStopQueue, useAStar, IsRushHourMode);
                    lstDirections.Items.Clear();
                    if (updatedTour.IsRouteAvailable && updatedTour.PathNodes.Count > 0)
                    {
                        _activePath = updatedTour.PathNodes;
                        _selectedEndNode = updatedTour.PathNodes.Last();
                        foreach (var step in updatedTour.TurnByTurnDirections) lstDirections.Items.Add(step);
                        msg += $"\nUpdated Tour: {updatedTour.TotalDistanceMeters:F0} m ({updatedTour.EstimatedTimeMinutes:F1} min)";
                    }
                    else
                    {
                        _activePath.Clear();
                        _selectedEndNode = null;
                        msg += "\nOne or more tour stops are now unreachable.";
                    }
                }
                else if (_selectedStartNode != null && _selectedEndNode != null)
                {
                    bool useAStar = cmbAlgorithm.SelectedIndex == 1;
                    var updated = _pathfinderService.FindShortestPath(_currentGraph, _selectedStartNode, _selectedEndNode, useAStar, IsRushHourMode);
                    lstDirections.Items.Clear();

                    if (updated.IsRouteAvailable && updated.PathNodes.Count > 0)
                    {
                        _activePath = updated.PathNodes;
                        foreach (var step in updated.TurnByTurnDirections)
                        {
                            lstDirections.Items.Add(step);
                        }
                        msg += $"\nDetour: {updated.TotalDistanceMeters:F0} m ({updated.EstimatedTimeMinutes:F1} min)";
                    }
                    else
                    {
                        _activePath.Clear();
                        msg += "\nNo route available with current road blocks.";
                    }
                }

                lblStatus.Text = msg;
                mapCanvas.Invalidate();
            }
        }

        private bool IsSegmentInActivePath(int fromId, int toId)
        {
            for (int i = 0; i < _activePath.Count - 1; i++)
            {
                int a = _activePath[i].NodeId;
                int b = _activePath[i + 1].NodeId;
                if ((a == fromId && b == toId) || (a == toId && b == fromId))
                {
                    return true;
                }
            }
            return false;
        }

        private PointF ConvertGpsToScreenPoint(LocationNode node, int width, int height, int pad = 95)
        {
            if (_currentGraph.Nodes.Count == 0) return PointF.Empty;

            double lonSpan = Math.Max(0.0001, _maxLon - _minLon);
            double latSpan = Math.Max(0.0001, _maxLat - _minLat);

            float usableW = Math.Max(100f, width - 2f * pad);
            float usableH = Math.Max(100f, height - 2f * pad);

            float baseX = pad + (float)((node.X - _minLon) / lonSpan * usableW);
            float baseY = (height - pad) - (float)((node.Y - _minLat) / latSpan * usableH);

            return new PointF(baseX * _zoom + _panOffset.X, baseY * _zoom + _panOffset.Y);
        }

        private enum NodeIconKind
        {
            House,
            Hospital,
            Mosque,
            Hotel,
            Restaurant,
            Park,
            University,
            Mall,
            Chowk
        }

        private static NodeIconKind GetNodeIconKind(LocationNode node)
        {
            if (node.Category == "Residence") return NodeIconKind.House;

            string lower = node.Name.ToLowerInvariant();
            if (lower.Contains("hospital") || lower.Contains("medical") || lower.Contains("dental") || lower.Contains("clinic"))
                return NodeIconKind.Hospital;
            if (lower.Contains("masjid") || lower.Contains("mosque"))
                return NodeIconKind.Mosque;
            if (lower.Contains("hotel") || lower.Contains("hostel") || lower.Contains("inn") || lower.Contains("residency"))
                return NodeIconKind.Hotel;
            if (lower.Contains("shinwari") || lower.Contains("jugnu") || lower.Contains("pizza") || lower.Contains("restaurant") || lower.Contains("cafe") || lower.Contains("kabab"))
                return NodeIconKind.Restaurant;
            if (lower.Contains("park") || lower.Contains("garden") || lower.Contains("green"))
                return NodeIconKind.Park;
            if (lower.Contains("university") || lower.Contains("school") || lower.Contains("college") || lower.Contains("lacas"))
                return NodeIconKind.University;
            if (lower.Contains("mall") || lower.Contains("market") || lower.Contains("emporium"))
                return NodeIconKind.Mall;

            return node.Category == "Facility" ? NodeIconKind.Mall : NodeIconKind.Chowk;
        }

        private static (Color Body, Color Roof) GetPrettyHousePalette(LocationNode node)
        {
            (Color Body, Color Roof)[] palettes =
            {
                (Color.FromArgb(244, 114, 182), Color.FromArgb(190, 24, 93)),
                (Color.FromArgb(56, 189, 248),  Color.FromArgb(3, 105, 161)),
                (Color.FromArgb(52, 211, 153),  Color.FromArgb(4, 120, 87)),
                (Color.FromArgb(251, 191, 36),  Color.FromArgb(180, 83, 9)),
                (Color.FromArgb(167, 139, 250), Color.FromArgb(91, 33, 182)),
                (Color.FromArgb(251, 146, 60),  Color.FromArgb(194, 65, 12)),
                (Color.FromArgb(45, 212, 191),  Color.FromArgb(15, 118, 110)),
                (Color.FromArgb(248, 113, 113), Color.FromArgb(185, 28, 28)),
                (Color.FromArgb(129, 140, 248), Color.FromArgb(55, 48, 163)),
                (Color.FromArgb(163, 230, 53),  Color.FromArgb(77, 124, 15))
            };

            int commaIdx = node.Name.IndexOf(',');
            string groupKey = commaIdx >= 0 ? node.Name.Substring(commaIdx + 1).Trim() : node.Name;
            int hash = Math.Abs(groupKey.Aggregate(17, (acc, c) => acc * 31 + c));

            return palettes[hash % palettes.Length];
        }

        private static void DrawBeautifulNodeIcon(Graphics g, PointF pt, LocationNode node, NodeIconKind kind, bool isSelected, bool isStop, float zoom, string? badgeText = null)
        {
            if (kind == NodeIconKind.House && !isSelected && !isStop)
            {
                var (bodyColor, roofColor) = GetPrettyHousePalette(node);
                float r = Math.Min(7.5f, 3.6f * (float)Math.Sqrt(zoom));

                if (zoom >= 2.2f)
                {
                    PointF[] roof =
                    {
                        new PointF(pt.X, pt.Y - r - 2.5f),
                        new PointF(pt.X - r - 2f, pt.Y - 0.5f),
                        new PointF(pt.X + r + 2f, pt.Y - 0.5f)
                    };
                    using var houseBody = new SolidBrush(bodyColor);
                    using var roofBrush = new SolidBrush(roofColor);
                    using var outlinePen = new Pen(Color.White, 1.1f);
                    using var doorBrush = new SolidBrush(Color.FromArgb(230, Color.White));

                    float bodyW = (r - 0.5f) * 2f;
                    float bodyH = r + 1f;
                    g.FillRectangle(houseBody, pt.X - r + 0.5f, pt.Y - 0.5f, bodyW, bodyH);
                    g.DrawRectangle(outlinePen, pt.X - r + 0.5f, pt.Y - 0.5f, bodyW, bodyH);
                    g.FillPolygon(roofBrush, roof);
                    g.DrawPolygon(outlinePen, roof);
                    g.FillRectangle(doorBrush, pt.X - 1.3f, pt.Y + bodyH - 4.2f, 2.6f, 3.7f);
                }
                else
                {
                    using var dotBrush = new SolidBrush(bodyColor);
                    using var ringPen = new Pen(Color.White, 1f);
                    g.FillEllipse(dotBrush, pt.X - r, pt.Y - r, r * 2, r * 2);
                    g.DrawEllipse(ringPen, pt.X - r, pt.Y - r, r * 2, r * 2);
                }
                return;
            }

            float radius = (isSelected || isStop) ? 13.5f : 11.5f;
            Color badgeColor = kind switch
            {
                NodeIconKind.Hospital => Color.FromArgb(220, 38, 38),
                NodeIconKind.Mosque => Color.FromArgb(5, 150, 105),
                NodeIconKind.Hotel => Color.FromArgb(37, 99, 235),
                NodeIconKind.Restaurant => Color.FromArgb(234, 88, 12),
                NodeIconKind.Park => Color.FromArgb(22, 163, 74),
                NodeIconKind.University => Color.FromArgb(79, 70, 229),
                NodeIconKind.Mall => Color.FromArgb(13, 148, 136),
                NodeIconKind.Chowk => Color.FromArgb(71, 85, 105),
                _ => Color.FromArgb(217, 119, 6)
            };

            if (isSelected) badgeColor = Color.FromArgb(234, 88, 12);
            else if (isStop) badgeColor = Color.FromArgb(124, 58, 237);

            using (var shadowBrush = new SolidBrush(Color.FromArgb(45, Color.Black)))
            {
                g.FillEllipse(shadowBrush, pt.X - radius + 1.5f, pt.Y - radius + 2f, radius * 2, radius * 2);
            }

            using (var badgeBrush = new SolidBrush(badgeColor))
            using (var borderPen = new Pen(Color.White, 2f))
            {
                g.FillEllipse(badgeBrush, pt.X - radius, pt.Y - radius, radius * 2, radius * 2);
                g.DrawEllipse(borderPen, pt.X - radius, pt.Y - radius, radius * 2, radius * 2);
            }

            if (!string.IsNullOrEmpty(badgeText))
            {
                using var badgeFont = new Font("Segoe UI", 8.5f, FontStyle.Bold);
                var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(badgeText, badgeFont, Brushes.White, new RectangleF(pt.X - radius, pt.Y - radius, radius * 2, radius * 2), sf);
                return;
            }

            using var whiteBrush = new SolidBrush(Color.White);
            using var whitePen = new Pen(Color.White, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };

            switch (kind)
            {
                case NodeIconKind.Hospital:
                    g.FillRectangle(whiteBrush, pt.X - 2f, pt.Y - 6f, 4f, 12f);
                    g.FillRectangle(whiteBrush, pt.X - 6f, pt.Y - 2f, 12f, 4f);
                    break;

                case NodeIconKind.Mosque:
                    g.FillPie(whiteBrush, pt.X - 6f, pt.Y - 4f, 12f, 11f, 180, 180);
                    g.FillRectangle(whiteBrush, pt.X - 6f, pt.Y + 1.5f, 12f, 4f);
                    g.DrawLine(whitePen, pt.X, pt.Y - 7f, pt.X, pt.Y - 4f);
                    break;

                case NodeIconKind.Hotel:
                    g.FillRectangle(whiteBrush, pt.X - 4.5f, pt.Y - 5.5f, 2.4f, 11f);
                    g.FillRectangle(whiteBrush, pt.X + 2.1f, pt.Y - 5.5f, 2.4f, 11f);
                    g.FillRectangle(whiteBrush, pt.X - 4.5f, pt.Y - 1.2f, 9f, 2.4f);
                    break;

                case NodeIconKind.Restaurant:
                    g.DrawLine(whitePen, pt.X - 3f, pt.Y - 5f, pt.X - 3f, pt.Y + 5.5f);
                    g.DrawLine(whitePen, pt.X - 4.8f, pt.Y - 5f, pt.X - 4.8f, pt.Y - 1f);
                    g.DrawLine(whitePen, pt.X - 1.2f, pt.Y - 5f, pt.X - 1.2f, pt.Y - 1f);
                    g.FillEllipse(whiteBrush, pt.X + 1.2f, pt.Y - 5.5f, 4.2f, 5.2f);
                    g.DrawLine(whitePen, pt.X + 3.3f, pt.Y - 0.5f, pt.X + 3.3f, pt.Y + 5.5f);
                    break;

                case NodeIconKind.Park:
                    PointF[] tree =
                    {
                        new PointF(pt.X, pt.Y - 6.5f),
                        new PointF(pt.X - 5.5f, pt.Y + 2.5f),
                        new PointF(pt.X + 5.5f, pt.Y + 2.5f)
                    };
                    g.FillPolygon(whiteBrush, tree);
                    g.FillRectangle(whiteBrush, pt.X - 1.5f, pt.Y + 2.5f, 3f, 3.5f);
                    break;

                case NodeIconKind.University:
                    PointF[] cap =
                    {
                        new PointF(pt.X, pt.Y - 5.5f),
                        new PointF(pt.X + 6.5f, pt.Y - 1.5f),
                        new PointF(pt.X, pt.Y + 2.5f),
                        new PointF(pt.X - 6.5f, pt.Y - 1.5f)
                    };
                    g.FillPolygon(whiteBrush, cap);
                    g.DrawLine(whitePen, pt.X + 5.5f, pt.Y - 1f, pt.X + 5.5f, pt.Y + 4.5f);
                    break;

                case NodeIconKind.Mall:
                    g.FillRectangle(whiteBrush, pt.X - 4.5f, pt.Y - 2f, 9f, 7.5f);
                    g.DrawArc(whitePen, pt.X - 2.8f, pt.Y - 5.5f, 5.6f, 6f, 180, 180);
                    break;

                case NodeIconKind.House:
                    PointF[] roof =
                    {
                        new PointF(pt.X, pt.Y - 6.5f),
                        new PointF(pt.X - 6f, pt.Y - 0.5f),
                        new PointF(pt.X + 6f, pt.Y - 0.5f)
                    };
                    g.FillPolygon(whiteBrush, roof);
                    g.FillRectangle(whiteBrush, pt.X - 4f, pt.Y - 0.5f, 8f, 6f);
                    break;

                default:
                    g.DrawEllipse(whitePen, pt.X - 4f, pt.Y - 4f, 8f, 8f);
                    break;
            }
        }

        private void MapCanvas_Paint(object? sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            foreach (var road in _currentGraph.GetAllUniqueRoads())
            {
                if (_currentGraph.Nodes.TryGetValue(road.FromNodeId, out var fromNode) &&
                    _currentGraph.Nodes.TryGetValue(road.ToNodeId, out var toNode))
                {
                    var fromPt = ConvertGpsToScreenPoint(fromNode, mapCanvas.Width, mapCanvas.Height);
                    var toPt = ConvertGpsToScreenPoint(toNode, mapCanvas.Width, mapCanvas.Height);

                    bool onRoute = !road.IsBlocked && IsSegmentInActivePath(road.FromNodeId, road.ToNodeId);
                    bool isCritical = !road.IsBlocked && _criticalRoadIds.Contains(road.RoadId);
                    bool isCongested = !road.IsBlocked && road.CongestionFactor >= 2.0;

                    Color lineColor = road.IsBlocked ? Color.Crimson
                                    : (onRoute ? Color.LimeGreen
                                    : (isCritical ? Color.DarkOrange
                                    : (isCongested ? Color.Coral : Color.FromArgb(165, 175, 188))));
                    float lineWidth = road.IsBlocked ? 3f : (onRoute ? 5.5f : (isCritical ? 4f : (isCongested ? 3f : 1.8f)));

                    using (Pen pen = new Pen(lineColor, lineWidth))
                    {
                        if (road.IsBlocked) pen.DashStyle = DashStyle.Dash;
                        g.DrawLine(pen, fromPt, toPt);
                    }
                }
            }

            var stopIndexByNodeId = new Dictionary<int, int>();
            for (int i = 0; i < _multiStopQueue.Count; i++)
            {
                stopIndexByNodeId[_multiStopQueue[i].NodeId] = i + 1;
            }

            var placedLabelRects = new List<RectangleF>();
            using var landmarkFont = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            using var residenceFont = new Font("Segoe UI", 7.5f, FontStyle.Regular);
            using var labelBgBrush = new SolidBrush(Color.FromArgb(235, Color.White));
            using var labelBorderPen = new Pen(Color.FromArgb(215, 222, 232), 1f);

            bool hasActiveRoute = _activePath.Count > 0;

            var orderedNodes = _currentGraph.Nodes.Values
                .OrderBy(n => n.Category == "Residence" ? 0 : 1)
                .ThenBy(n => (n == _selectedStartNode || n == _selectedEndNode) ? 2 : 1);

            foreach (var node in orderedNodes)
            {
                PointF pt = ConvertGpsToScreenPoint(node, mapCanvas.Width, mapCanvas.Height);
                if (pt.X < -60 || pt.X > mapCanvas.Width + 60 || pt.Y < -60 || pt.Y > mapCanvas.Height + 60)
                    continue;

                bool isResidence = node.Category == "Residence";
                NodeIconKind iconKind = GetNodeIconKind(node);

                if (_coverageMap.TryGetValue(node.NodeId, out var cov))
                {
                    float haloR = isResidence ? Math.Min(14f, 8f * _zoom) : Math.Min(28f, 20f * _zoom);
                    Color haloColor = !cov.IsReachable ? Color.FromArgb(140, Color.Crimson)
                                    : cov.ArrivalMinutes <= 1.0 ? Color.FromArgb(140, Color.LimeGreen)
                                    : cov.ArrivalMinutes <= 2.0 ? Color.FromArgb(140, Color.Gold)
                                    : Color.FromArgb(140, Color.Tomato);
                    using (SolidBrush haloBrush = new SolidBrush(haloColor))
                    {
                        g.FillEllipse(haloBrush, pt.X - haloR, pt.Y - haloR, haloR * 2, haloR * 2);
                    }
                }

                bool isSelected = (node == _selectedStartNode || node == _selectedEndNode);
                bool isStop = stopIndexByNodeId.ContainsKey(node.NodeId);
                string? badge = node == _selectedStartNode ? "S"
                              : node == _selectedEndNode ? "E"
                              : isStop ? stopIndexByNodeId[node.NodeId].ToString()
                              : null;

                DrawBeautifulNodeIcon(g, pt, node, iconKind, isSelected, isStop, _zoom, badge);

                bool showLabel = !isResidence || isSelected || isStop || (!hasActiveRoute && _zoom >= 2.2f);
                if (showLabel)
                {
                    float badgeOffset = (!isResidence || isSelected || isStop) ? 14f : 8f;
                    Font activeFont = isResidence ? residenceFont : landmarkFont;
                    SizeF textSize = g.MeasureString(node.Name, activeFont);

                    float rectW = textSize.Width + 4f;
                    float rectH = textSize.Height + 1f;
                    float rectX = Math.Clamp(pt.X - rectW / 2f, 4f, Math.Max(4f, mapCanvas.Width - rectW - 4f));
                    float rectY = Math.Clamp(pt.Y + badgeOffset, 4f, Math.Max(4f, mapCanvas.Height - rectH - 4f));
                    var labelRect = new RectangleF(rectX, rectY, rectW, rectH);

                    bool overlaps = !isSelected && !isStop && placedLabelRects.Any(existing => existing.IntersectsWith(labelRect));
                    if (!overlaps)
                    {
                        placedLabelRects.Add(labelRect);
                        g.FillRectangle(labelBgBrush, labelRect);
                        if (!isResidence || isSelected || isStop)
                            g.DrawRectangle(labelBorderPen, labelRect.X, labelRect.Y, labelRect.Width, labelRect.Height);
                        g.DrawString(node.Name, activeFont, isResidence ? Brushes.DimGray : Brushes.Black, labelRect.X + 2f, labelRect.Y + 0.5f);
                    }
                }
            }

            string zoomHint = hasActiveRoute
                ? $"Zoom: {_zoom:F1}x | Route Active (House numbers hidden for clarity — click any node to clear)"
                : $"Zoom: {_zoom:F1}x  (Scroll to zoom | Drag to pan | Double-click to reset)";
            g.DrawString(zoomHint, residenceFont, Brushes.DimGray, 12, 10);

            DrawCompactLegend(g, residenceFont);
        }

        private void DrawCompactLegend(Graphics g, Font font)
        {
            var box = new RectangleF(12, mapCanvas.Height - 98, 178, 86);
            using var bg = new SolidBrush(Color.FromArgb(235, Color.White));
            using var border = new Pen(Color.FromArgb(203, 213, 225), 1f);
            g.FillRectangle(bg, box);
            g.DrawRectangle(border, box.X, box.Y, box.Width, box.Height);

            (string Label, Color Color, bool Dashed)[] items =
            {
                ("Active Route", Color.LimeGreen, false),
                ("Critical Road", Color.DarkOrange, false),
                ("Congested", Color.Coral, false),
                ("Blocked Road", Color.Crimson, true)
            };

            for (int i = 0; i < items.Length; i++)
            {
                float y = box.Y + 12 + i * 18;
                using var pen = new Pen(items[i].Color, 3f);
                if (items[i].Dashed) pen.DashStyle = DashStyle.Dash;
                g.DrawLine(pen, box.X + 10, y, box.X + 34, y);
                g.DrawString(items[i].Label, font, Brushes.Black, box.X + 42, y - 7);
            }
        }
    }
}