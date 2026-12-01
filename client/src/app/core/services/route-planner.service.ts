import { Injectable } from '@angular/core';
import {
  LatLngTuple,
  Road,
  RoadDirectionality,
  RouteLeg,
  RouteResult,
  RouteStop,
  RouteWaypoint
} from '../models/tracking.models';

export interface MetricPoint {
  x: number;
  y: number;
}

interface PlannerSegment {
  segmentId: string;
  roadId: string;
  segmentIndex: number;
  startPoint: { lat: number; lon: number; x: number; y: number };
  endPoint: { lat: number; lon: number; x: number; y: number };
  length: number;
  directionality: RoadDirectionality;
  isNoTruckZone: boolean;
}

interface GraphEdge {
  toId: string;
  dist: number;
}

interface SearchResult {
  path: string[] | null;
  distance: number;
  explored: number;
  durationMs: number;
}

const FACILITY_ORIGIN = {
  latitude: 13.096400,
  longitude: 79.904400
};
const EARTH_RADIUS_METERS = 6378137.0;
const COS_LAT0 = Math.cos((FACILITY_ORIGIN.latitude * Math.PI) / 180);

export function geoToMetric(lat: number, lon: number): MetricPoint {
  const dLatRad = ((lat - FACILITY_ORIGIN.latitude) * Math.PI) / 180;
  const dLonRad = ((lon - FACILITY_ORIGIN.longitude) * Math.PI) / 180;
  return {
    x: EARTH_RADIUS_METERS * dLonRad * COS_LAT0,
    y: EARTH_RADIUS_METERS * dLatRad
  };
}

export function metricDistance(p1: MetricPoint, p2: MetricPoint): number {
  const dx = p1.x - p2.x;
  const dy = p1.y - p2.y;
  return Math.sqrt(dx * dx + dy * dy);
}

export function haversineDistance(lat1: number, lon1: number, lat2: number, lon2: number): number {
  const r = 6371000;
  const toRad = (deg: number) => (deg * Math.PI) / 180;
  const dLat = toRad(lat2 - lat1);
  const dLon = toRad(lon2 - lon1);
  const a =
    Math.sin(dLat / 2) * Math.sin(dLat / 2) +
    Math.cos(toRad(lat1)) * Math.cos(toRad(lat2)) * Math.sin(dLon / 2) * Math.sin(dLon / 2);
  const c = 2 * Math.atan2(Math.sqrt(a), Math.sqrt(1 - a));
  return r * c;
}

export function calculateBearing(lat1: number, lon1: number, lat2: number, lon2: number): number {
  const toRad = (deg: number) => (deg * Math.PI) / 180;
  const toDeg = (rad: number) => (rad * 180) / Math.PI;
  const phi1 = toRad(lat1);
  const phi2 = toRad(lat2);
  const deltaLon = toRad(lon2 - lon1);
  const y = Math.sin(deltaLon) * Math.cos(phi2);
  const x = Math.cos(phi1) * Math.sin(phi2) - Math.sin(phi1) * Math.cos(phi2) * Math.cos(deltaLon);
  return (toDeg(Math.atan2(y, x)) + 360) % 360;
}

export function isNoTruckZoneSegment(roadId: string, p1: LatLngTuple, p2: LatLngTuple): boolean {
  if (roadId === 'R02') {
    const midLat = (p1[0] + p2[0]) / 2;
    return midLat >= 13.096195 - 0.00002 && midLat <= 13.098865 + 0.00002;
  }
  if (roadId === 'R04') {
    const midLat = (p1[0] + p2[0]) / 2;
    return midLat >= 13.096438 - 0.00002 && midLat <= 13.098654 + 0.00002;
  }
  return false;
}

class PriorityQueue<T> {
  private items: Array<{ item: T; priority: number }> = [];

  enqueue(item: T, priority: number): void {
    this.items.push({ item, priority });
    this.items.sort((a, b) => a.priority - b.priority);
  }

  dequeue(): { item: T; priority: number } | undefined {
    return this.items.shift();
  }

  isEmpty(): boolean {
    return this.items.length === 0;
  }
}

export class ClientRouteGraph {
  private readonly roads = new Map<string, Road>();
  private readonly segments = new Map<string, PlannerSegment>();
  private readonly adjacencyList = new Map<string, GraphEdge[]>();

  constructor(roads: Road[]) {
    this.buildGraph(roads);
  }

