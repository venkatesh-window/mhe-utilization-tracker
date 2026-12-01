import L from 'leaflet';
import {
  FacilityGate,
  FacilityLandmark,
  LatLngTuple,
  RawGpsPoint,
  Road,
  RouteResult,
  TouchedPoint,
  TrajectoryPoint,
  VehiclePosition
} from '../../core/models/tracking.models';
import {
  calculateBearing,
  haversineDistance,
  isNoTruckZoneSegment
} from '../../core/services/route-planner.service';

export function escapeHtml(value: string): string {
  return value
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');
}

interface NoTruckZoneDef {
  id: string;
  roadId: string;
  name: string;
  coordinates: LatLngTuple[];
  labels: Array<{ id: string; position: LatLngTuple }>;
}

const NO_TRUCK_ZONES: NoTruckZoneDef[] = [
  {
    id: 'ntz_east',
    roadId: 'R02',
    name: 'East Internal No Truck Zone',
    coordinates: [
      [13.098865, 79.906552],
      [13.098269, 79.906561],
      [13.097788, 79.906540],
      [13.097181, 79.906583],
      [13.096784, 79.906626],
      [13.096386, 79.906626],
      [13.096195, 79.906595]
    ],
    labels: [
      { id: 'ntz_east_l1', position: [13.09805, 79.90655] },
      { id: 'ntz_east_l2', position: [13.09685, 79.90660] }
    ]
  },
  {
    id: 'ntz_west',
    roadId: 'R04',
    name: 'West Internal No Truck Zone',
    coordinates: [
      [13.096438, 79.902540],
      [13.096700, 79.902531],
      [13.097035, 79.902531],
      [13.097422, 79.902520],
      [13.097746, 79.902520],
      [13.098039, 79.902477],
      [13.098363, 79.902509],
      [13.098654, 79.902465]
    ],
    labels: [
      { id: 'ntz_west_l1', position: [13.09715, 79.90253] },
      { id: 'ntz_west_l2', position: [13.09815, 79.90249] }
    ]
  }
];

function createDirectionArrowIcon(bearing: number, isSelected: boolean): L.DivIcon {
  const size = isSelected ? 22 : 18;
  const color = isSelected ? '#ffffff' : '#fbbf24';
  const strokeColor = '#0f172a';

  return L.divIcon({
    className: 'road-direction-arrow-icon',
    html: `
      <div style="transform: rotate(${bearing}deg); width: ${size}px; height: ${size}px; display: flex; align-items: center; justify-content: center; pointer-events: none;">
        <svg width="${size}" height="${size}" viewBox="0 0 24 24" fill="${color}" stroke="${strokeColor}" stroke-width="2.5" stroke-linejoin="round" style="filter: drop-shadow(0 2px 4px rgba(0,0,0,0.8));">
          <polygon points="12 2 20 21 12 17 4 21 12 2" />
        </svg>
      </div>
    `,
    iconSize: [size, size],
    iconAnchor: [size / 2, size / 2]
  });
}

function createNoTruckZoneTextIcon(label = 'NO TRUCK ZONE'): L.DivIcon {
  return L.divIcon({
    className: 'no-truck-zone-text-icon',
    html: `
      <div class="flex items-center justify-center pointer-events-none select-none">
        <div class="px-2 py-0.5 bg-red-600/95 hover:bg-red-500 text-white font-mono font-black text-[10px] tracking-widest rounded border border-white shadow-[0_2px_8px_rgba(0,0,0,0.85)] whitespace-nowrap">
          ${escapeHtml(label)}
        </div>
      </div>
    `,
    iconSize: [116, 24],
    iconAnchor: [58, 12]
  });
}

