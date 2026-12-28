import { useEffect, useMemo, useRef, useState, type CSSProperties, type FormEvent } from 'react';
import * as maplibregl from 'maplibre-gl';
import 'maplibre-gl/dist/maplibre-gl.css';

const API_BASE = 'http://localhost:5022';

type Scheme = {
  id: string;
  name: string;
  geoJsonFile: string;
};

type RouteResponse = {
  schemeId: string;
  origin: string;
  destination: string;
  stops?: string[];
  emergencyMode: boolean;
  blockedEdges?: string[];
  status: string;
  distanceMeters: number | null;
  pathNodes: string[];
  coordinates: number[][];
};

type GraphNode = {
  id: string;
  label: string;
  category: string;
  lon: number;
  lat: number;
};

type GraphEdge = {
  id: string;
  name: string;
  from: string;
  to: string;
  lengthMeters: number;
};

type ParsedSchemeGraph = {
  nodes: GraphNode[];
  edges: GraphEdge[];
  hasLines: boolean;
};

function haversineMeters(a: [number, number], b: [number, number]): number {
  const R = 6371000;
  const toRad = (d: number) => (d * Math.PI) / 180;
  const dLat = toRad(b[1] - a[1]);
  const dLon = toRad(b[0] - a[0]);
  const lat1 = toRad(a[1]);
  const lat2 = toRad(b[1]);
  const h =
    Math.sin(dLat / 2) ** 2 +
    Math.cos(lat1) * Math.cos(lat2) * Math.sin(dLon / 2) ** 2;
  return 2 * R * Math.asin(Math.min(1, Math.sqrt(h)));
}

function parseGeoJsonToGraph(geojson: unknown): ParsedSchemeGraph {
  const nodesMap = new Map<string, GraphNode>();
  const edges: GraphEdge[] = [];
  let hasLines = false;
  let edgeCounter = 1;

  const coordKey = (lon: number, lat: number) => `${lon.toFixed(6)},${lat.toFixed(6)}`;

  const ensureNode = (lon: number, lat: number, label?: string, category = 'Intersection') => {
    const key = coordKey(lon, lat);
    const existing = nodesMap.get(key);
    if (existing) {
      if (label && existing.label.startsWith('Node ')) {
        existing.label = label;
        existing.category = category;
      }
      return existing;
    }
    const idx = nodesMap.size + 1;
    const node: GraphNode = {
      id: String(idx),
      label: label && label.trim() ? label.trim() : `Node ${idx}`,
      category,
      lon,
      lat
    };
    nodesMap.set(key, node);
    return node;
  };

  const addLine = (coords: unknown, name: string) => {
    if (!Array.isArray(coords)) return;
    const pts: [number, number][] = [];
    for (const pt of coords) {
      if (Array.isArray(pt) && pt.length >= 2 && typeof pt[0] === 'number' && typeof pt[1] === 'number') {
        pts.push([pt[0], pt[1]]);
      }
    }
    if (pts.length < 2) return;
    hasLines = true;
    for (let i = 0; i < pts.length - 1; i++) {
      const a = ensureNode(pts[i][0], pts[i][1]);
      const b = ensureNode(pts[i + 1][0], pts[i + 1][1]);
      if (a.id === b.id) continue;
      edges.push({
        id: String(edgeCounter++),
        name: name || `Road ${edgeCounter - 1}`,
        from: a.id,
        to: b.id,
        lengthMeters: Math.round(haversineMeters(pts[i], pts[i + 1]))
      });
    }
  };

  const obj = geojson as {
    type?: string;
    features?: Array<{
      properties?: Record<string, unknown>;
      geometry?: { type?: string; coordinates?: unknown };
    }>;
  };

  if (obj?.type === 'FeatureCollection' && Array.isArray(obj.features)) {
    for (const f of obj.features) {
      const g = f?.geometry;
      if (!g?.type) continue;
      const props = f.properties ?? {};
      const name = typeof props.name === 'string' ? props.name : '';

      if (g.type === 'LineString') {
        addLine(g.coordinates, name);
      } else if (g.type === 'MultiLineString' && Array.isArray(g.coordinates)) {
        for (const line of g.coordinates) addLine(line, name);
      } else if (g.type === 'Point' && Array.isArray(g.coordinates) && g.coordinates.length >= 2) {
        const lon = Number(g.coordinates[0]);
        const lat = Number(g.coordinates[1]);
        if (!Number.isNaN(lon) && !Number.isNaN(lat)) {
          const cat =
            props.amenity || props.leisure || props.tourism ? 'Facility' : 'Intersection';
          ensureNode(lon, lat, name || `POI ${nodesMap.size + 1}`, cat);
        }
      }
    }
  }

  return { nodes: Array.from(nodesMap.values()), edges, hasLines };
}

