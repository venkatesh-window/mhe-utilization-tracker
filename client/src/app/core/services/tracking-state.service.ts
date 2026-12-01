import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { firstValueFrom } from 'rxjs';
import defaultRoadsData from '../data/roads.json';
import defaultLandmarksData from '../data/facilityLandmarks.json';
import {
  FacilityLandmarksDataset,
  GpsApiFetchLog,
  GpsObservationRequest,
  LatLngTuple,
  LiveTrackingStatus,
  Road,
  TrackingResetEvent,
  VehicleCatalogEntry,
  VehiclePathResponse,
  VehiclePosition
} from '../models/tracking.models';
import { TrackingApiService } from './tracking-api.service';
import { TrackingSignalrService } from './tracking-signalr.service';

@Injectable({ providedIn: 'root' })
export class TrackingStateService {
  private readonly api = inject(TrackingApiService);
  private readonly signalr = inject(TrackingSignalrService);
  private readonly destroyRef = inject(DestroyRef);

  readonly roads = signal<Road[]>(defaultRoadsData as Road[]);
  readonly landmarksData = signal<FacilityLandmarksDataset>(defaultLandmarksData as FacilityLandmarksDataset);
  readonly vehicles = signal<Record<string, VehiclePosition>>({});
  readonly trajectories = signal<Record<string, LatLngTuple[]>>({});
  readonly rawTrajectories = signal<Record<string, LatLngTuple[]>>({});
  readonly vehicleCatalog = signal<VehicleCatalogEntry[]>([]);
  readonly vehiclePathDetails = signal<Record<string, VehiclePathResponse>>({});
  readonly apiFetchLogs = signal<GpsApiFetchLog[]>([]);
  readonly databaseMode = signal<string>('');
  readonly selectedVehicleId = signal<string | null>(null);
  readonly isLoadingVehiclePath = signal<boolean>(false);
  readonly isLoadingFetchLogs = signal<boolean>(false);
  readonly focusVehicleTrigger = signal<number>(0);
  readonly liveStatus = signal<LiveTrackingStatus>({
    state: 'STOPPED',
    isConfigured: false,
    isPolling: false,
    provider: 'SkyNav GPS API v2',
    pollIntervalSeconds: 3,
    totalPolls: 0,
    successfulPolls: 0,
    failedPolls: 0,
    totalIngestedObservations: 0,
    activeVehicleCount: 0,
    activeVehicleIds: []
  });
  readonly isSyncing = signal<boolean>(false);
  readonly selectedRoad = signal<Road | null>(null);
  readonly isLoading = signal<boolean>(true);
  readonly errorMessage = signal<string | null>(null);

  readonly isConnected = this.signalr.isConnected;
  readonly vehicleList = computed(() => Object.values(this.vehicles()));
  readonly activeVehicle = computed(() => {
    const id = this.selectedVehicleId();
    const map = this.vehicles();
    if (id && map[id]) {
      return map[id];
    }
    if (id) {
      const cat = this.vehicleCatalog().find(c => c.vehicleId === id);
      if (cat && typeof cat.latitude === 'number' && typeof cat.longitude === 'number') {
        return {
          vehicleId: cat.vehicleId,
          latitude: cat.latitude,
          longitude: cat.longitude,
          rawLatitude: cat.rawLatitude,
          rawLongitude: cat.rawLongitude,
          roadId: cat.roadId,
          roadName: cat.roadName,
          speed: cat.speed ?? 0,
          trackingStatus: cat.trackingStatus ?? 'LIVE',
          confidenceScore: 1,
          isSnapped: Boolean(cat.roadId),
          timestamp: cat.lastUpdatedAt ?? ''
        } satisfies VehiclePosition;
      }
      return null;
    }
    return this.vehicleList()[0] ?? null;
  });
  readonly activeTrajectory = computed(() => {
    const id = this.selectedVehicleId() ?? this.activeVehicle()?.vehicleId ?? null;
    return id ? (this.trajectories()[id] ?? []) : [];
  });
  readonly activeRawTrajectory = computed(() => {
    const id = this.selectedVehicleId() ?? this.activeVehicle()?.vehicleId ?? null;
    return id ? (this.rawTrajectories()[id] ?? []) : [];
  });
  readonly activePathDetails = computed(() => {
    const id = this.selectedVehicleId() ?? this.activeVehicle()?.vehicleId ?? null;
    return id ? (this.vehiclePathDetails()[id] ?? null) : null;
  });
  readonly activeTotalDbObservations = computed(() => {
    const details = this.activePathDetails();
    if (details) return details.totalLoggedObservations;
    const id = this.selectedVehicleId() ?? this.activeVehicle()?.vehicleId ?? null;
    if (id) {
      const cat = this.vehicleCatalog().find(c => c.vehicleId === id);
      if (cat) return cat.observationCount;
    }
    return this.activeRawTrajectory().length;
  });

