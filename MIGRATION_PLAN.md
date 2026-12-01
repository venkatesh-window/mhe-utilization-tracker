# Migration Plan: Caterpillar Intelligent Material Handler Tracking System
## MERN Stack → Angular 19 + ASP.NET Core (.NET 10) + MongoDB + SignalR + Leaflet

---

## 1. Executive Summary & Audit Scope

This document defines the complete migration blueprint for the **Caterpillar Intelligent Material Handler Tracking System** (Thiruvallur Manufacturing Facility) from its existing MERN stack (`React 19 + Vite + Node.js + Express + Socket.IO + Mongoose`) to **`Angular 19 + ASP.NET Core (.NET 10) + MongoDB Official C# Driver + SignalR + Leaflet`**.

### Key Audit Finding: Actual Application Domain Scope
A thorough inspection of every source file in `client/` and `server/` confirms that the existing MERN codebase focuses specifically on **real-time GPS map-matching, kinematic filtering, facility road graph management, multi-stop directed route planning, and GPS simulation playback** for Caterpillar Thiruvallur (`13.096400, 79.904400`):
- **Existing Modules**: Facility road network CRUD & landmarks, 4-stage GPS map-matching pipeline (Adaptive Kalman Filter → RBush Spatial Road Candidates → Hidden Markov Model → Viterbi Trellis + Road Snapper), A* / Dijkstra directed route planner with No-Truck Zones, Socket.IO real-time telemetry streaming, GPS simulation replay (`testGpsData.json`), and an interactive Leaflet facility map UI.
- **Modules Not Present in Existing MERN Codebase**: No `User`, `Auth/Login/JWT`, `Factory` multi-tenant catalog, `Driver`, `Booking`, or `Utilization/Delivery` collections, controllers, routes, or UI pages currently exist in `client/` or `server/`. Per the migration mandate (*"complete technology migration, not a UI redesign or a fresh project — preserve all existing features, algorithms, business logic, data, and behavior"*), all existing features will be migrated with 100% behavioral fidelity without inventing unrequested screens that alter the product's UX, while configuring clean ASP.NET Core validation, CORS, centralized error handling, and secure configuration patterns.

---

## 2. Existing MERN Architecture Audit

### 2.1 Technology Inventory (Existing)
| Layer | Technology / Library | Purpose in Existing Codebase |
|---|---|---|
| Frontend Framework | React `^19.3.1`, Vite `^8.3.6` | Single-page map UI (`TrackingMap`) |
| Styling | Tailwind CSS `^4.3.5` (`@tailwindcss/vite`), custom CSS | Dark industrial Slate/Amber UI + Leaflet overrides |
| Maps | Leaflet `^1.9.4`, `react-leaflet` `^5.0.0` | Satellite / Dark OSM / Offline Blueprint CAD map |
| Icons | `lucide-react` `^1.75.0` | UI console, legend, control icons |
| Real-time Client | `socket.io-client` `^4.8.4` | Live vehicle updates, road sync, simulation state |
| Backend Runtime | Node.js ESM, Express `^4.21.2` | REST API (`PORT=5000`) |
| Real-time Server | Socket.IO `^4.8.1` | Bidirectional telemetry & simulation commands |
| Database / ODM | Mongoose `^8.12.1` + `inMemoryStore.js` fallback | MongoDB (`caterpillar-tracker`) or in-memory fallback |
| Spatial / Geometry | `rbush` `^4.0.1` (`@turf/turf` listed, unused in `src/`) | 2D R-tree bounding-box spatial index |
| Testing | `node:test`, `node:assert/strict` | 7 test suites, 27 tests (all passing at baseline) |

### 2.2 Complete Inventory of Existing Files & Responsibilities

#### Backend (`server/src/`)
1. **Entry & Config**:
   - `index.js`: Express app, HTTP server, Socket.IO setup, CORS (`ALLOWED_ORIGIN`), `/health` endpoint, mounts `/api/roads`, `/api/simulation`, `/api/tracking`, attaches `errorHandler`, calls `connectDB()`, `roadNetworkService.initialize()`, `simulationService.loadObservations()`.
   - `config/db.js`: Connects via Mongoose to `MONGODB_URI || mongodb://127.0.0.1:27017/caterpillar-tracker` (2000ms timeout); falls back to `inMemoryDB` if Mongo daemon is unavailable.
   - `config/inMemoryStore.js`: `MemoryCollection` CRUD mimicking Mongoose chained `.sort().limit().lean()`.
   - `config/roads.json`: 9 directed plant roads (`R01`–`R09`), `directionality: "oneway"`, `flowDirection`, `connectedRoads`, `points`, and `noTruckZone` definitions on `R02` and `R04`.
   - `config/facilityLandmarks.json`: Facility center `[13.096400, 79.904400]`, 27 named landmarks (`L01`–`L27`), and 6 access gates (`G01`–`G06`).
   - `config/testGpsData.json`: 186 chronological observations for `MH001` (2s intervals, noisy GPS around `R01` perimeter loop, accuracy 4–13.5m).
   - `config/testGpsData.backup.json`: 32 multi-vehicle observations (`MH001` & `MH002`) with an outlier point (`accuracy: 14`).
