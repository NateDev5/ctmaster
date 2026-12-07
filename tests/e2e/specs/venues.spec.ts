import { expect, test } from '@playwright/test';
import { ADMIN, MAYA } from '../support/env';
import { Api, dateValue, login, slot, unique, venueWithApprovedBooking } from '../support/helpers';

const cards = (page: import('@playwright/test').Page) => page.locator('.cards article');

test.describe('Venue browsing and search', () => {
  test('lists the seeded venues @readonly', async ({ page }) => {
    await login(page, MAYA);
    expect(await cards(page).count()).toBeGreaterThanOrEqual(20);
    for (const name of ['Main Auditorium', 'Gymnasium A', 'Conference Hall 1', 'Central Quad']) {
      await expect(page.getByRole('heading', { name, exact: true })).toBeVisible();
    }
  });

  test('search by name matches part of the name, ignoring case @readonly', async ({ page }) => {
    await login(page, MAYA);
    await page.getByLabel('Search').fill('gym');
    await page.getByRole('button', { name: 'Search' }).click();
    const names = await cards(page).locator('h2').allTextContents();
    expect(names.length).toBeGreaterThan(0);
    for (const name of names) expect(name.toLowerCase()).toContain('gym');
  });

  test('category filter shows only that category @readonly', async ({ page }) => {
    await login(page, MAYA);
    await page.getByLabel('Category').selectOption({ label: 'Studios' });
    await page.getByRole('button', { name: 'Search' }).click();
    const categories = await cards(page).locator('.eyebrow').allTextContents();
    expect(categories.length).toBeGreaterThan(0);
    for (const c of categories) expect(c).toBe('Studios');
  });

  test('search with no match says so @readonly', async ({ page }) => {
    await login(page, MAYA);
    await page.getByLabel('Search').fill('zzz-no-such-venue');
    await page.getByRole('button', { name: 'Search' }).click();
    await expect(page.getByText('No venues match your search.')).toBeVisible();
    await expect(cards(page)).toHaveCount(0);
  });

  test('Clear resets the filters @readonly', async ({ page }) => {
    await login(page, MAYA);
    const all = await cards(page).count();
    await page.getByLabel('Search').fill('gym');
    await page.getByRole('button', { name: 'Search' }).click();
    await page.getByRole('link', { name: 'Clear' }).click();
    await expect(page.getByLabel('Search')).toHaveValue('');
    await expect(cards(page)).toHaveCount(all);
  });

  test('members (and the admin, who is also a member) can request a reservation @readonly', async ({ page }) => {
    await login(page, MAYA);
    await expect(page.getByRole('link', { name: 'Request reservation' }).first()).toBeVisible();
    await page.getByRole('button', { name: 'Sign out' }).click();
    await login(page, ADMIN);
    await expect(page.getByRole('link', { name: 'Request reservation' }).first()).toBeVisible();
  });

  test('date filter hides a venue that is booked that day and shows it on a free day', async ({ page }) => {
    const busy = slot(40, 14, 3);
    const { venue } = await venueWithApprovedBooking(busy);
    await login(page, MAYA);

    await page.getByLabel('Search').fill(venue.name);
    await page.getByLabel('Available date (UTC)').fill(dateValue(busy.start));
    await page.getByRole('button', { name: 'Search' }).click();
    await expect(page.getByRole('heading', { name: venue.name })).toHaveCount(0);

    await page.getByLabel('Available date (UTC)').fill(dateValue(slot(41, 0).start));
    await page.getByRole('button', { name: 'Search' }).click();
    await expect(page.getByRole('heading', { name: venue.name })).toBeVisible();
  });

  test('a pending request does not hide a venue from the date filter', async ({ page }) => {
    const admin = await Api.as(ADMIN);
    const venue = await admin.createVenue(unique('Pending Hall'));
    const maya = await Api.as(MAYA);
    const s = slot(42, 10);
    await maya.requestReservation(venue.id, unique('pending only'), s);
    await Promise.all([admin.dispose(), maya.dispose()]);

    await login(page, MAYA);
    await page.getByLabel('Search').fill(venue.name);
    await page.getByLabel('Available date (UTC)').fill(dateValue(s.start));
    await page.getByRole('button', { name: 'Search' }).click();
    await expect(page.getByRole('heading', { name: venue.name })).toBeVisible();
  });

  test('inactive venues are hidden from members', async ({ page }) => {
    const admin = await Api.as(ADMIN);
    const venue = await admin.createVenue(unique('Closed Hall'), { isActive: false });
    await admin.dispose();
    await login(page, MAYA);
    await page.getByLabel('Search').fill(venue.name);
    await page.getByRole('button', { name: 'Search' }).click();
    await expect(page.getByText('No venues match your search.')).toBeVisible();
  });
});