export function renderRoadLayer(
  layerGroup: L.LayerGroup,
  roads: Road[],
  selectedRoad: Road | null,
  showArrows: boolean,
  onSelectRoad: (road: Road) => void
): void {
  layerGroup.clearLayers();
  if (!roads || roads.length === 0) return;

  const selectedId = selectedRoad?.roadId || selectedRoad?.id;

  for (const road of roads) {
    const roadId = road.roadId || road.id || '';
    const roadName = road.roadName || road.name || '';
    const isSelected = selectedId === roadId;
    const isOneway = (road.directionality || 'oneway') === 'oneway';

    // Outer casing
    L.polyline(road.points, {
      color: isSelected ? '#ffcd00' : '#0b0f19',
      weight: isSelected ? 11 : 8,
      opacity: 0.95,
      lineCap: 'round',
      lineJoin: 'round'
    }).addTo(layerGroup);

    // Road surface
    const surface = L.polyline(road.points, {
      color: isSelected ? '#fef08a' : isOneway ? '#334155' : '#475569',
      weight: isSelected ? 6 : 4.5,
      opacity: 0.95,
      dashArray: isOneway ? '12 6' : undefined,
      lineCap: 'round',
      lineJoin: 'round'
    });

    surface.on('click', (ev: L.LeafletMouseEvent) => {
      L.DomEvent.stopPropagation(ev);
      onSelectRoad(road);
    });

    surface.bindTooltip(
      `<span>[${escapeHtml(roadId)}] ${escapeHtml(roadName)} ${isOneway ? '➔ ONE-WAY' : '⇄ TWO-WAY'}</span>`,
      { direction: 'top', offset: [0, -6], opacity: 0.95, className: 'road-tooltip' }
    );

    const exitsHtml = road.connectedRoads?.length
      ? `<div class="mt-1.5 pt-1.5 border-t border-slate-200">
           <span class="font-semibold text-slate-900">Directed Graph Next Exits:</span>
           <div class="flex flex-wrap gap-1 mt-1">
             ${road.connectedRoads.map(c => `<span class="bg-slate-100 text-slate-800 text-[10px] font-bold px-1.5 py-0.5 rounded border border-slate-300">➔ ${escapeHtml(c)}</span>`).join('')}
           </div>
         </div>`
      : '';

    const flowHtml = road.flowDirection
      ? `<div><span class="font-semibold text-slate-900">Flow:</span> <span class="font-bold text-amber-700">${escapeHtml(road.flowDirection)}</span></div>`
      : '';

    surface.bindPopup(
      `<div class="p-2 text-slate-900 text-xs font-mono min-w-[220px]">
         <div class="font-bold text-sm text-amber-600 mb-1 flex items-center justify-between">
           <span>[${escapeHtml(roadId)}] ${escapeHtml(roadName)}</span>
         </div>
         <div class="space-y-1 text-[11px] text-slate-700">
           <div class="flex items-center gap-1.5">
             <span class="font-semibold text-slate-900">Traffic Direction:</span>
             <span class="px-1.5 py-0.2 rounded font-bold text-[10px] ${isOneway ? 'bg-amber-100 text-amber-800 border border-amber-300' : 'bg-blue-100 text-blue-800 border border-blue-300'}">
               ${isOneway ? '➔ ONE-WAY ONLY' : '⇄ BIDIRECTIONAL'}
             </span>
           </div>
           ${flowHtml}
           <div><span class="font-semibold text-slate-900">Segments:</span> ${road.points.length - 1} (${road.points.length} nodes)</div>
           ${exitsHtml}
         </div>
       </div>`,
      { className: 'road-popup' }
    );

    surface.addTo(layerGroup);
  }

  // No-Truck Zone Overlays
  for (const zone of NO_TRUCK_ZONES) {
    L.polyline(zone.coordinates, {
      color: '#450a0a',
      weight: 10,
      opacity: 0.95,
      lineCap: 'round',
      lineJoin: 'round'
    }).addTo(layerGroup);

    const redLine = L.polyline(zone.coordinates, {
      color: '#dc2626',
      weight: 5.5,
      opacity: 1.0,
      dashArray: '8 6',
      lineCap: 'round',
      lineJoin: 'round'
    });

    redLine.bindTooltip(
      '<span class="font-bold text-red-400">⛔ NO TRUCK ZONE - Trucks Strictly Prohibited (Both Directions)</span>',
      { direction: 'top', offset: [0, -6], opacity: 0.95, className: 'road-tooltip' }
    );

    redLine.bindPopup(
      `<div class="p-2 text-slate-900 text-xs font-mono min-w-[210px]">
         <div class="font-bold text-sm text-red-600 mb-1 border-b border-slate-200 pb-1">⛔ NO TRUCK ZONE</div>
         <div class="space-y-1 text-[11px] text-slate-700">
           <div><span class="font-semibold text-slate-900">Road:</span> [${escapeHtml(zone.roadId)}] ${escapeHtml(zone.name)}</div>
           <div><span class="font-semibold text-slate-900">Status:</span> Impassable for trucks</div>
           <div class="text-[10px] text-slate-500 pt-1">No material handler or truck may travel in either direction.</div>
         </div>
       </div>`,
      { className: 'road-popup' }
    );
    redLine.addTo(layerGroup);

    for (const lbl of zone.labels) {
      L.marker(lbl.position, {
        icon: createNoTruckZoneTextIcon('NO TRUCK ZONE'),
        interactive: false,
        zIndexOffset: 350
      }).addTo(layerGroup);
    }
  }

  // Directed Flow Arrows
  if (showArrows) {
    for (const road of roads) {
      const roadId = road.roadId || road.id || '';
      const isOneway = (road.directionality || 'oneway') === 'oneway';
      if (!isOneway) continue;

      const pts = road.points;
      if (!pts || pts.length < 2) continue;

      let accumulatedDistance = 0;
      const minDistanceBetweenArrows = 35;

      for (let i = 0; i < pts.length - 1; i++) {
        const p1 = pts[i];
        const p2 = pts[i + 1];
        if (isNoTruckZoneSegment(roadId, p1, p2)) continue;

        const segDist = haversineDistance(p1[0], p1[1], p2[0], p2[1]);
        accumulatedDistance += segDist;

        if (accumulatedDistance >= minDistanceBetweenArrows || i === 0 || i === pts.length - 2) {
          const midLat = (p1[0] + p2[0]) / 2;
          const midLon = (p1[1] + p2[1]) / 2;
          const bearing = calculateBearing(p1[0], p1[1], p2[0], p2[1]);
          L.marker([midLat, midLon], {
            icon: createDirectionArrowIcon(bearing, selectedId === roadId),
            interactive: false,
            zIndexOffset: 300
          }).addTo(layerGroup);
          accumulatedDistance = 0;
        }
      }
    }
  }
}