2. **Mongoose Models / Collections**:
   - `models/Road.js` → `roads` collection (`roadId` unique indexed, `roadName`, `points` `[[lat, lon]]`, `directionality` enum `'oneway'|'bidirectional'`, `connectedRoads`, `timestamps`).
   - `models/GPSObservation.js` → `gpsobservations` collection (`vehicleId` indexed, `latitude`, `longitude`, `timestamp` indexed, `speed`, `heading`, `accuracy`, `timestamps`).
   - `models/VehicleState.js` → `vehiclestates` collection (`vehicleId` unique indexed, `latitude`, `longitude`, `rawLatitude`, `rawLongitude`, `roadId`, `roadName`, `heading`, `speed`, `trackingStatus` `'LIVE'|'PREDICTED'|'STALE'`, `confidenceScore`, `isSnapped`, `timestamp`, `timestamps`).
   - `models/TrackingHistory.js` → `trackinghistories` collection (same payload as `VehicleState`, non-unique `vehicleId` + compound index `{ vehicleId: 1, timestamp: 1 }`).
3. **Controllers & Routes**:
   - `roadRoutes.js` / `roadController.js`:
     - `GET /api/roads`
     - `GET /api/roads/landmarks`
     - `POST /api/roads` (returns `201`, or `400` on error)
     - `PUT /api/roads/:roadId` (returns `200`, or `400` on error)
     - `DELETE /api/roads/:roadId` (returns `{ message }`, or `404` on error)
   - `simulationRoutes.js` / `simulationController.js`:
     - `POST /api/simulation/start` (body `{ speed }`)
     - `POST /api/simulation/pause`
     - `POST /api/simulation/resume`
     - `POST /api/simulation/reset`
     - `POST /api/simulation/reload`
     - `GET /api/simulation/status`
   - `trackingRoutes.js` / `trackingController.js`:
     - `GET /api/tracking/:vehicleId/location` (`404` if not found)
     - `GET /api/tracking/:vehicleId/history?limit=1000` (returns `{ vehicleId, count, trajectory }`)
     - `POST /api/tracking/observation` (`201`, validates numerical lat/lon)
   - `GET /health`: returns `{ status: "ok", system, timestamp }`.
4. **Services**:
   - `roadNetworkService.js`: Seeds DB from `roads.json`, builds `RoadNetworkGraph`, rebuilds graph & emits `roads:updated`.
   - `vehicleTrackingService.js`: Runs the 4-algorithm pipeline per observation, maintains per-vehicle `ViterbiMatcher` and `lastConfirmedPositions`, persists `GPSObservation`, `VehicleState`, `TrackingHistory`, computes `roadPath` via `getInterpolatedRoadPath`, emits `vehicle:update`, and handles `resetTracking`.
   - `simulationService.js`: Loads & sorts `testGpsData.json`, watches file via `fs.watch` for live-reload, schedules playback timer respecting `deltaMs / speedMultiplier` (clamped `[0.25, 20.0]`, min step `100ms`), emits `simulation:status`.
5. **Socket.IO (`sockets/trackingSocket.js`)**:
   - On connect: emits `roads:init`, `simulation:status`, and `vehicle:update` (for `MH001` if present).
   - Listens: `simulation:start`, `simulation:pause`, `simulation:resume`, `simulation:reset`, `simulation:setSpeed`, `tracking:observation` (with ack `{ success, data | error }`).