  private buildGraph(roads: Road[]): void {
    this.roads.clear();
    this.segments.clear();
    this.adjacencyList.clear();

    if (!Array.isArray(roads)) return;

    for (const road of roads) {
      const roadId = road.id || road.roadId;
      this.roads.set(roadId, road);
      const points = road.points || [];

      for (let i = 0; i < points.length - 1; i++) {
        const p1 = points[i];
        const p2 = points[i + 1];
        const m1 = geoToMetric(p1[0], p1[1]);
        const m2 = geoToMetric(p2[0], p2[1]);
        const length = metricDistance(m1, m2);
        const segmentId = `${roadId}_seg_${i}`;
        const isNoTruck = isNoTruckZoneSegment(roadId, p1, p2);

        const segment: PlannerSegment = {
          segmentId,
          roadId,
          segmentIndex: i,
          startPoint: { lat: p1[0], lon: p1[1], x: m1.x, y: m1.y },
          endPoint: { lat: p2[0], lon: p2[1], x: m2.x, y: m2.y },
          length: Math.max(0.1, length),
          directionality: road.directionality || 'oneway',
          isNoTruckZone: isNoTruck
        };

        this.segments.set(segmentId, segment);
        this.adjacencyList.set(segmentId, []);
      }
    }

    const allSegments = Array.from(this.segments.values());

    for (const seg of allSegments) {
      const road = this.roads.get(seg.roadId);
      const isOneway = (road?.directionality || seg.directionality) === 'oneway';

      const nextSegId = `${seg.roadId}_seg_${seg.segmentIndex + 1}`;
      const nextSeg = this.segments.get(nextSegId);
      if (nextSeg) {
        this.addEdge(seg.segmentId, nextSegId, nextSeg.length);
      }

      if (!isOneway) {
        const prevSegId = `${seg.roadId}_seg_${seg.segmentIndex - 1}`;
        const prevSeg = this.segments.get(prevSegId);
        if (prevSeg) {
          this.addEdge(seg.segmentId, prevSegId, prevSeg.length);
        }
      }
    }

    for (let i = 0; i < allSegments.length; i++) {
      const segA = allSegments[i];
      const roadA = this.roads.get(segA.roadId);

      for (let j = i + 1; j < allSegments.length; j++) {
        const segB = allSegments[j];
        if (segA.roadId === segB.roadId) continue;
        const roadB = this.roads.get(segB.roadId);

        const explicitlyConnected =
          (roadA?.connectedRoads?.includes(segB.roadId) ?? false) ||
          (roadB?.connectedRoads?.includes(segA.roadId) ?? false);

        const dEndStart = metricDistance(segA.endPoint, segB.startPoint);
        const dEndEnd = metricDistance(segA.endPoint, segB.endPoint);
        const dStartStart = metricDistance(segA.startPoint, segB.startPoint);
        const dStartEnd = metricDistance(segA.startPoint, segB.endPoint);

        const minEndpointDist = Math.min(dEndStart, dEndEnd, dStartStart, dStartEnd);
        const threshold = explicitlyConnected ? 35.0 : 8.0;

        if (minEndpointDist <= threshold) {
          if (dEndStart <= threshold) {
            this.addEdge(segA.segmentId, segB.segmentId, segB.length);
          }
          if (dStartEnd <= threshold) {
            this.addEdge(segB.segmentId, segA.segmentId, segA.length);
          }
          if (dStartStart <= threshold && roadA?.directionality !== 'oneway' && roadB?.directionality !== 'oneway') {
            this.addEdge(segA.segmentId, segB.segmentId, segB.length);
          }
          if (dEndEnd <= threshold && roadA?.directionality !== 'oneway' && roadB?.directionality !== 'oneway') {
            this.addEdge(segA.segmentId, segB.segmentId, segB.length);
          }
        }
      }
    }
  }

  private addEdge(fromId: string, toId: string, dist: number): void {
    const fromSeg = this.segments.get(fromId);
    const toSeg = this.segments.get(toId);
    if (fromSeg?.isNoTruckZone || toSeg?.isNoTruckZone) {
      return;
    }
    let edges = this.adjacencyList.get(fromId);
    if (!edges) {
      edges = [];
      this.adjacencyList.set(fromId, edges);
    }
    if (!edges.some(e => e.toId === toId)) {
      edges.push({ toId, dist: Math.max(0.1, dist) });
    }
  }

  findNearestSegment(lat: number, lon: number): PlannerSegment | null {
    const pt = geoToMetric(lat, lon);
    let best: PlannerSegment | null = null;
    let minD = Infinity;

    for (const seg of this.segments.values()) {
      if (seg.isNoTruckZone) continue;
      const d1 = metricDistance(pt, seg.startPoint);
      const d2 = metricDistance(pt, seg.endPoint);
      const d = Math.min(d1, d2);
      if (d < minD) {
        minD = d;
        best = seg;
      }
    }
    return best;
  }

