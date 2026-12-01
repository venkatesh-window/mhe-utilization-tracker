import { Component, OnInit, inject } from '@angular/core';
import { TrackingStateService } from '../../core/services/tracking-state.service';
import { FacilityMapComponent } from './components/facility-map.component';

@Component({
  selector: 'app-tracking-map-page',
  standalone: true,
  imports: [FacilityMapComponent],
  template: `
    <div class="flex flex-col h-screen w-screen bg-slate-950 text-slate-100 overflow-hidden font-sans select-none">
      <!-- Top Header (~10% height) -->
      <header class="h-[10vh] min-h-[56px] max-h-[72px] bg-slate-900 border-b border-slate-800 px-5 flex items-center justify-between z-10 shadow-lg">
        <div class="flex items-center gap-3">
          <!-- Caterpillar Brand Mark -->
          <div class="bg-amber-400 text-slate-950 font-black text-sm px-2.5 py-1 rounded tracking-tight">
            CAT
          </div>
          <div>
            <h1 class="text-sm font-bold tracking-tight text-white flex items-center gap-2">
              <span>Intelligent Material Handler Tracking System</span>
              <span class="text-[10px] text-amber-400 font-mono font-normal bg-amber-950/70 border border-amber-800/60 px-1.5 py-0.2 rounded">
                THIRUVALLUR FACILITY
              </span>
            </h1>
            <p class="text-[11px] text-slate-400 font-mono flex items-center gap-2">
              <span>Road-Constrained Positioning:</span>
              <span class="text-rose-400 font-semibold">Live SkyNav Raw GPS</span>
              <span class="text-slate-500">→</span>
              <span class="text-blue-400 font-semibold">Algorithm Corrected Road Path</span>
            </p>
          </div>
        </div>

        <!-- Vehicle Telemetry & Status Badges -->
        <div class="flex items-center gap-4 text-xs font-mono">
          @if (state.activeVehicle(); as activeVehicle) {
            <div class="flex items-center gap-3 bg-slate-850 border border-slate-750 px-3 py-1.5 rounded-lg shadow-sm">
              <span class="font-bold text-amber-400">{{ activeVehicle.vehicleId }}</span>
              <span class="text-slate-500">|</span>
              <span class="text-slate-200">
                {{ activeVehicle.roadName || 'Off-Road' }} ({{ activeVehicle.roadId || 'NONE' }})
              </span>
              <span class="text-slate-500">|</span>
              <span class="text-slate-300">
                {{ (activeVehicle.speed * 3.6).toFixed(1) }} km/h
              </span>
              <span class="text-slate-500">|</span>
              <span
                class="font-bold px-2 py-0.5 rounded text-[10px] text-white"
                [class.bg-emerald-600]="activeVehicle.trackingStatus === 'LIVE'"
                [class.bg-amber-600]="activeVehicle.trackingStatus === 'PREDICTED'"
                [class.bg-rose-600]="activeVehicle.trackingStatus !== 'LIVE' && activeVehicle.trackingStatus !== 'PREDICTED'"
              >
                {{ activeVehicle.trackingStatus }}
              </span>
            </div>
          } @else {
            <div class="text-slate-500 text-xs italic bg-slate-900/60 border border-slate-800 px-3 py-1 rounded">
              Awaiting live SkyNav GPS transmission...
            </div>
          }

          <!-- Connection Dot -->
          <div class="flex items-center gap-1.5 text-xs text-slate-400">
            <span
              [class]="'w-2 h-2 rounded-full ' + (state.isConnected() ? 'bg-emerald-400 shadow-[0_0_6px_rgba(52,211,153,0.8)]' : 'bg-rose-500')"
            ></span>
            <span class="text-[11px]">{{ state.isConnected() ? 'ONLINE' : 'OFFLINE' }}</span>
          </div>
        </div>
      </header>

      <!-- Main Map (~90% height) -->
      <main class="flex-1 w-full relative">
        <app-facility-map
          [roads]="state.roads()"
          [landmarksData]="state.landmarksData()"
          [vehicles]="state.vehicles()"
          [trajectories]="state.trajectories()"
          [rawTrajectories]="state.rawTrajectories()"
          [vehicleCatalog]="state.vehicleCatalog()"
          [activePathDetails]="state.activePathDetails()"
          [apiFetchLogs]="state.apiFetchLogs()"
          [databaseMode]="state.databaseMode()"
          [isLoadingVehiclePath]="state.isLoadingVehiclePath()"
          [isLoadingFetchLogs]="state.isLoadingFetchLogs()"
          [focusVehicleTrigger]="state.focusVehicleTrigger()"
          [totalDbObservations]="state.activeTotalDbObservations()"
          [liveStatus]="state.liveStatus()"
          [selectedVehicleId]="state.selectedVehicleId()"
          [isSyncing]="state.isSyncing()"
          [isConnected]="state.isConnected()"
          [selectedRoad]="state.selectedRoad()"
          (selectRoad)="state.selectRoad($event)"
          (selectVehicle)="state.selectVehicle($event)"
          (focusVehicle)="state.focusSelectedVehicle()"
          (reloadVehicle)="state.reloadSelectedVehicle()"
          (refreshLogs)="state.loadApiFetchLogs(state.selectedVehicleId())"
          (startLive)="state.startLiveTracking($event)"
          (stopLive)="state.stopLiveTracking()"
          (syncNow)="state.syncLiveNow()"
          (resetLive)="state.resetLiveTracking()"
          (setPollInterval)="state.setPollInterval($event)"
          (clearPaths)="state.clearPaths()"
        />
      </main>
    </div>
  `
})
export class TrackingMapPageComponent implements OnInit {
  protected readonly state = inject(TrackingStateService);

  ngOnInit(): void {
    this.state.initialize();
  }
}
