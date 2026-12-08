import { test, expect } from '@playwright/test';

const BASE_URL = 'http://127.0.0.1:5190';

// Helper to wait for app to be ready
async function waitForApp(page: any) {
  // Wait for either login gate or main app to appear
  await page.waitForSelector('[data-testid="app"], .gate, .topbar', { state: 'visible', timeout: 10000 });
}

// Test 1: Screenshot login page
test('screenshot login page', async ({ page }) => {
  await page.goto(BASE_URL);
  await waitForApp(page);
  await page.screenshot({ path: 'tests/screenshots/login-page.png', fullPage: true });
  console.log('✓ Login page screenshot captured');
});

// Test 2: Screenshot after login (requires valid credentials)
// This test will just show the app structure when not authenticated
test('screenshot unauthenticated app', async ({ page }) => {
  await page.goto(BASE_URL);
  await waitForApp(page);
  // Take screenshot of the login gate
  const loginGate = page.locator('.gate');
  await expect(loginGate).toBeVisible();
  await page.screenshot({ path: 'tests/screenshots/unauthenticated.png', fullPage: true });
  console.log('✓ Unauthenticated app screenshot captured');
});

// Test 3: Screenshot projects section
test('screenshot projects section', async ({ page }) => {
  await page.goto(BASE_URL);
  await waitForApp(page);
  // Navigate to projects section
  const projectsLink = page.locator('text=Proyectos');
  if (await projectsLink.isVisible()) {
    await projectsLink.click();
    await page.waitForLoadState('networkidle');
  }
  await page.screenshot({ path: 'tests/screenshots/projects-section.png', fullPage: true });
  console.log('✓ Projects section screenshot captured');
});

// Test 4: Screenshot connection section
test('screenshot connection section', async ({ page }) => {
  await page.goto(BASE_URL);
  await waitForApp(page);
  // Navigate to connection section
  const connectionLink = page.locator('text=Conexión');
  if (await connectionLink.isVisible()) {
    await connectionLink.click();
    await page.waitForLoadState('networkidle');
  }
  await page.screenshot({ path: 'tests/screenshots/connection-section.png', fullPage: true });
  console.log('✓ Connection section screenshot captured');
});

// Test 5: Full page screenshot
test('full page screenshot', async ({ page }) => {
  await page.goto(BASE_URL);
  await waitForApp(page);
  await page.screenshot({ path: 'tests/screenshots/full-page.png', fullPage: true });
  console.log('✓ Full page screenshot captured');
});