function createLandmarkIcon(landmark: FacilityLandmark, isOrigin: boolean): L.DivIcon {
  let innerHtml = '';
  let iconSize: [number, number] = [90, 26];
  let iconAnchor: [number, number] = [45, 13];

  if (isOrigin) {
    iconSize = [28, 36];
    iconAnchor = [14, 36];
    innerHtml = `
      <div class="relative flex flex-col items-center group cursor-pointer animate-bounce-subtle">
        <div class="filter drop-shadow-[0_3px_5px_rgba(0,0,0,0.6)] transition-transform group-hover:scale-110">
          <svg width="28" height="36" viewBox="0 0 28 36" fill="none" xmlns="http://www.w3.org/2000/svg">
            <path d="M14 0C6.27 0 0 6.27 0 14C0 24.5 14 36 14 36C14 36 28 24.5 28 14C28 6.27 21.73 0 14 0Z" fill="#dc2626" stroke="#ffffff" stroke-width="2"/>
            <circle cx="14" cy="14" r="8.5" fill="#ffffff"/>
            <text x="14" y="14.5" font-family="system-ui, -apple-system, sans-serif" font-weight="900" font-size="11" fill="#dc2626" text-anchor="middle" dominant-baseline="central">U</text>
          </svg>
        </div>
        <div class="absolute -bottom-1 w-3 h-3 bg-red-500/50 rounded-full animate-ping pointer-events-none"></div>
      </div>
    `;
  } else if (landmark.type === 'checkpoint') {
    const label = 'GATE 1 CHECKPOINT';
    const estimatedWidth = Math.max(68, label.length * 8 + 16);
    iconSize = [estimatedWidth, 24];
    iconAnchor = [estimatedWidth / 2, 12];
    innerHtml = `
      <div class="inline-flex items-center justify-center bg-amber-400 hover:bg-amber-300 text-slate-950 font-black text-[10px] tracking-tight px-2 py-0.5 rounded-xs border-[1.5px] border-black shadow-lg cursor-pointer select-none transition-transform hover:scale-105">
        <span class="whitespace-nowrap uppercase font-mono">${label}</span>
      </div>
    `;
  } else if (landmark.type === 'patrol') {
    iconSize = [125, 30];
    iconAnchor = [62, 15];
    innerHtml = `
      <div class="flex items-center gap-1.5 bg-amber-400 hover:bg-amber-300 text-slate-950 font-black text-[10px] tracking-tight px-2 py-0.5 rounded border-2 border-black shadow-xl cursor-pointer select-none">
        <span class="text-xs">👮</span>
        <span class="whitespace-nowrap uppercase">${escapeHtml(landmark.name)}</span>
      </div>
    `;
  } else {
    const label = landmark.name;
    const estimatedWidth = Math.max(68, label.length * 8 + 16);
    iconSize = [estimatedWidth, 24];
    iconAnchor = [estimatedWidth / 2, 12];
    innerHtml = `
      <div class="inline-flex items-center justify-center bg-amber-400 hover:bg-amber-300 text-slate-950 font-black text-[10px] tracking-tight px-2 py-0.5 rounded-xs border-[1.5px] border-black shadow-lg cursor-pointer select-none transition-transform hover:scale-105">
        <span class="whitespace-nowrap uppercase font-mono">${escapeHtml(label)}</span>
      </div>
    `;
  }

  return L.divIcon({
    className: 'facility-landmark-icon',
    html: innerHtml,
    iconSize,
    iconAnchor
  });
}

