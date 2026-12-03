import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Subject } from 'rxjs';
import { signal } from '@angular/core';
import {
  LiveTrackingStatus,
  Road,
  TrackingResetEvent,
  VehiclePosition
} from '../models/tracking.models';
import { TrackingSignalrService } from './tracking-signalr.service';
import { TrackingStateService } from './tracking-state.service';

describe('TrackingStateService', () => {
  let service: TrackingStateService;
  let httpMock: HttpTestingController;

  const roadsInit$ = new Subject<Road[]>();
  const roadsUpdated$ = new Subject<Road[]>();
  const liveStatus$ = new Subject<LiveTrackingStatus>();
  const vehiclesInit$ = new Subject<VehiclePosition[]>();
  const vehicleUpdate$ = new Subject<VehiclePosition>();
  const trackingReset$ = new Subject<TrackingResetEvent>();
  const reconnected$ = new Subject<void>();

  const mockSignalr = {
    isConnected: signal(true),
    connectedNow: true,
    roadsInit$: roadsInit$.asObservable(),
    roadsUpdated$: roadsUpdated$.asObservable(),
    liveStatus$: liveStatus$.asObservable(),
    vehiclesInit$: vehiclesInit$.asObservable(),
    vehicleUpdate$: vehicleUpdate$.asObservable(),
    trackingReset$: trackingReset$.asObservable(),
    reconnected$: reconnected$.asObservable(),
    connect: jasmine.createSpy('connect').and.returnValue(Promise.resolve()),
    setPollInterval: jasmine.createSpy('setPollInterval').and.returnValue(Promise.resolve(null)),
    syncLiveNow: jasmine.createSpy('syncLiveNow').and.returnValue(Promise.resolve(null)),
    sendObservation: jasmine.createSpy('sendObservation').and.returnValue(Promise.resolve(null))
  };

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: TrackingSignalrService, useValue: mockSignalr },
        TrackingStateService
      ]
    });

    service = TestBed.inject(TrackingStateService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  async function flushInitialRequests(): Promise<void> {
    for (let i = 0; i < 10; i++) {
      const pending = httpMock.match(() => true);
      if (pending.length === 0) {
        await Promise.resolve();
        const nextPending = httpMock.match(() => true);
        if (nextPending.length === 0) break;
        flushMatching(nextPending);
      } else {
        flushMatching(pending);
      }
      await Promise.resolve();
    }
  }

  function flushMatching(reqs: ReturnType<HttpTestingController['match']>): void {
    for (const req of reqs) {
      if (req.request.url.endsWith('/api/roads')) req.flush([]);
      else if (req.request.url.endsWith('/api/roads/landmarks')) req.flush({ facility: '', center: [0, 0], landmarks: [], gates: [] });
      else if (req.request.url.endsWith('/api/live-tracking/vehicles')) req.flush([]);
      else if (req.request.url.endsWith('/api/live-tracking/vehicle-catalog')) req.flush([]);
      else if (req.request.url.includes('/api/live-tracking/fetch-logs')) req.flush({ database: 'mongodb', count: 0, logs: [] });
      else req.flush({
        state: 'STOPPED',
        isConfigured: true,
        isPolling: false,
        provider: 'SkyNav GPS API v2',
        targetHost: 'demo.skynavgps.com',
        pollIntervalSeconds: 3,
        totalPolls: 0,
        successfulPolls: 0,
        failedPolls: 0,
        totalIngestedObservations: 0,
        activeVehicleCount: 0,
        activeVehicleIds: []
      });
    }
  }

  it('should update vehicle signals and deduplicate trajectories on SignalR vehicle:update', async () => {
    service.initialize();
    await flushInitialRequests();

    vehicleUpdate$.next({
      vehicleId: 'MH001',
      latitude: 13.09375,
      longitude: 79.90755,
      rawLatitude: 13.0937,
      rawLongitude: 79.90756,
      roadId: 'R01',
      roadName: 'Perimeter Road',
      heading: 270,
      speed: 4.5,
      trackingStatus: 'LIVE',
      confidenceScore: 0.94,
      isSnapped: true,
      timestamp: '2026-11-27T04:00:00.000Z',
      roadPath: [[13.09375, 79.90755], [13.09375, 79.90755]]
    });

    expect(service.activeVehicle()?.vehicleId).toBe('MH001');
    expect(service.activeTrajectory().length).toBe(1);
    expect(service.activeRawTrajectory().length).toBe(1);

    trackingReset$.next({ vehicleId: null });
    expect(service.activeVehicle()).toBeNull();
    expect(service.activeTrajectory().length).toBe(0);
    expect(service.activeRawTrajectory().length).toBe(0);
  });

  it('should load noisy raw GPS and corrected road path when selecting a vehicle ID', async () => {
    service.initialize();
    await flushInitialRequests();

    service.selectVehicle('869888060130539');
    await Promise.resolve();

    const pathReq = httpMock.expectOne(r => r.url.includes('/api/live-tracking/vehicle-path'));
    expect(pathReq.request.url).toContain('vehicleId=869888060130539');
    pathReq.flush({
      vehicleId: '869888060130539',
      database: 'mongodb',
      totalLoggedObservations: 4,
      rawPointCount: 2,
      correctedStepCount: 2,
      rawPoints: [
        { latitude: 13.09370, longitude: 79.90756, timestamp: '2026-11-27T04:00:00.000Z' },
        { latitude: 13.09380, longitude: 79.90739, timestamp: '2026-11-27T04:00:03.000Z' }
      ],
      correctedPath: [
        [13.09375, 79.90755],
        [13.09376, 79.90738]
      ],
      correctedPoints: [
        {
          latitude: 13.09375,
          longitude: 79.90755,
          rawLatitude: 13.09370,
          rawLongitude: 79.90756,
          roadId: 'R01',
          roadName: 'Perimeter Road',
          speed: 4.5,
          trackingStatus: 'LIVE',
          confidenceScore: 0.95,
          isSnapped: true,
          timestamp: '2026-11-27T04:00:00.000Z'
        }
      ]
    });

    await Promise.resolve();
    await Promise.resolve();

    expect(service.selectedVehicleId()).toBe('869888060130539');
    expect(service.databaseMode()).toBe('mongodb');
    expect(service.activeRawTrajectory()).toEqual([[13.09370, 79.90756], [13.09380, 79.90739]]);
    expect(service.activeTrajectory()).toEqual([[13.09375, 79.90755], [13.09376, 79.90738]]);
    expect(service.focusVehicleTrigger()).toBe(1);
  });

  it('should not append unsnapped off-road SignalR points to the blue corrected trajectory', async () => {
    service.initialize();
    await flushInitialRequests();

    vehicleUpdate$.next({
      vehicleId: 'MH_OFFROAD',
      latitude: 13.095057,
      longitude: 79.907573,
      rawLatitude: 13.095057,
      rawLongitude: 79.907573,
      roadId: null,
      roadName: null,
      heading: 0,
      speed: 0,
      trackingStatus: 'PREDICTED',
      confidenceScore: 0.1,
      isSnapped: false,
      timestamp: '2026-12-01T04:20:47.000Z'
    });

    expect(service.activeRawTrajectory()).toEqual([[13.095057, 79.907573]]);
    expect(service.activeTrajectory()).toEqual([]);
  });

  it('should never stitch a straight chord on discontinuous SignalR updates and should resync on reconnect', async () => {
    service.initialize();
    await flushInitialRequests();

    service.selectVehicle('869888060374665');
    const pathReq = httpMock.expectOne(r => r.url.includes('/api/live-tracking/vehicle-path'));
    pathReq.flush({
      vehicleId: '869888060374665',
      totalLoggedObservations: 1,
      rawPointCount: 1,
      correctedStepCount: 1,
      rawPoints: [{ latitude: 13.097212, longitude: 79.901583, source: 'skynav_api', timestamp: '2026-12-03T03:00:00.000Z' }],
      correctedPath: [[13.097074, 79.901608]],
      correctedPoints: [{ latitude: 13.097074, longitude: 79.901608, roadId: 'R09', isSnapped: true, speed: 0, trackingStatus: 'LIVE', confidenceScore: 0.9, timestamp: '2026-12-03T03:00:00.000Z' }]
    });
    await Promise.resolve();

    // Discontinuous bare update across plant (missing/1-point roadPath) must NOT stitch directly NW -> SE
    vehicleUpdate$.next({
      vehicleId: '869888060374665',
      latitude: 13.094694,
      longitude: 79.906606,
      rawLatitude: 13.09468,
      rawLongitude: 79.906463,
      roadId: 'R02',
      roadName: 'Road 02',
      heading: 180,
      speed: 2,
      trackingStatus: 'LIVE',
      confidenceScore: 0.9,
      isSnapped: true,
      timestamp: '2026-12-03T03:05:00.000Z',
      roadPath: []
    });

    // Trajectory stays uncorrupted instead of containing [NW, SE] straight chord
    expect(service.activeTrajectory()).toEqual([[13.097074, 79.901608]]);

    // Older out-of-order timestamp must also be dropped cleanly
    vehicleUpdate$.next({
      vehicleId: '869888060374665',
      latitude: 13.09375,
      longitude: 79.90755,
      rawLatitude: 13.09375,
      rawLongitude: 79.90755,
      roadId: 'R01',
      heading: 0,
      speed: 0,
      trackingStatus: 'LIVE',
      confidenceScore: 0.9,
      isSnapped: true,
      timestamp: '2026-12-03T02:50:00.000Z',
      roadPath: [[13.09375, 79.90755]]
    });
    expect(service.vehicles()['869888060374665']?.timestamp).toBe('2026-12-03T03:05:00.000Z');

    // SignalR reconnect reloads authoritative server-matched trajectory
    reconnected$.next();
    await new Promise(resolve => setTimeout(resolve, 0));
    const statusReq = httpMock.expectOne(r => r.url.endsWith('/api/live-tracking/status'));
    statusReq.flush({
      state: 'CONNECTED',
      isConfigured: true,
      isPolling: true,
      provider: 'SkyNav GPS API v2',
      targetHost: 'demo.skynavgps.com',
      pollIntervalSeconds: 3,
      totalPolls: 5,
      successfulPolls: 5,
      failedPolls: 0,
      totalIngestedObservations: 10,
      activeVehicleCount: 1,
      activeVehicleIds: ['869888060374665']
    });
    await new Promise(resolve => setTimeout(resolve, 0));
    httpMock.expectOne(r => r.url.endsWith('/api/live-tracking/vehicle-catalog')).flush([]);
    await new Promise(resolve => setTimeout(resolve, 0));
    httpMock.expectOne(r => r.url.includes('/api/live-tracking/fetch-logs')).flush({ database: 'mongodb', count: 0, logs: [] });
    await new Promise(resolve => setTimeout(resolve, 0));
    httpMock.expectOne(r => r.url.endsWith('/api/live-tracking/vehicles')).flush([]);
    await new Promise(resolve => setTimeout(resolve, 0));

    const reloadReq = httpMock.expectOne(r => r.url.includes('/api/live-tracking/vehicle-path'));
    reloadReq.flush({
      vehicleId: '869888060374665',
      totalLoggedObservations: 2,
      rawPointCount: 2,
      correctedStepCount: 2,
      rawPoints: [
        { latitude: 13.097212, longitude: 79.901583, source: 'skynav_api', timestamp: '2026-12-03T03:00:00.000Z' },
        { latitude: 13.09468, longitude: 79.906463, source: 'skynav_api', timestamp: '2026-12-03T03:05:00.000Z' }
      ],
      correctedPath: [
        [13.097074, 79.901608],
        [13.098055, 79.901562],
        [13.098994, 79.906905],
        [13.094694, 79.906606]
      ],
      correctedPoints: []
    });
    await Promise.resolve();
    expect(service.activeTrajectory().length).toBe(4);
    expect(service.activeTrajectory()).toContain([13.098055, 79.901562]);
  });
});
