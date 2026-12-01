import { Component, ElementRef, HostListener, computed, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormArray, FormBuilder, FormControl, ReactiveFormsModule } from '@angular/forms';
import {
  LucideAngularModule,
  Radio,
  Play,
  Square,
  RefreshCw,
  RotateCcw,
  Clock,
  Eye,
  EyeOff,
  Trash2,
  ChevronDown,
  ChevronUp,
  Navigation,
  Plus,
  X,
  SlidersHorizontal,
  ShieldCheck,
  AlertTriangle,
  Truck,
  Crosshair,
  Database,
  Search,
  Check
} from 'lucide-angular';
import {
  FacilityLandmark,
  LiveTrackingStatus,
  VehicleCatalogEntry,
  VehiclePosition
} from '../../../core/models/tracking.models';

const YARD_NAMES = new Set(['PT YD', 'HEX YD 2', 'SCRAP YD', 'HEX FG', 'OHT FG', 'TIRE YD', 'BODY YD', 'FUEL YD', 'RI ENG YD']);
const PLANT_NAMES = new Set(['BHL', 'AFM', 'AMT', 'ATP']);
const DOCK_NAMES = new Set(['PT DOCK', 'SFO DOCK', 'HEX LSC2 DOCK', 'RI LSC1 DOCK']);
const LOGISTICS_NAMES = new Set(['ILC H2K (North)', 'ILC H2K (West)', 'ILC H2K (East)', 'HEX LSC 3', 'LSC 4']);
const UTILITY_NAMES = new Set(['TOOLS', 'HYD OIL', 'LPG']);

