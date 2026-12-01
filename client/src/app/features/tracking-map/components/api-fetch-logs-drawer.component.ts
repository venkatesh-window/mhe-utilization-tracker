import { Component, HostListener, computed, input, output, signal } from '@angular/core';
import {
  LucideAngularModule,
  Database,
  RefreshCw,
  X,
  ChevronDown,
  ChevronRight,
  CheckCircle2,
  AlertCircle,
  MapPin
} from 'lucide-angular';
import {
  GpsApiFetchLog,
  RawGpsPoint,
  TrajectoryPoint
} from '../../../core/models/tracking.models';

@Component({
  selector: 'app-api-fetch-logs-drawer',
  standalone: true,
  imports: [LucideAngularModule],
  template: `
    @if (open()) {
      <aside
        role="dialog"
        aria-label="Database GPS Fetch Logs and Coordinate Comparison"
        class="absolute bottom-6 left-4 z-[1050] w-[540px] max-w-[calc(100vw-32px)] max-h-[62vh] bg-slate-900/95 backdrop-blur-md border border-slate-700 rounded-2xl shadow-2xl flex flex-col font-mono text-xs text-slate-200 overflow-hidden pointer-events-auto"
      >
        <!-- Header -->
        <div class="px-4 py-2.5 bg-slate-850 border-b border-slate-750 flex items-center justify-between gap-3">
          <div class="flex items-center gap-2 min-w-0">
            <lucide-icon [img]="DatabaseIcon" [size]="14" class="text-amber-400 shrink-0" />
            <span class="font-bold text-slate-100 truncate">Database GPS Logs</span>
            <span
              [class]="'text-[10px] px-2 py-0.5 rounded font-semibold border shrink-0 ' + (databaseMode() === 'mongodb' ? 'text-emerald-300 bg-emerald-950/60 border-emerald-700/60' : 'text-amber-300 bg-amber-950/60 border-amber-700/60')"
            >
              {{ databaseMode() === 'mongodb' ? 'MongoDB' : (databaseMode() || 'DB Connected') }}
            </span>
          </div>

          <div class="flex items-center gap-1.5 shrink-0">
            <button
              type="button"
              (click)="refreshLogs.emit()"
              [disabled]="isLoading()"
              class="flex items-center gap-1 px-2 py-1 rounded-lg bg-slate-800 hover:bg-slate-700 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-amber-400 disabled:opacity-50 text-slate-200 text-[11px] font-semibold cursor-pointer transition-colors"
              title="Reload logs from database"
            >
              <lucide-icon [img]="RefreshCwIcon" [size]="12" [class.animate-spin]="isLoading()" />
              <span>Refresh</span>
            </button>
            <button
              type="button"
              (click)="closeDrawer.emit()"
              class="p-1 rounded-lg text-slate-400 hover:text-white hover:bg-slate-800 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-amber-400 cursor-pointer transition-colors"
              aria-label="Close database logs drawer"
            >
              <lucide-icon [img]="XIcon" [size]="15" />
            </button>
          </div>
        </div>

        <!-- Tabs -->
        <div class="px-3 pt-2 bg-slate-900 border-b border-slate-800 flex items-center gap-2" role="tablist">
          <button
            type="button"
            role="tab"
            [attr.aria-selected]="activeTab() === 'fetches'"
            (click)="activeTab.set('fetches')"
            [class]="'px-3 py-1.5 rounded-t-lg text-[11px] font-bold border-b-2 transition-colors cursor-pointer ' + (activeTab() === 'fetches' ? 'text-amber-300 border-amber-400 bg-slate-950/70' : 'text-slate-400 border-transparent hover:text-slate-200')"
          >
            API Fetch History ({{ filteredFetchLogs().length }})
          </button>
          <button
            type="button"
            role="tab"
            [attr.aria-selected]="activeTab() === 'coordinates'"
            (click)="activeTab.set('coordinates')"
            [class]="'px-3 py-1.5 rounded-t-lg text-[11px] font-bold border-b-2 transition-colors cursor-pointer ' + (activeTab() === 'coordinates' ? 'text-amber-300 border-amber-400 bg-slate-950/70' : 'text-slate-400 border-transparent hover:text-slate-200')"
          >
            Noisy vs Corrected ({{ selectedVehicleId() || 'None' }})
          </button>
        </div>

        <!-- Body -->
        <div class="flex-1 overflow-y-auto p-3 space-y-2 bg-slate-950/60">
          @if (activeTab() === 'fetches') {
            @if (filteredFetchLogs().length === 0) {
              <div class="text-center py-8 text-slate-400 text-[11px]">
                No API fetch records logged in the database yet. Start live polling or click Sync to record fetches.
              </div>
            } @else {
              @for (log of filteredFetchLogs(); track log.fetchId) {
                <div class="bg-slate-900/90 border border-slate-800 rounded-xl overflow-hidden">
                  <button
                    type="button"
                    (click)="toggleExpanded(log.fetchId)"
                    [attr.aria-expanded]="expandedFetchId() === log.fetchId"
                    class="w-full px-3 py-2 flex items-center justify-between gap-2 text-left hover:bg-slate-850 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-amber-400 cursor-pointer transition-colors"
                  >
                    <div class="flex items-center gap-2 min-w-0">
                      <lucide-icon
                        [img]="expandedFetchId() === log.fetchId ? ChevronDownIcon : ChevronRightIcon"
                        [size]="13"
                        class="text-slate-400 shrink-0"
                      />
                      @if (log.success) {
                        <lucide-icon [img]="CheckCircle2Icon" [size]="13" class="text-emerald-400 shrink-0" />
                      } @else {
                        <lucide-icon [img]="AlertCircleIcon" [size]="13" class="text-rose-400 shrink-0" />
                      }
                      <span class="text-slate-100 font-semibold truncate">
                        {{ formatTime(log.fetchedAt) }}
                      </span>
                      <span class="text-[10px] px-1.5 py-0.5 rounded bg-slate-800 text-slate-300 border border-slate-700 shrink-0">
                        {{ log.source }}
                      </span>
                    </div>

                    <div class="flex items-center gap-2 text-[10px] shrink-0">
                      <span class="text-sky-300 font-bold">{{ log.fetchedCount }} fetched</span>
                      <span class="text-emerald-400 font-bold">{{ log.ingestedCount }} new</span>
                      @if (log.skippedDuplicateCount > 0) {
                        <span class="text-slate-400">{{ log.skippedDuplicateCount }} dup</span>
                      }
                      @if (log.invalidCount > 0) {
                        <span class="text-rose-400">{{ log.invalidCount }} inv</span>
                      }
                    </div>
                  </button>

                  @if (expandedFetchId() === log.fetchId) {
                    <div class="px-3 pb-2.5 pt-1 border-t border-slate-800/80 bg-slate-950/60 space-y-1.5 text-[10px]">
                      <div class="flex flex-wrap items-center justify-between gap-2 text-slate-400">
                        <span>Fetch ID: <strong class="text-slate-200">{{ log.fetchId }}</strong></span>
                        <span>Host: <strong class="text-slate-200">{{ log.targetHost || 'n/a' }}</strong></span>
                        @if (log.httpStatusCode) {
                          <span>HTTP: <strong class="text-slate-200">{{ log.httpStatusCode }}</strong></span>
                        }
                      </div>

                      @if (log.error) {
                        <div class="text-rose-300 bg-rose-950/40 border border-rose-800/60 rounded-lg px-2 py-1">
                          {{ log.error }}
                        </div>
                      }

                      @if (log.items.length > 0) {
                        <div class="space-y-1 max-h-40 overflow-y-auto">
                          @for (item of log.items; track $index) {
                            <div class="flex items-center justify-between gap-2 bg-slate-900/90 border border-slate-800 rounded-lg px-2 py-1">
                              <div class="flex items-center gap-1.5 min-w-0">
                                <lucide-icon [img]="MapPinIcon" [size]="11" class="text-rose-400 shrink-0" />
                                <span class="text-amber-300 font-bold truncate">{{ item.vehicleId }}</span>
                              </div>
                              <span class="text-slate-200 tabular-nums">
                                {{ item.latitude.toFixed(6) }}, {{ item.longitude.toFixed(6) }}
                              </span>
                              <span
                                [class]="'px-1.5 py-0.5 rounded text-[9px] font-bold uppercase shrink-0 ' + (item.status === 'ingested' ? 'bg-emerald-950/70 text-emerald-300' : 'bg-slate-800 text-slate-400')"
                              >
                                {{ item.status }}
                              </span>
                            </div>
                          }
                        </div>
                      } @else {
                        <div class="text-slate-500 italic">No valid GPS coordinates in this response.</div>
                      }
                    </div>
                  }
                </div>
              }
            }
          } @else {
            @if (!selectedVehicleId()) {
              <div class="text-center py-8 text-slate-400 text-[11px]">
                Choose a Vehicle ID in the console to compare its logged Red noisy coordinates against its Blue corrected path.
              </div>
            } @else if (comparisonRows().length === 0) {
              <div class="text-center py-8 text-slate-400 text-[11px]">
                No logged trajectory points found yet for vehicle {{ selectedVehicleId() }}.
              </div>
            } @else {
              <div class="flex items-center justify-between text-[10px] text-slate-400 px-1 pb-1">
                <span>
                  <strong class="text-rose-400">Red (Raw):</strong> {{ rawPoints().length }} pts
                </span>
                <span>
                  <strong class="text-blue-400">Blue (Corrected):</strong> {{ correctedPoints().length }} steps
                </span>
              </div>
              <div class="space-y-1">
                @for (row of comparisonRows(); track $index) {
                  <div class="bg-slate-900/90 border border-slate-800 rounded-lg px-2.5 py-1.5 text-[10px] space-y-1">
                    <div class="flex items-center justify-between text-slate-400">
                      <span>#{{ row.index }} &middot; {{ formatTime(row.timestamp) }}</span>
                      <span class="text-slate-200 font-semibold">
                        {{ row.roadId || 'OFF-ROAD' }} ({{ row.status }})
                      </span>
                    </div>
                    <div class="grid grid-cols-2 gap-2 tabular-nums">
                      <div class="text-rose-300 truncate">
                        Raw: {{ row.rawText }}
                      </div>
                      <div class="text-blue-300 truncate">
                        Snapped: {{ row.correctedText }}
                      </div>
                    </div>
                  </div>
                }
              </div>
            }
          }
        </div>
      </aside>
    }
  `
})
export class ApiFetchLogsDrawerComponent {
  readonly open = input<boolean>(false);
  readonly databaseMode = input<string>('');
  readonly selectedVehicleId = input<string | null>(null);
  readonly fetchLogs = input<GpsApiFetchLog[]>([]);
  readonly rawPoints = input<RawGpsPoint[]>([]);
  readonly correctedPoints = input<TrajectoryPoint[]>([]);
  readonly isLoading = input<boolean>(false);

