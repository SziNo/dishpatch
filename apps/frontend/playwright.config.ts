import { defineConfig, devices } from "@playwright/test";

/** The production build, under the strict CSP, against the local stack (scripts/browser-check.sh). */
export default defineConfig({
  testDir: "e2e",
  workers: 1, // the tests share the demo customers
  timeout: 45_000,
  expect: { timeout: 15_000 },
  forbidOnly: !!process.env["CI"],
  reporter: "list",
  use: {
    actionTimeout: 10_000,
    baseURL: "http://localhost:5173",
    screenshot: "only-on-failure",
    // On a developer's machine the tests would keep the graphics card busy for nothing.
    launchOptions: { args: process.env["CI"] ? [] : ["--disable-gpu"] },
  },
  projects: [{ name: "desktop", use: devices["Desktop Chrome"] }],
  webServer: {
    command: "npm run preview",
    url: "http://localhost:5173",
    reuseExistingServer: false,
  },
});
