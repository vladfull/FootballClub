import { defineConfig } from '@playwright/test';

/**
 * Конфігурація e2e. Тести працюють проти запущеного `docker compose up` (staff-web :5173, Gateway/Identity :5000).
 * Параметри середовища: STAFF_URL (за замовчуванням http://localhost:5173), CHROMIUM_HOST_MAP (див. README — для запуску в контейнері).
 */
export default defineConfig({
  testDir: './specs',
  timeout: 60_000,
  workers: 1,
  retries: 0,
  reporter: [['list']],
  use: {
    baseURL: process.env.STAFF_URL ?? 'http://localhost:5173',
    trace: 'off',
    launchOptions: {
      args: process.env.CHROMIUM_HOST_MAP ? [`--host-resolver-rules=${process.env.CHROMIUM_HOST_MAP}`] : [],
    },
  },
  projects: [{ name: 'chromium', use: { browserName: 'chromium' } }],
});
