import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  ApiFetchLogsResponse,
  FacilityLandmarksDataset,
  GpsObservationRequest,
  LiveSyncResult,
  LiveTrackingStatus,
  Road,
  VehicleCatalogEntry,
  VehiclePathResponse,
  VehiclePosition
} from '../models/tracking.models';

export interface VehicleHistoryResponse {
  vehicleId: string;
  count: number;
  trajectory: VehiclePosition[];
}

@Injectable({ providedIn: 'root' })
export class TrackingApiService {
  private readonly http = inject(HttpClient);
  private readonly apiBase = environment.apiBaseUrl;

  fetchRoads(): Observable<Road[]> {
    return this.http.get<Road[]>(`${this.apiBase}/api/roads`);
  }

  fetchLandmarks(): Observable<FacilityLandmarksDataset> {
    return this.http.get<FacilityLandmarksDataset>(`${this.apiBase}/api/roads/landmarks`);
  }

  fetchVehicles(): Observable<VehiclePosition[]> {
    return this.http.get<VehiclePosition[]>(`${this.apiBase}/api/live-tracking/vehicles`);
  }

  fetchVehicleLocation(vehicleId: string): Observable<VehiclePosition> {
    return this.http.get<VehiclePosition>(`${this.apiBase}/api/live-tracking/vehicles/${encodeURIComponent(vehicleId)}/location`);
  }

  fetchVehicleHistory(vehicleId: string, limit = 500): Observable<VehicleHistoryResponse> {
    return this.http.get<VehicleHistoryResponse>(
      `${this.apiBase}/api/live-tracking/vehicles/${encodeURIComponent(vehicleId)}/history?limit=${limit}`
    );
  }

  fetchVehicleCatalog(): Observable<VehicleCatalogEntry[]> {
    return this.http.get<VehicleCatalogEntry[]>(`${this.apiBase}/api/live-tracking/vehicle-catalog`);
  }

  fetchVehiclePath(vehicleId: string, limit = 1000): Observable<VehiclePathResponse> {
    return this.http.get<VehiclePathResponse>(
      `${this.apiBase}/api/live-tracking/vehicle-path?vehicleId=${encodeURIComponent(vehicleId)}&limit=${limit}`
    );
  }

  fetchApiFetchLogs(vehicleId?: string | null, limit = 50): Observable<ApiFetchLogsResponse> {
    const params = new URLSearchParams();
    params.set('limit', String(limit));
    if (vehicleId && vehicleId.trim().length > 0) {
      params.set('vehicleId', vehicleId.trim());
    }
    return this.http.get<ApiFetchLogsResponse>(`${this.apiBase}/api/live-tracking/fetch-logs?${params.toString()}`);
  }

  fetchLiveStatus(): Observable<LiveTrackingStatus> {
    return this.http.get<LiveTrackingStatus>(`${this.apiBase}/api/live-tracking/status`);
  }

  startLiveTracking(pollIntervalSeconds?: number): Observable<LiveTrackingStatus> {
    return this.http.post<LiveTrackingStatus>(`${this.apiBase}/api/live-tracking/start`, {
      pollIntervalSeconds: pollIntervalSeconds ?? null
    });
  }

  stopLiveTracking(): Observable<LiveTrackingStatus> {
    return this.http.post<LiveTrackingStatus>(`${this.apiBase}/api/live-tracking/stop`, {});
  }

  syncLiveNow(): Observable<LiveSyncResult> {
    return this.http.post<LiveSyncResult>(`${this.apiBase}/api/live-tracking/sync`, {});
  }

  resetLiveTracking(): Observable<LiveTrackingStatus> {
    return this.http.post<LiveTrackingStatus>(`${this.apiBase}/api/live-tracking/reset`, {});
  }

  setPollInterval(pollIntervalSeconds: number): Observable<LiveTrackingStatus> {
    return this.http.put<LiveTrackingStatus>(`${this.apiBase}/api/live-tracking/poll-interval`, {
      pollIntervalSeconds
    });
  }

  sendSensorObservation(observation: GpsObservationRequest): Observable<VehiclePosition> {
    return this.http.post<VehiclePosition>(`${this.apiBase}/api/tracking/observation`, observation);
  }
}