function createBarrierGateIcon(gate: FacilityGate): L.DivIcon {
  return L.divIcon({
    className: 'barrier-gate-icon',
    html: `
      <div class="flex items-center gap-1 bg-slate-900/90 text-white text-[9px] font-mono px-1.5 py-0.5 rounded border border-amber-500 shadow-lg cursor-pointer">
        <div class="w-3.5 h-1.5 bg-gradient-to-r from-red-600 via-white to-red-600 border border-slate-700"></div>
        <span>${gate.hasOfficer ? '👮' : '🚧'}</span>
      </div>
    `,
    iconSize: [60, 20],
    iconAnchor: [30, 10]
  });
}

export function renderLandmarksLayer(
  layerGroup: L.LayerGroup,
  landmarks: FacilityLandmark[],
  gates: FacilityGate[],
  showBuildings: boolean,
  showGates: boolean,
  selectedOrigin: string
): void {
  layerGroup.clearLayers();

  if (showBuildings) {
    for (const landmark of landmarks) {
      if (landmark.type === 'no_truck_zone') continue;
      const isOrigin =
        landmark.name === selectedOrigin ||
        (selectedOrigin === 'YOU ARE HERE' && landmark.type === 'checkpoint');

      const marker = L.marker(landmark.coordinates, {
        icon: createLandmarkIcon(landmark, isOrigin),
        zIndexOffset: isOrigin ? 1200 : landmark.type === 'checkpoint' ? 1000 : 500
      });

      marker.bindTooltip(
        isOrigin
          ? `<span class="font-bold text-red-400">📍 Source (Origin): ${escapeHtml(landmark.name)}</span>`
          : `<span>${escapeHtml(landmark.name)} (${escapeHtml(landmark.category)})</span>`,
        { direction: 'top', offset: [0, isOrigin ? -36 : -12], opacity: 0.95, className: 'road-tooltip' }
      );

      const badgeHtml = isOrigin
        ? '<span class="text-[10px] bg-red-100 text-red-800 font-bold px-1.5 py-0.5 rounded border border-red-300">📍 SOURCE (ORIGIN)</span>'
        : `<span class="text-[10px] bg-slate-100 text-slate-700 font-semibold px-1.5 py-0.5 rounded">${escapeHtml(landmark.category)}</span>`;

      marker.bindPopup(
        `<div class="p-2 text-slate-900 text-xs font-mono min-w-[220px]">
           <div class="flex items-center justify-between border-b border-slate-200 pb-1 mb-1.5">
             <span class="font-bold text-sm text-amber-700">${escapeHtml(landmark.name)}</span>
             ${badgeHtml}
           </div>
           <p class="text-[11px] text-slate-600 mb-2 leading-relaxed">${escapeHtml(landmark.description)}</p>
           <div class="bg-slate-100 rounded p-1.5 text-[10px] text-slate-700 flex flex-col gap-0.5">
             <div><span class="font-semibold text-slate-900">Latitude:</span> ${landmark.coordinates[0].toFixed(6)}</div>
             <div><span class="font-semibold text-slate-900">Longitude:</span> ${landmark.coordinates[1].toFixed(6)}</div>
           </div>
         </div>`,
        { className: 'road-popup' }
      );

      marker.addTo(layerGroup);
    }
  }

  if (showGates) {
    for (const gate of gates) {
      const marker = L.marker(gate.coordinates, {
        icon: createBarrierGateIcon(gate),
        zIndexOffset: 450
      });
      marker.bindTooltip(`<span>${escapeHtml(gate.name)}</span>`, { direction: 'top', offset: [0, -10], opacity: 0.95 });
      marker.bindPopup(
        `<div class="p-1.5 text-xs font-mono text-slate-900">
           <div class="font-bold text-amber-600 mb-0.5">🚧 Access Control Gate</div>
           <div class="text-[11px] text-slate-700 mb-1">${escapeHtml(gate.name)}</div>
           <div class="text-[10px] text-slate-500 font-mono">[${gate.coordinates[0].toFixed(6)}, ${gate.coordinates[1].toFixed(6)}]</div>
         </div>`,
        { className: 'road-popup' }
      );
      marker.addTo(layerGroup);
    }
  }
}

