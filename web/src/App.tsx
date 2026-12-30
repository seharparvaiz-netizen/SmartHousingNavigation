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

type RouteStats = {
  distanceMeters: number;
  nodesCount: number;
  elapsedMs: number;
  etaMinutes: number;
  algorithm: string;
};

type AlternateRouteInfo = {
  coords: [number, number][];
  distanceMeters: number;
  etaMinutes: number;
  deltaPercent: number | null;
  penalizedEdgeId: string;
  status: string;
};

type BenchmarkResult = {
  dijkstra: RouteStats | null;
  astar: RouteStats | null;
  agreement: boolean;
  fasterAlgorithm: string;
};

type BlockAction = {
  edgeId: string;
  previousBlocked: boolean;
};

type NodeKind =
  | 'house'
  | 'restaurant'
  | 'hospital'
  | 'hotel'
  | 'school'
  | 'mosque'
  | 'park'
  | 'shop'
  | 'gate'
  | 'club'
  | 'hub'
  | 'intersection';

type GraphNode = {
  id: string;
  label: string;
  category: string;
  kind: NodeKind;
  lon: number;
  lat: number;
};

type GraphEdge = {
  id: string;
  name: string;
  isNamed: boolean;
  from: string;
  to: string;
  lengthMeters: number;
};

type ParsedSchemeGraph = {
  nodes: GraphNode[];
  edges: GraphEdge[];
  hasLines: boolean;
};

const NODE_STYLE: Record<NodeKind, { color: string; badge: string; label: string }> = {
  house: { color: '#2563eb', badge: '', label: 'House' },
  restaurant: { color: '#e11d48', badge: 'R', label: 'Restaurant' },
  hospital: { color: '#dc2626', badge: '+', label: 'Hospital' },
  hotel: { color: '#ea580c', badge: 'H', label: 'Hotel' },
  school: { color: '#7c3aed', badge: 'S', label: 'School' },
  mosque: { color: '#059669', badge: 'M', label: 'Mosque' },
  park: { color: '#16a34a', badge: 'P', label: 'Park' },
  shop: { color: '#d97706', badge: 'C', label: 'Commercial' },
  gate: { color: '#1e293b', badge: 'O', label: 'Gate' },
  club: { color: '#0d9488', badge: 'G', label: 'Club' },
  hub: { color: '#2563eb', badge: 'O', label: 'Landmark' },
  intersection: { color: '#3b82f6', badge: '', label: 'Road Node' }
};

function detectNodeKind(props: Record<string, unknown>, name: string): NodeKind {
  const n = name.toLowerCase();
  const amenity = String(props.amenity ?? '').toLowerCase();
  const tourism = String(props.tourism ?? '').toLowerCase();
  const leisure = String(props.leisure ?? '').toLowerCase();
  const shop = String(props.shop ?? '').toLowerCase();
  const building = String(props.building ?? '').toLowerCase();
  const highway = String(props.highway ?? '').toLowerCase();

  if (
    amenity === 'hospital' ||
    amenity === 'clinic' ||
    amenity === 'pharmacy' ||
    amenity === 'dentist' ||
    n.includes('hospital') ||
    n.includes('clinic') ||
    n.includes('dental') ||
    n.includes('medical')
  ) {
    return 'hospital';
  }
  if (
    tourism === 'hotel' ||
    tourism === 'hostel' ||
    n.includes('hotel') ||
    n.includes('hostel') ||
    n.includes('inn')
  ) {
    return 'hotel';
  }
  if (
    amenity === 'restaurant' ||
    amenity === 'cafe' ||
    amenity === 'fast_food' ||
    n.includes('restaurant') ||
    n.includes('cafe') ||
    n.includes('food') ||
    n.includes('burger') ||
    n.includes('pizza')
  ) {
    return 'restaurant';
  }
  if (
    amenity === 'school' ||
    amenity === 'college' ||
    amenity === 'university' ||
    n.includes('school') ||
    n.includes('college') ||
    n.includes('university') ||
    n.includes('lacas') ||
    n.includes('academy')
  ) {
    return 'school';
  }
  if (
    amenity === 'place_of_worship' ||
    n.includes('mosque') ||
    n.includes('masjid') ||
    n.includes('jamia')
  ) {
    return 'mosque';
  }
  if (
    leisure === 'park' ||
    leisure === 'garden' ||
    leisure === 'playground' ||
    n.includes('park') ||
    n.includes('garden')
  ) {
    return 'park';
  }
  if (
    leisure === 'golf_course' ||
    n.includes('golf') ||
    n.includes('country club') ||
    n.includes('club')
  ) {
    return 'club';
  }
  if (
    shop !== '' ||
    amenity === 'marketplace' ||
    amenity === 'bank' ||
    amenity === 'fuel' ||
    n.includes('mall') ||
    n.includes('commercial') ||
    n.includes('market') ||
    n.includes('mart') ||
    n.includes('plaza')
  ) {
    return 'shop';
  }
  if (n.includes('gate') || n.includes('chowk') || highway === 'gate') {
    return 'gate';
  }
  if (
    building === 'house' ||
    building === 'residential' ||
    building === 'apartments' ||
    n.includes('house') ||
    n.includes('block') ||
    n.includes('sector')
  ) {
    return 'house';
  }
  if (name.trim().length > 0 && !name.startsWith('Node ')) {
    return 'hub';
  }
  return 'intersection';
}

const PIN_COLORS = ['#2563eb', '#16a34a', '#dc2626', '#0ea5e9', '#64748b'];

function getPinColor(n: GraphNode): string {
  const num = Number(n.id) || 0;
  return PIN_COLORS[num % PIN_COLORS.length];
}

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

function extractRoadName(props: Record<string, unknown>, edgeId: number): { name: string; isNamed: boolean } {
  const candidates = [props.name, props['name:en'], props.ref, props['addr:street'], props.street];
  for (const val of candidates) {
    if (typeof val === 'string' && val.trim().length > 0) {
      return { name: val.trim(), isNamed: true };
    }
  }
  const highway =
    typeof props.highway === 'string' && props.highway.trim().length > 0
      ? props.highway.trim().replace(/_/g, ' ')
      : 'Road';
  return { name: `${highway} #${edgeId}`, isNamed: false };
}

