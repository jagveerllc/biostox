// End-to-end tests against a running compose stack (README.md). One worker: the scenarios share one stack.
import { defineConfig, devices } from '@playwright/test';
import { APP } from './lib/env.ts';

// A system Chrome instead of Playwright's Chromium, when CHROME points at one.
const chrome = process.env['CHROME'] ? { executablePath: process.env['CHROME'] } : {};

/** WebGL drawn in software, slowly but the same on every machine. */
const visual = {
  testDir: './specs/visual',
  outputDir: './test-results/visual',
  timeout: 420_000,
  expect: { timeout: 80_000 },
  use: {
    launchOptions: { ...chrome, args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader'] },
    reducedMotion: 'reduce' as const,
    navigationTimeout: 45_000,
    actionTimeout: 60_000,
  },
};

export default defineConfig({
  testDir: './specs',
  // Waits for the first ingestion pass.
  globalSetup: './lib/global-setup.ts',
  outputDir: './test-results/artifacts',
  workers: 1,
  fullyParallel: false,
  forbidOnly: !!process.env['CI'],
  retries: 0,
  timeout: 120_000,
  expect: { timeout: 15_000 },
  reporter: [['list'], ['html', { open: 'never', outputFolder: './playwright-report' }]],
  use: {
    ...devices['Desktop Chrome'],
    baseURL: APP,
    headless: true,
    launchOptions: chrome,
    viewport: { width: 1280, height: 900 },
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    actionTimeout: 15_000,
    navigationTimeout: 30_000,
  },
  projects: [
    { name: 'app', testDir: './specs/app' },
    // What the lenses and pages look like, on a desktop and a phone (npm run test:visual).
    { name: 'visual-desktop', ...visual, use: { ...visual.use, viewport: { width: 1440, height: 960 } } },
    { name: 'visual-mobile', ...visual, use: { ...visual.use, viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true } },
    // Sign-in, Explore and Catalogs in Firefox and WebKit (npm run test:browsers).
    { name: 'firefox', testDir: './specs/browsers', use: { ...devices['Desktop Firefox'], viewport: { width: 1280, height: 900 }, launchOptions: {} } },
    { name: 'webkit', testDir: './specs/browsers', use: { ...devices['Desktop Safari'], viewport: { width: 1280, height: 900 }, launchOptions: {} } },
  ],
});