@Component({
  selector: 'app-sensor-test-panel',
  standalone: true,
  imports: [ReactiveFormsModule, LucideAngularModule],
  template: `
    <div
      class="absolute top-4 left-4 z-[1000] w-[356px] max-w-[calc(100vw-32px)] bg-slate-900/95 backdrop-blur-md border border-slate-700/80 rounded-2xl shadow-2xl font-mono text-xs text-slate-200 overflow-hidden select-none transition-all duration-200 pointer-events-auto"
    >
      <!-- Panel Header -->
      <div class="px-4 py-2.5 bg-slate-850 border-b border-slate-750 flex items-center justify-between">
        <div class="flex items-center gap-2">
          <span class="relative flex h-2.5 w-2.5">
            <span
              class="animate-ping absolute inline-flex h-full w-full rounded-full opacity-75"
              [class.bg-emerald-400]="isConnected() && liveStatus().isPolling"
              [class.bg-amber-400]="isConnected() && !liveStatus().isPolling"
              [class.bg-rose-500]="!isConnected()"
            ></span>
            <span
              class="relative inline-flex rounded-full h-2.5 w-2.5"
              [class.bg-emerald-500]="isConnected() && liveStatus().isPolling"
              [class.bg-amber-500]="isConnected() && !liveStatus().isPolling"
              [class.bg-rose-500]="!isConnected()"
            ></span>
          </span>
          <span class="font-bold text-slate-100 tracking-wide text-xs">
            LIVE GPS CONSOLE
          </span>
        </div>

        <div class="flex items-center gap-1.5">
          <span [class]="'text-[10px] px-2 py-0.5 rounded font-bold border ' + statusBadgeClass()">
            {{ liveStatus().state }}
          </span>
          <button
            type="button"
            (click)="isExpanded.set(!isExpanded())"
            class="text-slate-400 hover:text-white p-1 rounded hover:bg-slate-800 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-amber-400 cursor-pointer transition-colors"
            [title]="isExpanded() ? 'Collapse panel' : 'Expand panel'"
          >
            <lucide-icon [img]="isExpanded() ? ChevronUpIcon : ChevronDownIcon" [size]="16" />
          </button>
        </div>
      </div>

      @if (isExpanded()) {
        <div class="p-3 space-y-2.5 max-h-[calc(100vh-135px)] overflow-y-auto" [formGroup]="routeForm">
          <!-- SECTION 1: Choose Vehicle ID & Red/Blue Trajectory Controls -->
          <div class="bg-slate-950/80 p-2.5 rounded-xl border border-blue-500/40 space-y-2 shadow-sm">
            <div class="flex items-center justify-between text-[11px] font-semibold">
              <span class="flex items-center gap-1.5 text-amber-300">
                <lucide-icon [img]="TruckIcon" [size]="13" class="text-amber-400" />
                <span>Vehicle ID Selector</span>
              </span>
              <span class="text-[10px] text-slate-400">
                {{ vehicleOptions().length }} logged
              </span>
            </div>

            <!-- Custom Accessible Vehicle Listbox Trigger + Focus & Reload -->
            <div class="relative flex items-center gap-1.5" #vehicleDropdownRoot>
              <button
                type="button"
                role="combobox"
                aria-label="Choose Vehicle ID"
                [attr.aria-expanded]="vehicleDropdownOpen()"
                aria-haspopup="listbox"
                (click)="toggleVehicleDropdown()"
                (keydown)="onVehicleTriggerKeydown($event)"
                class="flex-1 min-w-0 flex items-center justify-between gap-2 bg-slate-900 hover:bg-slate-850 border border-slate-700 hover:border-amber-400/70 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-amber-400 rounded-lg px-2.5 py-1.5 text-left transition-colors cursor-pointer"
              >
                <span class="truncate font-bold text-[11px]" [class.text-amber-300]="!!activeVehicleId()" [class.text-slate-400]="!activeVehicleId()">
                  {{ activeVehicleId() || (vehicleOptions().length > 0 ? 'Choose Vehicle ID...' : 'No vehicles logged yet') }}
                </span>
                <span class="flex items-center gap-1.5 shrink-0">
                  @if (activeCatalogItem(); as item) {
                    <span class="text-[9px] px-1.5 py-0.5 rounded bg-slate-800 text-slate-300 border border-slate-700">
                      {{ item.observationCount || rawCount() }} db
                    </span>
                  }
                  <lucide-icon
                    [img]="vehicleDropdownOpen() ? ChevronUpIcon : ChevronDownIcon"
                    [size]="13"
                    class="text-slate-400"
                  />
                </span>
              </button>

              <button
                type="button"
                (click)="focusVehicle.emit()"
                [disabled]="!activeVehicleId() && rawCount() === 0 && correctedCount() === 0"
                class="p-1.5 rounded-lg bg-slate-900 hover:bg-slate-800 disabled:opacity-40 text-sky-300 border border-slate-700 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-amber-400 cursor-pointer transition-colors shrink-0"
                title="Focus map on selected vehicle path"
                aria-label="Focus map on selected vehicle path"
              >
                <lucide-icon [img]="CrosshairIcon" [size]="14" />
              </button>

              <button
                type="button"
                (click)="reloadVehicle.emit()"
                [disabled]="isLoadingVehiclePath()"
                class="p-1.5 rounded-lg bg-slate-900 hover:bg-slate-800 disabled:opacity-50 text-emerald-300 border border-slate-700 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-amber-400 cursor-pointer transition-colors shrink-0"
                title="Reload vehicle coordinates from database"
                aria-label="Reload vehicle coordinates from database"
              >
                <lucide-icon [img]="RefreshCwIcon" [size]="14" [class.animate-spin]="isLoadingVehiclePath()" />
              </button>

              @if (vehicleDropdownOpen()) {
                <div
                  class="absolute left-0 right-0 top-full mt-1.5 z-50 bg-slate-900 border border-slate-600 rounded-xl shadow-2xl overflow-hidden"
                >
                  @if (vehicleOptions().length > 3) {
                    <div class="p-1.5 border-b border-slate-800 flex items-center gap-1.5 bg-slate-950/70">
                      <lucide-icon [img]="SearchIcon" [size]="12" class="text-slate-400 shrink-0 ml-1" />
                      <input
                        type="text"
                        [value]="vehicleSearchQuery()"
                        (input)="onVehicleSearchInput($event)"
                        (keydown)="onVehicleListKeydown($event)"
                        placeholder="Filter Vehicle ID..."
                        aria-label="Filter Vehicle ID"
                        class="w-full bg-transparent text-xs text-slate-100 placeholder:text-slate-500 focus:outline-none py-0.5"
                      />
                    </div>
                  }

                  <ul
                    role="listbox"
                    aria-label="Logged Vehicle IDs"
                    class="max-h-52 overflow-y-auto py-1 divide-y divide-slate-800/60"
                  >
                    @if (filteredVehicleOptions().length === 0) {
                      <li class="px-3 py-2.5 text-[11px] text-slate-400 text-center">
                        No matching Vehicle IDs in database
                      </li>
                    } @else {
                      @for (opt of filteredVehicleOptions(); track opt.vehicleId; let idx = $index) {
                        <li
                          role="option"
                          [attr.aria-selected]="activeVehicleId() === opt.vehicleId"
                          (click)="chooseVehicle(opt.vehicleId)"
                          (mouseenter)="highlightedVehicleIdx.set(idx)"
                          [class]="'px-2.5 py-2 flex items-center justify-between gap-2 cursor-pointer transition-colors ' + (activeVehicleId() === opt.vehicleId ? 'bg-amber-500/15' : (highlightedVehicleIdx() === idx ? 'bg-slate-800' : ''))"
                        >
                          <div class="min-w-0 flex items-center gap-1.5">
                            @if (activeVehicleId() === opt.vehicleId) {
                              <lucide-icon [img]="CheckIcon" [size]="12" class="text-amber-400 shrink-0" />
                            } @else {
                              <span class="w-3 shrink-0"></span>
                            }
                            <div class="min-w-0">
                              <div class="font-bold text-[11px] text-slate-100 truncate">
                                {{ opt.vehicleId }}
                              </div>
                              <div class="text-[9px] text-slate-400 truncate">
                                {{ opt.roadId ? opt.roadId + ' · ' + (opt.roadName || '') : 'Off-Road / Raw GPS' }}
                              </div>
                            </div>
                          </div>

                          <div class="flex items-center gap-1.5 shrink-0 text-[9px]">
                            <span class="px-1.5 py-0.5 rounded bg-rose-950/60 text-rose-300 border border-rose-800/50 font-semibold">
                              {{ opt.distinctObservationCount || opt.observationCount }} raw
                            </span>
                            @if (opt.trackingStatus) {
                              <span
                                class="px-1.5 py-0.5 rounded font-bold text-white"
                                [class.bg-emerald-700]="opt.trackingStatus === 'LIVE'"
                                [class.bg-amber-700]="opt.trackingStatus === 'PREDICTED'"
                                [class.bg-rose-700]="opt.trackingStatus !== 'LIVE' && opt.trackingStatus !== 'PREDICTED'"
                              >
                                {{ opt.trackingStatus }}
                              </span>
                            }
                          </div>
                        </li>
                      }
                    }
                  </ul>
                </div>
              }
            </div>

            <!-- Dual Path Stats & Toggles (Red Noisy vs Blue Corrected) -->
            <div class="pt-1.5 border-t border-slate-800/80 space-y-1.5">
              <div class="flex items-center justify-between text-[11px]">
                <span class="text-slate-400 font-semibold">Path Representation</span>
                <div class="flex items-center gap-2">
                  @if (isLoadingVehiclePath()) {
                    <span class="text-[10px] text-amber-300">Loading...</span>
                  }
                  <button
                    type="button"
                    (click)="clearPaths.emit()"
                    class="text-[10px] text-slate-400 hover:text-rose-400 flex items-center gap-1 cursor-pointer transition-colors"
                    title="Clear drawn paths from map"
                  >
                    <lucide-icon [img]="Trash2Icon" [size]="11" />
                    <span>Clear</span>
                  </button>
                </div>
              </div>

              <!-- Red Noisy GPS Coordinates -->
              <div class="flex items-center justify-between text-xs">
                <div class="flex items-center gap-2 min-w-0">
                  <span class="w-3.5 h-1.5 bg-rose-500 rounded-sm inline-block shadow-[0_0_6px_rgba(244,63,94,0.6)] shrink-0"></span>
                  <span class="text-rose-400 font-semibold text-[11px] truncate">Noisy GPS (Red):</span>
                  <span class="font-bold text-white text-[11px] shrink-0">{{ rawCount() }} pts</span>
                </div>
                <button
                  type="button"
                  (click)="toggleRaw.emit()"
                  [class]="'p-1 rounded cursor-pointer transition-colors ' + (showRaw() ? 'text-rose-400 hover:bg-rose-950/50' : 'text-slate-600 hover:text-slate-400')"
                  [title]="showRaw() ? 'Hide Red Noisy GPS' : 'Show Red Noisy GPS'"
                >
                  <lucide-icon [img]="showRaw() ? EyeIcon : EyeOffIcon" [size]="13" />
                </button>
              </div>

              <!-- Blue Corrected Road Path -->
              <div class="flex items-center justify-between text-xs">
                <div class="flex items-center gap-2 min-w-0">
                  <span class="w-3.5 h-1.5 bg-blue-500 rounded-sm inline-block shadow-[0_0_8px_rgba(59,130,246,0.8)] shrink-0"></span>
                  <span class="text-blue-400 font-semibold text-[11px] truncate">Corrected Path (Blue):</span>
                  <span class="font-bold text-white text-[11px] shrink-0">{{ correctedCount() }} pts</span>
                </div>
                <button
                  type="button"
                  (click)="toggleCorrected.emit()"
                  [class]="'p-1 rounded cursor-pointer transition-colors ' + (showCorrected() ? 'text-blue-400 hover:bg-blue-950/50' : 'text-slate-600 hover:text-slate-400')"
                  [title]="showCorrected() ? 'Hide Blue Corrected Path' : 'Show Blue Corrected Path'"
                >
                  <lucide-icon [img]="showCorrected() ? EyeIcon : EyeOffIcon" [size]="13" />
                </button>
              </div>

              <!-- Active Snap Telemetry + DB Fetch Logs Button -->
              <div class="pt-1.5 border-t border-slate-800/80 flex items-center justify-between gap-2 text-[10px]">
                <div class="flex items-center gap-1.5 min-w-0 text-slate-400">
                  @if (latestVehicle(); as veh) {
                    <span class="truncate">
                      Road: <strong class="text-slate-200">{{ veh.roadId || 'NONE' }}</strong>
                    </span>
                    <span
                      class="font-bold px-1.5 py-0.2 rounded text-white shrink-0"
                      [class.bg-emerald-600]="veh.trackingStatus === 'LIVE'"
                      [class.bg-amber-600]="veh.trackingStatus === 'PREDICTED'"
                      [class.bg-rose-600]="veh.trackingStatus !== 'LIVE' && veh.trackingStatus !== 'PREDICTED'"
                    >
                      {{ veh.trackingStatus }}
                    </span>
                  } @else {
                    <span class="truncate">DB Logs: <strong class="text-slate-200">{{ totalDbObservations() }}</strong></span>
                  }
                </div>

                <button
                  type="button"
                  (click)="toggleLogsDrawer.emit()"
                  [class]="'flex items-center gap-1 px-2 py-1 rounded-lg border text-[10px] font-bold transition-colors cursor-pointer shrink-0 ' + (logsDrawerOpen() ? 'bg-amber-400 text-slate-950 border-amber-300' : 'bg-slate-900 hover:bg-slate-800 text-amber-300 border-slate-700')"
                  title="Inspect database API fetch logs and coordinates"
                >
                  <lucide-icon [img]="DatabaseIcon" [size]="11" />
                  <span>DB Logs ({{ fetchLogCount() }})</span>
                </button>
              </div>
            </div>
          </div>

          <!-- SECTION 2: Live SkyNav GPS Feed -->
          <div class="space-y-2 bg-slate-950/60 p-2.5 rounded-xl border border-slate-800/80">
            <div class="flex items-center justify-between text-[11px] text-slate-300 font-semibold">
              <span class="flex items-center gap-1.5">
                <lucide-icon [img]="RadioIcon" [size]="12" class="text-amber-400" />
                <span>Live SkyNav GPS v2</span>
              </span>
              <span class="text-[10px] text-slate-400 flex items-center gap-1">
                <lucide-icon [img]="ShieldCheckIcon" [size]="11" class="text-emerald-400" />
                <span>{{ liveStatus().successfulPolls }} ok / {{ vehicleOptions().length || liveStatus().activeVehicleCount }} unit</span>
              </span>
            </div>

            @if (liveStatus().isConfigured && liveStatus().targetHost) {
              <div class="text-[10px] text-emerald-300/90 bg-emerald-950/30 border border-emerald-800/40 rounded-lg px-2 py-1 flex items-center justify-between">
                <span class="truncate">{{ liveStatus().targetHost }}/api_v2</span>
                <span class="text-slate-400 shrink-0 ml-2">{{ liveStatus().totalIngestedObservations }} pts</span>
              </div>
            } @else {
              <div class="text-[10px] text-amber-300 bg-amber-950/40 border border-amber-700/50 rounded-lg px-2 py-1.5 leading-snug">
                Add <code class="text-amber-200 font-bold">SKYNAV_API_URL</code> and <code class="text-amber-200 font-bold">SKYNAV_AUTHORIZATION_KEY</code> to <code class="text-amber-200 font-bold">.env</code> to connect live GPS.
              </div>
            }

            @if (liveStatus().lastError && liveStatus().isConfigured) {
              <div class="text-[10px] text-rose-300 bg-rose-950/50 border border-rose-700/50 rounded-lg px-2 py-1 leading-tight">
                {{ liveStatus().lastError }}
              </div>
            }

            <div class="flex items-center gap-1.5">
              @if (!liveStatus().isPolling) {
                <button
                  type="button"
                  (click)="startLive.emit(liveStatus().pollIntervalSeconds)"
                  class="flex-1 flex items-center justify-center gap-1.5 bg-amber-500 hover:bg-amber-400 text-slate-950 font-bold py-1.5 px-2.5 rounded-lg transition-colors cursor-pointer shadow-md text-[11px]"
                  title="Start live SkyNav GPS polling"
                >
                  <lucide-icon [img]="PlayIcon" [size]="13" class="fill-slate-950" />
                  <span>Start Live</span>
                </button>
              } @else {
                <button
                  type="button"
                  (click)="stopLive.emit()"
                  class="flex-1 flex items-center justify-center gap-1.5 bg-rose-500/20 hover:bg-rose-500/30 text-rose-300 border border-rose-500/40 font-bold py-1.5 px-2.5 rounded-lg transition-colors cursor-pointer text-[11px]"
                  title="Stop live polling"
                >
                  <lucide-icon [img]="SquareIcon" [size]="12" />
                  <span>Stop</span>
                </button>
              }

              <button
                type="button"
                [disabled]="isSyncing()"
                (click)="syncNow.emit()"
                class="flex items-center justify-center gap-1 bg-emerald-500/20 hover:bg-emerald-500/30 disabled:opacity-50 text-emerald-300 border border-emerald-500/40 px-2.5 py-1.5 rounded-lg transition-colors cursor-pointer text-[11px] font-bold"
                title="Fetch latest SkyNav GPS reading now and log to DB"
              >
                <lucide-icon [img]="RefreshCwIcon" [size]="12" [class.animate-spin]="isSyncing()" />
                <span>Sync</span>
              </button>

              <button
                type="button"
                (click)="resetLive.emit()"
                class="flex items-center justify-center gap-1 bg-slate-800 hover:bg-slate-700 text-slate-300 border border-slate-700 px-2 py-1.5 rounded-lg transition-colors cursor-pointer text-[11px]"
                title="Clear tracked vehicle history"
              >
                <lucide-icon [img]="RotateCcwIcon" [size]="12" />
              </button>
            </div>

            <!-- Poll Interval Buttons -->
            <div class="flex items-center justify-between bg-slate-900/70 px-2 py-1 rounded-lg border border-slate-800">
              <span class="flex items-center gap-1 text-[10px] text-slate-400">
                <lucide-icon [img]="ClockIcon" [size]="11" class="text-slate-400" />
                <span>Poll Interval</span>
              </span>
              <div class="flex items-center gap-0.5">
                @for (sec of pollIntervalOptions; track sec) {
                  <button
                    type="button"
                    (click)="setPollInterval.emit(sec)"
                    [class]="'px-1.5 py-0.5 rounded text-[10px] font-bold cursor-pointer transition-colors ' + (liveStatus().pollIntervalSeconds === sec ? 'bg-amber-400 text-slate-950' : 'text-slate-400 hover:text-slate-200')"
                  >
                    {{ sec }}s
                  </button>
                }
              </div>
            </div>
          </div>

          <!-- SECTION 3: Source & Destination Selection & Shortest Green Route -->
          <div class="space-y-2 bg-slate-950/80 p-2.5 rounded-xl border border-emerald-500/40 shadow-sm">
            <div class="flex items-center justify-between text-[11px] font-semibold text-emerald-400">
              <button
                type="button"
                (click)="routeSectionOpen.set(!routeSectionOpen())"
                class="flex items-center gap-1.5 text-left cursor-pointer hover:text-emerald-300 transition-colors"
              >
                <lucide-icon [img]="NavigationIcon" [size]="12" class="rotate-45 text-emerald-400" />
                <span>Shortest Route Navigation</span>
                <lucide-icon [img]="routeSectionOpen() ? ChevronUpIcon : ChevronDownIcon" [size]="12" class="text-slate-400" />
              </button>
              <button
                type="button"
                (click)="resetRouteForm()"
                class="text-[10px] text-slate-400 hover:text-amber-400 flex items-center gap-1 cursor-pointer transition-colors"
                title="Reset Origin to Gate 1, Destination to PT YD, and Clear Stops"
              >
                <lucide-icon [img]="RotateCcwIcon" [size]="10" />
                <span>Reset</span>
              </button>
            </div>

            @if (routeSectionOpen()) {
              <!-- Select Source (Origin) -->
            <div>
              <label class="text-[9px] uppercase font-semibold text-slate-400 mb-1 flex items-center justify-between">
                <span class="flex items-center gap-1.5">
                  <span class="w-4 h-4 rounded-full bg-red-600 border border-white flex items-center justify-center text-white font-black text-[9px] shadow-sm shrink-0">
                    U
                  </span>
                  <span>Select Source (Origin):</span>
                </span>
                <span class="text-red-400 font-bold">Any Plant Location</span>
              </label>
              <select
                formControlName="origin"
                class="w-full bg-slate-900 border border-red-500/60 hover:border-red-400 rounded-lg px-2 py-1.5 text-xs text-amber-300 font-bold focus:outline-none focus:ring-1 focus:ring-red-400 cursor-pointer shadow-inner"
              >
                @if (checkpointOptions().length > 0) {
                  <optgroup label="Facility Access &amp; Gate" class="bg-slate-900 text-rose-400 font-bold">
                    @for (lm of checkpointOptions(); track lm.name) {
                      <option [value]="lm.name" class="bg-slate-950 text-slate-100 font-medium">
                        {{ lm.name === 'YOU ARE HERE' ? 'Gate 1 (YOU ARE HERE)' : lm.name }}
                      </option>
                    }
                  </optgroup>
                }
                <optgroup label="Storage Yards &amp; Finished Goods" class="bg-slate-900 text-amber-400 font-bold">
                  @for (lm of yardOptions(); track lm.name) {
                    <option [value]="lm.name" class="bg-slate-950 text-slate-100 font-medium">{{ lm.name }}</option>
                  }
                </optgroup>
                <optgroup label="Manufacturing &amp; Assembly Plants" class="bg-slate-900 text-blue-400 font-bold">
                  @for (lm of plantOptions(); track lm.name) {
                    <option [value]="lm.name" class="bg-slate-950 text-slate-100 font-medium">{{ lm.name }}</option>
                  }
                </optgroup>
                <optgroup label="Loading &amp; Receiving Docks" class="bg-slate-900 text-emerald-400 font-bold">
                  @for (lm of dockOptions(); track lm.name) {
                    <option [value]="lm.name" class="bg-slate-950 text-slate-100 font-medium">{{ lm.name }}</option>
                  }
                </optgroup>
                <optgroup label="Logistics Supply Centers" class="bg-slate-900 text-purple-400 font-bold">
                  @for (lm of logisticsOptions(); track lm.name) {
                    <option [value]="lm.name" class="bg-slate-950 text-slate-100 font-medium">{{ lm.name }}</option>
                  }
                </optgroup>
                <optgroup label="Maintenance &amp; Utilities" class="bg-slate-900 text-cyan-400 font-bold">
                  @for (lm of utilityOptions(); track lm.name) {
                    <option [value]="lm.name" class="bg-slate-950 text-slate-100 font-medium">{{ lm.name }}</option>
                  }
                </optgroup>
                @if (otherOptions().length > 0) {
                  <optgroup label="Other Facility Points" class="bg-slate-900 text-slate-400 font-bold">
                    @for (lm of otherOptions(); track lm.name) {
                      <option [value]="lm.name" class="bg-slate-950 text-slate-100 font-medium">{{ lm.name }}</option>
                    }
                  </optgroup>
                }
              </select>
            </div>

            <!-- Intermediate Stops (Waypoints) -->
            <div class="pt-0.5">
              <div class="flex items-center justify-between py-1 px-1">
                <div class="flex items-center gap-1.5 text-[10px] text-slate-400 font-semibold">
                  <span class="w-1.5 h-1.5 rounded-full bg-amber-400"></span>
                  <span>Via Stops @if (stopsArray.length > 0) { ({{ stopsArray.length }}) }</span>
                </div>

                <div class="flex items-center gap-1">
                  @if (stopsArray.length > 0) {
                    <button
                      type="button"
                      (click)="stopsOpen.set(!stopsOpen())"
                      class="text-[9px] text-slate-400 hover:text-amber-300 px-1.5 py-0.5 rounded bg-slate-900 border border-slate-700/60 cursor-pointer flex items-center gap-1 transition-colors"
                      [title]="stopsOpen() ? 'Slide Up to Collapse Stops' : 'Slide Down to Expand Stops'"
                    >
                      <lucide-icon [img]="SlidersHorizontalIcon" [size]="9" />
                      <span>{{ stopsOpen() ? 'Slide ▴' : 'Slide ▾' }}</span>
                    </button>
                  }
                  <button
                    type="button"
                    (click)="handleAddStopClick()"
                    class="flex items-center gap-1 px-2 py-0.5 rounded bg-amber-500/20 hover:bg-amber-500/30 text-amber-300 border border-amber-500/40 text-[10px] font-bold cursor-pointer transition-all hover:scale-105 active:scale-95 shadow-sm"
                    title="Add intermediate stop / waypoint (+)"
                  >
                    <lucide-icon [img]="PlusIcon" [size]="11" class="stroke-[3]" />
                    <span>Add Stop</span>
                  </button>
                </div>
              </div>

              <div
                formArrayName="stops"
                class="space-y-1.5 overflow-hidden transition-all duration-300 ease-in-out"
                [class.max-h-96]="stopsOpen() && stopsArray.length > 0"
                [class.opacity-100]="stopsOpen() && stopsArray.length > 0"
                [class.py-1]="stopsOpen() && stopsArray.length > 0"
                [class.max-h-0]="!(stopsOpen() && stopsArray.length > 0)"
                [class.opacity-0]="!(stopsOpen() && stopsArray.length > 0)"
                [class.py-0]="!(stopsOpen() && stopsArray.length > 0)"
              >
                @for (stopCtrl of stopsArray.controls; track $index) {
                  <div class="flex items-center gap-1.5 bg-slate-900/90 border border-amber-500/50 rounded-lg p-1.5 shadow-sm transition-all">
                    <div class="w-5 h-5 rounded-full bg-amber-500 border border-white flex items-center justify-center text-slate-950 font-black text-[10px] shrink-0 shadow-sm">
                      {{ $index + 1 }}
                    </div>

                    <div class="flex-1 min-w-0">
                      <select
                        [formControlName]="$index"
                        class="w-full bg-slate-950 border border-slate-700 hover:border-amber-400/80 rounded px-1.5 py-1 text-xs text-amber-300 font-bold focus:outline-none focus:ring-1 focus:ring-amber-400 cursor-pointer"
                      >
                        @if (checkpointOptions().length > 0) {
                          <optgroup label="Facility Access &amp; Gate" class="bg-slate-900 text-rose-400 font-bold">
                            @for (lm of checkpointOptions(); track lm.name) {
                              <option [value]="lm.name" class="bg-slate-950 text-slate-100 font-medium">
                                {{ lm.name === 'YOU ARE HERE' ? 'Gate 1 (YOU ARE HERE)' : lm.name }}
                              </option>
                            }
                          </optgroup>
                        }
                        <optgroup label="Storage Yards &amp; Finished Goods" class="bg-slate-900 text-amber-400 font-bold">
                          @for (lm of yardOptions(); track lm.name) {
                            <option [value]="lm.name" class="bg-slate-950 text-slate-100 font-medium">{{ lm.name }}</option>
                          }
                        </optgroup>
                        <optgroup label="Manufacturing &amp; Assembly Plants" class="bg-slate-900 text-blue-400 font-bold">
                          @for (lm of plantOptions(); track lm.name) {
                            <option [value]="lm.name" class="bg-slate-950 text-slate-100 font-medium">{{ lm.name }}</option>
                          }
                        </optgroup>
                        <optgroup label="Loading &amp; Receiving Docks" class="bg-slate-900 text-emerald-400 font-bold">
                          @for (lm of dockOptions(); track lm.name) {
                            <option [value]="lm.name" class="bg-slate-950 text-slate-100 font-medium">{{ lm.name }}</option>
                          }
                        </optgroup>
                        <optgroup label="Logistics Supply Centers" class="bg-slate-900 text-purple-400 font-bold">
                          @for (lm of logisticsOptions(); track lm.name) {
                            <option [value]="lm.name" class="bg-slate-950 text-slate-100 font-medium">{{ lm.name }}</option>
                          }
                        </optgroup>
                        <optgroup label="Maintenance &amp; Utilities" class="bg-slate-900 text-cyan-400 font-bold">
                          @for (lm of utilityOptions(); track lm.name) {
                            <option [value]="lm.name" class="bg-slate-950 text-slate-100 font-medium">{{ lm.name }}</option>
                          }
                        </optgroup>
                        @if (otherOptions().length > 0) {
                          <optgroup label="Other Facility Points" class="bg-slate-900 text-slate-400 font-bold">
                            @for (lm of otherOptions(); track lm.name) {
                              <option [value]="lm.name" class="bg-slate-950 text-slate-100 font-medium">{{ lm.name }}</option>
                            }
                          </optgroup>
                        }
                      </select>
                    </div>

                    <button
                      type="button"
                      (click)="removeStop($index)"
                      class="w-5 h-5 rounded hover:bg-rose-500/20 text-slate-400 hover:text-rose-400 flex items-center justify-center cursor-pointer transition-colors shrink-0"
                      title="Remove this stop"
                    >
                      <lucide-icon [img]="XIcon" [size]="12" />
                    </button>
                  </div>
                }

                @if (stopsArray.length > 0 && stopsArray.length < 5) {
                  <button
                    type="button"
                    (click)="handleAddStopClick()"
                    class="w-full py-1 text-[9px] font-bold text-amber-400/90 hover:text-amber-300 bg-amber-500/10 hover:bg-amber-500/20 border border-dashed border-amber-500/30 rounded-md flex items-center justify-center gap-1 transition-colors cursor-pointer"
                  >
                    <lucide-icon [img]="PlusIcon" [size]="10" />
                    <span>+ Add Another Stop (Next Leg)</span>
                  </button>
                }
              </div>
            </div>

            <!-- Final Destination Dropdown -->
            <div>
              <label class="text-[9px] uppercase font-semibold text-slate-400 mb-1 flex items-center justify-between">
                <span>Select Final Destination:</span>
                <span class="text-emerald-400 font-bold">All Facility Locations</span>
              </label>
              <select
                formControlName="destination"
                class="w-full bg-slate-900 border border-emerald-500/60 hover:border-emerald-400 rounded-lg px-2 py-1.5 text-xs text-amber-300 font-bold focus:outline-none focus:ring-1 focus:ring-emerald-400 cursor-pointer shadow-inner"
              >
                @if (checkpointOptions().length > 0) {
                  <optgroup label="Facility Access &amp; Gate" class="bg-slate-900 text-rose-400 font-bold">
                    @for (lm of checkpointOptions(); track lm.name) {
                      <option [value]="lm.name" class="bg-slate-950 text-slate-100 font-medium">
                        {{ lm.name === 'YOU ARE HERE' ? 'Gate 1 (YOU ARE HERE)' : lm.name }}
                      </option>
                    }
                  </optgroup>
                }
                <optgroup label="Storage Yards &amp; Finished Goods" class="bg-slate-900 text-amber-400 font-bold">
                  @for (lm of yardOptions(); track lm.name) {
                    <option [value]="lm.name" class="bg-slate-950 text-slate-100 font-medium">{{ lm.name }}</option>
                  }
                </optgroup>
                <optgroup label="Manufacturing &amp; Assembly Plants" class="bg-slate-900 text-blue-400 font-bold">
                  @for (lm of plantOptions(); track lm.name) {
                    <option [value]="lm.name" class="bg-slate-950 text-slate-100 font-medium">{{ lm.name }}</option>
                  }
                </optgroup>
                <optgroup label="Loading &amp; Receiving Docks" class="bg-slate-900 text-emerald-400 font-bold">
                  @for (lm of dockOptions(); track lm.name) {
                    <option [value]="lm.name" class="bg-slate-950 text-slate-100 font-medium">{{ lm.name }}</option>
                  }
                </optgroup>
                <optgroup label="Logistics Supply Centers" class="bg-slate-900 text-purple-400 font-bold">
                  @for (lm of logisticsOptions(); track lm.name) {
                    <option [value]="lm.name" class="bg-slate-950 text-slate-100 font-medium">{{ lm.name }}</option>
                  }
                </optgroup>
                <optgroup label="Maintenance &amp; Utilities" class="bg-slate-900 text-cyan-400 font-bold">
                  @for (lm of utilityOptions(); track lm.name) {
                    <option [value]="lm.name" class="bg-slate-950 text-slate-100 font-medium">{{ lm.name }}</option>
                  }
                </optgroup>
                @if (otherOptions().length > 0) {
                  <optgroup label="Other Facility Points" class="bg-slate-900 text-slate-400 font-bold">
                    @for (lm of otherOptions(); track lm.name) {
                      <option [value]="lm.name" class="bg-slate-950 text-slate-100 font-medium">{{ lm.name }}</option>
                    }
                  </optgroup>
                }
              </select>
            </div>

            <!-- Route Error -->
            @if (routeError()) {
              <div class="bg-rose-950/70 border border-rose-500/60 rounded-lg p-2 text-[10px] text-rose-300 flex items-start gap-1.5 leading-tight">
                <lucide-icon [img]="AlertTriangleIcon" [size]="12" class="text-rose-400 shrink-0 mt-0.5" />
                <div>
                  <span class="font-bold text-rose-200">No Truck Path: </span>
                  <span>{{ routeError() }} (Check one-way flow &amp; No-Truck Zones)</span>
                </div>
              </div>
            }

            <!-- Route Status & Toggle -->
            <div class="flex items-center justify-between pt-1 border-t border-emerald-500/20 text-[10px]">
              <div class="flex items-center gap-1 overflow-x-auto py-0.5 max-w-[205px] scrollbar-none text-[10px]">
                <span class="w-2 h-2 rounded-full bg-emerald-400 animate-pulse shrink-0"></span>
                <span class="text-slate-400 shrink-0">Path:</span>
                <span class="text-white font-bold shrink-0">
                  {{ currentOrigin() === 'YOU ARE HERE' ? 'Gate 1' : currentOrigin() }}
                </span>
                @for (stop of currentStops(); track $index) {
                  <span class="text-amber-400 font-bold shrink-0">-&gt;</span>
                  <span class="text-amber-300 font-bold shrink-0">
                    {{ stop === 'YOU ARE HERE' ? 'Gate 1' : stop }}
                  </span>
                }
                <span class="text-emerald-400 font-bold shrink-0">-&gt;</span>
                <span class="text-emerald-300 font-bold truncate">
                  {{ currentDestination() === 'YOU ARE HERE' ? 'Gate 1' : currentDestination() }}
                </span>
              </div>
              <button
                type="button"
                (click)="toggleShowRoute.emit()"
                [class]="'px-2 py-0.5 rounded text-[10px] font-bold transition-all cursor-pointer ' + (showGreenRoute() ? 'bg-emerald-500 text-slate-950 shadow hover:bg-emerald-400' : 'bg-slate-800 text-slate-400 hover:text-white')"
              >
                {{ showGreenRoute() ? 'Hide Green' : 'Show Green' }}
              </button>
            </div>
            }
          </div>
        </div>
      }
    </div>
  `
})
export class SensorTestPanelComponent {
  private readonly fb = inject(FormBuilder);
  private readonly destroyRef = inject(DestroyRef);
  private readonly hostEl = inject(ElementRef<HTMLElement>);