export function renderGreenRouteLayer(
  layerGroup: L.LayerGroup,
  routeResult: RouteResult | null,
  visible: boolean
): void {
  layerGroup.clearLayers();
  if (!visible || !routeResult || !routeResult.pathCoordinates || routeResult.pathCoordinates.length < 2) {
    return;
  }

  const positions = routeResult.pathCoordinates;
  const destCoords = routeResult.destination!.coords;
  const originCoords = routeResult.origin!.coords;
  const destName = routeResult.destination!.name;
  const stops = routeResult.stops || [];

  L.polyline(positions, {
    color: '#022c22',
    weight: 12,
    opacity: 0.95,
    lineCap: 'round',
    lineJoin: 'round'
  }).addTo(layerGroup);

  const primaryLine = L.polyline(positions, {
    color: '#10b981',
    weight: 6,
    opacity: 1.0,
    lineCap: 'round',
    lineJoin: 'round'
  });

  primaryLine.bindTooltip(
    `<span class="font-bold text-emerald-400">🟢 Route to ${escapeHtml(destName)}</span>`,
    { direction: 'top', offset: [0, -10], opacity: 0.95, className: 'road-tooltip' }
  );
  primaryLine.bindPopup(
    `<div class="p-2 text-slate-900 text-xs font-mono min-w-[200px]">
       <div class="font-bold text-sm text-emerald-700 mb-1 border-b border-slate-200 pb-1 flex items-center justify-between">
         <span>Shortest Route</span>
         <span class="text-[10px] bg-emerald-100 text-emerald-800 px-1.5 py-0.2 rounded font-bold">DIRECTED</span>
       </div>
       <div class="space-y-1 text-[11px] text-slate-700">
         <div><span class="font-semibold text-slate-900">Origin:</span> <span class="font-semibold text-slate-800">${escapeHtml(routeResult.origin!.name)}</span></div>
         <div><span class="font-semibold text-slate-900">Destination:</span> <span class="font-bold text-emerald-800">${escapeHtml(destName)}</span></div>
         <div class="pt-1 text-[10px] text-slate-500">Strictly follows one-way plant road directions</div>
       </div>
     </div>`,
    { className: 'road-popup' }
  );
  primaryLine.addTo(layerGroup);

  L.polyline(positions, {
    color: '#ffffff',
    weight: 2,
    opacity: 0.9,
    dashArray: '10, 14',
    lineCap: 'round',
    lineJoin: 'round'
  }).addTo(layerGroup);

  // Origin beacon
  const originBeacon = L.marker(originCoords, {
    icon: L.divIcon({
      className: 'route-origin-beacon-icon',
      html: `
        <div class="relative flex items-center justify-center pointer-events-none">
          <div class="w-5 h-5 rounded-full bg-emerald-500/40 border-2 border-emerald-400 animate-ping"></div>
          <div class="absolute w-2 h-2 rounded-full bg-emerald-400 shadow-sm"></div>
        </div>
      `,
      iconSize: [20, 20],
      iconAnchor: [10, 10]
    }),
    zIndexOffset: 1210
  });
  originBeacon.bindTooltip(`<span>📍 Departure: ${escapeHtml(routeResult.origin!.name)}</span>`, {
    direction: 'top', offset: [0, -14], opacity: 0.95
  });
  originBeacon.addTo(layerGroup);

  // Intermediate stops
  for (const stop of stops) {
    const stopMarker = L.marker(stop.coords, {
      icon: L.divIcon({
        className: 'intermediate-stop-marker-icon',
        html: `
          <div class="relative flex flex-col items-center group cursor-pointer animate-bounce-subtle">
            <div class="flex items-center gap-1.5 bg-amber-500 hover:bg-amber-400 text-slate-950 font-black text-[11px] font-mono tracking-tight px-2 py-0.5 rounded-md shadow-2xl border-2 border-white ring-4 ring-amber-500/50">
              <span class="w-4 h-4 rounded-full bg-slate-950 text-amber-400 flex items-center justify-center text-[10px] font-black">${stop.order}</span>
              <span class="uppercase">${escapeHtml(stop.name)}</span>
            </div>
            <div class="w-0 h-0 border-l-[5px] border-l-transparent border-r-[5px] border-r-transparent border-t-[7px] border-t-amber-500"></div>
            <div class="absolute -bottom-1 w-3 h-3 bg-amber-400/40 rounded-full animate-ping"></div>
          </div>
        `,
        iconSize: [110, 38],
        iconAnchor: [55, 34]
      }),
      zIndexOffset: 1220 + stop.order
    });
    stopMarker.bindTooltip(`<span>🛑 Stop ${stop.order}: ${escapeHtml(stop.name)}</span>`, {
      direction: 'top', offset: [0, -14], opacity: 0.95
    });
    stopMarker.bindPopup(
      `<div class="p-1.5 text-slate-900 text-xs font-mono">
         <div class="font-bold text-amber-700">🛑 Stop #${stop.order} (Waypoint)</div>
         <div class="font-semibold">${escapeHtml(stop.name)}</div>
         <div class="text-[10px] text-slate-500 pt-0.5">Waypoint along route to ${escapeHtml(destName)}</div>
       </div>`,
      { className: 'road-popup' }
    );
    stopMarker.addTo(layerGroup);
  }

  // Destination arrival flag
  const destMarker = L.marker(destCoords, {
    icon: L.divIcon({
      className: 'destination-marker-icon',
      html: `
        <div class="relative flex flex-col items-center group cursor-pointer animate-bounce-subtle">
          <div class="flex items-center gap-1.5 bg-emerald-500 hover:bg-emerald-400 text-slate-950 font-black text-[11px] font-mono tracking-tight px-2.5 py-1 rounded-md shadow-2xl border-2 border-white ring-4 ring-emerald-500/50">
            <span>🏁</span>
            <span class="uppercase">${escapeHtml(destName)}</span>
          </div>
          <div class="w-0 h-0 border-l-[6px] border-l-transparent border-r-[6px] border-r-transparent border-t-[8px] border-t-emerald-500"></div>
          <div class="absolute -bottom-1 w-3.5 h-3.5 bg-emerald-400/40 rounded-full animate-ping"></div>
        </div>
      `,
      iconSize: [110, 44],
      iconAnchor: [55, 38]
    }),
    zIndexOffset: 1250
  });
  destMarker.bindPopup(
    `<div class="p-1.5 text-slate-900 text-xs font-mono">
       <div class="font-bold text-emerald-700">🏁 Route Destination</div>
       <div class="font-semibold">${escapeHtml(destName)}</div>
       <div class="text-[10px] text-slate-500">[${destCoords[0].toFixed(6)}, ${destCoords[1].toFixed(6)}]</div>
     </div>`,
    { className: 'road-popup' }
  );
  destMarker.addTo(layerGroup);
}