6. **Core Algorithms (`server/src/algorithms/`)**:
   - `coordinateTransform.js`: Local Cartesian projection anchored at `(13.096400, 79.904400)`, `R = 6378137.0`, `geoToMetric`, `metricToGeo`, `metricDistance`, `haversineDistance`, `calculateBearing`, `calculateMetricHeading`.
   - `adaptiveKalman.js`: `AdaptiveKalmanFilter` (`[x, y, vx, vy]^T`, `q=1.0`, `defaultGpsAccuracy=4.0`, `outlierThreshold=9.21`, `maxMissedUpdates=10`, dynamic `dt` clamped `(0.001, 10.0]`, adaptive `R`, Mahalanobis distance `d^2` with `> 2.5x` rejection and moderate `R` scaling, Joseph-form `P` update, `handleMissingObservation`) + `VehicleKalmanTracker` (per-vehicle map).
   - `roadGeometry.js`: `validateRoadGeometry`, `segmentsIntersect`, `projectPointToSegment`, `isNoTruckZoneSegment`, `decomposeRoadToSegments`.
   - `roadGraph.js`: `RoadNetworkGraph` (`junctionTolerance = 3.5m`, RBush index, directed edges honoring `oneway`/`bidirectional` & No-Truck Zones, cross-road junction edges within `junctionTolerance` or intersection or `35m` if `connectedRoads`, Dijkstra `findShortestSegmentPath`, `getNetworkDistance`, `shortestPathDistance`, `getInterpolatedRoadPath`).
   - `roadCandidates.js`: `generateRoadCandidates` (topK, 3-sigma gate `clamp(3.5*uncertainty, baseRadius=40, 120)` + 2x fallback, heading delta, wrong-way `15m` penalty, same-road `-2m` continuity bonus).
   - `hmmMatcher.js`: `HMMMapMatcher` (`beta=6.0`, `defaultSigma=4.0`, `maxVehicleSpeed=10.0`, `unconnectedPenalty=80.0`, Gaussian emission log-prob minus heading penalty `(headingDelta/180)*1.5`, Newson & Krumm transition log-prob minus quadratic speed excess penalty).
   - `viterbiMatcher.js`: `ViterbiMatcher` (`maxWindowSize=40`, log-space DP trellis, collapse/underflow emission fallback recovery, `getOptimalSequence` backtrack).
   - `roadSnapper.js`: `snapToRoad` (`maxSnapDistance=35.0`, projection onto chosen segment, heading alignment, `LIVE`/`PREDICTED`/`STALE`, confidence score).
   - `routePlanner.js`: `RoutePlanner` (A* + Dijkstra validation + `planRoute` + `planMultiStopRoute`).
   - `trackingConfidence.js`: `evaluateTrackingStatus`.
7. **CLI & Tests**:
   - `testing/runGpsSimulation.js`: CLI simulation runner (`--speed`, `--reset`).
   - `tests/*.test.js`: 7 test files covering all 4 algorithms, road geometry validation, integrated pipeline, and route planner (27 tests total).

#### Frontend (`client/src/`)
1. **Pages & Entry**: `main.jsx`, `App.jsx`, `pages/TrackingMap.jsx` (header with CAT badge, facility tag, active vehicle telemetry pill, connection status dot, full-height `<FacilityMap />`).
2. **State & Services**:
   - `hooks/useTracking.js`: Loads initial roads (with built-in `roads.json` fallback) & simulation status, subscribes to Socket.IO events, tracks `vehicles`, `trajectories` (blue), `rawTrajectories` (red), `simulationStatus`, `isConnected`, `selectedRoad`.
   - `services/trackingApi.js`: REST wrapper for roads, tracking, simulation, observation injection.
   - `services/socket.js`: Socket.IO client singleton.
   - `algorithms/routePlanner.js`: `ClientRoutePlanner` (A* + Dijkstra validation + `planMultiStopRoute`, respecting one-way rules and No-Truck Zones).
3. **Active Components**:
   - `FacilityMap.jsx`: Leaflet map (`center: [13.096400, 79.904400], zoom: 16, minZoom: 14, maxZoom: 19`), tile switcher (`Satellite` ArcGIS, `Dark` OSM with CSS filter, `Offline CAD` blueprint grid, optional `Cat GIS` via `VITE_MAP_TILE_URL`), layer toggles (`Blocks`, `Arrows`), route computation (`useMemo`).
   - `RoadLayer.jsx`: Road casing + surface polylines (`oneway` dashed, selected highlighted), No-Truck Zone red hazard overlays + badges, directed yellow flow arrow markers spaced ~35m apart, tooltips & popups.
   - `FacilityLandmarks.jsx`: 27 named building/yard/dock/checkpoint badges + red `"U"` origin pin + 6 access gate markers with tooltips & popups.
   - `GreenRouteLayer.jsx`: 3-layer emerald shortest-route polyline (halo, green core, white dashed flow), departure beacon, numbered amber stop pins, emerald arrival flag marker.
   - `VehicleMarker.jsx`: Animated pulse ring + rotated core arrow dot + `vehicleId` badge + telemetry popup.
   - `VehicleTrajectory.jsx`: Red raw noisy GPS polyline + circle markers (`Raw Sensor Ping #N`), blue 3-layer road-snapped polyline, amber real-time correction connector segment.
   - `MapTouchHandler.jsx`: Click-anywhere coordinate inspector with accuracy circle + popup copy button.
   - `CoordinateHud.jsx`: Top-center pill HUD showing touched lat/lon with copy & dismiss.
   - `SensorTestPanel.jsx`: Top-left collapsible console (`330px`) with Shortest Route Navigation (origin, sliding multi-stop drawer up to 5 stops, destination, error alert, itinerary bar, show/hide green toggle), Sensor GPS Stream controls (`Start Stream`/`Pause`/`Resume`, `Reset`, `1x`/`2x`/`5x` speed, progress counter), Path Representation counters + visibility toggles + Clear, active snap status.
   - `MapLegend.jsx`: Bottom-right collapsible legend card.

