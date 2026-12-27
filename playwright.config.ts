import os from 'node:os';
import path from 'node:path';
import { defineConfig, devices } from '@playwright/test';

// The browser tests run the production build, with its CSP, served by a real
// Development control plane seeded with demo data (Seed:Demo). Each run gets a
// new database, so the one-time bootstrap key is there to claim. Workers
// inherit SSLRP_E2E_RUN from the main process, so all of them agree on the path.
process.env.SSLRP_E2E_RUN ??= String(Date.now());
export const e2eDatabase = path.join(os.tmpdir(), `sslrp-e2e-${process.env.SSLRP_E2E_RUN}.db`);

// CI names a folder with the built API and builds the pages itself; without one the run builds both first.
const builtApi = process.env.SSLRP_E2E_API;
export const apiDirectory = path.resolve(builtApi ?? 'server/src/SslReverseProxy.Api/bin/Debug/net10.0');
const buildFirst = builtApi ? '' : 'bun run build && dotnet build server/src/SslReverseProxy.Api && ';

// The proxy runs only when SSLRP_TEST_CADDY names a Caddy binary with the caddy-ratelimit plugin.
// It listens on unprivileged ports and issues from its own CA, with its config and data under the run's temp directory.
export const caddyPath = process.env.SSLRP_TEST_CADDY || undefined;
export const proxyHttpPort = 8780;
// e2e/alerts.spec.ts listens here for the run's alert target.
export const alertListenerPort = 8790;
// e2e/traffic.spec.ts stands in for the sign-in providers here, and serves the Cloudflare Access keys the control plane reads.
export const signInStubPort = 8791;
const proxyHttpsPort = 8743;
const proxyDir = path.join(os.tmpdir(), `sslrp-e2e-${process.env.SSLRP_E2E_RUN}-proxy`);

// Every spec but setup shares one control plane, one database and one Caddy. The first group needs the servers
// as seeded; the second adds servers, counts traffic and compares configs, so it follows the first with one
// worker, and the third runs beside it. A spec in neither of the first two must not add servers or touch the proxy.
const asSeeded = /(smoke|apikeys|certificates)\.spec\.ts/;
const drivesProxy = /(backup|preview|traffic)\.spec\.ts/;
const besideProxy = /(alerts|passkeys|setup)\.spec\.ts/;
const chromium = { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 1000 } };

export default defineConfig({
  testDir: 'e2e',
  workers: 4,
  // Claims the one-time bootstrap key before two workers can both ask for it.
  globalSetup: './e2e/claim-key.ts',
  forbidOnly: !!process.env.CI,
  reporter: process.env.CI ? [['list'], ['html', { open: 'never' }]] : 'list',
  use: {
    baseURL: 'http://localhost:4173',
    // The forge keeps no artifacts, so a trace recorded there is thrown away. A picture and a copy of the page for
    // every step took a third of the run's processor time; a failed test gets one picture of its end instead.
    trace: process.env.GITEA_ACTIONS ? 'off' : { mode: 'retain-on-failure', screenshots: false, snapshots: false },
    screenshot: 'only-on-failure',
  },
  projects: [
    { name: 'as seeded', testMatch: asSeeded, use: chromium },
    { name: 'others', testIgnore: [asSeeded, drivesProxy, besideProxy], use: chromium },
    // Playwright starts the projects that depend on another only once every project without dependencies is done, so
    // setup.spec.ts, which needs nothing from the others, still runs with the last group: it is the longest test.
    { name: 'proxy', testMatch: drivesProxy, dependencies: ['as seeded'], workers: 1, use: chromium },
    { name: 'beside the proxy', testMatch: besideProxy, dependencies: ['as seeded'], use: chromium },
  ],
  webServer: {
    command: `${buildFirst}dotnet "${path.join(apiDirectory, 'SslReverseProxy.Api.dll')}"`,
    url: 'http://localhost:4173/api/health',
    timeout: 240_000,
    env: {
      // No VITE_API_BASE_URL: the build calls /api on its own origin.
      VITE_API_BASE_URL: '',
      ASPNETCORE_ENVIRONMENT: 'Development',
      ASPNETCORE_CONTENTROOT: apiDirectory,
      ASPNETCORE_WEBROOT: path.resolve('dist'),
      // The browser uses 4173, an origin the Development settings allow passkeys on; the demo rules' upstream is 5195.
      ASPNETCORE_URLS: 'http://localhost:4173;http://localhost:5195',
      ConnectionStrings__AppDb: `Data Source=${e2eDatabase}`,
      Seed__Demo: 'true',
      // Every spec's requests come from loopback, so the run shares one client's allowance.
      Security__RequestsPerMinute: '1000',
      ...(caddyPath ? { Proxy__CaddyPath: caddyPath } : {}),
      Proxy__HttpPort: String(proxyHttpPort),
      Proxy__HttpsPort: String(proxyHttpsPort),
      Proxy__CertificateIssuer: 'internal',
      Proxy__TrafficSampleSeconds: '1',
      Proxy__CertificateCheckSeconds: '1',
      Proxy__RenewCheckSeconds: '1',
      Proxy__RenewMinimumAgeMinutes: '0',
      Alerts__Targets__0__Name: 'e2e',
      Alerts__Targets__0__Kind: 'webhook',
      Alerts__Targets__0__Url: `http://127.0.0.1:${alertListenerPort}/api/webhook/e2e-hook`,
      Alerts__Targets__0__Token: 'e2e-alert-token',
      // No demo server comes back up, so the run sends this target test alerts only.
      Alerts__Targets__0__Events__0: 'server.up',
      Proxy__ControlPlaneUrl: 'http://127.0.0.1:5195',
      Proxy__CloudflareAccessCertsUrl: `http://127.0.0.1:${signInStubPort}/{team}/certs`,
      Proxy__ConfigDirectory: path.join(proxyDir, 'config'),
      XDG_DATA_HOME: path.join(proxyDir, 'data'),
    },
  },
});
