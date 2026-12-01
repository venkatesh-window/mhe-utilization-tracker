export type LatLngTuple = [number, number];

export type RoadDirectionality = 'oneway' | 'bidirectional';
export type TrackingStatus = 'LIVE' | 'PREDICTED' | 'STALE';
export type LiveFeedState = 'UNCONFIGURED' | 'STOPPED' | 'POLLING' | 'CONNECTED' | 'ERROR';
export type MapStyleId = 'satellite' | 'dark' | 'blueprint' | 'internal';

export interface NoTruckZone {
  startCoords: LatLngTuple;
  endCoords: LatLngTuple;
  label: string;
}

export interface Road {
  id?: string;
  roadId: string;
  name?: string;
  roadName: string;
  directionality: RoadDirectionality;
  flowDirection?: string | null;
  description?: string | null;
  connectedRoads: string[];
  points: LatLngTuple[];
  noTruckZone?: NoTruckZone | null;
}

export interface FacilityLandmark {
  id: string;
  name: string;
  shortName: string;
  category: string;
  type: string;
  coordinates: LatLngTuple;
  badgeColor: string;
  textColor: string;
  description: string;
}

export interface FacilityGate {
  id: string;
  name: string;
  coordinates: LatLngTuple;
  hasOfficer: boolean;
}

export interface FacilityLandmarksDataset {
  facility: string;
  center: LatLngTuple;
  landmarks: FacilityLandmark[];
  gates: FacilityGate[];
}

export interface GpsObservation {
  vehicleId: string;
  latitude: number;
  longitude: number;
  timestamp: string;
  speed?: number | null;
  heading?: number | null;
  accuracy?: number | null;
}

export interface GpsObservationRequest {
  vehicleId?: string;
  latitude: number;
  longitude: number;
  speed?: number;
  heading?: number;
  accuracy?: number;
  timestamp?: string;
}

export interface VehiclePosition {
  vehicleId: string;
  latitude: number;
  longitude: number;
  rawLatitude?: number | null;
  rawLongitude?: number | null;
  roadId?: string | null;
  roadName?: string | null;
  heading?: number | null;
  speed: number;
  trackingStatus: TrackingStatus;
  confidenceScore: number;
  isSnapped: boolean;
  timestamp: string;
  roadPath?: LatLngTuple[];
}

export interface LiveTrackingStatus {
  state: LiveFeedState;
  isConfigured: boolean;
  isPolling: boolean;
  provider: string;
  targetHost?: string | null;
  pollIntervalSeconds: number;
  totalPolls: number;
  successfulPolls: number;
  failedPolls: number;
  totalIngestedObservations: number;
  activeVehicleCount: number;
  activeVehicleIds: string[];
  lastPollAt?: string | null;
  lastSuccessAt?: string | null;
  lastError?: string | null;
}

export interface LiveSyncResult {
  success: boolean;
  polledAt: string;
  fetchedCount: number;
  ingestedCount: number;
  skippedDuplicateCount: number;
  invalidCount: number;
  error?: string | null;
  vehicles: VehiclePosition[];
}

export interface TrackingResetEvent {
  vehicleId?: string | null;
}

export interface TouchedPoint {
  lat: number;
  lng: number;
}

export interface RouteWaypoint {
  name: string;
  coords: LatLngTuple;
  order?: number;
}

export interface RouteStop {
  id: string;
  order: number;
  name: string;
  coords: LatLngTuple;
}

export interface RouteLeg {
  legIndex: number;
  fromName: string;
  toName: string;
  distanceMeters: number;
  estimatedDurationSec: number;
  pathCoordinates: LatLngTuple[];
}

export interface RouteAlgorithmSummary {
  name: string;
  distanceMeters: number;
  nodesExplored?: number;
  durationMs?: number;
  isValidated?: boolean;
  differenceMeters?: number;
}

export interface RouteResult {
  error?: string;
  origin?: {
    name: string;
    coords: LatLngTuple;
  };
  destination?: {
    name: string;
    coords: LatLngTuple;
  };
  stops?: RouteStop[];
  legs?: RouteLeg[];
  isMultiStop?: boolean;
  pathCoordinates?: LatLngTuple[];
  distanceMeters?: number;
  distanceKm?: string;
  estimatedDurationSec?: number;
  segmentCount?: number;
  primaryAlgorithm?: RouteAlgorithmSummary;
  validationAlgorithm?: RouteAlgorithmSummary;
}

export interface HubAck<T> {
  success: boolean;
  data?: T;
  error?: string;
}

export interface VehicleCatalogEntry {
  vehicleId: string;
  roadId?: string | null;
  roadName?: string | null;
  trackingStatus?: TrackingStatus | null;
  latitude?: number | null;
  longitude?: number | null;
  rawLatitude?: number | null;
  rawLongitude?: number | null;
  speed?: number | null;
  observationCount: number;
  distinctObservationCount: number;
  historyCount: number;
  lastUpdatedAt?: string | null;
}

export interface RawGpsPoint {
  latitude: number;
  longitude: number;
  speed?: number | null;
  heading?: number | null;
  accuracy?: number | null;
  source?: string | null;
  timestamp: string;
  fetchedAt?: string | null;
}

export interface TrajectoryPoint {
  latitude: number;
  longitude: number;
  rawLatitude?: number | null;
  rawLongitude?: number | null;
  roadId?: string | null;
  roadName?: string | null;
  heading?: number | null;
  speed: number;
  trackingStatus: TrackingStatus;
  confidenceScore: number;
  isSnapped: boolean;
  timestamp: string;
  roadPath?: LatLngTuple[] | null;
}

export interface VehiclePathResponse {
  vehicleId: string;
  database: string;
  latestState?: VehiclePosition | null;
  totalLoggedObservations: number;
  rawPointCount: number;
  correctedStepCount: number;
  rawPoints: RawGpsPoint[];
  correctedPath: LatLngTuple[];
  correctedPoints: TrajectoryPoint[];
}

export interface GpsApiFetchedItem {
  vehicleId: string;
  latitude: number;
  longitude: number;
  speed?: number | null;
  heading?: number | null;
  accuracy?: number | null;
  timestamp: string;
  status: string;
}

export interface GpsApiFetchLog {
  fetchId: string;
  source: string;
  targetHost?: string | null;
  httpStatusCode?: number | null;
  success: boolean;
  fetchedCount: number;
  ingestedCount: number;
  skippedDuplicateCount: number;
  invalidCount: number;
  vehicleIds: string[];
  items: GpsApiFetchedItem[];
  error?: string | null;
  fetchedAt: string;
}

export interface ApiFetchLogsResponse {
  database: string;
  count: number;
  logs: GpsApiFetchLog[];
}