  readonly landmarks = input<FacilityLandmark[]>([]);
  readonly liveStatus = input.required<LiveTrackingStatus>();
  readonly vehicleList = input<VehiclePosition[]>([]);
  readonly vehicleCatalog = input<VehicleCatalogEntry[]>([]);
  readonly selectedVehicleId = input<string | null>(null);
  readonly isSyncing = input<boolean>(false);
  readonly isConnected = input<boolean>(false);
  readonly isLoadingVehiclePath = input<boolean>(false);
  readonly rawCount = input<number>(0);
  readonly correctedCount = input<number>(0);
  readonly totalDbObservations = input<number>(0);
  readonly fetchLogCount = input<number>(0);
  readonly logsDrawerOpen = input<boolean>(false);
  readonly latestVehicle = input<VehiclePosition | null>(null);
  readonly showRaw = input<boolean>(true);
  readonly showCorrected = input<boolean>(true);
  readonly showGreenRoute = input<boolean>(true);
  readonly routeError = input<string | undefined>(undefined);

  readonly routeSelectionChanged = output<{ origin: string; destination: string; stops: string[] }>();
  readonly selectVehicle = output<string | null>();
  readonly focusVehicle = output<void>();
  readonly reloadVehicle = output<void>();
  readonly toggleLogsDrawer = output<void>();
  readonly startLive = output<number>();
  readonly stopLive = output<void>();
  readonly syncNow = output<void>();
  readonly resetLive = output<void>();
  readonly setPollInterval = output<number>();
  readonly toggleRaw = output<void>();
  readonly toggleCorrected = output<void>();
  readonly clearPaths = output<void>();
  readonly toggleShowRoute = output<void>();

