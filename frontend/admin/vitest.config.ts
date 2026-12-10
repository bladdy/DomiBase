import { defineConfig } from "vitest/config";

// Unit tests only. End-to-end screenshot tests live in tests/ and run under
// Playwright (`npm run test:e2e`); without this include Vitest picks them up
// and fails because they cannot be executed by the Vitest runner.
export default defineConfig({
  test: {
    include: ["src/**/*.test.ts"]
  }
});