function parseGeoJsonToGraph(geojson: unknown): ParsedSchemeGraph {
  const nodesMap = new Map<string, GraphNode>();
  const edges: GraphEdge[] = [];
  let hasLines = false;
  let edgeCounter = 1;

  const coordKey = (lon: number, lat: number) => `${lon.toFixed(6)},${lat.toFixed(6)}`;

  const ensureNode = (
    lon: number,
    lat: number,
    label?: string,
    kind: NodeKind = 'intersection',
    category = 'Intersection'
  ) => {
    const key = coordKey(lon, lat);
    const existing = nodesMap.get(key);
    if (existing) {
      if (label && existing.label.startsWith('Node ')) {
        existing.label = label.trim();
        existing.category = category;
        existing.kind = kind;
      } else if (kind !== 'intersection' && existing.kind === 'intersection') {
        existing.kind = kind;
        existing.category = category;
      }
      return existing;
    }
    const idx = nodesMap.size + 1;
    const node: GraphNode = {
      id: String(idx),
      label: label && label.trim() ? label.trim() : `Node ${idx}`,
      category,
      kind,
      lon,
      lat
    };
    nodesMap.set(key, node);
    return node;
  };

  const addLine = (coords: unknown, props: Record<string, unknown>) => {
    if (!Array.isArray(coords)) return;
    const pts: [number, number][] = [];
    for (const pt of coords) {
      if (Array.isArray(pt) && pt.length >= 2 && typeof pt[0] === 'number' && typeof pt[1] === 'number') {
        pts.push([pt[0], pt[1]]);
      }
    }
    if (pts.length < 2) return;
    hasLines = true;
    const rawName = typeof props.name === 'string' ? props.name : '';
    const lineKind = detectNodeKind(props, rawName);

    for (let i = 0; i < pts.length - 1; i++) {
      const a = ensureNode(pts[i][0], pts[i][1], undefined, lineKind === 'house' ? 'house' : 'intersection');
      const b = ensureNode(pts[i + 1][0], pts[i + 1][1], undefined, lineKind === 'house' ? 'house' : 'intersection');
      if (a.id === b.id) continue;
      const edgeId = edgeCounter++;
      const extracted = extractRoadName(props, edgeId);
      edges.push({
        id: String(edgeId),
        name: extracted.name,
        isNamed: extracted.isNamed,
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
        addLine(g.coordinates, props);
      } else if (g.type === 'MultiLineString' && Array.isArray(g.coordinates)) {
        for (const line of g.coordinates) addLine(line, props);
      } else if (g.type === 'Point' && Array.isArray(g.coordinates) && g.coordinates.length >= 2) {
        const lon = Number(g.coordinates[0]);
        const lat = Number(g.coordinates[1]);
        if (!Number.isNaN(lon) && !Number.isNaN(lat)) {
          const kind = detectNodeKind(props, name);
          const cat = kind !== 'intersection' && kind !== 'house' ? 'Facility' : 'Intersection';
          ensureNode(lon, lat, name || `POI ${nodesMap.size + 1}`, kind, cat);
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
  const [aiPrompt, setAiPrompt] = useState('');
  const [isParsingAi, setIsParsingAi] = useState(false);
  const [origin, setOrigin] = useState('');
  const [destination, setDestination] = useState('');
  const [stops, setStops] = useState<string[]>([]);
  const [selectedRoadId, setSelectedRoadId] = useState<string>('');
  const [blockedEdges, setBlockedEdges] = useState<string[]>([]);
  const [blockHistory, setBlockHistory] = useState<BlockAction[]>([]);
  const [isUpdatingBlock, setIsUpdatingBlock] = useState(false);
  const [emergencyMode, setEmergencyMode] = useState(false);

  const [viewMode, setViewMode] = useState<'auto' | 'map' | 'diagram'>('diagram');
  const [showRoadNames, setShowRoadNames] = useState(true);
  const [showBottlenecks, setShowBottlenecks] = useState(false);
  const [showEmergencyZones, setShowEmergencyZones] = useState(false);
  const [hoveredNodeId, setHoveredNodeId] = useState<string | null>(null);
  const [routeCoords, setRouteCoords] = useState<[number, number][]>([]);

  const [schemeGraph, setSchemeGraph] = useState<ParsedSchemeGraph>({ nodes: [], edges: [], hasLines: false });
  const [isLoadingRoute, setIsLoadingRoute] = useState(false);
  const [routeSummary, setRouteSummary] = useState<string>('');
  const [routeResult, setRouteResult] = useState<string>('');
  const [showRouteJson, setShowRouteJson] = useState(false);
  const [showDirections, setShowDirections] = useState(false);
  const [routePathNodes, setRoutePathNodes] = useState<string[]>([]);
  const [routeStats, setRouteStats] = useState<RouteStats | null>(null);

  const [alternateRoute, setAlternateRoute] = useState<AlternateRouteInfo | null>(null);
  const [isLoadingAlternate, setIsLoadingAlternate] = useState(false);
  const [showAlternateRoute, setShowAlternateRoute] = useState(false);
  const [lastRouteStops, setLastRouteStops] = useState<string[]>([]);

  const [benchmark, setBenchmark] = useState<BenchmarkResult | null>(null);
  const [isBenchmarking, setIsBenchmarking] = useState(false);

  const [zoom, setZoom] = useState(1);
  const [pan, setPan] = useState({ x: 0, y: 0 });
  const dragRef = useRef<{ active: boolean; startX: number; startY: number; origX: number; origY: number }>({
    active: false,
    startX: 0,
    startY: 0,
    origX: 0,
    origY: 0
  });

  const clearAlternateOverlay = () => {
    setAlternateRoute(null);
    setShowAlternateRoute(false);

    const map = mapRef.current;
    if (!map || !mapLoadedRef.current) return;
    const altSource = map.getSource('alt-route-data') as maplibregl.GeoJSONSource | undefined;
    if (altSource) {
      altSource.setData({ type: 'FeatureCollection', features: [] });
    }
  };

  const renderAlternateOverlay = (coords: [number, number][]) => {
    const map = mapRef.current;
    if (!map || !mapLoadedRef.current || coords.length < 2) return;

    const altGeoJson: GeoJSON.FeatureCollection = {
      type: 'FeatureCollection',
      features: [
        {
          type: 'Feature',
          properties: {},
          geometry: { type: 'LineString', coordinates: coords }
        }
      ]
    };

    const existingSource = map.getSource('alt-route-data') as maplibregl.GeoJSONSource | undefined;
    if (existingSource) {
      existingSource.setData(altGeoJson);
    } else {
      map.addSource('alt-route-data', { type: 'geojson', data: altGeoJson });
      map.addLayer({
        id: 'alt-route-line',
        type: 'line',
        source: 'alt-route-data',
        paint: {
          'line-color': '#d97706',
          'line-width': 4,
          'line-dasharray': [2, 1.5],
          'line-opacity': 0.92
        }
      });
    }
  };

  const clearRouteOverlay = () => {
    markersRef.current.forEach((m) => m.remove());
    markersRef.current = [];
    setRouteCoords([]);
    clearAlternateOverlay();

    const map = mapRef.current;
    if (!map || !mapLoadedRef.current) return;
    const routeSource = map.getSource('route-data') as maplibregl.GeoJSONSource | undefined;
    if (routeSource) {
      routeSource.setData({ type: 'FeatureCollection', features: [] });
    }
  };

  const handleClearRoute = () => {
    setOrigin('');
    setDestination('');
    setStops([]);
    setLastRouteStops([]);
    setRouteSummary('');
    setRouteResult('');
    setRouteStats(null);
    setRoutePathNodes([]);
    setShowDirections(false);
    setBenchmark(null);
    clearRouteOverlay();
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
        {
          type: 'Feature',
          properties: {},
          geometry: { type: 'LineString', coordinates: validCoords }
        }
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
        paint: { 'line-color': '#16a34a', 'line-width': 5 }
      });
    }

    const startMarker = new maplibregl.Marker({ color: '#16a34a' })
      .setLngLat(validCoords[0])
      .setPopup(new maplibregl.Popup({ offset: 24 }).setText('Origin'))
      .addTo(map);
    const endMarker = new maplibregl.Marker({ color: '#dc2626' })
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
    fetch(`${API_BASE}/api/blocked-roads/${encodeURIComponent(selectedScheme)}`)
      .then((res) => (res.ok ? res.json() : { blockedEdges: [] }))
      .then((data: { blockedEdges?: string[] }) => {
        setBlockedEdges(Array.isArray(data.blockedEdges) ? data.blockedEdges : []);
      })
      .catch(() => {});
  }, [selectedScheme]);

  useEffect(() => {
    if (!mapContainerRef.current || mapRef.current) return;

    const map = new maplibregl.Map({
      container: mapContainerRef.current,
      style: {
        version: 8,
        sources: {},
        layers: [{ id: 'background', type: 'background', paint: { 'background-color': '#f8fafc' } }]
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
    setOrigin('');
    setDestination('');
    setStops([]);
    setLastRouteStops([]);
    setBlockHistory([]);
    setRouteSummary('');
    setRouteResult('');
    setRouteStats(null);
    setRoutePathNodes([]);
    setShowDirections(false);
    setBenchmark(null);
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
              paint: { 'line-color': '#94a3b8', 'line-width': 2.0, 'line-opacity': 0.9 }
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

  const degreeMap = useMemo(() => {
    const deg = new Map<string, number>();
    for (const e of schemeGraph.edges) {
      deg.set(e.from, (deg.get(e.from) ?? 0) + 1);
      deg.set(e.to, (deg.get(e.to) ?? 0) + 1);
    }
    return deg;
  }, [schemeGraph.edges]);

  const edgeById = useMemo(
    () => new Map<string, GraphEdge>(schemeGraph.edges.map((e) => [e.id, e])),
    [schemeGraph.edges]
  );

  const edgeByPair = useMemo(() => {
    const pairMap = new Map<string, GraphEdge>();
    for (const e of schemeGraph.edges) {
      pairMap.set(`${e.from}-${e.to}`, e);
      pairMap.set(`${e.to}-${e.from}`, e);
    }
    return pairMap;
  }, [schemeGraph.edges]);

  const nodeByKey = useMemo(() => {
    const map = new Map<string, GraphNode>();
    for (const n of schemeGraph.nodes) {
      map.set(n.id, n);
      map.set(n.label.toLowerCase(), n);
    }
    return map;
  }, [schemeGraph.nodes]);

  const callRouteApi = async (
    overrideStops?: string[],
    labelPrefix = 'Route',
    overrideBlocked?: string[]
  ) => {
    setIsLoadingRoute(true);
    setRouteSummary('');
    setBenchmark(null);
    clearAlternateOverlay();

    const cleanedStops = (overrideStops ?? stops).map((s) => s.trim()).filter(Boolean);
    setLastRouteStops(cleanedStops);
    const cleanedBlocked = (overrideBlocked ?? blockedEdges).map((b) => b.trim()).filter(Boolean);
    const isEmergency = emergencyMode || routingMode === 'emergency';

    const t0 = performance.now();
    try {
      const res = await fetch(`${API_BASE}/api/route`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          schemeId: selectedScheme,
          origin,
          destination,
          stops: cleanedStops,
          emergencyMode: isEmergency,
          blockedEdges: cleanedBlocked
        })
      });
      const data = (await res.json()) as RouteResponse;
      const elapsedMs = +(performance.now() - t0).toFixed(1);
      setRouteResult(JSON.stringify(data, null, 2));

      if (data.status === 'Ok' && Array.isArray(data.coordinates) && data.coordinates.length >= 2) {
        const distM = data.distanceMeters ?? 0;
        const nodesCount = data.pathNodes?.length ?? data.coordinates.length;
        const km = data.distanceMeters != null ? `${(distM / 1000).toFixed(2)} km` : 'N/A';
        const speedKmh = isEmergency ? 60 : routingMode === 'congestion' ? 20 : 40;
        const etaMinutes = +(((distM / 1000) / speedKmh) * 60).toFixed(1);

        setRoutePathNodes(Array.isArray(data.pathNodes) ? data.pathNodes : []);
        setRouteStats({
          distanceMeters: distM,
          nodesCount,
          elapsedMs,
          etaMinutes,
          algorithm: isEmergency
            ? 'Priority A* / Dijkstra'
            : routingMode === 'congestion'
            ? 'Congestion-Weighted Shortest Path'
            : 'Shortest Path (Dijkstra / A*)'
        });
        setRouteSummary(`${labelPrefix} found: ${km} (${nodesCount} nodes)`);
        renderRouteOverlay(data.coordinates);
      } else {
        setRouteStats(null);
        setRoutePathNodes([]);
        clearRouteOverlay();
        setRouteSummary(`Status: ${data.status}`);
      }
    } catch (err) {
      setRouteStats(null);
      setRoutePathNodes([]);
      clearRouteOverlay();
      const message = err instanceof Error ? err.message : String(err);
      setRouteSummary('Request failed');
      setRouteResult(`Route error: ${message}`);
    } finally {
      setIsLoadingRoute(false);
    }
  };

  const handleComputeAlternateRoute = async () => {
    if (!routeStats || !origin.trim() || !destination.trim() || isLoadingAlternate) return;

    if (alternateRoute && showAlternateRoute) {
      setShowAlternateRoute(false);
      const map = mapRef.current;
      const altSource = map?.getSource('alt-route-data') as maplibregl.GeoJSONSource | undefined;
      if (map && mapLoadedRef.current && altSource) {
        altSource.setData({ type: 'FeatureCollection', features: [] });
      }
      return;
    }

    if (alternateRoute && !showAlternateRoute) {
      setShowAlternateRoute(true);
      renderAlternateOverlay(alternateRoute.coords);
      return;
    }

    setIsLoadingAlternate(true);
    try {
      let candidateEdgeId = selectedRoadId;
      let bestLen = -1;
      for (let i = 0; i < routePathNodes.length - 1; i++) {
        const a = nodeByKey.get(routePathNodes[i]) ?? nodeByKey.get(routePathNodes[i].toLowerCase());
        const b = nodeByKey.get(routePathNodes[i + 1]) ?? nodeByKey.get(routePathNodes[i + 1].toLowerCase());
        const edge = a && b ? edgeByPair.get(`${a.id}-${b.id}`) : undefined;
        if (edge && !blockedEdges.includes(edge.id) && edge.lengthMeters > bestLen) {
          bestLen = edge.lengthMeters;
          candidateEdgeId = edge.id;
        }
      }

      const penalizedBlocked = candidateEdgeId
        ? Array.from(new Set([...blockedEdges, candidateEdgeId]))
        : blockedEdges;

      const isEmergency = emergencyMode || routingMode === 'emergency';
      const res = await fetch(`${API_BASE}/api/route`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          schemeId: selectedScheme,
          origin,
          destination,
          stops: lastRouteStops,
          emergencyMode: isEmergency,
          blockedEdges: penalizedBlocked
        })
      });

      const data = (await res.json()) as RouteResponse;
      const validCoords = Array.isArray(data.coordinates)
        ? data.coordinates.filter(
            (pt): pt is [number, number] =>
              Array.isArray(pt) && pt.length >= 2 && typeof pt[0] === 'number' && typeof pt[1] === 'number'
          )
        : [];

      if (data.status === 'Ok' && validCoords.length >= 2 && data.distanceMeters != null) {
        const altDist = data.distanceMeters;
        const speedKmh = isEmergency ? 60 : routingMode === 'congestion' ? 20 : 40;
        const altEta = +(((altDist / 1000) / speedKmh) * 60).toFixed(1);
        const deltaPercent =
          routeStats.distanceMeters > 0
            ? +(((altDist - routeStats.distanceMeters) / routeStats.distanceMeters) * 100).toFixed(1)
            : null;

        const info: AlternateRouteInfo = {
          coords: validCoords,
          distanceMeters: altDist,
          etaMinutes: altEta,
          deltaPercent,
          penalizedEdgeId: candidateEdgeId,
          status: 'Ok'
        };
        setAlternateRoute(info);
        setShowAlternateRoute(true);
        renderAlternateOverlay(validCoords);
      } else {
        setAlternateRoute({
          coords: [],
          distanceMeters: 0,
          etaMinutes: 0,
          deltaPercent: null,
          penalizedEdgeId: candidateEdgeId,
          status: data.status || 'No alternate detour'
        });
        setShowAlternateRoute(true);
      }
    } catch {
      setRouteSummary('Alternate route check failed');
    } finally {
      setIsLoadingAlternate(false);
    }
  };

  const runAlgorithmQuery = async (algorithm: 'dijkstra' | 'a-star'): Promise<RouteStats | null> => {
    const isEmergency = emergencyMode || routingMode === 'emergency';
    const speedKmh = isEmergency ? 60 : routingMode === 'congestion' ? 20 : 40;
    const t0 = performance.now();

    const res = await fetch(`${API_BASE}/api/route`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        schemeId: selectedScheme,
        origin,
        destination,
        stops: lastRouteStops,
        emergencyMode: isEmergency,
        blockedEdges,
        algorithm
      })
    });

    const elapsedMs = +(performance.now() - t0).toFixed(1);
    if (!res.ok) return null;

    const data = (await res.json()) as RouteResponse;
    if (data.status !== 'Ok' || data.distanceMeters == null) return null;

    const distM = data.distanceMeters;
    return {
      distanceMeters: distM,
      nodesCount: data.pathNodes?.length ?? data.coordinates?.length ?? 0,
      elapsedMs,
      etaMinutes: +(((distM / 1000) / speedKmh) * 60).toFixed(1),
      algorithm: algorithm === 'a-star' ? 'A* (Euclidean Heuristic)' : 'Dijkstra'
    };
  };

  const handleRunBenchmark = async () => {
    if (!origin.trim() || !destination.trim() || isBenchmarking) return;
    setIsBenchmarking(true);
    try {
      const [dijkstra, astar] = await Promise.all([
        runAlgorithmQuery('dijkstra'),
        runAlgorithmQuery('a-star')
      ]);

      const agreement =
        dijkstra != null &&
        astar != null &&
        Math.abs(dijkstra.distanceMeters - astar.distanceMeters) < 1;

      const fasterAlgorithm =
        dijkstra && astar
          ? astar.elapsedMs <= dijkstra.elapsedMs
            ? `A* (${(dijkstra.elapsedMs - astar.elapsedMs).toFixed(1)} ms faster)`
            : `Dijkstra (${(astar.elapsedMs - dijkstra.elapsedMs).toFixed(1)} ms faster)`
          : 'N/A';

      setBenchmark({ dijkstra, astar, agreement, fasterAlgorithm });
    } catch {
      setRouteSummary('Benchmark request failed');
    } finally {
      setIsBenchmarking(false);
    }
  };

  const handleAiParseRoute = async () => {
    if (!aiPrompt.trim()) return;
    setIsParsingAi(true);
    try {
      const res = await fetch(`${API_BASE}/api/ai/parse-route`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ prompt: aiPrompt.trim() })
      });
      if (!res.ok) {
        setRouteSummary(`AI parse failed (${res.status})`);
        return;
      }
      const parsed = (await res.json()) as {
        origin?: string;
        destination?: string;
        emergencyMode?: boolean;
      };
      if (parsed.origin) setOrigin(parsed.origin);
      if (parsed.destination) setDestination(parsed.destination);
      if (typeof parsed.emergencyMode === 'boolean') {
        setEmergencyMode(parsed.emergencyMode);
        if (parsed.emergencyMode) setRoutingMode('emergency');
      }
      setRouteSummary('AI filled Origin & Destination');
    } catch {
      setRouteSummary('AI request failed');
    } finally {
      setIsParsingAi(false);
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

  const setRoadBlockState = async (edgeId: string, blocked: boolean, recordHistory = true) => {
    if (!edgeId || isUpdatingBlock) return;
    const previousBlocked = blockedEdges;
    const wasBlocked = previousBlocked.includes(edgeId);
    const optimisticBlocked = blocked
      ? wasBlocked
        ? previousBlocked
        : [...previousBlocked, edgeId]
      : previousBlocked.filter((id) => id !== edgeId);

    setIsUpdatingBlock(true);
    setBlockedEdges(optimisticBlocked);

    try {
      const res = await fetch(`${API_BASE}/api/blocked-roads`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          schemeId: selectedScheme,
          edgeId,
          blocked
        })
      });

      if (!res.ok) {
        setBlockedEdges(previousBlocked);
        setRouteResult(`Failed to persist road block (HTTP ${res.status}).`);
        return;
      }

      const data = (await res.json()) as { blockedEdges?: string[] };
      const finalBlocked = Array.isArray(data.blockedEdges) ? data.blockedEdges : optimisticBlocked;
      setBlockedEdges(finalBlocked);

      if (recordHistory && wasBlocked !== blocked) {
        setBlockHistory((prev) => [...prev, { edgeId, previousBlocked: wasBlocked }]);
      }

      if (origin.trim() && destination.trim()) {
        await callRouteApi(undefined, 'Rerouted', finalBlocked);
      }
    } catch (err) {
      setBlockedEdges(previousBlocked);
      setRouteResult(
        `Failed to persist road block: ${err instanceof Error ? err.message : String(err)}`
      );
    } finally {
      setIsUpdatingBlock(false);
    }
  };

  const handleToggleRoadBlock = async () => {
    if (!selectedRoadId) return;
    const nextBlocked = !blockedEdges.includes(selectedRoadId);
    await setRoadBlockState(selectedRoadId, nextBlocked, true);
  };

  const handleUnblockRoad = async (edgeId: string) => {
    await setRoadBlockState(edgeId, false, true);
  };

  const handleUndoBlock = async () => {
    const last = blockHistory[blockHistory.length - 1];
    if (!last || isUpdatingBlock) return;
    setBlockHistory((prev) => prev.slice(0, -1));
    setSelectedRoadId(last.edgeId);
    await setRoadBlockState(last.edgeId, last.previousBlocked, false);
  };

  const directionsSteps = useMemo(() => {
    if (routePathNodes.length < 2) return [] as Array<{ text: string; meters: number }>;

    const steps: Array<{ text: string; meters: number }> = [];
    let currentRoad = '';
    let currentMeters = 0;

    for (let i = 0; i < routePathNodes.length - 1; i++) {
      const a = nodeByKey.get(routePathNodes[i]) ?? nodeByKey.get(routePathNodes[i].toLowerCase());
      const b = nodeByKey.get(routePathNodes[i + 1]) ?? nodeByKey.get(routePathNodes[i + 1].toLowerCase());
      const edge = a && b ? edgeByPair.get(`${a.id}-${b.id}`) : undefined;
      const roadName = edge?.name ?? 'Connecting road';
      const segLen = edge?.lengthMeters ?? 0;

      if (roadName === currentRoad) {
        currentMeters += segLen;
      } else {
        if (currentRoad) {
          steps.push({ text: `Take ${currentRoad}`, meters: currentMeters });
        }
        currentRoad = roadName;
        currentMeters = segLen;
      }
    }

    if (currentRoad) {
      steps.push({ text: `Take ${currentRoad}`, meters: currentMeters });
    }

    return steps;
  }, [routePathNodes, nodeByKey, edgeByPair]);

  const locationSuggestions = useMemo(() => {
    return schemeGraph.nodes
      .filter((n) => !n.label.startsWith('POI '))
      .sort((a, b) => {
        const aIsNode = a.label.startsWith('Node ') ? 1 : 0;
        const bIsNode = b.label.startsWith('Node ') ? 1 : 0;
        if (aIsNode !== bIsNode) return aIsNode - bIsNode;
        return Number(a.id) - Number(b.id);
      })
      .slice(0, 1000);
  }, [schemeGraph.nodes]);

  const { projectedNodes, projectedById, projectCoord } = useMemo(() => {
    const all = schemeGraph.nodes;
    if (all.length === 0) {
      return {
        projectedNodes: [] as Array<GraphNode & { px: number; py: number }>,
        projectedById: new Map<string, GraphNode & { px: number; py: number }>(),
        projectCoord: (_lon: number, _lat: number) => ({ px: 0, py: 0 })
      };
    }

    const lons = all.map((n) => n.lon);
    const lats = all.map((n) => n.lat);
    const minLon = Math.min(...lons);
    const maxLon = Math.max(...lons);
    const minLat = Math.min(...lats);
    const maxLat = Math.max(...lats);
    const spanLon = Math.max(maxLon - minLon, 1e-5);
    const spanLat = Math.max(maxLat - minLat, 1e-5);

    const project = (lon: number, lat: number) => ({
      px: 60 + ((lon - minLon) / spanLon) * 840,
      py: 520 - ((lat - minLat) / spanLat) * 460
    });

    const list = all.map((n) => ({ ...n, ...project(n.lon, n.lat) }));
    return {
      projectedNodes: list,
      projectedById: new Map(list.map((n) => [n.id, n])),
      projectCoord: project
    };
  }, [schemeGraph.nodes]);

  const visibleLabelIds = useMemo(() => {
    const minSpacing = Math.max(20, 68 / Math.sqrt(zoom));
    const placed: Array<{ px: number; py: number }> = [];
    const ids = new Set<string>();

    const candidates = projectedNodes.filter((n) => {
      const isSelected =
        n.label.toLowerCase() === origin.trim().toLowerCase() ||
        n.label.toLowerCase() === destination.trim().toLowerCase() ||
        n.id === hoveredNodeId;
      const isLandmark = n.kind !== 'intersection' && n.kind !== 'house' && !n.label.startsWith('Node ');
      return isSelected || isLandmark;
    });

    candidates.sort((a, b) => {
      const aPri = a.id === hoveredNodeId ? 2 : a.kind !== 'intersection' ? 1 : 0;
      const bPri = b.id === hoveredNodeId ? 2 : b.kind !== 'intersection' ? 1 : 0;
      return bPri - aPri;
    });

    for (const n of candidates) {
      const tooClose = placed.some((p) => Math.hypot(p.px - n.px, p.py - n.py) < minSpacing);
      if (!tooClose) {
        placed.push({ px: n.px, py: n.py });
        ids.add(n.id);
      }
    }
    return ids;
  }, [projectedNodes, zoom, hoveredNodeId, origin, destination]);

  const roadLabels = useMemo(() => {
    if (!showRoadNames || schemeGraph.edges.length === 0) {
      return [] as Array<{
        id: string;
        name: string;
        mx: number;
        my: number;
        angle: number;
        blocked: boolean;
        selected: boolean;
        isNamed: boolean;
      }>;
    }

    const grouped = new Map<
      string,
      {
        name: string;
        isNamed: boolean;
        segments: Array<{
          edge: GraphEdge;
          a: GraphNode & { px: number; py: number };
          b: GraphNode & { px: number; py: number };
          len: number;
        }>;
      }
    >();

    for (const edge of schemeGraph.edges) {
      const a = projectedById.get(edge.from);
      const b = projectedById.get(edge.to);
      if (!a || !b) continue;
      const len = Math.hypot(b.px - a.px, b.py - a.py);
      if (len < 4) continue;

      const isBlockedOrSelected = blockedEdges.includes(edge.id) || edge.id === selectedRoadId;
      const key = isBlockedOrSelected
        ? `edge-${edge.id}`
        : edge.isNamed
        ? edge.name.toLowerCase()
        : `edge-${edge.id}`;
      const entry = grouped.get(key) ?? { name: edge.name, isNamed: edge.isNamed, segments: [] };
      entry.segments.push({ edge, a, b, len });
      grouped.set(key, entry);
    }

    const minLabelSpacing = Math.max(24, 72 / Math.sqrt(zoom));
    const placed: Array<{ x: number; y: number }> = [];
    const results: Array<{
      id: string;
      name: string;
      mx: number;
      my: number;
      angle: number;
      blocked: boolean;
      selected: boolean;
      isNamed: boolean;
    }> = [];

    const entries = [...grouped.values()].sort((a, b) => {
      const aPinned = a.segments.some((s) => s.edge.id === selectedRoadId || blockedEdges.includes(s.edge.id)) ? 1 : 0;
      const bPinned = b.segments.some((s) => s.edge.id === selectedRoadId || blockedEdges.includes(s.edge.id)) ? 1 : 0;
      if (aPinned !== bPinned) return bPinned - aPinned;
      if (a.isNamed !== b.isNamed) return a.isNamed ? -1 : 1;
      const totalA = a.segments.reduce((sum, s) => sum + s.len, 0);
      const totalB = b.segments.reduce((sum, s) => sum + s.len, 0);
      return totalB - totalA;
    });

    const maxLabels = zoom >= 2.2 ? 140 : 65;

    for (const group of entries) {
      const best = [...group.segments].sort((x, y) => y.len - x.len)[0];
      if (!best) continue;
      const mx = (best.a.px + best.b.px) / 2;
      const my = (best.a.py + best.b.py) / 2;
      const isSelected = best.edge.id === selectedRoadId;
      const isBlocked = blockedEdges.includes(best.edge.id);

      if (!isSelected && !isBlocked) {
        if (!group.isNamed && zoom < 1.5) continue;
        const tooClose = placed.some((p) => Math.hypot(p.x - mx, p.y - my) < minLabelSpacing);
        if (tooClose) continue;
      }

      let angle = (Math.atan2(best.b.py - best.a.py, best.b.px - best.a.px) * 180) / Math.PI;
      if (angle > 90 || angle < -90) angle += 180;

      placed.push({ x: mx, y: my });
      results.push({
        id: best.edge.id,
        name: group.name,
        mx,
        my,
        angle,
        blocked: isBlocked,
        selected: isSelected,
        isNamed: group.isNamed
      });

      if (results.length >= maxLabels) break;
    }

    return results;
  }, [showRoadNames, schemeGraph.edges, projectedById, zoom, selectedRoadId, blockedEdges]);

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

  const altRouteSvgPoints = useMemo(() => {
    if (!showAlternateRoute || !alternateRoute || alternateRoute.coords.length < 2) return '';
    return alternateRoute.coords
      .map(([lon, lat]) => {
        const p = projectCoord(lon, lat);
        return `${p.px},${p.py}`;
      })
      .join(' ');
  }, [showAlternateRoute, alternateRoute, projectCoord]);

  const roadScale = Math.max(0.12, Math.min(1.0, 1 / Math.sqrt(zoom)));
  const badgeScale = Math.max(0.24, Math.min(1.0, 1 / Math.pow(zoom, 0.65)));
  const labelScale = Math.max(0.35, Math.min(1.0, 1 / Math.pow(zoom, 0.72)));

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
            <option value="diagram">Graph View</option>
            <option value="auto">Auto View</option>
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
          {locationSuggestions.map((n) => (
            <option key={n.id} value={n.label} />
          ))}
        </datalist>

        <form onSubmit={handleRoute} style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
          <div style={{ display: 'flex', gap: 4 }}>
            <input
              placeholder="Ask AI (e.g. Lacas to H1 Park emergency)"
              value={aiPrompt}
              onChange={(e) => setAiPrompt(e.target.value)}
              style={{ flex: 1, padding: 6 }}
            />
            <button
              type="button"
              disabled={isParsingAi}
              onClick={handleAiParseRoute}
              style={btnStyle('#0f766e', { width: 'auto', padding: '6px 10px' })}
            >
              {isParsingAi ? '...' : 'Ask AI'}
            </button>
          </div>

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

          <div style={{ display: 'grid', gridTemplateColumns: '1.4fr 1fr', gap: 6 }}>
            <button type="button" onClick={handleFindNearestFacility} style={btnStyle('#0d9488')}>
              Find Nearest Facility
            </button>
            <button type="button" onClick={handleClearRoute} style={btnStyle('#475569')}>
              Clear Route
            </button>
          </div>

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
                x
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
              schemeGraph.edges.slice(0, 200).map((edge) => (
                <option key={edge.id} value={edge.id}>
                  #{edge.id} - {edge.name} ({edge.lengthMeters}m)
                </option>
              ))
            )}
          </select>

          <div style={{ display: 'grid', gridTemplateColumns: '1.5fr 1fr', gap: 6 }}>
            <button
              type="button"
              disabled={isUpdatingBlock || !selectedRoadId}
              onClick={handleToggleRoadBlock}
              style={btnStyle('#dc2626', {
                opacity: isUpdatingBlock || !selectedRoadId ? 0.65 : 1,
                cursor: isUpdatingBlock || !selectedRoadId ? 'not-allowed' : 'pointer'
              })}
            >
              {blockedEdges.includes(selectedRoadId)
                ? `Unblock #${selectedRoadId}`
                : 'Toggle Block'}
            </button>
            <button
              type="button"
              disabled={isUpdatingBlock || blockHistory.length === 0}
              onClick={() => void handleUndoBlock()}
              style={btnStyle('#475569', {
                opacity: isUpdatingBlock || blockHistory.length === 0 ? 0.5 : 1
              })}
            >
              Undo ({blockHistory.length})
            </button>
          </div>

          {blockedEdges.map((edgeId) => {
            const edge = edgeById.get(edgeId);
            const label = edge
              ? `#${edge.id} - ${edge.name} (${edge.lengthMeters}m)`
              : `Road #${edgeId}`;

            return (
              <div key={edgeId} style={{ display: 'flex', gap: 4 }}>
                <input
                  type="text"
                  readOnly
                  value={label}
                  title={label}
                  onClick={() => setSelectedRoadId(edgeId)}
                  style={{
                    flex: 1,
                    padding: 5,
                    background: '#1e293b',
                    color: '#fca5a5',
                    border: '1px solid #dc2626',
                    borderRadius: 4,
                    fontSize: 12,
                    cursor: 'pointer'
                  }}
                />
                <button
                  type="button"
                  disabled={isUpdatingBlock}
                  onClick={() => void handleUnblockRoad(edgeId)}
                  title={`Unblock ${label}`}
                  aria-label={`Unblock ${label}`}
                  style={{
                    padding: '0 8px',
                    borderRadius: 4,
                    cursor: isUpdatingBlock ? 'not-allowed' : 'pointer'
                  }}
                >
                  x
                </button>
              </div>
            );
          })}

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
              checked={showRoadNames}
              onChange={(e) => setShowRoadNames(e.target.checked)}
            />{' '}
            Show Road Names (zoom in for street IDs)
          </label>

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

        {routeStats && (
          <div style={{ background: '#1e293b', padding: 8, borderRadius: 4, fontSize: 12, lineHeight: 1.5 }}>
            <div style={{ fontWeight: 700, marginBottom: 4, color: '#93c5fd' }}>Route Analytics</div>
            <div>Algorithm: {routeStats.algorithm}</div>
            <div>
              Primary: {(routeStats.distanceMeters / 1000).toFixed(2)} km ({routeStats.etaMinutes} min)
            </div>
            {alternateRoute && alternateRoute.status === 'Ok' && (
              <div style={{ color: '#fcd34d' }}>
                Alternate: {(alternateRoute.distanceMeters / 1000).toFixed(2)} km ({alternateRoute.etaMinutes} min)
                {alternateRoute.deltaPercent != null
                  ? ` — ${alternateRoute.deltaPercent >= 0 ? '+' : ''}${alternateRoute.deltaPercent}%`
                  : ''}
              </div>
            )}
            <div>Nodes in Path: {routeStats.nodesCount}</div>
            <div>API Time: {routeStats.elapsedMs} ms</div>
          </div>
        )}

        {routeStats && (
          <div style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
            <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 6 }}>
              <button
                type="button"
                onClick={() => setShowDirections((v) => !v)}
                style={btnStyle('#0284c7')}
              >
                {showDirections ? 'Hide Steps' : 'Directions'}
              </button>
              <button
                type="button"
                disabled={isLoadingAlternate}
                onClick={() => void handleComputeAlternateRoute()}
                style={btnStyle('#b45309', { opacity: isLoadingAlternate ? 0.65 : 1 })}
              >
                {isLoadingAlternate
                  ? 'Testing...'
                  : showAlternateRoute
                  ? 'Hide Alt'
                  : 'Alt Route'}
              </button>
            </div>

            <button
              type="button"
              disabled={isBenchmarking}
              onClick={() => void handleRunBenchmark()}
              style={btnStyle('#334155', { opacity: isBenchmarking ? 0.65 : 1 })}
            >
              {isBenchmarking ? 'Benchmarking...' : 'Benchmark Dijkstra vs A*'}
            </button>

            {benchmark && (
              <div style={{ background: '#1e293b', padding: 8, borderRadius: 4, fontSize: 11 }}>
                <div style={{ fontWeight: 700, color: '#93c5fd', marginBottom: 4 }}>
                  DSA Benchmark ({benchmark.agreement ? 'Optimal Match' : 'Check Weights'})
                </div>
                <table style={{ width: '100%', borderCollapse: 'collapse', textAlign: 'left' }}>
                  <thead>
                    <tr style={{ color: '#cbd5e1', borderBottom: '1px solid #334155' }}>
                      <th style={{ padding: '2px 0' }}>Algo</th>
                      <th>Dist</th>
                      <th>Nodes</th>
                      <th>ms</th>
                    </tr>
                  </thead>
                  <tbody>
                    <tr>
                      <td style={{ padding: '3px 0' }}>Dijkstra</td>
                      <td>
                        {benchmark.dijkstra
                          ? `${(benchmark.dijkstra.distanceMeters / 1000).toFixed(2)}k`
                          : '—'}
                      </td>
                      <td>{benchmark.dijkstra?.nodesCount ?? '—'}</td>
                      <td>{benchmark.dijkstra?.elapsedMs ?? '—'}</td>
                    </tr>
                    <tr>
                      <td style={{ padding: '3px 0' }}>A*</td>
                      <td>
                        {benchmark.astar
                          ? `${(benchmark.astar.distanceMeters / 1000).toFixed(2)}k`
                          : '—'}
                      </td>
                      <td>{benchmark.astar?.nodesCount ?? '—'}</td>
                      <td>{benchmark.astar?.elapsedMs ?? '—'}</td>
                    </tr>
                  </tbody>
                </table>
                <div style={{ marginTop: 4, color: '#cbd5e1' }}>
                  Faster call: <b>{benchmark.fasterAlgorithm}</b>
                </div>
              </div>
            )}

            {alternateRoute && showAlternateRoute && alternateRoute.status !== 'Ok' && (
              <div style={{ background: '#451a03', padding: 6, borderRadius: 4, fontSize: 11, color: '#fde68a' }}>
                Resilience test (#{alternateRoute.penalizedEdgeId}): {alternateRoute.status}
              </div>
            )}

            {showDirections && (
              <div
                style={{
                  background: '#1e293b',
                  padding: 8,
                  borderRadius: 4,
                  fontSize: 12,
                  maxHeight: 190,
                  overflowY: 'auto',
                  lineHeight: 1.5
                }}
              >
                <div style={{ fontWeight: 700, marginBottom: 4, color: '#93c5fd' }}>
                  Turn-by-Turn Directions
                </div>
                <div>
                  1. Start at <b>{origin || routePathNodes[0] || 'Origin'}</b>
                </div>
                {directionsSteps.map((step, idx) => (
                  <div key={idx}>
                    {idx + 2}. {step.text}
                    {step.meters > 0 ? ` (${step.meters} m)` : ''}
                  </div>
                ))}
                <div>
                  {directionsSteps.length + 2}. Arrive at{' '}
                  <b>{destination || routePathNodes[routePathNodes.length - 1] || 'Destination'}</b>
                </div>
              </div>
            )}
          </div>
        )}

        <div style={{ fontSize: 11, color: '#cbd5e1' }}>
          Loaded: {schemeGraph.nodes.length} locations, {schemeGraph.edges.length} roads.
        </div>

        {routeResult && (
          <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
            <button
              type="button"
              onClick={() => setShowRouteJson((v) => !v)}
              style={btnStyle('#334155', { padding: '5px 8px', fontSize: 11 })}
            >
              {showRouteJson ? 'Hide JSON' : 'Show JSON'}
            </button>
            {showRouteJson && (
              <pre
                style={{
                  margin: 0,
                  fontSize: 11,
                  whiteSpace: 'pre-wrap',
                  background: '#1e293b',
                  padding: 8,
                  borderRadius: 4
                }}
              >
                {routeResult}
              </pre>
            )}
          </div>
        )}
      </aside>

      <main style={{ flex: 1, position: 'relative', background: '#ffffff', overflow: 'hidden' }}>
        <div
          ref={mapContainerRef}
          style={{ width: '100%', height: '100%', display: useDiagram ? 'none' : 'block' }}
        />

        {useDiagram && (
          <div
            onWheel={(e) => {
              e.preventDefault();
              setZoom((z) => {
                const factor = e.deltaY < 0 ? 1.3 : 0.77;
                return Math.max(0.6, Math.min(60, +(z * factor).toFixed(2)));
              });
            }}
            onMouseDown={(e) => {
              dragRef.current = { active: true, startX: e.clientX, startY: e.clientY, origX: pan.x, origY: pan.y };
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
              Zoom: {zoom.toFixed(1)}x — Blue highlight = selected road to block, Red dashed = blocked
            </div>

            <div
              style={{
                position: 'absolute',
                bottom: 12,
                right: 12,
                background: 'rgba(255, 255, 255, 0.94)',
                border: '1px solid #cbd5e1',
                borderRadius: 6,
                padding: '8px 10px',
                fontSize: 11,
                color: '#0f172a',
                zIndex: 2,
                display: 'grid',
                gridTemplateColumns: 'auto auto',
                gap: '4px 12px',
                boxShadow: '0 2px 6px rgba(0,0,0,0.08)'
              }}
            >
              <span><b style={{ color: '#dc2626' }}>+</b> Hospital</span>
              <span><b style={{ color: '#059669' }}>M</b> Mosque</span>
              <span><b style={{ color: '#16a34a' }}>P</b> Park</span>
              <span><b style={{ color: '#7c3aed' }}>S</b> School</span>
              <span><b style={{ color: '#ea580c' }}>H</b> Hotel</span>
              <span><b style={{ color: '#2563eb' }}>⌂</b> House / Node</span>
              <span><b style={{ color: '#16a34a' }}>—</b> Active Route</span>
              <span><b style={{ color: '#d97706' }}>---</b> Alt Route</span>
              <span><b style={{ color: '#dc2626' }}>---</b> Blocked Road</span>
            </div>

            <svg viewBox="0 0 960 580" style={{ width: '100%', height: '100%' }}>
              <g transform={`translate(${pan.x}, ${pan.y}) scale(${zoom})`}>
                {schemeGraph.edges.map((e) => {
                  const a = projectedById.get(e.from);
                  const b = projectedById.get(e.to);
                  if (!a || !b) return null;
                  const blocked = blockedEdges.includes(e.id);
                  const selected = e.id === selectedRoadId;
                  return (
                    <line
                      key={e.id}
                      x1={a.px}
                      y1={a.py}
                      x2={b.px}
                      y2={b.py}
                      stroke={blocked ? '#dc2626' : selected ? '#2563eb' : '#cbd5e1'}
                      strokeWidth={(blocked ? 2.8 : selected ? 3.2 : 1.15) * roadScale}
                      strokeOpacity={blocked || selected ? 0.96 : 0.85}
                      strokeDasharray={blocked ? '4 3' : undefined}
                      onClick={(ev) => {
                        ev.stopPropagation();
                        setSelectedRoadId(e.id);
                      }}
                      style={{ cursor: 'pointer' }}
                    />
                  );
                })}

                {altRouteSvgPoints && (
                  <polyline
                    points={altRouteSvgPoints}
                    fill="none"
                    stroke="#d97706"
                    strokeWidth={3.6 * roadScale}
                    strokeDasharray="6 4"
                    strokeLinecap="round"
                    strokeLinejoin="round"
                    opacity={0.92}
                  />
                )}

                {routeSvgPoints && (
                  <polyline
                    points={routeSvgPoints}
                    fill="none"
                    stroke="#16a34a"
                    strokeWidth={4.8 * roadScale}
                    strokeLinecap="round"
                    strokeLinejoin="round"
                  />
                )}

                {projectedNodes
                  .filter((n) => n.kind === 'intersection' || n.kind === 'house')
                  .map((n) => {
                    const houseColor = getPinColor(n);
                    const s = 1.05 * badgeScale;
                    return (
                      <g
                        key={n.id}
                        transform={`translate(${n.px},${n.py}) scale(${s})`}
                        onMouseEnter={() => setHoveredNodeId(n.id)}
                        onMouseLeave={() => setHoveredNodeId(null)}
                        onClick={() => {
                          if (n.label.startsWith('POI ')) return;
                          if (!origin) setOrigin(n.label);
                          else if (!destination) setDestination(n.label);
                          else setOrigin(n.label);
                        }}
                        style={{ cursor: 'pointer' }}
                      >
                        <polygon
                          points="-4.2,-0.5 0,-4.8 4.2,-0.5"
                          fill={houseColor}
                          stroke="#ffffff"
                          strokeWidth={0.55}
                          strokeLinejoin="round"
                        />
                        <rect
                          x={-3.1}
                          y={-0.6}
                          width={6.2}
                          height={4.4}
                          rx={0.4}
                          fill={houseColor}
                          stroke="#ffffff"
                          strokeWidth={0.55}
                        />
                        <rect
                          x={-0.9}
                          y={1.2}
                          width={1.8}
                          height={2.6}
                          fill="#ffffff"
                        />
                      </g>
                    );
                  })}

                {projectedNodes
                  .filter((n) => n.kind !== 'intersection' && n.kind !== 'house')
                  .map((n) => {
                    const st = NODE_STYLE[n.kind];
                    const showLabel = visibleLabelIds.has(n.id);
                    const badgeR = 7.2 * badgeScale;
                    return (
                      <g
                        key={n.id}
                        transform={`translate(${n.px}, ${n.py})`}
                        onMouseEnter={() => setHoveredNodeId(n.id)}
                        onMouseLeave={() => setHoveredNodeId(null)}
                        onClick={() => {
                          if (n.label.startsWith('POI ')) return;
                          if (!origin) setOrigin(n.label);
                          else if (!destination) setDestination(n.label);
                          else setOrigin(n.label);
                        }}
                        style={{ cursor: 'pointer' }}
                      >
                        <circle
                          cx={0}
                          cy={0}
                          r={badgeR}
                          fill={st.color}
                          stroke="#ffffff"
                          strokeWidth={1.6 * badgeScale}
                        />
                        <text
                          x={0}
                          y={badgeR * 0.36}
                          textAnchor="middle"
                          fontSize={8.5 * badgeScale}
                          fontWeight={700}
                          fill="#ffffff"
                        >
                          {st.badge}
                        </text>
                        {showLabel && (
                          <g transform={`translate(0, ${(badgeR + 9.5) * labelScale})`}>
                            <rect
                              x={-Math.max(26, n.label.length * 2.9) * labelScale}
                              y={-7.5 * labelScale}
                              width={Math.max(52, n.label.length * 5.8) * labelScale}
                              height={13.5 * labelScale}
                              rx={2 * labelScale}
                              fill="#ffffff"
                              stroke="#64748b"
                              strokeWidth={0.8 * labelScale}
                            />
                            <text
                              x={0}
                              y={2.2 * labelScale}
                              textAnchor="middle"
                              fontSize={8 * labelScale}
                              fontWeight={600}
                              fill="#0f172a"
                            >
                              {n.label}
                            </text>
                          </g>
                        )}
                      </g>
                    );
                  })}

                {roadLabels.map((rl) => (
                  <g
                    key={`road-lbl-${rl.id}`}
                    transform={`translate(${rl.mx}, ${rl.my}) rotate(${rl.angle}) scale(${labelScale})`}
                    style={{ pointerEvents: 'none' }}
                  >
                    <rect
                      x={-Math.max(24, rl.name.length * 2.5)}
                      y={-6.5}
                      width={Math.max(48, rl.name.length * 5.0)}
                      height={12}
                      rx={2}
                      fill={rl.blocked ? '#fef2f2' : rl.selected ? '#eff6ff' : '#f8fafc'}
                      fillOpacity={0.94}
                      stroke={rl.blocked ? '#dc2626' : rl.selected ? '#2563eb' : '#94a3b8'}
                      strokeWidth={rl.selected || rl.blocked ? 1.0 : 0.7}
                    />
                    <text
                      x={0}
                      y={2.2}
                      textAnchor="middle"
                      fontSize={7.2}
                      fontWeight={rl.blocked || rl.selected ? 700 : 500}
                      fill={rl.blocked ? '#991b1b' : rl.selected ? '#1d4ed8' : '#334155'}
                    >
                      {rl.name}
                    </text>
                  </g>
                ))}
              </g>
            </svg>
          </div>
        )}
      </main>
    </div>
  );
}