export function renderTrajectoryLayer(
  layerGroup: L.LayerGroup,
  rawPoints: LatLngTuple[],
  correctedPoints: LatLngTuple[],
  showRaw: boolean,
  showCorrected: boolean,
  rawMeta: RawGpsPoint[] = [],
  correctedMeta: TrajectoryPoint[] = []
): void {
  layerGroup.clearLayers();
  const hasRaw = showRaw && rawPoints.length > 0;
  const hasCorrected = showCorrected && correctedPoints.length > 0;

  if (hasRaw && rawPoints.length >= 2) {
    L.polyline(rawPoints, {
      color: '#450a0a',
      weight: 6,
      opacity: 0.7,
      lineCap: 'round',
      lineJoin: 'round'
    }).addTo(layerGroup);

    L.polyline(rawPoints, {
      color: '#ef4444',
      weight: 3.5,
      opacity: 0.9,
      dashArray: '6, 6',
      lineCap: 'round',
      lineJoin: 'round'
    }).addTo(layerGroup);
  }

  if (hasRaw) {
    rawPoints.forEach((pt, idx) => {
      const meta = rawMeta[idx];
      const tsLabel = meta?.timestamp ? `<br/>Time: ${escapeHtml(new Date(meta.timestamp).toLocaleTimeString())}` : '';
      const dot = L.circleMarker(pt, {
        radius: idx === rawPoints.length - 1 ? 5.5 : 3.5,
        color: '#b91c1c',
        fillColor: '#f87171',
        fillOpacity: 0.9,
        weight: 1.5
      });
      dot.bindTooltip(
        `<span class="text-[10px] font-mono text-red-300">Noisy GPS #${idx + 1}<br/>${pt[0].toFixed(6)}, ${pt[1].toFixed(6)}${tsLabel}</span>`,
        { direction: 'top', offset: [0, -4], opacity: 0.95, className: 'road-tooltip' }
      );
      dot.addTo(layerGroup);
    });
  }

  if (hasCorrected && correctedPoints.length >= 2) {
    L.polyline(correctedPoints, {
      color: '#0f172a',
      weight: 8,
      opacity: 0.85,
      lineCap: 'round',
      lineJoin: 'round'
    }).addTo(layerGroup);

    L.polyline(correctedPoints, {
      color: '#1d4ed8',
      weight: 6,
      opacity: 0.6,
      lineCap: 'round',
      lineJoin: 'round'
    }).addTo(layerGroup);

    L.polyline(correctedPoints, {
      color: '#3b82f6',
      weight: 4,
      opacity: 1.0,
      lineCap: 'round',
      lineJoin: 'round'
    }).addTo(layerGroup);
  }

  if (hasCorrected) {
    if (correctedMeta.length > 0) {
      correctedMeta.forEach((pt, idx) => {
        if (pt.isSnapped === false) return;
        const isLast = idx === correctedMeta.length - 1;
        const dot = L.circleMarker([pt.latitude, pt.longitude], {
          radius: isLast ? 5.5 : 3.5,
          color: '#1e3a8a',
          fillColor: '#60a5fa',
          fillOpacity: 0.95,
          weight: 1.5
        });
        const roadLabel = pt.roadId ? `${escapeHtml(pt.roadId)} (${escapeHtml(pt.roadName || '')})` : 'Off-Road';
        const tsLabel = pt.timestamp ? `<br/>Time: ${escapeHtml(new Date(pt.timestamp).toLocaleTimeString())}` : '';
        dot.bindTooltip(
          `<span class="text-[10px] font-mono text-blue-300">Corrected #${idx + 1} [${roadLabel}]<br/>${pt.latitude.toFixed(6)}, ${pt.longitude.toFixed(6)}${tsLabel}</span>`,
          { direction: 'top', offset: [0, -4], opacity: 0.95, className: 'road-tooltip' }
        );
        dot.addTo(layerGroup);
      });
    } else if (correctedPoints.length === 1) {
      const pt = correctedPoints[0];
      const dot = L.circleMarker(pt, {
        radius: 5.5,
        color: '#1e3a8a',
        fillColor: '#60a5fa',
        fillOpacity: 0.95,
        weight: 1.5
      });
      dot.bindTooltip(
        `<span class="text-[10px] font-mono text-blue-300">Corrected Snapped Point<br/>${pt[0].toFixed(6)}, ${pt[1].toFixed(6)}</span>`,
        { direction: 'top', offset: [0, -4], opacity: 0.95, className: 'road-tooltip' }
      );
      dot.addTo(layerGroup);
    }
  }

  const latestRaw = hasRaw ? rawPoints[rawPoints.length - 1] : null;
  const latestCorrected = hasCorrected ? correctedPoints[correctedPoints.length - 1] : null;
  if (latestRaw && latestCorrected) {
    L.polyline([latestRaw, latestCorrected], {
      color: '#fbbf24',
      weight: 2,
      dashArray: '3, 4',
      opacity: 0.85
    }).addTo(layerGroup);
  }
}

