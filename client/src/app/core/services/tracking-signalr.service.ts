import { Injectable, OnDestroy, signal } from '@angular/core';
import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel
} from '@microsoft/signalr';
import { Observable, Subject } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  GpsObservationRequest,
  HubAck,
  LiveSyncResult,
  LiveTrackingStatus,
  Road,
  TrackingResetEvent,
  VehiclePosition
} from '../models/tracking.models';

@Injectable({ providedIn: 'root' })
export class TrackingSignalrService implements OnDestroy {
  private readonly roadsInitSubject = new Subject<Road[]>();
  private readonly roadsUpdatedSubject = new Subject<Road[]>();
  private readonly liveStatusSubject = new Subject<LiveTrackingStatus>();
  private readonly vehiclesInitSubject = new Subject<VehiclePosition[]>();
  private readonly vehicleUpdateSubject = new Subject<VehiclePosition>();
  private readonly trackingResetSubject = new Subject<TrackingResetEvent>();
  private readonly reconnectedSubject = new Subject<void>();

  private connection: HubConnection | null = null;
  private startPromise: Promise<void> | null = null;
  private handlersRegistered = false;

  readonly isConnected = signal(false);

  readonly roadsInit$: Observable<Road[]> = this.roadsInitSubject.asObservable();
  readonly roadsUpdated$: Observable<Road[]> = this.roadsUpdatedSubject.asObservable();
  readonly liveStatus$: Observable<LiveTrackingStatus> = this.liveStatusSubject.asObservable();
  readonly vehiclesInit$: Observable<VehiclePosition[]> = this.vehiclesInitSubject.asObservable();
  readonly vehicleUpdate$: Observable<VehiclePosition> = this.vehicleUpdateSubject.asObservable();
  readonly trackingReset$: Observable<TrackingResetEvent> = this.trackingResetSubject.asObservable();
  readonly reconnected$: Observable<void> = this.reconnectedSubject.asObservable();

  async connect(): Promise<void> {
    if (this.connection && this.connection.state === HubConnectionState.Connected) {
      return;
    }

    if (this.startPromise) {
      return this.startPromise;
    }

    if (!this.connection) {
      this.connection = new HubConnectionBuilder()
        .withUrl(environment.signalRHubUrl)
        .withAutomaticReconnect([0, 1000, 2000, 5000, 10000])
        .configureLogging(LogLevel.Warning)
        .build();

      this.registerHandlers(this.connection);
    }

    this.startPromise = this.connection
      .start()
      .then(() => {
        this.isConnected.set(true);
      })
      .catch((err: unknown) => {
        this.isConnected.set(false);
        console.warn('[SignalR] Initial connection failed, retrying...', err);
      })
      .finally(() => {
        this.startPromise = null;
      });

    return this.startPromise;
  }

  private registerHandlers(conn: HubConnection): void {
    if (this.handlersRegistered) return;
    this.handlersRegistered = true;

    conn.onreconnecting(() => this.isConnected.set(false));
    conn.onreconnected(() => {
      this.isConnected.set(true);
      this.reconnectedSubject.next();
    });
    conn.onclose(() => this.isConnected.set(false));

    conn.on('roads:init', (roads: Road[]) => this.roadsInitSubject.next(roads));
    conn.on('roads:updated', (roads: Road[]) => this.roadsUpdatedSubject.next(roads));
    conn.on('live:status', (status: LiveTrackingStatus) => this.liveStatusSubject.next(status));
    conn.on('vehicles:init', (vehicles: VehiclePosition[]) => this.vehiclesInitSubject.next(vehicles));
    conn.on('vehicle:update', (update: VehiclePosition) => this.vehicleUpdateSubject.next(update));
    conn.on('tracking:reset', (evt: TrackingResetEvent) => this.trackingResetSubject.next(evt));
  }

  get connectedNow(): boolean {
    return this.connection?.state === HubConnectionState.Connected;
  }

  async setPollInterval(seconds: number): Promise<LiveTrackingStatus | null> {
    if (!this.connection || !this.connectedNow) return null;
    return this.connection.invoke<LiveTrackingStatus>('SetPollInterval', seconds);
  }

  async syncLiveNow(): Promise<LiveSyncResult | null> {
    if (!this.connection || !this.connectedNow) return null;
    return this.connection.invoke<LiveSyncResult>('SyncLiveNow');
  }

  async sendObservation(observation: GpsObservationRequest): Promise<HubAck<VehiclePosition> | null> {
    if (!this.connection || !this.connectedNow) return null;
    return this.connection.invoke<HubAck<VehiclePosition>>('SendTrackingObservation', observation);
  }

  async subscribeVehicle(vehicleId: string): Promise<void> {
    if (!this.connection || !this.connectedNow) return;
    await this.connection.invoke('SubscribeVehicle', vehicleId);
  }

  async subscribeFacility(facilityId: string): Promise<void> {
    if (!this.connection || !this.connectedNow) return;
    await this.connection.invoke('SubscribeFacility', facilityId);
  }

  ngOnDestroy(): void {
    this.connection?.stop().catch(() => {});
    this.roadsInitSubject.complete();
    this.roadsUpdatedSubject.complete();
    this.liveStatusSubject.complete();
    this.vehiclesInitSubject.complete();
    this.vehicleUpdateSubject.complete();
    this.trackingResetSubject.complete();
    this.reconnectedSubject.complete();
  }
}
