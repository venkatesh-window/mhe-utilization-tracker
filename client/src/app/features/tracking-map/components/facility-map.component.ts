import {
  AfterViewInit,
  Component,
  DestroyRef,
  ElementRef,
  NgZone,
  ViewChild,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  untracked
} from '@angular/core';
import L from 'leaflet';
import { LucideAngularModule, Globe, Moon, Layers, ShieldCheck, Navigation } from 'lucide-angular';
import { environment } from '../../../../environments/environment';
import {
  FacilityLandmarksDataset,
  GpsApiFetchLog,
  LatLngTuple,
  LiveTrackingStatus,
  MapStyleId,
  Road,
  RouteResult,
  RouteWaypoint,
  TouchedPoint,
  VehicleCatalogEntry,
  VehiclePathResponse,
  VehiclePosition
} from '../../../core/models/tracking.models';
import { RoutePlannerService } from '../../../core/services/route-planner.service';
import {
  buildVehicleIcon,
  buildVehiclePopupHtml,
  renderGreenRouteLayer,
  renderLandmarksLayer,
  renderRoadLayer,
  renderTouchedPointLayer,
  renderTrajectoryLayer
} from '../leaflet-layers';
import { ApiFetchLogsDrawerComponent } from './api-fetch-logs-drawer.component';
import { CoordinateHudComponent } from './coordinate-hud.component';
import { MapLegendComponent } from './map-legend.component';
import { SensorTestPanelComponent } from './sensor-test-panel.component';

interface MapStyleConfig {
  id: MapStyleId;
  label: string;
  name: string;
  icon: typeof Globe;
  url: string | null;
  attribution: string;
  className: string;
  maxZoom: number;
}

const FACILITY_CENTER: LatLngTuple = [13.096400, 79.904400];
const ORIGIN_YOU_ARE_HERE: LatLngTuple = [13.093553, 79.907792];