### 2.3 Issues, Bugs, Duplication & Dead Code Identified During Audit
1. **Bug — `RoadNetworkService.createRoad` (`server/src/services/roadNetworkService.js:106`)**: Calls `new Road(roadData)` and `await road.save()`, but `Road` (`server/src/models/Road.js`) is a plain object wrapper, not a Mongoose constructor. Fix in .NET: use `IRoadRepository.CreateAsync(...)`.
2. **Bug — Destructive Re-Seeding (`server/src/services/roadNetworkService.js:36`)**: `if (roads.length === 0 || roads.length !== 9)` deletes and overwrites all roads on startup if a user adds or deletes a road. Fix in .NET: seed from `roads.json` only when the `roads` collection is empty (`Count == 0`), preserving user CRUD edits across restarts.
3. **Bug — React Hooks Order Violation (`client/src/components/RoadLayer.jsx:101-104`)**: Early `return null` precedes `useMemo` calls. Eliminated naturally by moving to Angular Services/Computed Signals.
4. **Unused/Legacy Components & Files**:
   - `client/src/components/ShortestRoutePanel.jsx` and `client/src/components/SimulationControls.jsx` (superseded by `SensorTestPanel.jsx`; never imported).
   - `client/src/App.css`, `client/src/assets/hero.png`, `react.svg`, `vite.svg`, `client/public/icons.svg`, `client/README.md` (unused Vite template boilerplate).
   - Unused imports: `Sun`, `Eye`, `EyeOff`, `ShieldAlert` in `FacilityMap.jsx`; `MapPin` in `SensorTestPanel.jsx`; `Send` in `MapTouchHandler.jsx`; `useMap` / `autoCenter` in `VehicleMarker.jsx`.
   - Unused NPM dependencies: `@turf/turf` and `mongodb-memory-server` in `server/package.json`.
   - `server/src/algorithms/trackingConfidence.js`: Standalone helper not wired into `vehicleTrackingService.js`.
   - Dead prop wiring: `sendSensorPoint` passed to `SensorTestPanel` (ignored) and `handleSend` defined in `MapTouchHandler` (unwired). Note: in Angular, we can wire a clean optional "Send Ping" action OR preserve exact current UI behavior cleanly.
5. **Duplicated Logic & Configs**:
   - `roads.json` and `facilityLandmarks.json` duplicated in both `client/src/config/` and `server/src/config/`.
   - Metric transform (`geoToMetric`, `metricDistance`, `isNoTruckZoneSegment`) duplicated in 3 files.
   - `RoutePlanner` exists on both server (`server/src/algorithms/routePlanner.js`) and client (`client/src/algorithms/routePlanner.js`) with a subtle cross-road edge difference: client `buildGraph` enforces directional `d_end_start` / `d_start_end` checks (`threshold = explicitlyConnected ? 35.0 : 8.0`), whereas server `RoadNetworkGraph._buildEdges` adds symmetric cross-road edges at intersections/endpoints (`junctionTolerance = 3.5m` or `35m` if `connectedRoads`). **Both behaviors must be preserved faithfully** (server `RoadNetworkGraph` for HMM/Viterbi map-matching and server-side route tests; client `ClientRoutePlanner` logic in Angular `RoutePlannerService` for exact UI green-route parity, plus optional backend route API!).

---

## 3. Target Architecture (Angular 19 + .NET 10 + MongoDB + SignalR)

### 3.1 Backend Solution (`server/CaterpillarMHE.sln`)
Clean 5-project .NET 10 solution mirroring Clean/Layered Architecture without over-abstraction:

- **`CaterpillarMHE.Domain`** (No external dependencies)
  - Entities (MongoDB BSON-compatible): `Road`, `NoTruckZone`, `GpsObservation`, `VehicleState`, `TrackingHistory`, `FacilityLandmark`, `FacilityGate`, `FacilityLandmarksDataset`.
  - Enums: `RoadDirectionality` (`oneway`, `bidirectional`), `TrackingStatus` (`LIVE`, `PREDICTED`, `STALE`), `SimulationRunState` (`IDLE`, `RUNNING`, `PAUSED`, `COMPLETED`).
  - Domain Value Objects / Algorithm Models: `MetricPoint`, `GeoCoordinate`, `RoadSegment`, `KalmanFilteredState`, `RoadCandidate`, `ViterbiStepCandidate`, `SnappedPosition`, `SimulationStatusDto`, `RoutePlanResult`.
- **`CaterpillarMHE.Application`** (Depends on `Domain`)
  - Interfaces: `IRoadRepository`, `IGpsObservationRepository`, `IVehicleStateRepository`, `ITrackingHistoryRepository`, `ITrackingNotificationPublisher`, `IFacilityDataProvider`, `IRoadNetworkService`, `IVehicleTrackingService`, `ISimulationService`.
  - Algorithms (exact mathematical ports in `double` precision):
    - `CoordinateTransform` (anchor `13.096400, 79.904400`, `EarthRadiusMeters = 6378137.0`)
    - `AdaptiveKalmanFilter` & `VehicleKalmanTracker`
    - `RoadGeometry` (`ValidateRoadGeometry`, `SegmentsIntersect`, `ProjectPointToSegment`, `IsNoTruckZoneSegment`, `DecomposeRoadToSegments`)
    - `SpatialIndex` (2D R-Tree / spatial grid matching RBush bounding-box queries identically)
    - `RoadNetworkGraph` (`Build`, `FindSegmentsNear`, `FindShortestSegmentPath`, `GetNetworkDistance`, `ShortestPathDistance`, `GetInterpolatedRoadPath`)
    - `RoadCandidateGenerator` (`GenerateRoadCandidates`)
    - `HmmMapMatcher` (`ComputeEmissionLogProb`, `ComputeTransitionLogProb`)
    - `ViterbiMatcher` (`ProcessStep`, `GetOptimalSequence`)
    - `RoadSnapper` (`SnapToRoad`)
    - `TrackingConfidenceEvaluator`
    - `RoutePlanner` (server A* + Dijkstra + multi-stop)
  - Services: `RoadNetworkService`, `VehicleTrackingService`, `SimulationService`.
  - DTOs & Request Validation.
- **`CaterpillarMHE.Infrastructure`** (Depends on `Application`, `Domain`; `MongoDB.Driver` 3.x)
  - `MongoDbSettings` (`ConnectionString`, `DatabaseName`, `UseInMemoryFallbackWhenOffline`).
  - `MongoDbContext` (initializes `IMongoDatabase`, creates MongoDB indexes matching Mongoose schemas, supports transparent fallback to thread-safe `InMemoryRepositoryStore` only if `MongoDB` daemon is unreachable when `UseInMemoryFallbackWhenOffline = true`).
  - Repositories: `MongoRoadRepository`, `MongoGpsObservationRepository`, `MongoVehicleStateRepository`, `MongoTrackingHistoryRepository` (plus matching in-memory store implementations for offline resilience/unit tests).
  - `FileFacilityDataProvider`: Reads `roads.json`, `facilityLandmarks.json`, `testGpsData.json` and watches `testGpsData.json` via `FileSystemWatcher` (debounced 300ms) for live reload.
  - `SimulationBackgroundWorker` (`BackgroundService` or timer-driven hosted simulation service).
- **`CaterpillarMHE.Api`** (Depends on `Application`, `Infrastructure`)
  - Controllers: `RoadsController` (`/api/roads`), `SimulationController` (`/api/simulation`), `TrackingController` (`/api/tracking`), `HealthController` (`/health`).
  - SignalR Hub: `TrackingHub` (`/hubs/tracking`) + `SignalRTrackingNotificationPublisher`.
  - Middleware: `GlobalExceptionMiddleware` (consistent `{ error: "..." }` JSON responses with HTTP status codes).
  - Configuration: `Program.cs`, `appsettings.json`, `appsettings.Development.json`, Swagger/OpenAPI, CORS (`AllowedOrigins`), camelCase JSON serialization (`JsonNamingPolicy.CamelCase`) + enum string serialization (`LIVE`, `PREDICTED`, `STALE`, `IDLE`, `RUNNING`, `PAUSED`, `COMPLETED`, `oneway`, `bidirectional`).
