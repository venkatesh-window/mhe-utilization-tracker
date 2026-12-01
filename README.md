# Caterpillar Intelligent Material Handler Tracking System

Real-time GPS Map-Matching and Kinematic Tracking Application for the Caterpillar Thiruvallur Manufacturing Facility, powered by **Angular 19 + ASP.NET Core (.NET 10) + MongoDB + SignalR + Leaflet + SkyNav Live GPS API v2**.

Combines four integrated core algorithms running on the .NET 10 backend plus real-time directed route planning:
1. **Adaptive Kalman Filter (AKF)** – Constant-velocity kinematic estimation with Joseph-form covariance stabilization, dynamic $\Delta t$, innovation residuals, and Mahalanobis outlier detection.
2. **Road Network Graph & 2D R-Tree Spatial Index** – Topological graph representation of internal facility roads with STR R-Tree metric spatial indexing and Dijkstra shortest-path calculations.
3. **Hidden Markov Model (HMM)** – Positional Gaussian emission probability with Newson & Krumm exponential network discrepancy transition model.
4. **Viterbi Algorithm** – Numerically stable log-likelihood dynamic programming trellis optimizer with sliding window support for real-time streaming road matching.
5. **A* & Dijkstra Directed Route Planner** – Shortest path navigation across 27 facility landmarks strictly honoring one-way plant circulation and No-Truck Zone corridors.

---

## 1. System Architecture

```
LIVE SKYNAV GPS API v2 (*.skynavgps.com/api_v2/... via Server-Side .env Credentials)
            |
            v
[1] SECURE SERVER-SIDE POLLING / WEBHOOK INGESTION (HTTPS + Domain Allowlist + Deduplication)
            |
            v
[2] ADAPTIVE KALMAN FILTER (Easting/Northing metric projection, dynamic Q, adaptive R, Joseph form)
            |
            v
[3] ROAD NETWORK GRAPH & 2D R-TREE (Top-K candidate segments within 3-sigma uncertainty radius)
            |
            v
[4] HIDDEN MARKOV MODEL (Emission Gaussian density + Transition network shortest path discrepancy)
            |
            v
[5] VITERBI DYNAMIC PROGRAMMING (Log-likelihood trellis optimization + backpointer path resolution)
            |
            v
[6] ROAD-CONSTRAINED SNAPPING (Perpendicular metric projection, heading alignment, confidence scoring)
            |
            v
[7] PERSISTENCE & BROADCAST (MongoDB Official C# Driver / In-Memory Fallback + ASP.NET Core SignalR)
            |
            v
[8] ANGULAR 19 + LEAFLET FACILITY MAP (Standalone components, Signals, Reactive Forms, SignalR client)
```

---

## 2. SkyNav Live GPS `.env` Configuration & Security

All SkyNav credentials stay strictly on the .NET backend (`.env` is gitignored and never sent to Angular):

1. Open `.env` in the repository root (copied from `.env.example`) and set:
   ```env
   SKYNAV_API_URL=https://YOUR_SUBDOMAIN.skynavgps.com/api_v2/YOUR_ENDPOINT
   SKYNAV_AUTHORIZATION_KEY=YOUR_SKYNAV_AUTHORIZATION_KEY
   ```
2. Security controls enforced automatically:
   - **HTTPS & Host Allowlist**: Rejects plaintext `http://`, IP addresses, `localhost`, and non-`*.skynavgps.com` domains or paths missing `/api_v2`.
   - **No Credential Redirect Leakage**: `SocketsHttpHandler` disables `AllowAutoRedirect` so `Authorization` headers can never be forwarded to another origin.
   - **Secret Redaction & Response Caps**: Authorization tokens and query parameters are never logged or returned in `/api/live-tracking/status` or `/health`; upstream payloads are capped at 5 MB.
   - **Fail-Closed Webhook & Optional Control API Key**: `POST /api/live-tracking/webhook` requires `SKYNAV_WEBHOOK_SECRET` with constant-time SHA-256 verification; `APP_CONTROL_API_KEY` optionally secures mutating control routes via `X-Api-Key`.
   - **Rate Limiting & Security Headers**: `/api/live-tracking/sync` and control endpoints are rate-limited (`30 req/min`), with `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, and `Cache-Control: no-store`.

---

## 3. Running Tests & Application

```bash
# Install Angular frontend dependencies
npm run install:client

# Build .NET 10 solution & Angular client
npm run build:server
npm run build:client

# Run all .NET 10 unit, SkyNav security/mapper, integration, MongoDB, and golden regression tests
npm test

# Run Angular 19 headless unit & Leaflet DOM tests
npm run test:client

# Perform a single CLI live sync against configured SkyNav api_v2
npm run live:sync

# Reset tracking state via CLI (preserves facility road geometry)
npm run test:tracking:reset
```

Start backend & frontend in two terminals:

```bash
npm run dev:server
npm run dev:client
```

Navigate to `http://localhost:4200`.

---

## 4. API Endpoints & SignalR Hub

### Live SkyNav Tracking
- `GET /api/live-tracking/status` – Safe feed status (host, poll counters, active vehicles; never exposes credentials)
- `POST /api/live-tracking/start` – Start background SkyNav polling (`{ "pollIntervalSeconds": 3 }`)
- `POST /api/live-tracking/stop` – Stop background polling
- `POST /api/live-tracking/sync` – Trigger an immediate live fetch & map-matching pass
- `POST /api/live-tracking/reset` – Reset vehicle state and trajectory history
- `PUT /api/live-tracking/poll-interval` – Update polling interval (`1–300` seconds)
- `GET /api/live-tracking/vehicles` – List all active road-matched vehicles
- `GET /api/live-tracking/vehicles/{vehicleId}/location` – Latest matched location for a vehicle
- `GET /api/live-tracking/vehicles/{vehicleId}/history?limit=1000` – Trajectory history
- `GET /api/live-tracking/logs?vehicleId=&limit=200` – Stored coordinate logs (raw + matched) with active DB backend indicator
- `POST /api/live-tracking/webhook` – Authenticated SkyNav push webhook (requires `SKYNAV_WEBHOOK_SECRET`)

### Facility Roads, Tracking & Health
- `GET /api/roads`, `GET /api/roads/landmarks`, `POST /api/roads`, `PUT /api/roads/{roadId}`, `DELETE /api/roads/{roadId}`
- `GET /api/tracking/vehicles`, `GET /api/tracking/{vehicleId}/location`, `GET /api/tracking/{vehicleId}/history`, `GET /api/tracking/{vehicleId}/observations`, `POST /api/tracking/observation`
- `GET /health` – Backend, database, and live SkyNav status

### SignalR Hub (`/hubs/tracking`)
- **Server → Client Events**: `roads:init`, `roads:updated`, `live:status`, `vehicles:init`, `vehicle:update`, `tracking:reset`
- **Client → Server Methods**: `StartLiveTracking`, `StopLiveTracking`, `SyncLiveNow`, `ResetLiveTracking`, `SetPollInterval`, `SendTrackingObservation`, `SubscribeVehicle`, `UnsubscribeVehicle`, `SubscribeFacility`, `UnsubscribeFacility`