@Component({
  selector: 'app-facility-map',
  standalone: true,
  imports: [
    LucideAngularModule,
    ApiFetchLogsDrawerComponent,
    CoordinateHudComponent,
    MapLegendComponent,
    SensorTestPanelComponent
  ],
  template: `
    <div class="relative w-full h-full overflow-hidden bg-slate-950" [class]="currentStyle().className">
      <div #mapContainer class="w-full h-full"></div>

      <!-- Floating Coordinate HUD -->
      <app-coordinate-hud
        [touchedPoint]="touchedPoint()"
        (clearTouched)="touchedPoint.set(null)"
      />

      <!-- Floating Live SkyNav GPS Control Console -->
      <app-sensor-test-panel
        [landmarks]="landmarksData().landmarks"
        [liveStatus]="liveStatus()"
        [vehicleList]="vehicleList()"
        [vehicleCatalog]="vehicleCatalog()"
        [selectedVehicleId]="selectedVehicleId()"
        [isSyncing]="isSyncing()"
        [isConnected]="isConnected()"
        [isLoadingVehiclePath]="isLoadingVehiclePath()"
        [rawCount]="activeRawTrajectory().length"
        [correctedCount]="activeTrajectory().length"
        [totalDbObservations]="totalDbObservations()"
        [fetchLogCount]="apiFetchLogs().length"
        [logsDrawerOpen]="logsDrawerOpen()"
        [latestVehicle]="latestVehicle()"
        [showRaw]="showRaw()"
        [showCorrected]="showCorrected()"
        [showGreenRoute]="showGreenRoute()"
        [routeError]="routeResult()?.error"
        (routeSelectionChanged)="onRouteSelectionChanged($event)"
        (selectVehicle)="selectVehicle.emit($event)"
        (focusVehicle)="focusVehicle.emit()"
        (reloadVehicle)="reloadVehicle.emit()"
        (toggleLogsDrawer)="logsDrawerOpen.set(!logsDrawerOpen())"
        (startLive)="startLive.emit($event)"
        (stopLive)="stopLive.emit()"
        (syncNow)="syncNow.emit()"
        (resetLive)="resetLive.emit()"
        (setPollInterval)="setPollInterval.emit($event)"
        (toggleRaw)="showRaw.set(!showRaw())"
        (toggleCorrected)="showCorrected.set(!showCorrected())"
        (clearPaths)="clearPaths.emit()"
        (toggleShowRoute)="showGreenRoute.set(!showGreenRoute())"
      />

      <!-- Database API Fetch Logs & Coordinate Comparison Drawer -->
      <app-api-fetch-logs-drawer
        [open]="logsDrawerOpen()"
        [databaseMode]="databaseMode()"
        [selectedVehicleId]="selectedVehicleId() ?? latestVehicle()?.vehicleId ?? null"
        [fetchLogs]="apiFetchLogs()"
        [rawPoints]="activePathDetails()?.rawPoints ?? []"
        [correctedPoints]="activePathDetails()?.correctedPoints ?? []"
        [isLoading]="isLoadingFetchLogs()"
        (closeDrawer)="logsDrawerOpen.set(false)"
        (refreshLogs)="refreshLogs.emit()"
      />

      <!-- Map Legend -->
      <app-map-legend />

      <!-- Top Right Floating Controls: Map Styles & Layer Toggles -->
      <div class="absolute top-4 right-4 z-[1000] flex flex-col gap-2 items-end pointer-events-auto">
        <!-- Layer Toggles -->
        <div class="bg-slate-900/95 backdrop-blur-md border border-slate-700/80 rounded-xl p-1.5 shadow-2xl flex items-center gap-1 font-mono text-xs">
          <button
            type="button"
            (click)="showBuildings.set(!showBuildings())"
            [class]="'flex items-center gap-1.5 px-2.5 py-1 rounded-lg text-xs font-semibold transition-all cursor-pointer ' + (showBuildings() ? 'bg-amber-400 text-slate-950 font-bold shadow-sm' : 'text-slate-400 hover:text-white hover:bg-slate-800')"
            title="Toggle Named Blocks and Docks"
          >
            <span>Blocks</span>
          </button>

          <button
            type="button"
            (click)="showArrows.set(!showArrows())"
            [class]="'flex items-center gap-1.5 px-2.5 py-1 rounded-lg text-xs font-semibold transition-all cursor-pointer ' + (showArrows() ? 'bg-amber-500 text-slate-950 font-bold shadow-sm' : 'text-slate-400 hover:text-white hover:bg-slate-800')"
            title="Toggle Directed One-Way Route Arrows"
          >
            <lucide-icon
              [img]="NavigationIcon"
              [size]="12"
              [class]="showArrows() ? 'text-slate-950' : 'text-amber-400'"
            />
            <span>Arrows</span>
          </button>
        </div>

        <!-- Map Tile Style Switcher -->
        <div class="bg-slate-900/95 backdrop-blur-md border border-slate-700/80 rounded-xl p-1 shadow-2xl flex items-center gap-1 font-mono text-xs">
          @for (style of styleList; track style.id) {
            <button
              type="button"
              (click)="mapStyle.set(style.id)"
              [class]="'flex items-center gap-1.5 px-2.5 py-1 rounded-lg text-xs font-medium transition-all cursor-pointer ' + (mapStyle() === style.id ? 'bg-amber-500 text-slate-950 font-bold shadow-sm' : 'text-slate-300 hover:text-white hover:bg-slate-800')"
              [title]="style.name"
            >
              <lucide-icon [img]="style.icon" [size]="13" />
              <span>{{ style.label }}</span>
            </button>
          }
        </div>
      </div>
    </div>
  `
})
export class FacilityMapComponent implements AfterViewInit {
  private readonly ngZone = inject(NgZone);
  private readonly destroyRef = inject(DestroyRef);
  private readonly routePlannerService = inject(RoutePlannerService);

  @ViewChild('mapContainer', { static: true }) mapContainerRef!: ElementRef<HTMLDivElement>;

  readonly roads = input.required<Road[]>();
  readonly landmarksData = input.required<FacilityLandmarksDataset>();
  readonly vehicles = input.required<Record<string, VehiclePosition>>();
  readonly trajectories = input.required<Record<string, LatLngTuple[]>>();
  readonly rawTrajectories = input<Record<string, LatLngTuple[]>>({});
  readonly vehicleCatalog = input<VehicleCatalogEntry[]>([]);
  readonly activePathDetails = input<VehiclePathResponse | null>(null);
  readonly apiFetchLogs = input<GpsApiFetchLog[]>([]);
  readonly databaseMode = input<string>('');
  readonly isLoadingVehiclePath = input<boolean>(false);
  readonly isLoadingFetchLogs = input<boolean>(false);
  readonly focusVehicleTrigger = input<number>(0);
  readonly totalDbObservations = input<number>(0);
  readonly liveStatus = input.required<LiveTrackingStatus>();
  readonly selectedVehicleId = input<string | null>(null);
  readonly isSyncing = input<boolean>(false);
  readonly isConnected = input<boolean>(false);
  readonly selectedRoad = input<Road | null>(null);