- **`CaterpillarMHE.Tests`** (xUnit)
  - Unit tests mirroring all 27 Node.js tests (`AdaptiveKalmanTests`, `RoadGeometryValidationTests`, `RoadGraphTests`, `HmmMatcherTests`, `ViterbiMatcherTests`, `IntegratedPipelineTests`, `RoutePlannerTests`).
  - Golden GPS Algorithm Regression Tests comparing every single observation of `testGpsData.json` (186 points) and `testGpsData.backup.json` (32 points) plus synthetic noise/corner/parallel/outage/outlier scenarios against the captured Node.js reference JSON within strict floating-point tolerances (`<= 1e-6` degrees lat/lon, `<= 1e-3` m/s speed, identical `roadId`, `segmentId`, `trackingStatus`).
  - MongoDB CRUD & compatibility integration tests + REST API / SignalR Hub integration tests (`WebApplicationFactory`).

### 3.2 Frontend Architecture (`client/` — Angular 19)
Standalone Angular 19 application preserving the exact dark industrial Caterpillar visual design (`#0d1117`, `#0f172a`, `#fbbf24` / `amber-400`, `#10b981` emerald, `#3b82f6` blue, `#ef4444` red):
- `src/environments/environment.ts` & `environment.development.ts`: `apiBaseUrl`, `signalRHubUrl`, `internalMapTileUrl`.
- `src/app/core/models/`: Strong TypeScript interfaces (`Road`, `FacilityLandmark`, `FacilityGate`, `VehiclePosition`, `SimulationStatus`, `RouteResult`, `TouchedPoint`, `MapStyleOption`, `GpsObservationRequest`).
- `src/app/core/services/`:
  - `tracking-api.service.ts` (`HttpClient` REST service)
  - `tracking-signalr.service.ts` (`@microsoft/signalr` `HubConnection` with automatic reconnect, connection status signal, `takeUntilDestroyed` cleanup, group subscriptions, invoke commands)
  - `tracking-state.service.ts` (Angular Signals managing `roads`, `vehicles`, `trajectories`, `rawTrajectories`, `simulationStatus`, `isConnected`, `selectedRoad`, `loading`, `error`, plus actions)
  - `route-planner.service.ts` (Direct TypeScript port of `ClientRoutePlanner` — A*, Dijkstra reference validation, multi-stop routing, No-Truck Zone filtering)
- `src/app/features/tracking-map/`:
  - `tracking-map.page.ts` (lazy-loaded standalone route `/`)
  - `components/facility-map/` (Imperative Leaflet instance initialized once in `AfterViewInit`, `NgZone.runOutsideAngular` / `effect()` layer synchronization so Leaflet never reinitializes on Angular change detection; manages road layer, landmark layer, green route layer, trajectory layer, vehicle markers, touch handler, tile switcher, and layer visibility)
  - `components/sensor-test-panel/` (Angular Reactive Forms / Signal-bound console matching existing UI 1:1 — origin/stops/destination navigation, GPS stream playback & speed controls, Red/Blue trajectory counters & toggles, active snap status)
  - `components/coordinate-hud/` (Floating coordinate inspection pill with copy feedback)
  - `components/map-legend/` (Collapsible legend panel)
- `src/app/app.routes.ts` & `src/app/app.config.ts` (`provideRouter`, `provideHttpClient`, `provideZoneChangeDetection`).

---

## 4. Detailed Migration Mappings

### 4.1 REST API Mapping (100% Route & Payload Compatibility)
| MERN Route | ASP.NET Core Endpoint | Method | Status Codes | Notes |
|---|---|---|---|---|
| `GET /health` | `HealthController.GetHealth` | `GET` | `200` | `{ status: "ok", system, timestamp }` |
| `GET /api/roads` | `RoadsController.GetRoads` | `GET` | `200` | Sorted by `roadId` ascending |
| `GET /api/roads/landmarks` | `RoadsController.GetLandmarks` | `GET` | `200` | Returns `facilityLandmarks.json` payload |
| `POST /api/roads` | `RoadsController.CreateRoad` | `POST` | `201`, `400` | Validates geometry, persists, rebuilds graph, emits `roads:updated` |
| `PUT /api/roads/:roadId` | `RoadsController.UpdateRoad` | `PUT` | `200`, `400`, `404` | Validates if points provided, updates, rebuilds graph |
| `DELETE /api/roads/:roadId` | `RoadsController.DeleteRoad` | `DELETE` | `200`, `404` | Deletes, rebuilds graph, returns `{ message }` |
| `POST /api/simulation/start` | `SimulationController.Start` | `POST` | `200` | Body `{ speed? }` |
| `POST /api/simulation/pause` | `SimulationController.Pause` | `POST` | `200` | |
| `POST /api/simulation/resume` | `SimulationController.Resume` | `POST` | `200` | |
| `POST /api/simulation/reset` | `SimulationController.Reset` | `POST` | `200` | |
| `POST /api/simulation/reload` | `SimulationController.Reload` | `POST` | `200` | |
| `GET /api/simulation/status` | `SimulationController.GetStatus` | `GET` | `200` | |
| `GET /api/tracking/:vehicleId/location` | `TrackingController.GetLocation` | `GET` | `200`, `404` | |
| `GET /api/tracking/:vehicleId/history` | `TrackingController.GetHistory` | `GET` | `200` | Query `?limit=1000` (capped/paginated cleanly), `{ vehicleId, count, trajectory }` |
| `POST /api/tracking/observation` | `TrackingController.PostObservation` | `POST` | `201`, `400` | Validates numerical lat/lon & range |

