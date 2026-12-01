import { TestBed } from '@angular/core/testing';
import roadsData from '../data/roads.json';
import landmarksData from '../data/facilityLandmarks.json';
import { Road, FacilityLandmarksDataset } from '../models/tracking.models';
import { RoutePlannerService } from './route-planner.service';

describe('RoutePlannerService', () => {
  let service: RoutePlannerService;
  const roads = roadsData as Road[];
  const landmarks = landmarksData as FacilityLandmarksDataset;

  beforeEach(() => {
    TestBed.configureTestingModule({});
    service = TestBed.inject(RoutePlannerService);
  });

  it('should compute A* and Dijkstra validated shortest route from Gate 1 to PT YD', () => {
    const graph = service.buildGraph(roads);
    const origin = landmarks.landmarks.find(l => l.name === 'YOU ARE HERE')!;
    const dest = landmarks.landmarks.find(l => l.name === 'PT YD')!;

    const result = graph.planRoute(origin.coordinates, dest.coordinates, {
      originName: 'Gate 1 (YOU ARE HERE)',
      destName: 'PT YD'
    });

    expect(result.error).toBeUndefined();
    expect(result.distanceMeters).toBeCloseTo(1201.3, 1);
    expect(result.validationAlgorithm?.isValidated).toBeTrue();
    expect(result.pathCoordinates?.length).toBeGreaterThan(20);
  });

  it('should compute multi-stop route honoring one-way flow and No-Truck Zones', () => {
    const graph = service.buildGraph(roads);
    const origin = landmarks.landmarks.find(l => l.name === 'YOU ARE HERE')!;
    const bhl = landmarks.landmarks.find(l => l.name === 'BHL')!;
    const tools = landmarks.landmarks.find(l => l.name === 'TOOLS')!;
    const ptYd = landmarks.landmarks.find(l => l.name === 'PT YD')!;

    const result = graph.planMultiStopRoute([
      { name: 'Gate 1 (Origin)', coords: origin.coordinates },
      { name: 'BHL', coords: bhl.coordinates },
      { name: 'TOOLS', coords: tools.coordinates },
      { name: 'PT YD', coords: ptYd.coordinates }
    ]);

    expect(result).not.toBeNull();
    expect(result?.error).toBeUndefined();
    expect(result?.isMultiStop).toBeTrue();
    expect(result?.legs?.length).toBe(3);
    expect(result?.distanceMeters).toBeCloseTo(3174.4, 1);
  });
});