  private initialized = false;
  private lastKnownPollCount = -1;
  private pathLoadSeq = 0;

  initialize(): void {
    if (this.initialized) return;
    this.initialized = true;

    this.signalr.roadsInit$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(roads => {
        if (roads && roads.length > 0) {
          this.roads.set(roads);
        }
      });

    this.signalr.roadsUpdated$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(roads => {
        if (roads && roads.length > 0) {
          this.roads.set(roads);
        }
      });

    this.signalr.liveStatus$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(status => {
        this.liveStatus.set(status);
        if (this.lastKnownPollCount >= 0 && status.totalPolls !== this.lastKnownPollCount) {
          void this.refreshCatalogAndLogs();
        }
        this.lastKnownPollCount = status.totalPolls;
      });

    this.signalr.vehiclesInit$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(list => {
        if (list && list.length > 0) {
          this.mergeInitialVehicles(list);
        }
      });

    this.signalr.vehicleUpdate$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(update => this.handleVehicleUpdate(update));

    this.signalr.trackingReset$
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(evt => this.handleTrackingReset(evt));

    void this.loadInitialData();
    void this.signalr.connect();
  }

  private async loadInitialData(): Promise<void> {
    this.isLoading.set(true);
    this.errorMessage.set(null);

    try {
      const roadList = await firstValueFrom(this.api.fetchRoads());
      if (roadList && roadList.length > 0) {
        this.roads.set(roadList);
      }
    } catch (err) {
      console.warn('Initial road fetch failed, using built-in facility roads', err);
    }

    try {
      const landmarks = await firstValueFrom(this.api.fetchLandmarks());
      if (landmarks && landmarks.landmarks?.length > 0) {
        this.landmarksData.set(landmarks);
      }
    } catch {
      // Built-in facilityLandmarks.json remains active
    }

    try {
      const status = await firstValueFrom(this.api.fetchLiveStatus());
      this.liveStatus.set(status);
      this.lastKnownPollCount = status.totalPolls;
    } catch {
      // SignalR syncs status upon connect
    }

    let initialVehicleId: string | null = this.selectedVehicleId();

    try {
      const catalog = await firstValueFrom(this.api.fetchVehicleCatalog());
      if (Array.isArray(catalog) && catalog.length > 0) {
        this.vehicleCatalog.set(catalog);
        if (!initialVehicleId) {
          initialVehicleId = catalog[0].vehicleId;
          this.selectedVehicleId.set(initialVehicleId);
        }
      }
    } catch {
      // Catalog may be unavailable in older/mock backends
    }

    try {
      const activeVehicles = await firstValueFrom(this.api.fetchVehicles());
      if (Array.isArray(activeVehicles) && activeVehicles.length > 0) {
        this.mergeInitialVehicles(activeVehicles);
        if (!initialVehicleId) {
          initialVehicleId = activeVehicles[0].vehicleId;
        }
      }
    } catch {
      // No active vehicles yet
    }

    if (initialVehicleId) {
      await this.loadVehiclePath(initialVehicleId, false);
    }

    await this.loadApiFetchLogs(null);
    this.isLoading.set(false);
  }

  private mergeInitialVehicles(list: VehiclePosition[]): void {
    this.vehicles.update(prev => {
      const next = { ...prev };
      for (const v of list) {
        next[v.vehicleId] = v;
      }
      return next;
    });

    this.vehicleCatalog.update(prev => {
      const map = new Map(prev.map(entry => [entry.vehicleId, entry]));
      for (const v of list) {
        if (!map.has(v.vehicleId)) {
          map.set(v.vehicleId, {
            vehicleId: v.vehicleId,
            roadId: v.roadId,
            roadName: v.roadName,
            trackingStatus: v.trackingStatus,
            latitude: v.latitude,
            longitude: v.longitude,
            rawLatitude: v.rawLatitude,
            rawLongitude: v.rawLongitude,
            speed: v.speed,
            observationCount: 0,
            distinctObservationCount: 0,
            historyCount: 0,
            lastUpdatedAt: v.timestamp
          });
        }
      }
      return Array.from(map.values());
    });

    if (!this.selectedVehicleId() && list.length > 0) {
      this.selectedVehicleId.set(list[0].vehicleId);
    }
  }