  readonly selectRoad = output<Road>();
  readonly selectVehicle = output<string | null>();
  readonly focusVehicle = output<void>();
  readonly reloadVehicle = output<void>();
  readonly refreshLogs = output<void>();
  readonly startLive = output<number>();
  readonly stopLive = output<void>();
  readonly syncNow = output<void>();
  readonly resetLive = output<void>();
  readonly setPollInterval = output<number>();
  readonly clearPaths = output<void>();

  readonly touchedPoint = signal<TouchedPoint | null>(null);
  readonly showRaw = signal(true);
  readonly showCorrected = signal(true);
  readonly logsDrawerOpen = signal(false);
  readonly mapStyle = signal<MapStyleId>('satellite');
  readonly showBuildings = signal(true);
  readonly showArrows = signal(true);
  readonly showGates = signal(true);

  readonly selectedOrigin = signal('YOU ARE HERE');
  readonly selectedDestination = signal('PT YD');
  readonly intermediateStops = signal<string[]>([]);
  readonly showGreenRoute = signal(true);

  protected readonly NavigationIcon = Navigation;

  readonly styleList: MapStyleConfig[] = this.buildMapStyles();
  readonly currentStyle = computed(
    () => this.styleList.find(s => s.id === this.mapStyle()) ?? this.styleList[0]
  );

  readonly vehicleList = computed(() => Object.values(this.vehicles()));
  readonly latestVehicle = computed<VehiclePosition | null>(() => {
    const id = this.selectedVehicleId();
    const map = this.vehicles();
    if (id) {
      return map[id] ?? this.activePathDetails()?.latestState ?? null;
    }
    return this.vehicleList()[0] ?? null;
  });
  readonly activeTrajectory = computed(() => {
    const id = this.selectedVehicleId() ?? this.latestVehicle()?.vehicleId ?? null;
    return id ? (this.trajectories()[id] ?? []) : [];
  });
  readonly activeRawTrajectory = computed(() => {
    const id = this.selectedVehicleId() ?? this.latestVehicle()?.vehicleId ?? null;
    return id ? (this.rawTrajectories()[id] ?? []) : [];
  });

  readonly routeGraph = computed(() => this.routePlannerService.buildGraph(this.roads()));
  readonly routeResult = computed<RouteResult | null>(() => {
    const destName = this.selectedDestination();
    const originName = this.selectedOrigin();
    if (!destName || !originName) return null;

    const landmarks = this.landmarksData().landmarks ?? [];
    const originLm = landmarks.find(l => l.name === originName) ?? {
      name: originName,
      coordinates: ORIGIN_YOU_ARE_HERE
    };
    const destLm = landmarks.find(l => l.name === destName);
    if (!destLm) return null;

    const waypoints: RouteWaypoint[] = [
      {
        name: originLm.name === 'YOU ARE HERE' ? 'Gate 1 (Origin)' : originLm.name,
        coords: originLm.coordinates
      }
    ];

    this.intermediateStops().forEach((stopName, idx) => {
      const stopLm = landmarks.find(l => l.name === stopName);
      if (stopLm) {
        waypoints.push({ name: stopLm.name, coords: stopLm.coordinates, order: idx + 1 });
      }
    });

    waypoints.push({ name: destLm.name, coords: destLm.coordinates });
    return this.routeGraph().planMultiStopRoute(waypoints);
  });

  private map: L.Map | null = null;
  private tileLayer: L.TileLayer | null = null;
  private roadsLayerGroup = L.layerGroup();
  private landmarksLayerGroup = L.layerGroup();
  private greenRouteLayerGroup = L.layerGroup();
  private trajectoryLayerGroup = L.layerGroup();
  private vehicleLayerGroup = L.layerGroup();
  private touchedLayerGroup = L.layerGroup();
  private readonly vehicleMarkers = new Map<string, L.Marker>();
  private mapReady = signal(false);