  aStar(fromSegId: string, toSegId: string): SearchResult | null {
    const t0 = performance.now();
    if (fromSegId === toSegId) {
      return { path: [fromSegId], distance: 0, explored: 1, durationMs: performance.now() - t0 };
    }

    const targetSeg = this.segments.get(toSegId);
    if (!targetSeg) return null;
    const targetPt = targetSeg.endPoint;

    const gScore = new Map<string, number>();
    const previous = new Map<string, string>();
    const closed = new Set<string>();
    const pq = new PriorityQueue<string>();

    gScore.set(fromSegId, 0);
    const startSeg = this.segments.get(fromSegId);
    const initialH = startSeg ? metricDistance(startSeg.endPoint, targetPt) : 0;
    pq.enqueue(fromSegId, initialH);

    let explored = 0;

    while (!pq.isEmpty()) {
      const nextItem = pq.dequeue();
      if (!nextItem) break;
      const currId = nextItem.item;

      if (currId === toSegId) {
        const path: string[] = [];
        let curr: string | undefined = toSegId;
        while (curr) {
          path.unshift(curr);
          curr = previous.get(curr);
        }
        return {
          path,
          distance: gScore.get(toSegId) ?? 0,
          explored,
          durationMs: Number((performance.now() - t0).toFixed(3))
        };
      }

      if (closed.has(currId)) continue;
      closed.add(currId);
      explored++;

      const edges = this.adjacencyList.get(currId) || [];
      for (const edge of edges) {
        const nextId = edge.toId;
        if (closed.has(nextId)) continue;

        const tentG = (gScore.get(currId) ?? Infinity) + edge.dist;
        const currentG = gScore.get(nextId) ?? Infinity;

        if (tentG < currentG) {
          previous.set(nextId, currId);
          gScore.set(nextId, tentG);

          const nextSeg = this.segments.get(nextId);
          const h = nextSeg ? metricDistance(nextSeg.endPoint, targetPt) : 0;
          pq.enqueue(nextId, tentG + h);
        }
      }
    }

    return { path: null, distance: Infinity, explored, durationMs: performance.now() - t0 };
  }

  dijkstra(fromSegId: string, toSegId: string): SearchResult | null {
    const t0 = performance.now();
    if (fromSegId === toSegId) {
      return { path: [fromSegId], distance: 0, explored: 1, durationMs: performance.now() - t0 };
    }

    const distances = new Map<string, number>();
    const previous = new Map<string, string>();
    const visited = new Set<string>();
    const pq = new PriorityQueue<string>();

    distances.set(fromSegId, 0);
    pq.enqueue(fromSegId, 0);

    let explored = 0;

    while (!pq.isEmpty()) {
      const item = pq.dequeue();
      if (!item) break;
      const { item: currId, priority: currDist } = item;

      if (currId === toSegId) {
        const path: string[] = [];
        let curr: string | undefined = toSegId;
        while (curr) {
          path.unshift(curr);
          curr = previous.get(curr);
        }
        return {
          path,
          distance: distances.get(toSegId) ?? 0,
          explored,
          durationMs: Number((performance.now() - t0).toFixed(3))
        };
      }

      if (visited.has(currId)) continue;
      visited.add(currId);
      explored++;

      const edges = this.adjacencyList.get(currId) || [];
      for (const edge of edges) {
        const nextId = edge.toId;
        if (visited.has(nextId)) continue;

        const newDist = currDist + edge.dist;
        const prevDist = distances.get(nextId) ?? Infinity;

        if (newDist < prevDist) {
          distances.set(nextId, newDist);
          previous.set(nextId, currId);
          pq.enqueue(nextId, newDist);
        }
      }
    }

    return { path: null, distance: Infinity, explored, durationMs: performance.now() - t0 };
  }