  async loadVehiclePath(vehicleId: string, shouldFocusMap = false): Promise<void> {
    const cleanId = vehicleId.trim();
    if (!cleanId) return;

    const seq = ++this.pathLoadSeq;
    this.isLoadingVehiclePath.set(true);
    try {
      const res = await firstValueFrom(this.api.fetchVehiclePath(cleanId, 1000));
      if (!res || typeof res.vehicleId !== 'string') return;
      if (seq !== this.pathLoadSeq && this.selectedVehicleId() !== cleanId) return;

      if (res.database) {
        this.databaseMode.set(res.database);
      }

      this.vehiclePathDetails.update(prev => ({ ...prev, [cleanId]: res }));

      const rawCoords: LatLngTuple[] = (res.rawPoints ?? []).map(
        pt => [pt.latitude, pt.longitude] as LatLngTuple
      );
      this.rawTrajectories.update(prev => ({
        ...prev,
        [cleanId]: rawCoords
      }));

      const corrCoords: LatLngTuple[] = Array.isArray(res.correctedPath) && res.correctedPath.length > 0
        ? res.correctedPath.filter(pt => Array.isArray(pt) && pt.length >= 2).map(pt => [pt[0], pt[1]] as LatLngTuple)
        : (res.correctedPoints ?? []).filter(pt => pt.isSnapped).map(pt => [pt.latitude, pt.longitude] as LatLngTuple);

      this.trajectories.update(prev => ({
        ...prev,
        [cleanId]: corrCoords
      }));

      if (res.latestState) {
        this.vehicles.update(prev => ({ ...prev, [cleanId]: res.latestState! }));
      }

      if (shouldFocusMap && (rawCoords.length > 0 || corrCoords.length > 0 || res.latestState)) {
        this.focusVehicleTrigger.update(n => n + 1);
      }
    } catch {
      // Fallback to legacy history endpoint if needed
      try {
        const hist = await firstValueFrom(this.api.fetchVehicleHistory(cleanId, 500));
        if (hist?.trajectory?.length > 0) {
          this.trajectories.update(prev => ({
            ...prev,
            [cleanId]: hist.trajectory.map(pt => [pt.latitude, pt.longitude] as LatLngTuple)
          }));
          this.rawTrajectories.update(prev => ({
            ...prev,
            [cleanId]: hist.trajectory
              .filter(pt => typeof pt.rawLatitude === 'number' && typeof pt.rawLongitude === 'number')
              .map(pt => [pt.rawLatitude!, pt.rawLongitude!] as LatLngTuple)
          }));
          if (shouldFocusMap) {
            this.focusVehicleTrigger.update(n => n + 1);
          }
        }
      } catch {
        // Ignore history fallback failure
      }
    } finally {
      if (seq === this.pathLoadSeq) {
        this.isLoadingVehiclePath.set(false);
      }
    }
  }

  async loadApiFetchLogs(vehicleId?: string | null): Promise<void> {
    this.isLoadingFetchLogs.set(true);
    try {
      const res = await firstValueFrom(this.api.fetchApiFetchLogs(vehicleId ?? null, 50));
      if (res && Array.isArray(res.logs)) {
        this.apiFetchLogs.set(res.logs);
        if (res.database) {
          this.databaseMode.set(res.database);
        }
      }
    } catch {
      // Ignore fetch log error when backend does not support endpoint
    } finally {
      this.isLoadingFetchLogs.set(false);
    }
  }

  async refreshCatalogAndLogs(): Promise<void> {
    try {
      const catalog = await firstValueFrom(this.api.fetchVehicleCatalog());
      if (Array.isArray(catalog)) {
        this.vehicleCatalog.set(catalog);
      }
    } catch {
      // Ignore transient catalog refresh error
    }
    await this.loadApiFetchLogs(null);
  }