  constructor() {
    effect(() => {
      if (!this.mapReady()) return;
      const style = this.currentStyle();
      this.ngZone.runOutsideAngular(() => this.updateTileLayer(style));
    });

    effect(() => {
      if (!this.mapReady()) return;
      const roads = this.roads();
      const selRoad = this.selectedRoad();
      const arrows = this.showArrows();
      this.ngZone.runOutsideAngular(() => {
        renderRoadLayer(this.roadsLayerGroup, roads, selRoad, arrows, road => {
          this.ngZone.run(() => this.selectRoad.emit(road));
        });
      });
    });

    effect(() => {
      if (!this.mapReady()) return;
      const ds = this.landmarksData();
      const buildings = this.showBuildings();
      const gates = this.showGates();
      const origin = this.selectedOrigin();
      this.ngZone.runOutsideAngular(() => {
        renderLandmarksLayer(
          this.landmarksLayerGroup,
          ds.landmarks ?? [],
          ds.gates ?? [],
          buildings,
          gates,
          origin
        );
      });
    });

    effect(() => {
      if (!this.mapReady()) return;
      const result = this.routeResult();
      const visible = this.showGreenRoute();
      this.ngZone.runOutsideAngular(() => {
        renderGreenRouteLayer(this.greenRouteLayerGroup, result, visible);
      });
    });

    effect(() => {
      if (!this.mapReady()) return;
      const rawPts = this.activeRawTrajectory();
      const corrPts = this.activeTrajectory();
      const showR = this.showRaw();
      const showC = this.showCorrected();
      const details = this.activePathDetails();
      const rawMeta = details?.rawPoints ?? [];
      const corrMeta = details?.correctedPoints ?? [];
      this.ngZone.runOutsideAngular(() => {
        renderTrajectoryLayer(this.trajectoryLayerGroup, rawPts, corrPts, showR, showC, rawMeta, corrMeta);
      });
    });

    effect(() => {
      if (!this.mapReady()) return;
      const trig = this.focusVehicleTrigger();
      if (trig <= 0) return;

      const rawPts = untracked(() => this.activeRawTrajectory());
      const corrPts = untracked(() => this.activeTrajectory());
      const latest = untracked(() => this.latestVehicle());

      this.ngZone.runOutsideAngular(() => this.fitToPoints(rawPts, corrPts, latest));
    });

    effect(() => {
      if (!this.mapReady()) return;
      const vehs = this.vehicleList();
      this.ngZone.runOutsideAngular(() => this.syncVehicleMarkers(vehs));
    });

    effect(() => {
      if (!this.mapReady()) return;
      const pt = this.touchedPoint();
      this.ngZone.runOutsideAngular(() => {
        renderTouchedPointLayer(this.touchedLayerGroup, pt, () => {
          this.ngZone.run(() => this.touchedPoint.set(null));
        });
      });
    });

    this.destroyRef.onDestroy(() => {
      this.ngZone.runOutsideAngular(() => {
        this.map?.remove();
        this.map = null;
        this.vehicleMarkers.clear();
      });
    });
  }

  ngAfterViewInit(): void {
    this.ngZone.runOutsideAngular(() => {
      const map = L.map(this.mapContainerRef.nativeElement, {
        center: FACILITY_CENTER,
        zoom: 16,
        minZoom: 3,
        maxZoom: 19,
        scrollWheelZoom: true
      });

      this.roadsLayerGroup.addTo(map);
      this.landmarksLayerGroup.addTo(map);
      this.greenRouteLayerGroup.addTo(map);
      this.trajectoryLayerGroup.addTo(map);
      this.vehicleLayerGroup.addTo(map);
      this.touchedLayerGroup.addTo(map);

      map.on('click', (e: L.LeafletMouseEvent) => {
        const pt: TouchedPoint = {
          lat: Number(e.latlng.lat.toFixed(6)),
          lng: Number(e.latlng.lng.toFixed(6))
        };
        this.ngZone.run(() => this.touchedPoint.set(pt));
      });

      this.map = map;
      this.ngZone.run(() => this.mapReady.set(true));
    });
  }