export function buildVehicleIcon(vehicle: VehiclePosition): { icon: L.DivIcon; statusColor: string } {
  const statusColor = vehicle.trackingStatus === 'LIVE'
    ? '#10b981'
    : vehicle.trackingStatus === 'PREDICTED'
      ? '#f59e0b'
      : '#ef4444';

  const headingDeg = typeof vehicle.heading === 'number' ? vehicle.heading : 0;

  const icon = L.divIcon({
    className: 'vehicle-marker-icon',
    html: `
      <div style="position: relative; width: 44px; height: 44px;">
        <div class="vehicle-pulse-ring" style="background-color: ${statusColor}; opacity: 0.35;"></div>
        <div class="vehicle-core-dot" style="transform: translate(-50%, -50%) rotate(${headingDeg}deg);">
          <div class="vehicle-heading-arrow"></div>
        </div>
        <div style="
          position: absolute;
          bottom: -8px;
          left: 50%;
          transform: translateX(-50%);
          background: #11141a;
          color: #ffcd00;
          font-family: monospace;
          font-weight: 700;
          font-size: 10px;
          padding: 1px 4px;
          border-radius: 3px;
          border: 1px solid #30363d;
          white-space: nowrap;
          pointer-events: none;
        ">
          ${escapeHtml(vehicle.vehicleId)}
        </div>
      </div>
    `,
    iconSize: [44, 44],
    iconAnchor: [22, 22]
  });

  return { icon, statusColor };
}

