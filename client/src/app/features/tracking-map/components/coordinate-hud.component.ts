import { Component, input, output, signal } from '@angular/core';
import { LucideAngularModule, Crosshair, Copy, Check, X } from 'lucide-angular';
import { TouchedPoint } from '../../../core/models/tracking.models';

@Component({
  selector: 'app-coordinate-hud',
  standalone: true,
  imports: [LucideAngularModule],
  template: `
    @if (touchedPoint(); as pt) {
      <div
        class="absolute top-4 left-1/2 -translate-x-1/2 z-[1000] bg-slate-900/95 backdrop-blur-md border border-sky-500/50 rounded-full px-4 py-2 shadow-[0_4px_24px_rgba(14,165,233,0.3)] flex items-center gap-3 font-mono text-xs text-slate-100"
      >
        <div class="flex items-center gap-2 pr-2 border-r border-slate-700/80">
          <span class="relative flex h-2 w-2">
            <span class="animate-ping absolute inline-flex h-full w-full rounded-full bg-sky-400 opacity-75"></span>
            <span class="relative inline-flex rounded-full h-2 w-2 bg-sky-500"></span>
          </span>
          <lucide-icon [img]="CrosshairIcon" [size]="13" class="text-sky-400" />
          <span class="text-[11px] font-bold text-sky-400 tracking-wider uppercase">
            POINT COORDINATES
          </span>
        </div>

        <div class="flex items-center gap-2.5 text-xs">
          <span class="text-slate-400">LAT:</span>
          <strong class="text-white font-bold">{{ pt.lat.toFixed(6) }}</strong>
          <span class="text-slate-600">|</span>
          <span class="text-slate-400">LON:</span>
          <strong class="text-white font-bold">{{ pt.lng.toFixed(6) }}</strong>
        </div>

        <div class="flex items-center gap-1.5 pl-2 border-l border-slate-700/80">
          <button
            type="button"
            (click)="handleCopy(pt)"
            class="flex items-center gap-1.5 bg-slate-800 hover:bg-slate-700 text-slate-200 px-2.5 py-1 rounded-md text-[11px] font-medium transition-colors cursor-pointer"
            title="Copy coordinates to clipboard"
          >
            @if (copied()) {
              <lucide-icon [img]="CheckIcon" [size]="12" class="text-emerald-400" />
              <span>Copied!</span>
            } @else {
              <lucide-icon [img]="CopyIcon" [size]="12" />
              <span>Copy</span>
            }
          </button>

          <button
            type="button"
            (click)="clearTouched.emit()"
            class="text-slate-400 hover:text-white p-1 rounded-md hover:bg-slate-800 cursor-pointer transition-colors"
            title="Dismiss touched point"
          >
            <lucide-icon [img]="XIcon" [size]="14" />
          </button>
        </div>
      </div>
    }
  `
})
export class CoordinateHudComponent {
  readonly touchedPoint = input<TouchedPoint | null>(null);
  readonly clearTouched = output<void>();

  readonly copied = signal(false);

  protected readonly CrosshairIcon = Crosshair;
  protected readonly CopyIcon = Copy;
  protected readonly CheckIcon = Check;
  protected readonly XIcon = X;

  handleCopy(pt: TouchedPoint): void {
    const text = `${pt.lat.toFixed(6)}, ${pt.lng.toFixed(6)}`;
    void navigator.clipboard.writeText(text);
    this.copied.set(true);
    setTimeout(() => this.copied.set(false), 2000);
  }
}
