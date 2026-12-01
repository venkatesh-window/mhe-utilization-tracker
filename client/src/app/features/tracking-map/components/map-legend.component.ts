import { Component, signal } from '@angular/core';
import { LucideAngularModule, ChevronDown, ChevronUp } from 'lucide-angular';

@Component({
  selector: 'app-map-legend',
  standalone: true,
  imports: [LucideAngularModule],
  template: `
    <div
      class="absolute bottom-6 right-6 z-[1000] bg-slate-900/95 backdrop-blur-md border border-slate-700/80 rounded-xl p-3 text-xs font-mono text-slate-200 shadow-2xl pointer-events-auto min-w-[260px] max-w-[320px]"
    >
      <div
        class="font-bold text-amber-400 uppercase tracking-wider text-[10px] pb-1.5 flex items-center justify-between cursor-pointer border-b border-slate-700/70"
        (click)="collapsed.set(!collapsed())"
      >
        <div class="flex items-center gap-1.5">
          <span>Map Legend &amp; Route Direction</span>
        </div>
        <div class="flex items-center gap-1 text-slate-400">
          <span class="text-[9px] font-normal">Directed Graph</span>
          <lucide-icon [img]="collapsed() ? ChevronUpIcon : ChevronDownIcon" [size]="12" />
        </div>
      </div>

      @if (!collapsed()) {
        <div class="space-y-2 mt-2">
          <!-- Directed One-Way Route -->
          <div class="flex items-center gap-2">
            <div class="w-5 h-5 flex items-center justify-center bg-slate-800 rounded border border-slate-700">
              <svg width="12" height="12" viewBox="0 0 24 24" fill="#fbbf24" stroke="#0f172a" stroke-width="2">
                <polygon points="12 2 20 21 12 17 4 21 12 2" />
              </svg>
            </div>
            <div>
              <div class="text-amber-400 font-bold text-[11px]">Directed Road Flow</div>
              <div class="text-[9px] text-slate-400">One-way vehicle transit only</div>
            </div>
          </div>

          <!-- No Truck Zone -->
          <div class="flex items-center gap-2">
            <div class="w-5 h-5 flex items-center justify-center bg-red-950/80 rounded border border-red-700">
              <span class="w-3.5 h-1 bg-red-500 rounded-sm inline-block shadow-[0_0_6px_rgba(239,68,68,0.8)]"></span>
            </div>
            <div>
              <div class="text-red-400 font-bold text-[11px]">No Truck Zone</div>
              <div class="text-[9px] text-slate-400">Trucks strictly prohibited</div>
            </div>
          </div>

          <!-- Named Facility Buildings / Docks -->
          <div class="flex items-center gap-2">
            <span class="bg-amber-400 text-slate-950 font-black px-1.5 py-0.5 rounded text-[9px] border border-black shadow-sm">
              BLOCK
            </span>
            <span class="text-slate-300 text-[11px]">Named Blocks, Docks &amp; Yards</span>
          </div>

          <!-- Shortest Path (Green) -->
          <div class="flex items-center gap-2">
            <div class="flex items-center">
              <span class="w-5 h-1.5 bg-emerald-500 rounded-sm inline-block shadow-[0_0_8px_rgba(16,185,129,0.8)]"></span>
              <span class="w-2 h-2 rounded-full bg-emerald-300 -ml-1 border border-slate-900"></span>
            </div>
            <div>
              <span class="text-emerald-400 font-bold text-[11px]">Shortest Route (Green)</span>
              <div class="text-[9px] text-slate-400">A* &amp; Dijkstra Validated</div>
            </div>
          </div>

          <!-- Selected Source (Origin Pin with 'U') -->
          <div class="flex items-center gap-2">
            <span class="flex items-center justify-center w-5 h-5 bg-rose-600 text-white font-black rounded-full text-[10px] border border-white shadow-sm">
              U
            </span>
            <div>
              <span class="text-rose-300 font-bold text-[11px]">Selected Source (Origin)</span>
              <div class="text-[9px] text-slate-400">Any plant location ("U" pin)</div>
            </div>
          </div>

          <!-- Intermediate Stops -->
          <div class="flex items-center gap-2">
            <span class="flex items-center justify-center w-5 h-5 bg-amber-500 text-slate-950 font-black rounded text-[10px] border border-white shadow-sm">
              1
            </span>
            <div>
              <span class="text-amber-400 font-bold text-[11px]">Intermediate Stops</span>
              <div class="text-[9px] text-slate-400">Waypoints along shortest path</div>
            </div>
          </div>

          <!-- Dual Path Comparison -->
          <div class="pt-1.5 border-t border-slate-800/80 space-y-1">
            <div class="flex items-center gap-2">
              <span class="w-4 h-1 bg-rose-500 rounded-sm inline-block shadow-[0_0_6px_rgba(244,63,94,0.6)]"></span>
              <span class="text-rose-400 text-[10px]">🔴 Noisy Raw GPS Sensor</span>
            </div>
            <div class="flex items-center gap-2">
              <span class="w-4 h-1.5 bg-blue-500 rounded-sm inline-block shadow-[0_0_8px_rgba(59,130,246,0.8)]"></span>
              <span class="text-blue-400 text-[10px]">🔵 Road Snapped Trajectory</span>
            </div>
          </div>

          <!-- Interactive hint -->
          <div class="pt-1 text-[9px] text-amber-300/80 border-t border-slate-800/60 flex items-center gap-1.5">
            <span>👆 Click any block/road to view GPS coords</span>
          </div>
        </div>
      }
    </div>
  `
})
export class MapLegendComponent {
  readonly collapsed = signal(false);
  protected readonly ChevronDownIcon = ChevronDown;
  protected readonly ChevronUpIcon = ChevronUp;
}
