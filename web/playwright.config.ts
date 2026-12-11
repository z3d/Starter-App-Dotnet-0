import { execFileSync } from 'node:child_process'
import { mkdirSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { defineConfig, devices } from '@playwright/test'

// The browser tests (`npm run e2e`): the web app against a live API and the dev Keycloak, the way
// a person uses it. web/e2e/run-e2e.sh boots that stack on its own ports and runs them; against a
// running local rig, point BASE_URL, API_URL and IDP_URL at it. The `deployed` project drives the
// built site the API serves instead of the dev server (E2E_DEPLOYED=1 in run-e2e.sh).
//
// The dev server is started here, on WEB_PORT, unless BASE_URL names one already running.
const baseURL = process.env.BASE_URL ?? `http://localhost:${process.env.WEB_PORT ?? '5183'}`
const apiUrl = process.env.API_URL ?? 'https://localhost:7286'
const idpUrl = process.env.IDP_URL ?? 'http://localhost:8090'

// An API on this machine over HTTPS (the AppHost's, by default) serves the ASP.NET development
// certificate, which Node does not trust by itself. The tests call it directly (e2e/lib/fixtures.ts),
// so the certificate is exported here and Node trusts exactly it through NODE_EXTRA_CA_CERTS, which
// Node reads when a process starts: the test workers, started after this, inherit it. No
// certificate check is turned off. run-e2e.sh's own stack serves the API over plain HTTP.
if (/^https:\/\/(localhost|127\.0\.0\.1)(:|\/|$)/.test(apiUrl) && !process.env.NODE_EXTRA_CA_CERTS) {
  const pem = fileURLToPath(new URL('./e2e-logs/dev-cert.pem', import.meta.url))
  mkdirSync(fileURLToPath(new URL('./e2e-logs/', import.meta.url)), { recursive: true })
  try {
    execFileSync('dotnet', ['dev-certs', 'https', '--export-path', pem, '--format', 'Pem'], { stdio: 'pipe' })
  } catch (error) {
    throw new Error(
      `the API at ${apiUrl} serves the development certificate, and exporting it failed ` +
        `(dotnet dev-certs https --export-path ${pem} --format Pem): ${String(error)}`,
    )
  }
  process.env.NODE_EXTRA_CA_CERTS = pem
}

export default defineConfig({
  outputDir: 'test-results',
  fullyParallel: false,
  workers: 1,
  retries: process.env.CI ? 1 : 0,
  timeout: 60_000,
  expect: { timeout: 10_000 },
  reporter: process.env.CI ? [['list'], ['html', { open: 'never', outputFolder: 'playwright-report' }]] : [['list']],
  use: {
    baseURL,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    timezoneId: 'Australia/Brisbane',
    locale: 'en-AU',
    colorScheme: 'light',
  },
  projects: [
    {
      name: 'chromium',
      testDir: 'e2e/tests',
      use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 } },
    },
    {
      name: 'deployed',
      testDir: 'e2e/deployed',
      use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 } },
    },
  ],
  webServer: process.env.BASE_URL
    ? undefined
    : {
        command: `npx vite --port ${new URL(baseURL).port} --strictPort`,
        url: baseURL,
        reuseExistingServer: !process.env.CI,
        timeout: 120_000,
        env: { VITE_API_URL: apiUrl },
      },
})