  onRouteSelectionChanged(sel: { origin: string; destination: string; stops: string[] }): void {
    this.selectedOrigin.set(sel.origin);
    this.selectedDestination.set(sel.destination);
    this.intermediateStops.set(sel.stops);
  }

  private fitToPoints(
    rawPts: LatLngTuple[],
    corrPts: LatLngTuple[],
    latest: VehiclePosition | null
  ): void {
    if (!this.map) return;

    const allPoints: LatLngTuple[] = [...rawPts, ...corrPts];
    if (latest && typeof latest.latitude === 'number' && typeof latest.longitude === 'number') {
      allPoints.push([latest.latitude, latest.longitude]);
    }
    if (allPoints.length === 0) return;

    const bounds = L.latLngBounds(allPoints);
    if (!bounds.isValid()) return;

    const sw = bounds.getSouthWest();
    const ne = bounds.getNorthEast();
    if (Math.abs(sw.lat - ne.lat) < 1e-5 && Math.abs(sw.lng - ne.lng) < 1e-5) {
      this.map.setView([sw.lat, sw.lng], 17, { animate: true });
    } else {
      this.map.fitBounds(bounds, { padding: [64, 64], maxZoom: 18, animate: true });
    }
  }

  private updateTileLayer(style: MapStyleConfig): void {
    if (!this.map) return;
    if (this.tileLayer) {
      this.map.removeLayer(this.tileLayer);
      this.tileLayer = null;
    }
    if (style.url) {
      this.tileLayer = L.tileLayer(style.url, {
        attribution: style.attribution,
        maxZoom: style.maxZoom
      }).addTo(this.map);
    }
  }

  private syncVehicleMarkers(vehicles: VehiclePosition[]): void {
    const activeIds = new Set<string>();

    for (const veh of vehicles) {
      if (typeof veh.latitude !== 'number' || typeof veh.longitude !== 'number') continue;
      activeIds.add(veh.vehicleId);

      const { icon, statusColor } = buildVehicleIcon(veh);
      const popupHtml = buildVehiclePopupHtml(veh, statusColor);

      const existing = this.vehicleMarkers.get(veh.vehicleId);
      if (existing) {
        existing.setLatLng([veh.latitude, veh.longitude]);
        existing.setIcon(icon);
        existing.setPopupContent(popupHtml);
      } else {
        const marker = L.marker([veh.latitude, veh.longitude], { icon, zIndexOffset: 1500 });
        marker.bindPopup(popupHtml, { className: 'vehicle-popup' });
        marker.addTo(this.vehicleLayerGroup);
        this.vehicleMarkers.set(veh.vehicleId, marker);
      }
    }

    for (const [id, marker] of this.vehicleMarkers.entries()) {
      if (!activeIds.has(id)) {
        this.vehicleLayerGroup.removeLayer(marker);
        this.vehicleMarkers.delete(id);
      }
    }
  }

  private buildMapStyles(): MapStyleConfig[] {
    const styles: MapStyleConfig[] = [
      {
        id: 'satellite',
        label: 'Satellite',
        name: 'Satellite Imagery',
        icon: Globe,
        url: 'https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}',
        attribution: '&copy; Satellite Imagery',
        className: '',
        maxZoom: 19
      },
      {
        id: 'dark',
        label: 'Dark',
        name: 'Dark Facility Map',
        icon: Moon,
        url: 'https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png',
        attribution: '&copy; OpenStreetMap',
        className: 'dark-tiles',
        maxZoom: 19
      },
      {
        id: 'blueprint',
        label: 'Offline CAD',
        name: '100% Offline Air-Gapped Plant Blueprint (Zero External Data)',
        icon: Layers,
        url: null,
        attribution: 'Caterpillar India — Internal Plant Network (Air-Gapped)',
        className: 'blueprint-tiles',
        maxZoom: 19
      }
    ];

    if (environment.internalMapTileUrl) {
      styles.push({
        id: 'internal',
        label: 'Cat GIS',
        name: 'Caterpillar Internal Intranet GIS Tile Server',
        icon: ShieldCheck,
        url: environment.internalMapTileUrl,
        attribution: '&copy; Caterpillar Internal Intranet GIS',
        className: '',
        maxZoom: 19
      });
    }

    return styles;
  }
}