  readonly closeDrawer = output<void>();
  readonly refreshLogs = output<void>();

  readonly activeTab = signal<'fetches' | 'coordinates'>('fetches');
  readonly expandedFetchId = signal<string | null>(null);

  protected readonly DatabaseIcon = Database;
  protected readonly RefreshCwIcon = RefreshCw;
  protected readonly XIcon = X;
  protected readonly ChevronDownIcon = ChevronDown;
  protected readonly ChevronRightIcon = ChevronRight;
  protected readonly CheckCircle2Icon = CheckCircle2;
  protected readonly AlertCircleIcon = AlertCircle;
  protected readonly MapPinIcon = MapPin;

  readonly filteredFetchLogs = computed(() => {
    const logs = this.fetchLogs();
    const vid = this.selectedVehicleId();
    if (!vid) return logs;
    const matching = logs.filter(l => l.vehicleIds.includes(vid));
    return matching.length > 0 ? matching : logs;
  });

  readonly comparisonRows = computed(() => {
    const corr = this.correctedPoints();
    const raw = this.rawPoints();

    if (corr.length > 0) {
      return corr
        .slice(-50)
        .reverse()
        .map((pt, idx) => ({
          index: corr.length - idx,
          timestamp: pt.timestamp,
          roadId: pt.roadId || null,
          status: pt.trackingStatus,
          rawText: typeof pt.rawLatitude === 'number' && typeof pt.rawLongitude === 'number'
            ? `${pt.rawLatitude.toFixed(6)}, ${pt.rawLongitude.toFixed(6)}`
            : 'n/a',
          correctedText: `${pt.latitude.toFixed(6)}, ${pt.longitude.toFixed(6)}`
        }));
    }

    return raw
      .slice(-50)
      .reverse()
      .map((pt, idx) => ({
        index: raw.length - idx,
        timestamp: pt.timestamp,
        roadId: null,
        status: pt.source || 'raw',
        rawText: `${pt.latitude.toFixed(6)}, ${pt.longitude.toFixed(6)}`,
        correctedText: 'pending'
      }));
  });

  @HostListener('document:keydown.escape')
  onEscapeKey(): void {
    if (this.open()) {
      this.closeDrawer.emit();
    }
  }

  toggleExpanded(fetchId: string): void {
    this.expandedFetchId.set(this.expandedFetchId() === fetchId ? null : fetchId);
  }

  formatTime(iso: string): string {
    if (!iso) return 'n/a';
    const d = new Date(iso);
    return Number.isNaN(d.getTime()) ? iso : d.toLocaleTimeString();
  }
}
