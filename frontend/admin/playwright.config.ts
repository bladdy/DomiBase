import { defineConfig } from "@playwright/test";

// End-to-end screenshot run. Requires the panel dev server (npm run dev) and
// the API stack to be reachable at the configured base URL.
export default defineConfig({
  testDir: "./tests",
  use: {
    baseURL: "http://127.0.0.1:5190"
  }
});
