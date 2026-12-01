import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const clientRoot = path.resolve(__dirname, '..');
const browserDistDir = path.join(clientRoot, 'dist', 'caterpillar-mhe-client', 'browser');

const rawApiUrl = (
  process.env.API_BASE_URL ||
  process.env.BACKEND_URL ||
  process.env.NG_APP_API_BASE_URL ||
  ''
).trim().replace(/\/+$/, '');

const rawSignalRUrl = (
  process.env.SIGNALR_HUB_URL ||
  (rawApiUrl ? `${rawApiUrl}/hubs/tracking` : '')
).trim();

const internalMapTileUrl = (process.env.INTERNAL_MAP_TILE_URL || '').trim();

const config = {};
if (rawApiUrl) {
  config.apiBaseUrl = rawApiUrl;
}
if (rawSignalRUrl) {
  config.signalRHubUrl = rawSignalRUrl;
}
if (internalMapTileUrl) {
  config.internalMapTileUrl = internalMapTileUrl;
}

if (fs.existsSync(browserDistDir)) {
  const outPath = path.join(browserDistDir, 'runtime-config.js');
  const contents = `window.__MHE_CONFIG__ = ${JSON.stringify(config, null, 2)};\n`;
  fs.writeFileSync(outPath, contents, 'utf8');
  console.log(`[RuntimeConfig] Wrote ${outPath} (apiBaseUrl=${config.apiBaseUrl || 'default'})`);
} else {
  console.warn(`[RuntimeConfig] Dist directory not found at ${browserDistDir}; skipping.`);
}