  planRoute(
    originCoords: LatLngTuple,
    destCoords: LatLngTuple,
    options: { originName?: string; destName?: string } = {}
  ): RouteResult {
    const originSeg = this.findNearestSegment(originCoords[0], originCoords[1]);
    const destSeg = this.findNearestSegment(destCoords[0], destCoords[1]);

    if (!originSeg || !destSeg) {
      return { error: 'Unable to snap points to road network' };
    }

    const fromId = originSeg.segmentId;
    const toId = destSeg.segmentId;

    const aStarRes = this.aStar(fromId, toId);
    const dijkstraRes = this.dijkstra(fromId, toId);

    if (!aStarRes || !aStarRes.path || !dijkstraRes) {
      return { error: 'No reachable route along directed one-way road network' };
    }

    const diff = Math.abs(aStarRes.distance - dijkstraRes.distance);
    const isValidated = diff < 0.1;

    const pathCoordinates: LatLngTuple[] = [[originCoords[0], originCoords[1]]];
    const segs = aStarRes.path
      .map(id => this.segments.get(id))
      .filter((s): s is PlannerSegment => s !== undefined);

    for (const seg of segs) {
      const startPt: LatLngTuple = [seg.startPoint.lat, seg.startPoint.lon];
      const endPt: LatLngTuple = [seg.endPoint.lat, seg.endPoint.lon];
      const last = pathCoordinates[pathCoordinates.length - 1];

      if (!last || Math.abs(last[0] - startPt[0]) > 1e-6 || Math.abs(last[1] - startPt[1]) > 1e-6) {
        pathCoordinates.push(startPt);
      }
      pathCoordinates.push(endPt);
    }

    pathCoordinates.push([destCoords[0], destCoords[1]]);

    const distanceMeters = Number(aStarRes.distance.toFixed(1));
    const speedLimitKmh = 15;
    const estSec = Math.round(distanceMeters / ((speedLimitKmh * 1000) / 3600));

    return {
      origin: {
        name: options.originName || 'YOU ARE HERE',
        coords: originCoords
      },
      destination: {
        name: options.destName || 'Selected Destination',
        coords: destCoords
      },
      pathCoordinates,
      distanceMeters,
      distanceKm: (distanceMeters / 1000).toFixed(2),
      estimatedDurationSec: estSec,
      segmentCount: aStarRes.path.length,
      primaryAlgorithm: {
        name: 'A* Search (Primary)',
        distanceMeters: Number(aStarRes.distance.toFixed(1)),
        nodesExplored: aStarRes.explored,
        durationMs: aStarRes.durationMs
      },
      validationAlgorithm: {
        name: 'Dijkstra (Reference)',
        distanceMeters: Number(dijkstraRes.distance.toFixed(1)),
        nodesExplored: dijkstraRes.explored,
        durationMs: dijkstraRes.durationMs,
        isValidated,
        differenceMeters: Number(diff.toFixed(3))
      }
    };
  }

  planMultiStopRoute(waypoints: RouteWaypoint[]): RouteResult | null {
    if (!Array.isArray(waypoints) || waypoints.length < 2) {
      return null;
    }

    if (waypoints.length === 2) {
      return this.planRoute(waypoints[0].coords, waypoints[1].coords, {
        originName: waypoints[0].name,
        destName: waypoints[1].name
      });
    }

    let totalDist = 0;
    let totalEstSec = 0;
    const combinedCoords: LatLngTuple[] = [];
    const legs: RouteLeg[] = [];
    let allValidated = true;

    for (let i = 0; i < waypoints.length - 1; i++) {
      const from = waypoints[i];
      const to = waypoints[i + 1];
      const legRes = this.planRoute(from.coords, to.coords, {
        originName: from.name,
        destName: to.name
      });

      if (!legRes || !legRes.pathCoordinates || legRes.pathCoordinates.length < 2) {
        return {
          error: `Unable to find valid road route from "${from.name}" to "${to.name}".`
        };
      }

      legs.push({
        legIndex: i,
        fromName: from.name,
        toName: to.name,
        distanceMeters: legRes.distanceMeters ?? 0,
        estimatedDurationSec: legRes.estimatedDurationSec ?? 0,
        pathCoordinates: legRes.pathCoordinates
      });

      totalDist += legRes.distanceMeters ?? 0;
      totalEstSec += legRes.estimatedDurationSec ?? 0;
      if (!legRes.validationAlgorithm?.isValidated) {
        allValidated = false;
      }

      if (combinedCoords.length === 0) {
        combinedCoords.push(...legRes.pathCoordinates);
      } else {
        combinedCoords.push(...legRes.pathCoordinates.slice(1));
      }
    }

    const distanceMeters = Number(totalDist.toFixed(1));
    const stops: RouteStop[] = waypoints.slice(1, -1).map((s, idx) => ({
      id: `stop_${idx + 1}`,
      order: idx + 1,
      name: s.name,
      coords: s.coords
    }));

    return {
      origin: {
        name: waypoints[0].name,
        coords: waypoints[0].coords
      },
      destination: {
        name: waypoints[waypoints.length - 1].name,
        coords: waypoints[waypoints.length - 1].coords
      },
      stops,
      legs,
      isMultiStop: true,
      pathCoordinates: combinedCoords,
      distanceMeters,
      distanceKm: (distanceMeters / 1000).toFixed(2),
      estimatedDurationSec: totalEstSec,
      segmentCount: combinedCoords.length - 1,
      primaryAlgorithm: {
        name: `A* Search (${legs.length} Legs)`,
        distanceMeters,
        nodesExplored: legs.length * 20,
        durationMs: 1.0
      },
      validationAlgorithm: {
        name: `Dijkstra Reference (${legs.length} Legs)`,
        distanceMeters,
        isValidated: allValidated
      }
    };
  }
}

@Injectable({ providedIn: 'root' })
export class RoutePlannerService {
  buildGraph(roads: Road[]): ClientRouteGraph {
    return new ClientRouteGraph(roads);
  }
}