export function buildVehiclePopupHtml(vehicle: VehiclePosition, statusColor: string): string {
  const headingText = vehicle.heading !== null && vehicle.heading !== undefined ? `${vehicle.heading}°` : 'N/A';
  return `
    <div class="p-2 text-slate-900 font-mono text-xs">
      <div class="flex items-center justify-between gap-2 border-b border-slate-200 pb-1 mb-2">
        <span class="font-bold text-sm text-slate-900">${escapeHtml(vehicle.vehicleId)}</span>
        <span class="text-[10px] font-bold px-1.5 py-0.5 rounded text-white" style="background-color: ${statusColor}">
          ${escapeHtml(vehicle.trackingStatus)}
        </span>
      </div>
      <div class="space-y-1">
        <div>Road: <span class="font-semibold">[${escapeHtml(vehicle.roadId || 'NONE')}] ${escapeHtml(vehicle.roadName || 'Off-Road')}</span></div>
        <div>Position: <span class="font-semibold">${vehicle.latitude.toFixed(6)}, ${vehicle.longitude.toFixed(6)}</span></div>
        <div>Speed: <span class="font-semibold">${(vehicle.speed * 3.6).toFixed(1)} km/h</span> (${vehicle.speed.toFixed(1)} m/s)</div>
        <div>Heading: <span class="font-semibold">${headingText}</span></div>
        <div class="text-[10px] text-slate-500 pt-1">${new Date(vehicle.timestamp).toLocaleTimeString()}</div>
      </div>
    </div>
  `;
}

export function renderTouchedPointLayer(
  layerGroup: L.LayerGroup,
  touchedPoint: TouchedPoint | null,
  onClearTouched: () => void
): void {
  layerGroup.clearLayers();
  if (!touchedPoint) return;

  L.circle([touchedPoint.lat, touchedPoint.lng], {
    radius: 5,
    color: '#38bdf8',
    fillColor: '#0284c7',
    fillOpacity: 0.2,
    weight: 1.5,
    dashArray: '3, 3'
  }).addTo(layerGroup);

  const touchIcon = L.divIcon({
    className: 'touch-marker-icon',
    html: `
      <div style="position: relative; width: 32px; height: 32px; display: flex; align-items: center; justify-content: center;">
        <div style="position: absolute; width: 28px; height: 28px; border-radius: 50%; border: 2px solid #38bdf8; background: rgba(56, 189, 248, 0.25); animation: pulse 1.5s infinite;"></div>
        <div style="width: 10px; height: 10px; background: #38bdf8; border: 2px solid #ffffff; border-radius: 50%; box-shadow: 0 0 8px rgba(56, 189, 248, 0.9);"></div>
      </div>
    `,
    iconSize: [32, 32],
    iconAnchor: [16, 16]
  });

  const marker = L.marker([touchedPoint.lat, touchedPoint.lng], { icon: touchIcon });

  const container = document.createElement('div');
  container.className = 'p-2 text-slate-900 font-mono text-xs min-w-[210px]';
  container.innerHTML = `
    <div class="flex items-center gap-1.5 font-bold text-sky-700 text-xs border-b border-slate-200 pb-1.5 mb-2">
      <span>🎯 Touched Coordinates</span>
    </div>
    <div class="space-y-1.5 mb-3 bg-slate-100 p-2 rounded border border-slate-200 text-[11px]">
      <div class="flex justify-between">
        <span class="text-slate-500 font-medium">Latitude:</span>
        <span class="font-bold text-slate-800">${touchedPoint.lat.toFixed(6)}</span>
      </div>
      <div class="flex justify-between">
        <span class="text-slate-500 font-medium">Longitude:</span>
        <span class="font-bold text-slate-800">${touchedPoint.lng.toFixed(6)}</span>
      </div>
    </div>
    <div class="flex items-center">
      <button type="button" class="copy-coords-btn w-full flex items-center justify-center gap-1.5 bg-slate-800 hover:bg-slate-700 text-white text-[11px] font-semibold py-1.5 px-3 rounded cursor-pointer transition-colors shadow-sm">
        <span>Copy Coordinates</span>
      </button>
    </div>
  `;

  const copyBtn = container.querySelector('.copy-coords-btn') as HTMLButtonElement | null;
  if (copyBtn) {
    copyBtn.addEventListener('click', (e) => {
      e.stopPropagation();
      const text = `${touchedPoint.lat.toFixed(6)}, ${touchedPoint.lng.toFixed(6)}`;
      void navigator.clipboard.writeText(text);
      copyBtn.textContent = 'Copied to Clipboard';
      setTimeout(() => {
        copyBtn.textContent = 'Copy Coordinates';
      }, 2000);
    });
  }

  marker.bindPopup(container, { closeButton: true, className: 'touch-popup' });
  marker.on('popupclose', () => onClearTouched());
  marker.addTo(layerGroup);
}