### 4.2 Real-Time Communication Mapping (Socket.IO → SignalR `/hubs/tracking`)
| Direction | Socket.IO Event | SignalR Event / Hub Method | Payload |
|---|---|---|---|
| Server → Client | `roads:init` | `roads:init` | `Road[]` sent on `OnConnectedAsync` |
| Server → Client | `roads:updated` | `roads:updated` | `Road[]` broadcast on road graph rebuild |
| Server → Client | `simulation:status` | `simulation:status` | `SimulationStatusDto` sent on connect & state changes |
| Server → Client | `vehicle:update` | `vehicle:update` | `VehicleUpdateDto` (includes `roadPath`) sent on connect (MH001) & each observation |
| Server → Client | `tracking:reset` | `tracking:reset` | `{ vehicleId: string \| null }` |
| Client → Server | `simulation:start` | `StartSimulation(speed)` | `double speed = 1.0` |
| Client → Server | `simulation:pause` | `PauseSimulation()` | — |
| Client → Server | `simulation:resume` | `ResumeSimulation()` | — |
| Client → Server | `simulation:reset` | `ResetSimulation()` | — |
| Client → Server | `simulation:setSpeed` | `SetSimulationSpeed(speed)` | `double speed` |
| Client → Server | `tracking:observation` | `SendTrackingObservation(obs)` | Returns `{ success, data?, error? }` |
| Client → Server | *(New Scalability)* | `SubscribeVehicle(vehicleId)` / `SubscribeFacility(facilityId)` | SignalR group management |

### 4.3 MongoDB Compatibility Strategy
- **Database Name**: `caterpillar-tracker` (configurable via `MongoDbSettings:ConnectionString` / `MONGODB_URI`).
- **Collections Preserved**: `roads`, `gpsobservations`, `vehiclestates`, `trackinghistories`.
- **ObjectId & Field Parity**:
  - `_id`: `ObjectId` mapped with `[BsonId] [BsonRepresentation(BsonType.ObjectId)]` (auto-generated on insert, excluded/mapped cleanly in JSON DTOs so API responses stay clean and Mongoose-created docs deserialize seamlessly).
  - Exact camelCase BSON element names (`roadId`, `roadName`, `points`, `directionality`, `connectedRoads`, `vehicleId`, `latitude`, `longitude`, `rawLatitude`, `rawLongitude`, `heading`, `speed`, `accuracy`, `trackingStatus`, `confidenceScore`, `isSnapped`, `timestamp`, `createdAt`, `updatedAt`).
  - `[BsonIgnoreExtraElements]` on domain entities plus explicit optional metadata (`id`, `name`, `flowDirection`, `description`, `noTruckZone`, `__v`) so existing documents created by Mongoose 8 deserialize with zero errors.
  - String enum representation (`[BsonRepresentation(BsonType.String)]`) matching Mongoose string enums (`oneway`/`bidirectional`, `LIVE`/`PREDICTED`/`STALE`).
- **Indexes**: Created idempotently at startup (`roads.roadId` unique, `gpsobservations.vehicleId` & `timestamp`, `vehiclestates.vehicleId` unique, `trackinghistories.vehicleId` & compound `{ vehicleId: 1, timestamp: 1 }`).

---

## 5. GPS Algorithm Preservation & Numerical Parity Strategy