function extendBoundsFromGeoJson(bounds: maplibregl.LngLatBounds, geometry: unknown): void {
  if (!geometry || typeof geometry !== 'object') return;
  const g = geometry as { coordinates?: unknown };
  const walk = (coords: unknown) => {
    if (!Array.isArray(coords)) return;
    if (coords.length >= 2 && typeof coords[0] === 'number' && typeof coords[1] === 'number') {
      bounds.extend([coords[0], coords[1]]);
      return;
    }
    for (const item of coords) walk(item);
  };
  walk(g.coordinates);
}

function fitMapToGeoJson(map: maplibregl.Map, geojson: unknown): void {
  const bounds = new maplibregl.LngLatBounds();
  const obj = geojson as { type?: string; features?: Array<{ geometry?: unknown }>; geometry?: unknown };
  if (obj?.type === 'FeatureCollection' && Array.isArray(obj.features)) {
    for (const f of obj.features) extendBoundsFromGeoJson(bounds, f.geometry);
  } else if (obj?.type === 'Feature') {
    extendBoundsFromGeoJson(bounds, obj.geometry);
  }
  if (!bounds.isEmpty()) {
    map.fitBounds(bounds, { padding: 48, maxZoom: 15, duration: 600 });
  }
}

export default function App() {
  const mapContainerRef = useRef<HTMLDivElement | null>(null);
  const mapRef = useRef<maplibregl.Map | null>(null);
  const mapLoadedRef = useRef<boolean>(false);
  const markersRef = useRef<maplibregl.Marker[]>([]);

  const [schemes, setSchemes] = useState<Scheme[]>([]);
  const [selectedScheme, setSelectedScheme] = useState<string>('johar-town');
  const [routingMode, setRoutingMode] = useState<string>('shortest-distance');
  const [origin, setOrigin] = useState('');
  const [destination, setDestination] = useState('');
  const [stops, setStops] = useState<string[]>([]);
  const [selectedRoadId, setSelectedRoadId] = useState<string>('');
  const [blockedEdges, setBlockedEdges] = useState<string[]>([]);
  const [emergencyMode, setEmergencyMode] = useState(false);

  const [viewMode, setViewMode] = useState<'auto' | 'map' | 'diagram'>('auto');
  const [showBottlenecks, setShowBottlenecks] = useState(false);
  const [showEmergencyZones, setShowEmergencyZones] = useState(false);
  const [hoveredNodeId, setHoveredNodeId] = useState<string | null>(null);
  const [routeCoords, setRouteCoords] = useState<[number, number][]>([]);

  const [schemeGraph, setSchemeGraph] = useState<ParsedSchemeGraph>({
    nodes: [],
    edges: [],
    hasLines: false
  });
  const [isLoadingRoute, setIsLoadingRoute] = useState(false);
  const [routeSummary, setRouteSummary] = useState<string>('');
  const [routeResult, setRouteResult] = useState<string>('');

  const [zoom, setZoom] = useState(1);
  const [pan, setPan] = useState({ x: 0, y: 0 });
  const dragRef = useRef<{ active: boolean; startX: number; startY: number; origX: number; origY: number }>({
    active: false,
    startX: 0,
    startY: 0,
    origX: 0,
    origY: 0
  });

  const clearRouteOverlay = () => {
    markersRef.current.forEach((m) => m.remove());
    markersRef.current = [];
    setRouteCoords([]);

    const map = mapRef.current;
    if (!map || !mapLoadedRef.current) return;
    const routeSource = map.getSource('route-data') as maplibregl.GeoJSONSource | undefined;
    if (routeSource) {
      routeSource.setData({ type: 'FeatureCollection', features: [] });
    }
  };

  const renderRouteOverlay = (coords: number[][]) => {
    const validCoords = coords.filter(
      (pt): pt is [number, number] =>
        Array.isArray(pt) && pt.length >= 2 && typeof pt[0] === 'number' && typeof pt[1] === 'number'
    );
    setRouteCoords(validCoords);

    const map = mapRef.current;
    if (!map || !mapLoadedRef.current || validCoords.length < 2) return;

    clearRouteOverlay();
    setRouteCoords(validCoords);

    const routeGeoJson: GeoJSON.FeatureCollection = {
      type: 'FeatureCollection',
      features: [
        { type: 'Feature', properties: {}, geometry: { type: 'LineString', coordinates: validCoords } }
      ]
    };

    const existingSource = map.getSource('route-data') as maplibregl.GeoJSONSource | undefined;
    if (existingSource) {
      existingSource.setData(routeGeoJson);
    } else {
      map.addSource('route-data', { type: 'geojson', data: routeGeoJson });
      map.addLayer({
        id: 'route-casing',
        type: 'line',
        source: 'route-data',
        paint: { 'line-color': '#0f172a', 'line-width': 8, 'line-opacity': 0.85 }
      });
      map.addLayer({
        id: 'route-line',
        type: 'line',
        source: 'route-data',
        paint: { 'line-color': '#f59e0b', 'line-width': 4.5 }
      });
    }

    const startMarker = new maplibregl.Marker({ color: '#22c55e' })
      .setLngLat(validCoords[0])
      .setPopup(new maplibregl.Popup({ offset: 24 }).setText('Origin'))
      .addTo(map);
    const endMarker = new maplibregl.Marker({ color: '#ef4444' })
      .setLngLat(validCoords[validCoords.length - 1])
      .setPopup(new maplibregl.Popup({ offset: 24 }).setText('Destination'))
      .addTo(map);
    markersRef.current = [startMarker, endMarker];

    const bounds = new maplibregl.LngLatBounds();
    for (const pt of validCoords) bounds.extend(pt);
    map.fitBounds(bounds, { padding: 64, maxZoom: 16, duration: 600 });
  };

  useEffect(() => {
    fetch(`${API_BASE}/api/schemes`)
      .then((res) => res.json())
      .then((data: Scheme[]) => {
        setSchemes(data);
        if (data.length > 0 && !data.some((s) => s.id === selectedScheme)) {
          setSelectedScheme(data[0].id);
        }
      })
      .catch((err) => setRouteResult(`Failed to load schemes: ${err.message}`));
  }, []);

  useEffect(() => {
    if (!mapContainerRef.current || mapRef.current) return;

    const map = new maplibregl.Map({
      container: mapContainerRef.current,
      style: {
        version: 8,
        sources: {},
        layers: [{ id: 'background', type: 'background', paint: { 'background-color': '#111827' } }]
      },
      center: [74.298, 31.469],
      zoom: 12
    });

    map.addControl(new maplibregl.NavigationControl({ showCompass: true }), 'top-right');
    map.on('load', () => {
      mapLoadedRef.current = true;
    });

    mapRef.current = map;
    return () => {
      clearRouteOverlay();
      map.remove();
      mapRef.current = null;
      mapLoadedRef.current = false;
    };
  }, []);

  useEffect(() => {
    const map = mapRef.current;
    clearRouteOverlay();
    setRouteSummary('');
    setZoom(1);
    setPan({ x: 0, y: 0 });

    const loadGeoJson = async () => {
      const res = await fetch(`${API_BASE}/api/schemes/${selectedScheme}/geojson`);
      if (!res.ok) {
        setSchemeGraph({ nodes: [], edges: [], hasLines: false });
        setRouteSummary(`GeoJSON unavailable (${res.status})`);
        return;
      }
      const geojson = await res.json();
      const parsed = parseGeoJsonToGraph(geojson);
      setSchemeGraph(parsed);
      setSelectedRoadId(parsed.edges[0]?.id ?? '');

      if (map) {
        const applySource = () => {
          mapLoadedRef.current = true;
          const sourceId = 'scheme-data';
          const existing = map.getSource(sourceId) as maplibregl.GeoJSONSource | undefined;
          if (existing) {
            existing.setData(geojson);
          } else {
            map.addSource(sourceId, { type: 'geojson', data: geojson });
            map.addLayer({
              id: 'scheme-lines',
              type: 'line',
              source: sourceId,
              paint: { 'line-color': '#38bdf8', 'line-width': 2, 'line-opacity': 0.85 }
            });
          }
          fitMapToGeoJson(map, geojson);
        };
        if (map.isStyleLoaded()) applySource();
        else map.once('load', applySource);
        map.resize();
      }
    };

    loadGeoJson().catch((err) => setRouteResult(`GeoJSON error: ${err.message}`));
  }, [selectedScheme]);

  const useDiagram = viewMode === 'diagram' || (viewMode === 'auto' && !schemeGraph.hasLines);

  useEffect(() => {
    if (!useDiagram && mapRef.current) {
      mapRef.current.resize();
    }
  }, [useDiagram]);

  const callRouteApi = async (overrideStops?: string[], labelPrefix = 'Route') => {
    setIsLoadingRoute(true);
    setRouteSummary('');

    const cleanedStops = (overrideStops ?? stops).map((s) => s.trim()).filter(Boolean);
    const cleanedBlocked = blockedEdges.map((b) => b.trim()).filter(Boolean);

    try {
      const res = await fetch(`${API_BASE}/api/route`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          schemeId: selectedScheme,
          origin,
          destination,
          stops: cleanedStops,
          emergencyMode: emergencyMode || routingMode === 'emergency',
          blockedEdges: cleanedBlocked
        })
      });
      const data = (await res.json()) as RouteResponse;
      setRouteResult(JSON.stringify(data, null, 2));

      if (data.status === 'Ok' && Array.isArray(data.coordinates) && data.coordinates.length >= 2) {
        const km = data.distanceMeters != null ? `${(data.distanceMeters / 1000).toFixed(2)} km` : 'N/A';
        setRouteSummary(`${labelPrefix} found: ${km} (${data.pathNodes?.length ?? data.coordinates.length} nodes)`);
        renderRouteOverlay(data.coordinates);
      } else {
        clearRouteOverlay();
        setRouteSummary(`Status: ${data.status}`);
      }
    } catch (err) {
      clearRouteOverlay();
      const message = err instanceof Error ? err.message : String(err);
      setRouteSummary('Request failed');
      setRouteResult(`Route error: ${message}`);
    } finally {
      setIsLoadingRoute(false);
    }
  };

  const handleRoute = async (e: FormEvent) => {
    e.preventDefault();
    await callRouteApi(undefined, 'Shortest route');
  };

  const handleFindNearestFacility = () => {
    const facilities = schemeGraph.nodes.filter((n) => n.category === 'Facility');
    if (facilities.length === 0) {
      setRouteSummary('No named facilities found in this GeoJSON');
      return;
    }
    const baseNode = schemeGraph.nodes.find(
      (n) => n.id === origin || n.label.toLowerCase() === origin.trim().toLowerCase()
    );
    const nearest = baseNode
      ? [...facilities].sort(
          (a, b) =>
            haversineMeters([baseNode.lon, baseNode.lat], [a.lon, a.lat]) -
            haversineMeters([baseNode.lon, baseNode.lat], [b.lon, b.lat])
        )[0]
      : facilities[0];

    setDestination(nearest.label);
    setRouteSummary(`Nearest facility: ${nearest.label}`);
  };

  const handleToggleRoadBlock = () => {
    if (!selectedRoadId) return;
    setBlockedEdges((prev) =>
      prev.includes(selectedRoadId) ? prev.filter((id) => id !== selectedRoadId) : [...prev, selectedRoadId]
    );
  };

  const degreeMap = useMemo(() => {
    const deg = new Map<string, number>();
    for (const e of schemeGraph.edges) {
      deg.set(e.from, (deg.get(e.from) ?? 0) + 1);
      deg.set(e.to, (deg.get(e.to) ?? 0) + 1);
    }
    return deg;
  }, [schemeGraph.edges]);

  const sampledNodes = useMemo(() => {
    const all = schemeGraph.nodes;
    if (all.length <= 280) return all;

    const priority = all.filter(
      (n) => n.category === 'Facility' || (degreeMap.get(n.id) ?? 0) >= 3
    );
    const remaining = all.filter(
      (n) => n.category !== 'Facility' && (degreeMap.get(n.id) ?? 0) < 3
    );

    const budget = Math.max(90, 280 - priority.length);
    const step = Math.max(1, Math.floor(remaining.length / budget));
    const picked: GraphNode[] = [...priority.slice(0, 190)];
    for (let i = 0; i < remaining.length && picked.length < 280; i += step) {
      picked.push(remaining[i]);
    }
    return picked;
  }, [schemeGraph.nodes, degreeMap]);

  const { projectedNodes, projectedById, projectCoord } = useMemo(() => {
    const boundsSource = schemeGraph.nodes.length > 0 ? schemeGraph.nodes : sampledNodes;
    if (boundsSource.length === 0 || sampledNodes.length === 0) {
      return {
        projectedNodes: [] as Array<GraphNode & { px: number; py: number }>,
        projectedById: new Map<string, GraphNode & { px: number; py: number }>(),
        projectCoord: (_lon: number, _lat: number) => ({ px: 0, py: 0 })
      };
    }

    const lons = boundsSource.map((n) => n.lon);
    const lats = boundsSource.map((n) => n.lat);
    const minLon = Math.min(...lons);
    const maxLon = Math.max(...lons);
    const minLat = Math.min(...lats);
    const maxLat = Math.max(...lats);
    const spanLon = Math.max(maxLon - minLon, 1e-5);
    const spanLat = Math.max(maxLat - minLat, 1e-5);

    const project = (lon: number, lat: number) => ({
      px: 70 + ((lon - minLon) / spanLon) * 820,
      py: 510 - ((lat - minLat) / spanLat) * 450
    });

    const list = sampledNodes.map((n) => ({ ...n, ...project(n.lon, n.lat) }));
    return {
      projectedNodes: list,
      projectedById: new Map(list.map((n) => [n.id, n])),
      projectCoord: project
    };
  }, [schemeGraph.nodes, sampledNodes]);

  const visibleEdges = useMemo(
    () =>
      schemeGraph.edges
        .filter((e) => projectedById.has(e.from) && projectedById.has(e.to))
        .slice(0, 1500),
    [schemeGraph.edges, projectedById]
  );

  const visibleLabelIds = useMemo(() => {
    const minSpacing = Math.max(18, 56 / zoom);
    const placed: Array<{ px: number; py: number }> = [];
    const ids = new Set<string>();

    const sorted = [...projectedNodes].sort((a, b) => {
      const aPriority =
        a.id === hoveredNodeId ||
        a.label.toLowerCase() === origin.trim().toLowerCase() ||
        a.label.toLowerCase() === destination.trim().toLowerCase() ||
        a.category === 'Facility' ||
        (degreeMap.get(a.id) ?? 0) >= 3
          ? 1
          : 0;
      const bPriority =
        b.id === hoveredNodeId ||
        b.label.toLowerCase() === origin.trim().toLowerCase() ||
        b.label.toLowerCase() === destination.trim().toLowerCase() ||
        b.category === 'Facility' ||
        (degreeMap.get(b.id) ?? 0) >= 3
          ? 1
          : 0;
      return bPriority - aPriority;
    });

    for (const n of sorted) {
      const tooClose = placed.some((p) => Math.hypot(p.px - n.px, p.py - n.py) < minSpacing);
      if (!tooClose) {
        placed.push({ px: n.px, py: n.py });
        ids.add(n.id);
      }
    }
    return ids;
  }, [projectedNodes, zoom, hoveredNodeId, origin, destination, degreeMap]);

  const bottlenecks = useMemo(() => {
    return [...degreeMap.entries()]
      .sort((a, b) => b[1] - a[1])
      .slice(0, 5)
      .map(([id, deg]) => ({ id, deg }));
  }, [degreeMap]);

  const btnStyle = (bg: string, extra?: CSSProperties): CSSProperties => ({
    width: '100%',
    padding: '7px 10px',
    background: bg,
    color: '#fff',
    border: 'none',
    borderRadius: 4,
    cursor: 'pointer',
    fontWeight: 600,
    fontSize: 12,
    ...extra
  });

  const routeSvgPoints = useMemo(
    () =>
      routeCoords
        .map(([lon, lat]) => {
          const p = projectCoord(lon, lat);
          return `${p.px},${p.py}`;
        })
        .join(' '),
    [routeCoords, projectCoord]
  );

  const invZoom = 1 / zoom;

  return (
    <div style={{ display: 'flex', height: '100vh', fontFamily: 'Segoe UI, sans-serif' }}>
      <aside
        style={{
          width: 310,
          padding: 12,
          background: '#0f172a',
          color: '#f8fafc',
          overflowY: 'auto',
          display: 'flex',
          flexDirection: 'column',
          gap: 8
        }}
      >
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
          <h3 style={{ margin: 0, fontSize: 16 }}>SmartHousing Nav</h3>
          <select
            value={viewMode}
            onChange={(e) => setViewMode(e.target.value as 'auto' | 'map' | 'diagram')}
            style={{ fontSize: 11, padding: 3 }}
            title="Map display mode"
          >
            <option value="auto">Auto View</option>
            <option value="diagram">Graph View</option>
            <option value="map">MapLibre</option>
          </select>
        </div>

        <select
          value={selectedScheme}
          onChange={(e) => setSelectedScheme(e.target.value)}
          style={{ width: '100%', padding: 6 }}
        >
          {schemes.map((s) => (
            <option key={s.id} value={s.id}>
              {s.name}
            </option>
          ))}
        </select>

        <select
          value={routingMode}
          onChange={(e) => setRoutingMode(e.target.value)}
          style={{ width: '100%', padding: 6 }}
        >
          <option value="shortest-distance">Shortest Distance (Off-Peak Traffic)</option>
          <option value="congestion">Congestion-Aware Routing</option>
          <option value="emergency">Emergency Priority Routing</option>
        </select>

        <datalist id="scheme-location-suggestions">
          {schemeGraph.nodes.slice(0, 250).map((n) => (
            <option key={n.id} value={n.label} />
          ))}
        </datalist>

        <form onSubmit={handleRoute} style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
          <input
            list="scheme-location-suggestions"
            placeholder="Origin (type for suggestions)"
            value={origin}
            onChange={(e) => setOrigin(e.target.value)}
            style={{ padding: 6 }}
          />
          <input
            list="scheme-location-suggestions"
            placeholder="Destination (type for suggestions)"
            value={destination}
            onChange={(e) => setDestination(e.target.value)}
            style={{ padding: 6 }}
          />

          <button type="submit" disabled={isLoadingRoute} style={btnStyle('#2563eb')}>
            {isLoadingRoute ? 'Calculating...' : 'Find Shortest Route'}
          </button>

          <button type="button" onClick={handleFindNearestFacility} style={btnStyle('#0d9488')}>
            Find Nearest Facility
          </button>

          <div style={{ display: 'grid', gridTemplateColumns: '1fr 1.4fr', gap: 6 }}>
            <button
              type="button"
              onClick={() => setStops((prev) => [...prev, ''])}
              style={btnStyle('#7c3aed')}
            >
              + Add Stop
            </button>
            <button
              type="button"
              onClick={() => callRouteApi(stops, 'Multi-stop route')}
              style={btnStyle('#6d28d9')}
            >
              Optimize Multi-Stop ({stops.filter((s) => s.trim()).length})
            </button>
          </div>

          {stops.map((stop, idx) => (
            <div key={idx} style={{ display: 'flex', gap: 4 }}>
              <input
                list="scheme-location-suggestions"
                placeholder={`Stop ${idx + 1} (suggestion)`}
                value={stop}
                onChange={(e) =>
                  setStops((prev) => prev.map((item, i) => (i === idx ? e.target.value : item)))
                }
                style={{ flex: 1, padding: 5 }}
              />
              <button
                type="button"
                onClick={() => setStops((prev) => prev.filter((_, i) => i !== idx))}
                style={{ padding: '0 8px' }}
              >
                ×
              </button>
            </div>
          ))}

          <select
            value={selectedRoadId}
            onChange={(e) => setSelectedRoadId(e.target.value)}
            style={{ padding: 6 }}
          >
            {schemeGraph.edges.length === 0 ? (
              <option value="">No road edges in GeoJSON</option>
            ) : (
              schemeGraph.edges.slice(0, 80).map((edge) => (
                <option key={edge.id} value={edge.id}>
                  #{edge.id} — {edge.name} ({edge.lengthMeters}m)
                </option>
              ))
            )}
          </select>

          <button type="button" onClick={handleToggleRoadBlock} style={btnStyle('#dc2626')}>
            {blockedEdges.includes(selectedRoadId)
              ? `Unblock Road #${selectedRoadId}`
              : 'Toggle Road Block'}
          </button>

          {blockedEdges.length > 0 && (
            <div style={{ fontSize: 11, color: '#fca5a5' }}>
              Blocked IDs: {blockedEdges.join(', ')}
            </div>
          )}

          <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 6 }}>
            <button
              type="button"
              onClick={() => setShowBottlenecks((v) => !v)}
              style={btnStyle('#d97706')}
            >
              Bottlenecks
            </button>
            <button
              type="button"
              onClick={() => setShowEmergencyZones((v) => !v)}
              style={btnStyle('#be185d')}
            >
              Emergency Zones
            </button>
          </div>

          <label style={{ fontSize: 12 }}>
            <input
              type="checkbox"
              checked={emergencyMode}
              onChange={(e) => setEmergencyMode(e.target.checked)}
            />{' '}
            Emergency Mode
          </label>
        </form>

        {showBottlenecks && (
          <div style={{ background: '#1e293b', padding: 8, borderRadius: 4, fontSize: 12 }}>
            <strong>Top Bottlenecks (by degree)</strong>
            {bottlenecks.length === 0 ? (
              <div>No edges loaded.</div>
            ) : (
              bottlenecks.map((b) => (
                <div key={b.id}>
                  Node {b.id}: {b.deg} connections
                </div>
              ))
            )}
          </div>
        )}

        {showEmergencyZones && (
          <div style={{ background: '#1e293b', padding: 8, borderRadius: 4, fontSize: 12 }}>
            <strong>Emergency Zones</strong>
            <div>Priority corridors enabled when Emergency Mode is active.</div>
          </div>
        )}

        {routeSummary && (
          <div style={{ background: '#1e293b', padding: 8, borderRadius: 4, fontSize: 12, fontWeight: 600 }}>
            {routeSummary}
          </div>
        )}

        <pre style={{ margin: 0, fontSize: 11, whiteSpace: 'pre-wrap' }}>{routeResult}</pre>
      </aside>

      <main style={{ flex: 1, position: 'relative', background: '#f8fafc', overflow: 'hidden' }}>
        <div
          ref={mapContainerRef}
          style={{
            width: '100%',
            height: '100%',
            display: useDiagram ? 'none' : 'block'
          }}
        />

        {useDiagram && (
          <div
            onWheel={(e) => {
              e.preventDefault();
              setZoom((z) => Math.max(0.6, Math.min(8, +(z + (e.deltaY < 0 ? 0.35 : -0.35)).toFixed(2))));
            }}
            onMouseDown={(e) => {
              dragRef.current = {
                active: true,
                startX: e.clientX,
                startY: e.clientY,
                origX: pan.x,
                origY: pan.y
              };
            }}
            onMouseMove={(e) => {
              if (!dragRef.current.active) return;
              setPan({
                x: dragRef.current.origX + (e.clientX - dragRef.current.startX),
                y: dragRef.current.origY + (e.clientY - dragRef.current.startY)
              });
            }}
            onMouseUp={() => {
              dragRef.current.active = false;
            }}
            onDoubleClick={() => {
              setZoom(1);
              setPan({ x: 0, y: 0 });
            }}
            style={{ width: '100%', height: '100%', cursor: 'grab' }}
          >
            <div style={{ position: 'absolute', top: 10, left: 14, fontSize: 12, color: '#475569', zIndex: 2 }}>
              Zoom: {zoom.toFixed(1)}x (Scroll to zoom | Drag to pan | Double-click to reset) — Click node to set Origin/Destination
            </div>
            <svg viewBox="0 0 960 580" style={{ width: '100%', height: '100%' }}>
              <g transform={`translate(${pan.x}, ${pan.y}) scale(${zoom})`}>
                {visibleEdges.map((e) => {
                  const a = projectedById.get(e.from);
                  const b = projectedById.get(e.to);
                  if (!a || !b) return null;
                  const blocked = blockedEdges.includes(e.id);
                  return (
                    <line
                      key={e.id}
                      x1={a.px}
                      y1={a.py}
                      x2={b.px}
                      y2={b.py}
                      stroke={blocked ? '#dc2626' : '#94a3b8'}
                      strokeWidth={(blocked ? 3 : 1.5) * invZoom}
                      strokeDasharray={blocked ? '5 4' : undefined}
                    />
                  );
                })}

                {routeSvgPoints && (
                  <polyline
                    points={routeSvgPoints}
                    fill="none"
                    stroke="#f59e0b"
                    strokeWidth={4.5 * invZoom}
                    strokeLinecap="round"
                    strokeLinejoin="round"
                  />
                )}

                {projectedNodes.map((n) => {
                  const showLabel = visibleLabelIds.has(n.id);
                  const isFacility = n.category === 'Facility';
                  const r = (isFacility ? 6.5 : 4.5) * invZoom;
                  return (
                    <g
                      key={n.id}
                      transform={`translate(${n.px}, ${n.py})`}
                      onMouseEnter={() => setHoveredNodeId(n.id)}
                      onMouseLeave={() => setHoveredNodeId(null)}
                      onClick={() => {
                        if (!origin) setOrigin(n.label);
                        else if (!destination) setDestination(n.label);
                        else setOrigin(n.label);
                      }}
                      style={{ cursor: 'pointer' }}
                    >
                      <circle
                        cx={0}
                        cy={0}
                        r={r}
                        fill={isFacility ? '#0d9488' : '#0f172a'}
                        stroke="#fff"
                        strokeWidth={1.4 * invZoom}
                      />
                      {showLabel && (
                        <text
                          x={8 * invZoom}
                          y={3.5 * invZoom}
                          fontSize={11 * invZoom}
                          fontWeight={isFacility || n.id === hoveredNodeId ? 600 : 400}
                          fill="#0f172a"
                        >
                          {n.label}
                        </text>
                      )}
                    </g>
                  );
                })}
              </g>
            </svg>
          </div>
        )}
      </main>
    </div>
  );
}