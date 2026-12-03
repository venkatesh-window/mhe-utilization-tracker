import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { Subject } from 'rxjs';
import {
  LiveTrackingStatus,
  Road,
  TrackingResetEvent,
  VehiclePosition
} from '../../core/models/tracking.models';
import { TrackingSignalrService } from '../../core/services/tracking-signalr.service';
import { TrackingMapPageComponent } from './tracking-map.page';

describe('TrackingMapPageComponent (DOM + Leaflet Integration)', () => {
  let fixture: ComponentFixture<TrackingMapPageComponent>;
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
    setPollInterval: jasmine.createSpy('setPollInterval').and.returnValue(Promise.resolve({
      state: 'POLLING',
      isConfigured: true,
      isPolling: true,
      provider: 'SkyNav GPS API v2',
      targetHost: 'demo.skynavgps.com',
      pollIntervalSeconds: 5,
      totalPolls: 0,
      successfulPolls: 0,
      failedPolls: 0,
      totalIngestedObservations: 0,
      activeVehicleCount: 0,
      activeVehicleIds: []
    })),
    syncLiveNow: jasmine.createSpy('syncLiveNow').and.returnValue(Promise.resolve(null)),
    sendObservation: jasmine.createSpy('sendObservation').and.returnValue(Promise.resolve(null))
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [TrackingMapPageComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: TrackingSignalrService, useValue: mockSignalr }
      ]
    }).compileComponents();

    fixture = TestBed.createComponent(TrackingMapPageComponent);
    httpMock = TestBed.inject(HttpTestingController);
    fixture.detectChanges();

    httpMock.match(() => true).forEach(req => {
      if (req.request.url.endsWith('/api/roads')) req.flush([]);
      else if (req.request.url.endsWith('/api/roads/landmarks')) req.flush({ facility: '', center: [13.0964, 79.9044], landmarks: [], gates: [] });
      else if (req.request.url.endsWith('/api/live-tracking/vehicles')) req.flush([]);
      else if (req.request.url.endsWith('/api/live-tracking/vehicle-catalog')) req.flush([]);
      else if (req.request.url.includes('/api/live-tracking/fetch-logs')) req.flush({ database: 'in-memory-fallback', count: 0, logs: [] });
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
    });
    fixture.detectChanges();
  });

  afterEach(() => {
    fixture.destroy();
  });

  it('should render header, Leaflet container, road vectors, landmarks, and telemetry updates', () => {
    const el: HTMLElement = fixture.nativeElement;
    expect(el.textContent).toContain('Intelligent Material Handler Tracking System');
    expect(el.textContent).toContain('THIRUVALLUR FACILITY');
    expect(el.textContent).toContain('ONLINE');
    expect(el.querySelector('.leaflet-container')).toBeTruthy();

    // Verify Leaflet rendered road & route polylines/paths
    const leafletPaths = el.querySelectorAll('.leaflet-overlay-pane svg path');
    expect(leafletPaths.length).toBeGreaterThan(5);

    // Emit live vehicle update via SignalR stream and verify header & vehicle marker update
    vehicleUpdate$.next({
      vehicleId: 'MH001',
      latitude: 13.09375,
      longitude: 79.90755,
      rawLatitude: 13.09370,
      rawLongitude: 79.90756,
      roadId: 'R01',
      roadName: 'Perimeter Road',
      heading: 270.9,
      speed: 4.5,
      trackingStatus: 'LIVE',
      confidenceScore: 0.94,
      isSnapped: true,
      timestamp: '2026-11-27T04:00:00.000Z',
      roadPath: [[13.09375, 79.90755]]
    });
    fixture.detectChanges();

    expect(el.textContent).toContain('MH001');
    expect(el.textContent).toContain('Perimeter Road (R01)');
    expect(el.textContent).toContain('16.2 km/h');
    expect(el.textContent).toContain('LIVE');
    expect(el.querySelector('.vehicle-marker-icon')).toBeTruthy();
  });

  it('should switch to Offline CAD blueprint mode when clicked', () => {
    const el: HTMLElement = fixture.nativeElement;
    const buttons = Array.from(el.querySelectorAll('button'));
    const cadBtn = buttons.find(b => b.textContent?.includes('Offline CAD'));
    expect(cadBtn).toBeTruthy();

    cadBtn!.click();
    fixture.detectChanges();

    expect(el.querySelector('.blueprint-tiles')).toBeTruthy();
  });

  it('should allow choosing a vehicle ID and render red noisy GPS and blue corrected path', async () => {
    const el: HTMLElement = fixture.nativeElement;

    vehicleUpdate$.next({
      vehicleId: 'VEH-77',
      latitude: 13.09375,
      longitude: 79.90755,
      rawLatitude: 13.09369,
      rawLongitude: 79.90759,
      roadId: 'R01',
      roadName: 'Perimeter Road',
      heading: 270,
      speed: 4.0,
      trackingStatus: 'LIVE',
      confidenceScore: 0.95,
      isSnapped: true,
      timestamp: '2026-11-27T04:00:00.000Z',
      roadPath: [[13.09375, 79.90755]]
    });
    fixture.detectChanges();

    const trigger = el.querySelector('button[aria-label="Choose Vehicle ID"]') as HTMLButtonElement | null;
    expect(trigger).toBeTruthy();
    trigger!.click();
    fixture.detectChanges();

    const options = Array.from(el.querySelectorAll('[role="option"]')) as HTMLElement[];
    const veh77Opt = options.find(o => o.textContent?.includes('VEH-77'));
    expect(veh77Opt).toBeTruthy();
    veh77Opt!.click();
    fixture.detectChanges();

    const pathReq = httpMock.expectOne(r => r.url.includes('/api/live-tracking/vehicle-path'));
    pathReq.flush({
      vehicleId: 'VEH-77',
      database: 'mongodb',
      totalLoggedObservations: 2,
      rawPointCount: 2,
      correctedStepCount: 2,
      rawPoints: [
        { latitude: 13.09369, longitude: 79.90759, timestamp: '2026-11-27T04:00:00.000Z' },
        { latitude: 13.09381, longitude: 79.90739, timestamp: '2026-11-27T04:00:03.000Z' }
      ],
      correctedPath: [
        [13.09375, 79.90755],
        [13.09376, 79.90738]
      ],
      correctedPoints: [
        {
          latitude: 13.09375,
          longitude: 79.90755,
          rawLatitude: 13.09369,
          rawLongitude: 79.90759,
          roadId: 'R01',
          roadName: 'Perimeter Road',
          speed: 4.0,
          trackingStatus: 'LIVE',
          confidenceScore: 0.95,
          isSnapped: true,
          timestamp: '2026-11-27T04:00:00.000Z'
        }
      ]
    });
    await fixture.whenStable();
    fixture.detectChanges();

    const pathEls = Array.from(el.querySelectorAll('.leaflet-overlay-pane svg path'));
    const strokes = pathEls.map(p => p.getAttribute('stroke'));
    expect(strokes).toContain('#ef4444');
    expect(strokes).toContain('#3b82f6');
  });
});