Every mathematical constant, matrix operation, and branch in the 4-stage pipeline will be ported identically:
1. **CoordinateTransform**: WGS84 spherical-earth local tangent projection (`Origin = (13.096400, 79.904400)`, `R = 6378137.0`). Mutable origin supported per instance/context for unit testing parity.
2. **Adaptive Kalman Filter**: 4-state `[x, y, vx, vy]`, `P(0) = diag(sigma0^2, sigma0^2, 25, 25)`, `q = 1.0`, `dt` clamped `(0.001, 10.0]`, `baseSigma = max(accuracy, 1.5)`, `outlierThreshold = 9.21`, reject if `d^2 > 2.5 * 9.21`, scale `R` if `9.21 < d^2 <= 23.025`, Joseph-form covariance update `(I-KH)P(I-KH)^T + KRK^T`, symmetry averaging, per-vehicle independent instances via `ConcurrentDictionary<string, AdaptiveKalmanFilter>`.
3. **Road Network Graph & Candidate Search**: Metric segment decomposition, `isNoTruckZoneSegment` tolerances (`0.00002` deg), R-Tree bounding box search with dynamic `clamp(uncertainty * 3.5, 40, 120)` + `2x` fallback, wrong-way `15.0` penalty, same-road `-2.0` continuity bonus, top `K = 6` in pipeline (`5` default).
4. **HMM + Viterbi**: Gaussian emission `sigma = max(2.5, uncertainty)` + `(headingDelta/180)*1.5`, Newson & Krumm transition (`beta = 6.0`, `maxVehicleSpeed = 10.0`, `unconnectedPenalty = 80.0`, speed excess `(excess^2)/4.0`), `maxWindowSize = 40` sliding window, collapse fallback recovery.
5. **Road Snapper & Interpolated Path**: `maxSnapDistance = 35.0`, perpendicular projection, bidirectional/oneway heading snapping, confidence scoring, Dijkstra path interpolation along road vertices.

**Verification**: Capture golden outputs from the existing Node.js pipeline on `testGpsData.json` (186 points), `testGpsData.backup.json` (32 points), and synthetic corner/parallel/outage/outlier test suites before deleting Node.js code; assert exact parity in xUnit regression tests.

---

## 6. Migration Phases & Checklist

- [x] **Phase 1: Codebase Audit & Planning** — Complete inspection of MERN codebase; author `MIGRATION_PLAN.md`.
- [x] **Phase 2: Golden Reference Capture & Environment Setup** — Export Node.js baseline algorithm outputs; install .NET 10 SDK & configure local MongoDB verification.
- [x] **Phase 3: .NET 10 Backend Migration** — Create `CaterpillarMHE.sln` (`Domain`, `Application`, `Infrastructure`, `Api`, `Tests`), implement algorithms, MongoDB repositories, REST APIs, SignalR Hub, and simulation service.
- [x] **Phase 4: Backend & GPS Regression Testing** — Run xUnit unit tests, MongoDB integration tests, API/SignalR tests, and golden dataset numerical regression tests.
- [x] **Phase 5: Angular 19 Frontend Migration** — Replace React with Angular 19 standalone app (`client/`), Tailwind v4, Leaflet map components, SignalR client, reactive state, and `RoutePlannerService`.
- [x] **Phase 6: End-to-End Integration & Verification** — Verify `.NET 10` CLI + live MongoDB simulation, SignalR + API integration, and Angular Karma `ChromeHeadless` DOM + Leaflet tests.
- [x] **Phase 7: Legacy Cleanup & Final Reporting** — Remove legacy MERN source artifacts, update `README.md` & `.env.example`, and author `MIGRATION_REPORT.md`.

---

## 7. Risks & Mitigations

| Risk | Impact | Mitigation |
|---|---|---|
| Floating-point divergence in Kalman/Viterbi (`double` vs JS IEEE-754 `number`) | Slightly different tie-breaks or drift | Both JS `number` and C# `double` are IEEE-754 64-bit; preserve exact operation ordering and assert against golden dataset |
| Leaflet marker/polyline reinitialization on Angular change detection | Map flicker, lost zoom/pan, memory leaks | Manage Leaflet imperatively in `NgZone.runOutsideAngular` using `L.LayerGroup` diffs and `DestroyRef` cleanup |
| MongoDB `ObjectId` vs `string` mismatch with existing Mongoose documents | Read failures on existing collections | Map `_id` as `BsonType.ObjectId`, ignore Mongoose `__v` via `[BsonIgnoreExtraElements]`, verify with real MongoDB test |
| SignalR vs Socket.IO payload casing or enum serialization differences | Frontend breaks on `LIVE` vs `0` | Configure `JsonStringEnumConverter` and `JsonNamingPolicy.CamelCase` globally on both Controllers and SignalR `AddJsonProtocol` |
| `testGpsData.json` live watch & file path resolution in .NET | Simulation fails to locate config JSONs | Resolve paths via `IHostEnvironment.ContentRootPath` / configurable `DataFilesSettings` and copy config JSONs to output directory |
