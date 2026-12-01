type RuntimeConfig = {
  apiBaseUrl?: string;
  signalRHubUrl?: string;
  internalMapTileUrl?: string;
};

const runtimeConfig: RuntimeConfig =
  (globalThis as { __MHE_CONFIG__?: RuntimeConfig }).__MHE_CONFIG__ ?? {};

const apiBaseUrl = (runtimeConfig.apiBaseUrl ?? 'http://localhost:5000').replace(/\/+$/, '');
const signalRHubUrl = runtimeConfig.signalRHubUrl || `${apiBaseUrl}/hubs/tracking`;

export const environment = {
  production: true,
  apiBaseUrl,
  signalRHubUrl,
  internalMapTileUrl: runtimeConfig.internalMapTileUrl ?? ''
};
