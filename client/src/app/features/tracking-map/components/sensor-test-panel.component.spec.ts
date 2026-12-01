import { ComponentFixture, TestBed } from '@angular/core/testing';
import landmarksData from '../../../core/data/facilityLandmarks.json';
import { FacilityLandmarksDataset } from '../../../core/models/tracking.models';
import { SensorTestPanelComponent } from './sensor-test-panel.component';

describe('SensorTestPanelComponent', () => {
  let component: SensorTestPanelComponent;
  let fixture: ComponentFixture<SensorTestPanelComponent>;
  const landmarks = (landmarksData as FacilityLandmarksDataset).landmarks;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SensorTestPanelComponent]
    }).compileComponents();

    fixture = TestBed.createComponent(SensorTestPanelComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('landmarks', landmarks);
    fixture.componentRef.setInput('liveStatus', {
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
    fixture.componentRef.setInput('isConnected', true);
    fixture.detectChanges();
  });

  it('should initialize Reactive Form with Gate 1 origin and PT YD destination', () => {
    expect(component.routeForm.controls.origin.value).toBe('YOU ARE HERE');
    expect(component.routeForm.controls.destination.value).toBe('PT YD');
    expect(component.stopsArray.length).toBe(0);
  });

  it('should add, remove, and reset intermediate stops reactively', () => {
    const emissions: Array<{ origin: string; destination: string; stops: string[] }> = [];
    component.routeSelectionChanged.subscribe(val => emissions.push(val));

    component.handleAddStopClick();
    expect(component.stopsArray.length).toBe(1);
    expect(emissions.length).toBeGreaterThan(0);
    expect(emissions[emissions.length - 1].stops.length).toBe(1);

    component.removeStop(0);
    expect(component.stopsArray.length).toBe(0);

    component.handleAddStopClick();
    component.routeForm.controls.destination.setValue('BHL');
    component.resetRouteForm();
    expect(component.routeForm.controls.origin.value).toBe('YOU ARE HERE');
    expect(component.routeForm.controls.destination.value).toBe('PT YD');
    expect(component.stopsArray.length).toBe(0);
  });

  it('should always show Vehicle ID selector even with a single vehicle and filter/select vehicles', () => {
    fixture.componentRef.setInput('vehicleCatalog', [
      {
        vehicleId: '869888060130539',
        roadId: 'R01',
        roadName: 'Perimeter Road',
        trackingStatus: 'LIVE',
        observationCount: 12,
        distinctObservationCount: 8,
        historyCount: 8
      }
    ]);
    fixture.detectChanges();

    const el: HTMLElement = fixture.nativeElement;
    const trigger = el.querySelector('button[aria-label="Choose Vehicle ID"]') as HTMLButtonElement | null;
    expect(trigger).toBeTruthy();

    const selectedEmissions: Array<string | null> = [];
    component.selectVehicle.subscribe(v => selectedEmissions.push(v));

    trigger!.click();
    fixture.detectChanges();

    const opts = Array.from(el.querySelectorAll('[role="option"]')) as HTMLElement[];
    expect(opts.length).toBe(1);
    expect(opts[0].textContent).toContain('869888060130539');

    opts[0].click();
    expect(selectedEmissions).toEqual(['869888060130539']);
  });
});