  private handleVehicleUpdate(data: VehiclePosition): void {
    const { vehicleId, latitude, longitude, rawLatitude, rawLongitude, roadPath } = data;

    this.vehicles.update(prev => ({ ...prev, [vehicleId]: data }));
    if (!this.selectedVehicleId()) {
      this.selectedVehicleId.set(vehicleId);
    }

    if (data.isSnapped && typeof latitude === 'number' && typeof longitude === 'number') {
      this.trajectories.update(prev => {
        const list = prev[vehicleId] ? [...prev[vehicleId]] : [];
        if (Array.isArray(roadPath) && roadPath.length > 0) {
          for (const pt of roadPath) {
            if (Array.isArray(pt) && pt.length >= 2) {
              const last = list[list.length - 1];
              if (!last || Math.abs(last[0] - pt[0]) > 1e-6 || Math.abs(last[1] - pt[1]) > 1e-6) {
                list.push([pt[0], pt[1]]);
              }
            }
          }
        } else {
          const last = list[list.length - 1];
          if (!last || Math.abs(last[0] - latitude) > 1e-6 || Math.abs(last[1] - longitude) > 1e-6) {
            list.push([latitude, longitude]);
          }
        }
        return { ...prev, [vehicleId]: list };
      });
    }

    const rawLat = typeof rawLatitude === 'number' ? rawLatitude : latitude;
    const rawLon = typeof rawLongitude === 'number' ? rawLongitude : longitude;
    if (typeof rawLat === 'number' && typeof rawLon === 'number') {
      this.rawTrajectories.update(prev => {
        const list = prev[vehicleId] ? [...prev[vehicleId]] : [];
        const last = list[list.length - 1];
        if (!last || last[0] !== rawLat || last[1] !== rawLon) {
          list.push([rawLat, rawLon]);
        }
        return { ...prev, [vehicleId]: list };
      });
    }

    this.vehicleCatalog.update(prev => {
      const idx = prev.findIndex(c => c.vehicleId === vehicleId);
      const existing = idx >= 0 ? prev[idx] : null;
      const updatedEntry: VehicleCatalogEntry = {
        vehicleId,
        roadId: data.roadId,
        roadName: data.roadName,
        trackingStatus: data.trackingStatus,
        latitude: data.latitude,
        longitude: data.longitude,
        rawLatitude: rawLat,
        rawLongitude: rawLon,
        speed: data.speed,
        observationCount: (existing?.observationCount ?? 0) + 1,
        distinctObservationCount: (existing?.distinctObservationCount ?? 0) + 1,
        historyCount: (existing?.historyCount ?? 0) + 1,
        lastUpdatedAt: data.timestamp
      };
      if (idx >= 0) {
        const next = [...prev];
        next[idx] = updatedEntry;
        return next;
      }
      return [updatedEntry, ...prev];
    });

    this.vehiclePathDetails.update(prev => {
      const details = prev[vehicleId];
      if (!details) return prev;
      return {
        ...prev,
        [vehicleId]: {
          ...details,
          latestState: data,
          totalLoggedObservations: details.totalLoggedObservations + 1,
          rawPointCount: details.rawPoints.length + 1,
          correctedStepCount: details.correctedPoints.length + 1,
          rawPoints: [
            ...details.rawPoints,
            {
              latitude: rawLat,
              longitude: rawLon,
              speed: data.speed,
              heading: data.heading,
              source: 'live',
              timestamp: data.timestamp
            }
          ],
          correctedPoints: [
            ...details.correctedPoints,
            {
              latitude: data.latitude,
              longitude: data.longitude,
              rawLatitude: rawLat,
              rawLongitude: rawLon,
              roadId: data.roadId,
              roadName: data.roadName,
              heading: data.heading,
              speed: data.speed,
              trackingStatus: data.trackingStatus,
              confidenceScore: data.confidenceScore,
              isSnapped: data.isSnapped,
              timestamp: data.timestamp,
              roadPath: data.roadPath
            }
          ]
        }
      };
    });
  }

  private handleTrackingReset(evt: TrackingResetEvent): void {
    const vehicleId = evt?.vehicleId;
    if (vehicleId) {
      this.vehicles.update(prev => {
        const copy = { ...prev };
        delete copy[vehicleId];
        return copy;
      });
      this.trajectories.update(prev => {
        const copy = { ...prev };
        delete copy[vehicleId];
        return copy;
      });
      this.rawTrajectories.update(prev => {
        const copy = { ...prev };
        delete copy[vehicleId];
        return copy;
      });
      this.vehiclePathDetails.update(prev => {
        const copy = { ...prev };
        delete copy[vehicleId];
        return copy;
      });
      this.vehicleCatalog.update(prev => prev.filter(c => c.vehicleId !== vehicleId));
      if (this.selectedVehicleId() === vehicleId) {
        this.selectedVehicleId.set(null);
      }
    } else {
      this.vehicles.set({});
      this.trajectories.set({});
      this.rawTrajectories.set({});
      this.vehiclePathDetails.set({});
      this.vehicleCatalog.set([]);
      this.apiFetchLogs.set([]);
      this.selectedVehicleId.set(null);
    }
  }

