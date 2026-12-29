// The desktop app's editor, shown in a browser by tests/CustomResume.EditorHost.
import { defineConfig } from '@playwright/test';

const port = Number(process.env.EDITOR_PORT || 8591);
const baseURL = `http://127.0.0.1:${port}/`;

export default defineConfig({
  testDir: './editor',
  fullyParallel: true,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  workers: Number(process.env.E2E_WORKERS || 4),
  timeout: 45_000,
  expect: { timeout: 10_000 },
  reporter: process.env.CI ? [['list'], ['github']] : 'list',
  use: {
    baseURL,
    viewport: { width: 1366, height: 900 },
    actionTimeout: 10_000,
    screenshot: 'only-on-failure',
    contextOptions: { reducedMotion: 'reduce' },
  },
  webServer: {
    command: 'dotnet run --project ../CustomResume.EditorHost',
    env: { EDITOR_PORT: String(port) },
    url: baseURL,
    timeout: 180_000,
    reuseExistingServer: false,
  },
});