  readonly isExpanded = signal(true);
  readonly routeSectionOpen = signal(false);
  readonly stopsOpen = signal(true);
  readonly vehicleDropdownOpen = signal(false);
  readonly vehicleSearchQuery = signal('');
  readonly highlightedVehicleIdx = signal(0);
  readonly pollIntervalOptions = [2, 3, 5, 10];

  readonly routeForm = this.fb.group({
    origin: this.fb.nonNullable.control('YOU ARE HERE'),
    stops: this.fb.array<FormControl<string>>([]),
    destination: this.fb.nonNullable.control('PT YD')
  });

  readonly currentOrigin = signal('YOU ARE HERE');
  readonly currentDestination = signal('PT YD');
  readonly currentStops = signal<string[]>([]);
  readonly statusBadgeClass = computed(() => {
    const state = this.liveStatus().state;
    if (state === 'CONNECTED') return 'text-emerald-300 bg-emerald-950/70 border-emerald-700/60';
    if (state === 'POLLING' || state === 'STOPPED') return 'text-amber-300 bg-amber-950/70 border-amber-700/60';
    return 'text-rose-300 bg-rose-950/70 border-rose-700/60';
  });

  readonly vehicleOptions = computed<VehicleCatalogEntry[]>(() => {
    const map = new Map<string, VehicleCatalogEntry>();
    for (const c of this.vehicleCatalog()) {
      map.set(c.vehicleId, c);
    }
    for (const v of this.vehicleList()) {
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

  readonly filteredVehicleOptions = computed<VehicleCatalogEntry[]>(() => {
    const q = this.vehicleSearchQuery().trim().toLowerCase();
    const list = this.vehicleOptions();
    if (!q) return list;
    return list.filter(item =>
      item.vehicleId.toLowerCase().includes(q) ||
      (item.roadId ?? '').toLowerCase().includes(q) ||
      (item.roadName ?? '').toLowerCase().includes(q)
    );
  });

  readonly activeVehicleId = computed(() =>
    this.selectedVehicleId() ?? this.latestVehicle()?.vehicleId ?? null
  );

  readonly activeCatalogItem = computed(() => {
    const id = this.activeVehicleId();
    return id ? (this.vehicleOptions().find(v => v.vehicleId === id) ?? null) : null;
  });

  readonly selectableLandmarks = computed(() =>
    this.landmarks().filter(lm => lm.type !== 'no_truck_zone')
  );
  readonly checkpointOptions = computed(() =>
    this.selectableLandmarks().filter(l => l.type === 'checkpoint' || l.name === 'YOU ARE HERE')
  );
  readonly yardOptions = computed(() => this.selectableLandmarks().filter(l => YARD_NAMES.has(l.name)));
  readonly plantOptions = computed(() => this.selectableLandmarks().filter(l => PLANT_NAMES.has(l.name)));
  readonly dockOptions = computed(() => this.selectableLandmarks().filter(l => DOCK_NAMES.has(l.name)));
  readonly logisticsOptions = computed(() => this.selectableLandmarks().filter(l => LOGISTICS_NAMES.has(l.name)));
  readonly utilityOptions = computed(() => this.selectableLandmarks().filter(l => UTILITY_NAMES.has(l.name)));
  readonly otherOptions = computed(() =>
    this.selectableLandmarks().filter(
      l =>
        !YARD_NAMES.has(l.name) &&
        !PLANT_NAMES.has(l.name) &&
        !DOCK_NAMES.has(l.name) &&
        !LOGISTICS_NAMES.has(l.name) &&
        !UTILITY_NAMES.has(l.name) &&
        l.type !== 'checkpoint' &&
        l.name !== 'YOU ARE HERE'
    )
  );

  protected readonly RadioIcon = Radio;
  protected readonly PlayIcon = Play;
  protected readonly SquareIcon = Square;
  protected readonly RefreshCwIcon = RefreshCw;
  protected readonly RotateCcwIcon = RotateCcw;
  protected readonly ClockIcon = Clock;
  protected readonly EyeIcon = Eye;
  protected readonly EyeOffIcon = EyeOff;
  protected readonly Trash2Icon = Trash2;
  protected readonly ChevronDownIcon = ChevronDown;
  protected readonly ChevronUpIcon = ChevronUp;
  protected readonly NavigationIcon = Navigation;
  protected readonly PlusIcon = Plus;
  protected readonly XIcon = X;
  protected readonly SlidersHorizontalIcon = SlidersHorizontal;
  protected readonly ShieldCheckIcon = ShieldCheck;
  protected readonly AlertTriangleIcon = AlertTriangle;
  protected readonly TruckIcon = Truck;
  protected readonly CrosshairIcon = Crosshair;
  protected readonly DatabaseIcon = Database;
  protected readonly SearchIcon = Search;
  protected readonly CheckIcon = Check;

  constructor() {
    this.routeForm.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(val => {
        const origin = val.origin || 'YOU ARE HERE';
        const destination = val.destination || 'PT YD';
        const stops = (val.stops ?? []).filter((s): s is string => typeof s === 'string');
        this.currentOrigin.set(origin);
        this.currentDestination.set(destination);
        this.currentStops.set(stops);
        this.routeSelectionChanged.emit({ origin, destination, stops });
      });
  }

  get stopsArray(): FormArray<FormControl<string>> {
    return this.routeForm.controls.stops;
  }

  @HostListener('document:click', ['$event'])
  onDocumentClick(event: MouseEvent): void {
    if (this.vehicleDropdownOpen() && !this.hostEl.nativeElement.contains(event.target as Node)) {
      this.vehicleDropdownOpen.set(false);
    }
  }

  toggleVehicleDropdown(): void {
    const next = !this.vehicleDropdownOpen();
    this.vehicleDropdownOpen.set(next);
    if (next) {
      this.vehicleSearchQuery.set('');
      const idx = this.filteredVehicleOptions().findIndex(v => v.vehicleId === this.activeVehicleId());
      this.highlightedVehicleIdx.set(idx >= 0 ? idx : 0);
    }
  }

  chooseVehicle(vehicleId: string): void {
    this.vehicleDropdownOpen.set(false);
    this.vehicleSearchQuery.set('');
    this.selectVehicle.emit(vehicleId);
  }

  onVehicleSearchInput(event: Event): void {
    const val = (event.target as HTMLInputElement).value;
    this.vehicleSearchQuery.set(val);
    this.highlightedVehicleIdx.set(0);
  }

  onVehicleTriggerKeydown(event: KeyboardEvent): void {
    if (event.key === 'Escape' && this.vehicleDropdownOpen()) {
      event.preventDefault();
      this.vehicleDropdownOpen.set(false);
      return;
    }
    if ((event.key === 'ArrowDown' || event.key === 'ArrowUp') && !this.vehicleDropdownOpen()) {
      event.preventDefault();
      this.toggleVehicleDropdown();
      return;
    }
    if (this.vehicleDropdownOpen()) {
      this.onVehicleListKeydown(event);
    }
  }

  onVehicleListKeydown(event: KeyboardEvent): void {
    const opts = this.filteredVehicleOptions();
    if (event.key === 'Escape') {
      event.preventDefault();
      this.vehicleDropdownOpen.set(false);
      return;
    }
    if (opts.length === 0) return;

    if (event.key === 'ArrowDown') {
      event.preventDefault();
      this.highlightedVehicleIdx.set((this.highlightedVehicleIdx() + 1) % opts.length);
    } else if (event.key === 'ArrowUp') {
      event.preventDefault();
      this.highlightedVehicleIdx.set((this.highlightedVehicleIdx() - 1 + opts.length) % opts.length);
    } else if (event.key === 'Enter') {
      event.preventDefault();
      const target = opts[this.highlightedVehicleIdx()];
      if (target) {
        this.chooseVehicle(target.vehicleId);
      }
    } else if (event.key === 'Home') {
      event.preventDefault();
      this.highlightedVehicleIdx.set(0);
    } else if (event.key === 'End') {
      event.preventDefault();
      this.highlightedVehicleIdx.set(opts.length - 1);
    }
  }

  handleAddStopClick(): void {
    this.stopsOpen.set(true);
    const candidates = ['TOOLS', 'BHL', 'AMT', 'PT DOCK', 'SFO DOCK', 'SCRAP YD', 'HEX FG'];
    const currentStops = this.stopsArray.getRawValue();
    const pick =
      candidates.find(
        c => c !== this.currentDestination() && c !== this.currentOrigin() && !currentStops.includes(c)
      ) ?? 'TOOLS';
    this.stopsArray.push(this.fb.nonNullable.control(pick));
  }

  removeStop(index: number): void {
    this.stopsArray.removeAt(index);
  }

  resetRouteForm(): void {
    this.stopsArray.clear({ emitEvent: false });
    this.routeForm.patchValue({ origin: 'YOU ARE HERE', destination: 'PT YD' });
  }
}
