import { expect, request, test } from '@playwright/test';
import { ADMIN, API_URL, MAYA } from '../support/env';
import { Api, login, slot, unique } from '../support/helpers';

test.describe('Security', () => {
  test('form posts without an anti-forgery token are rejected @readonly', async ({ page }) => {
    await login(page, MAYA);
    const res = await page.request.post('/Account/Logout', { maxRedirects: 0 });
    expect(res.status()).toBe(400);
    await page.goto('/Reservations');
    await expect(page.getByRole('heading', { name: 'My reservations' })).toBeVisible();
  });

  test('API refuses requests without a token @readonly', async () => {
    const anon = await request.newContext({ baseURL: API_URL });
    for (const path of ['/api/venues', '/api/reservations/mine', '/api/admin/reservations']) {
      expect((await anon.get(path)).status(), path).toBe(401);
    }
    await anon.dispose();
  });

  test('API refuses a tampered token @readonly', async () => {
    const forged = await request.newContext({ baseURL: API_URL, extraHTTPHeaders: { Authorization: 'Bearer eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJ4Iiwicm9sZSI6IkFkbWluIn0.invalid-signature' } });
    expect((await forged.get('/api/venues')).status()).toBe(401);
    await forged.dispose();
  });

  test('a member token cannot use admin API endpoints @readonly', async () => {
    const maya = await Api.as(MAYA);
    expect((await maya.ctx.get('/api/admin/reservations')).status()).toBe(403);
    expect((await maya.ctx.post('/api/venues', { data: { name: 'Nope', location: 'x', capacity: 1, categoryId: 1 } })).status()).toBe(403);
    await maya.dispose();
  });

  test('user-entered text is shown as text, not run as HTML', async ({ page }) => {
    const admin = await Api.as(ADMIN);
    const venue = await admin.createVenue(unique('XSS Hall'));
    await admin.dispose();
    const payload = `<img src=x onerror="window.__xss=1"> ${unique('xss')}`;
    const maya = await Api.as(MAYA);
    await maya.requestReservation(venue.id, payload.slice(0, 100), slot(60, 10));
    await maya.dispose();

    await login(page, MAYA);
    await page.goto('/Reservations');
    await expect(page.getByText('<img src=x onerror="window.__xss=1">', { exact: false }).first()).toBeVisible();
    expect(await page.evaluate(() => (window as unknown as { __xss?: number }).__xss)).toBeUndefined();
  });
});