  selectRoad(road: Road | null): void {
    this.selectedRoad.set(road);
  }

  selectVehicle(vehicleId: string | null): void {
    this.selectedVehicleId.set(vehicleId);
    if (vehicleId) {
      void this.loadVehiclePath(vehicleId, true);
    }
  }

  focusSelectedVehicle(): void {
    this.focusVehicleTrigger.update(n => n + 1);
  }

  async reloadSelectedVehicle(): Promise<void> {
    const id = this.selectedVehicleId() ?? this.activeVehicle()?.vehicleId ?? null;
    await this.refreshCatalogAndLogs();
    if (id) {
      await this.loadVehiclePath(id, true);
    }
  }

  async startLiveTracking(pollIntervalSeconds?: number): Promise<void> {
    try {
      const targetInterval = pollIntervalSeconds ?? this.liveStatus().pollIntervalSeconds;
      const status = await firstValueFrom(this.api.startLiveTracking(targetInterval));
      this.liveStatus.set(status);
    } catch (err) {
      console.error('Failed to start live SkyNav GPS feed:', err);
      this.errorMessage.set('Failed to start live SkyNav GPS feed.');
    }
  }

  async stopLiveTracking(): Promise<void> {
    try {
      const status = await firstValueFrom(this.api.stopLiveTracking());
      this.liveStatus.set(status);
    } catch (err) {
      console.error('Failed to stop live SkyNav GPS feed:', err);
    }
  }

  async syncLiveNow(): Promise<void> {
    if (this.isSyncing()) return;
    this.isSyncing.set(true);
    try {
      await firstValueFrom(this.api.syncLiveNow());
      const status = await firstValueFrom(this.api.fetchLiveStatus());
      this.liveStatus.set(status);
      this.lastKnownPollCount = status.totalPolls;
      await this.refreshCatalogAndLogs();
      const selected = this.selectedVehicleId();
      if (selected) {
        await this.loadVehiclePath(selected, false);
      } else if (this.vehicleCatalog().length > 0) {
        this.selectVehicle(this.vehicleCatalog()[0].vehicleId);
      }
    } catch (err) {
      console.error('Failed to sync live SkyNav GPS feed:', err);
    } finally {
      this.isSyncing.set(false);
    }
  }

  async resetLiveTracking(): Promise<void> {
    try {
      const status = await firstValueFrom(this.api.resetLiveTracking());
      this.liveStatus.set(status);
      this.vehicles.set({});
      this.trajectories.set({});
      this.rawTrajectories.set({});
      this.vehiclePathDetails.set({});
      this.vehicleCatalog.set([]);
      this.apiFetchLogs.set([]);
      this.selectedVehicleId.set(null);
    } catch (err) {
      console.error('Failed to reset live tracking:', err);
    }
  }

  async setPollInterval(seconds: number): Promise<void> {
    if (this.signalr.connectedNow) {
      try {
        const updated = await this.signalr.setPollInterval(seconds);
        if (updated) this.liveStatus.set(updated);
        return;
      } catch (err) {
        console.error('Failed to set poll interval via SignalR:', err);
      }
    }

    try {
      const updated = await firstValueFrom(this.api.setPollInterval(seconds));
      this.liveStatus.set(updated);
    } catch (err) {
      console.error('Failed to set poll interval:', err);
    }
  }

  async sendSensorPoint(point: GpsObservationRequest): Promise<void> {
    const payload: GpsObservationRequest = {
      vehicleId: point.vehicleId || 'MH001',
      latitude: Number(point.latitude),
      longitude: Number(point.longitude),
      speed: point.speed !== undefined ? Number(point.speed) : 3.5,
      heading: point.heading !== undefined ? Number(point.heading) : 0,
      accuracy: point.accuracy !== undefined ? Number(point.accuracy) : 4.0,
      timestamp: point.timestamp || new Date().toISOString()
    };

    if (this.signalr.connectedNow) {
      await this.signalr.sendObservation(payload);
    } else {
      await firstValueFrom(this.api.sendSensorObservation(payload));
    }
  }

  clearPaths(): void {
    this.trajectories.set({});
    this.rawTrajectories.set({});
  }
}
