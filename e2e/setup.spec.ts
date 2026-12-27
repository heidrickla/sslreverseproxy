import { spawn, spawnSync } from 'node:child_process';
import os from 'node:os';
import path from 'node:path';
import { expect, test } from '@playwright/test';
import { apiDirectory } from '../playwright.config';

// A first run as an installation has it: a Production control plane over a new database, serving the built pages.
const port = 5196;
const origin = `http://localhost:${port}`;
const app = path.join(apiDirectory, 'SslReverseProxy.Api.dll');
const env = {
  ...process.env,
  ASPNETCORE_ENVIRONMENT: 'Production',
  ASPNETCORE_URLS: `http://127.0.0.1:${port}`,
  ASPNETCORE_WEBROOT: path.resolve('dist'),
  ConnectionStrings__AppDb: `Data Source=${path.join(os.tmpdir(), `sslrp-e2e-${process.env.SSLRP_E2E_RUN}-setup.db`)}`,
  Console__Port: String(port),
};

test('the setup link creates the administrator, once', async ({ page, request }) => {
  const server = spawn('dotnet', [app], { env, stdio: 'ignore' });
  try {
    await expect.poll(() => request.get(`${origin}/api/health`).then(r => r.status(), () => 0), { timeout: 60_000 }).toBe(200);
    const link = spawnSync('dotnet', [app, 'setup-link'], { env, encoding: 'utf8' }).stdout.trim();
    expect(link.startsWith(`${origin}/#setup=`)).toBe(true);

    await page.route('https://api.dicebear.com/**', route =>
      route.fulfill({ contentType: 'image/svg+xml', body: '<svg xmlns="http://www.w3.org/2000/svg" width="1" height="1"/>' }));
    const problems: string[] = [];
    page.on('console', m => { if (m.type() === 'error' && !m.text().includes('401')) problems.push(m.text()); });
    const cdp = await page.context().newCDPSession(page);
    await cdp.send('WebAuthn.enable', { enableUI: false });
    await cdp.send('WebAuthn.addVirtualAuthenticator', {
      options: {
        protocol: 'ctap2', transport: 'internal', hasResidentKey: true,
        hasUserVerification: true, isUserVerified: true, automaticPresenceSimulation: true,
      },
    });

    // Without the link's code the page only asks for it.
    await page.goto(origin);
    await expect(page.getByLabel('Setup code')).toBeVisible();

    await page.goto(link);
    await page.getByRole('button', { name: 'Use it only on this computer' }).click();
    expect(page.url()).toBe(`${origin}/`);
    await page.getByLabel('Your name').fill('Pat');
    await page.getByRole('button', { name: 'Create administrator and passkey' }).click();
    const recoveryKey = await page.getByLabel('Recovery key').inputValue();
    await page.getByRole('button', { name: 'I have saved it' }).click();
    await page.locator('aside nav').waitFor();

    // The passkey signs in again, and so does the recovery key.
    const signOut = async () => {
      await page.getByRole('button', { name: /User Avatar/ }).click();
      await page.getByRole('menuitem', { name: 'Sign out' }).click();
    };
    await signOut();
    await page.getByRole('button', { name: 'Sign in with a passkey' }).click();
    await page.locator('aside nav').waitFor();
    await signOut();
    await page.getByLabel('API key').fill(recoveryKey);
    await page.getByRole('button', { name: 'Sign in', exact: true }).click();
    await page.locator('aside nav').waitFor();

    // The link is spent, and no other can be made.
    await page.evaluate(() => sessionStorage.clear());
    await page.goto('about:blank');
    await page.goto(link);
    await expect(page.getByLabel('API key')).toBeVisible();
    await expect(page.getByLabel('Setup code')).toHaveCount(0);
    expect(spawnSync('dotnet', [app, 'setup-link'], { env }).status).toBe(3);
    expect(problems).toEqual([]);
  } finally {
    server.kill();
  }
});
