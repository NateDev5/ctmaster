import { expect, test, type Page } from '@playwright/test';
import { ADMIN, LIAM, MAYA } from '../support/env';
import { Api, login, slot, unique } from '../support/helpers';

const venueRow = (page: Page, name: string) => page.locator('tbody tr', { has: page.getByRole('cell', { name, exact: true }) });
const requestRow = (page: Page, title: string) => page.locator('tbody tr', { hasText: title });

async function fillVenueForm(page: Page, v: { name: string; location?: string; capacity?: string; category?: string; description?: string }) {
  await page.getByLabel('Name').fill(v.name);
  if (v.description !== undefined) await page.getByLabel('Description').fill(v.description);
  await page.getByLabel('Location').fill(v.location ?? 'Test Wing T-2');
  await page.getByLabel('Capacity').fill(v.capacity ?? '25');
  await page.getByLabel('Category').selectOption({ label: v.category ?? 'Lounges' });
}

async function pendingRequest(venueTitle = 'Room') {
  const admin = await Api.as(ADMIN);
  const venue = await admin.createVenue(unique(venueTitle));
  await admin.dispose();
  const maya = await Api.as(MAYA);
  const title = unique('Needs review');
  const { id } = await maya.requestReservation(venue.id, title, slot(45, 13));
  await maya.dispose();
  return { venue, title, id };
}

test.describe('Admin: venue management', () => {
  test('admin adds a venue and members can find it', async ({ page }) => {
    const name = unique('New Lounge');
    await login(page, ADMIN);
    await page.goto('/Admin/Venues');
    await page.getByRole('link', { name: 'Add venue' }).click();
    await expect(page.getByRole('heading', { name: 'Add venue' })).toBeVisible();
    await fillVenueForm(page, { name, description: 'A quiet lounge.', capacity: '30' });
    await page.getByRole('button', { name: 'Save venue' }).click();

    await expect(page.getByText('Venue saved.')).toBeVisible();
    await expect(venueRow(page, name)).toContainText('30');
    await expect(venueRow(page, name)).toContainText('Active');

    await page.getByRole('button', { name: 'Sign out' }).click();
    await login(page, MAYA);
    await page.getByLabel('Search').fill(name);
    await page.getByRole('button', { name: 'Search' }).click();
    const card = page.locator('.cards article', { hasText: name });
    await expect(card).toContainText('Lounges');
    await expect(card).toContainText('A quiet lounge.');
    await expect(card).toContainText('30 people');
  });

  test('venue form validates required fields and ranges', async ({ page }) => {
    await login(page, ADMIN);
    await page.goto('/Admin/Edit');
    await page.getByLabel('Capacity').fill('0');
    await page.getByRole('button', { name: 'Save venue' }).click();
    const errors = page.locator('.error');
    await expect(errors).toContainText('Name');
    await expect(errors).toContainText('Location');
    await expect(errors).toContainText('Capacity');
    await expect(errors).toContainText('CategoryId');
  });

  test('a duplicate venue name is refused', async ({ page }) => {
    await login(page, ADMIN);
    await page.goto('/Admin/Edit');
    await fillVenueForm(page, { name: 'Main Auditorium' });
    await page.getByRole('button', { name: 'Save venue' }).click();
    await expect(page.locator('.error')).toContainText("A venue named 'Main Auditorium' already exists.");
  });

  test('admin edits a venue', async ({ page }) => {
    const admin = await Api.as(ADMIN);
    const venue = await admin.createVenue(unique('Editable'));
    await admin.dispose();
    await login(page, ADMIN);
    await page.goto('/Admin/Venues');
    await venueRow(page, venue.name).getByRole('link', { name: 'Edit' }).click();
    await expect(page.getByRole('heading', { name: 'Edit venue' })).toBeVisible();
    await expect(page.getByLabel('Name')).toHaveValue(venue.name);
    await page.getByLabel('Capacity').fill('123');
    await page.getByLabel('Location').fill('North Wing N-9');
    await page.getByRole('button', { name: 'Save venue' }).click();
    await expect(page.getByText('Venue saved.')).toBeVisible();
    await expect(venueRow(page, venue.name)).toContainText('123');
    await expect(venueRow(page, venue.name)).toContainText('North Wing N-9');
  });

  test('admin deactivates and reactivates a venue', async ({ page }) => {
    const admin = await Api.as(ADMIN);
    const venue = await admin.createVenue(unique('Toggle'));
    await admin.dispose();
    await login(page, ADMIN);
    await page.goto('/Admin/Venues');

    await venueRow(page, venue.name).getByRole('link', { name: 'Edit' }).click();
    await page.getByLabel('Active (accepts bookings)').uncheck();
    await page.getByRole('button', { name: 'Save venue' }).click();
    await expect(venueRow(page, venue.name)).toContainText('Inactive');

    await page.getByRole('link', { name: 'Explore venues' }).click();
    await page.getByLabel('Search').fill(venue.name);
    await page.getByRole('button', { name: 'Search' }).click();
    await expect(page.getByText('No venues match your search.')).toBeVisible();

    await page.goto('/Admin/Venues');
    await venueRow(page, venue.name).getByRole('link', { name: 'Edit' }).click();
    await page.getByLabel('Active (accepts bookings)').check();
    await page.getByRole('button', { name: 'Save venue' }).click();
    await expect(venueRow(page, venue.name)).toContainText('Active');
  });
});

test.describe('Admin: reservation requests', () => {
  test('requests list shows the member and the venue', async ({ page }) => {
    const { venue, title } = await pendingRequest();
    await login(page, ADMIN);
    await page.goto('/Admin/Requests');
    const row = requestRow(page, title);
    await expect(row).toContainText(venue.name);
    await expect(row).toContainText('Maya Chen');
    await expect(row).toContainText('Pending');
  });

  test('admin approves a request and the member sees it approved', async ({ page }) => {
    const { title } = await pendingRequest();
    await login(page, ADMIN);
    await page.goto('/Admin/Requests');
    await requestRow(page, title).getByRole('button', { name: 'Approve' }).click();
    await expect(page.getByText('Request updated.')).toBeVisible();
    await expect(requestRow(page, title)).toContainText('Approved');
    await expect(requestRow(page, title).getByRole('button')).toHaveCount(0);

    await page.getByRole('button', { name: 'Sign out' }).click();
    await login(page, MAYA);
    await page.goto('/Reservations');
    await expect(page.locator('.cards article', { hasText: title }).locator('.status')).toHaveText('Approved');
  });

  test('admin rejects a request and the member sees it rejected', async ({ page }) => {
    const { title } = await pendingRequest();
    await login(page, ADMIN);
    await page.goto('/Admin/Requests');
    await requestRow(page, title).getByRole('button', { name: 'Reject' }).click();
    await expect(requestRow(page, title)).toContainText('Rejected');

    await page.getByRole('button', { name: 'Sign out' }).click();
    await login(page, MAYA);
    await page.goto('/Reservations');
    const card = page.locator('.cards article', { hasText: title });
    await expect(card.locator('.status')).toHaveText('Rejected');
    await expect(card.getByRole('button', { name: 'Cancel reservation' })).toHaveCount(0);
  });

  test('approving the second of two overlapping requests is refused', async ({ page }) => {
    const admin = await Api.as(ADMIN);
    const venue = await admin.createVenue(unique('Contested'));
    await admin.dispose();
    const maya = await Api.as(MAYA);
    const liam = await Api.as(LIAM);
    const first = unique('First come');
    const second = unique('Second come');
    await maya.requestReservation(venue.id, first, slot(50, 18, 2));
    await liam.requestReservation(venue.id, second, slot(50, 19, 2));
    await Promise.all([maya.dispose(), liam.dispose()]);

    await login(page, ADMIN);
    await page.goto('/Admin/Requests');
    await requestRow(page, first).getByRole('button', { name: 'Approve' }).click();
    await expect(requestRow(page, first)).toContainText('Approved');
    await requestRow(page, second).getByRole('button', { name: 'Approve' }).click();
    await expect(page.getByRole('alert')).toContainText(`${venue.name} already has an approved reservation that overlaps this request.`);
    await expect(requestRow(page, second)).toContainText('Pending');
  });

  test('a cancelled request can no longer be approved', async () => {
    const { id } = await pendingRequest();
    const maya = await Api.as(MAYA);
    expect((await maya.ctx.post(`/api/reservations/${id}/cancel`)).status()).toBe(200);
    await maya.dispose();
    const admin = await Api.as(ADMIN);
    const res = await admin.ctx.post(`/api/admin/reservations/${id}/approve`);
    expect(res.status()).toBeGreaterThanOrEqual(400);
    expect(await res.text()).toContain('Only pending requests can be approved');
    await admin.dispose();
  });
});

test.describe('Admin: calendar', () => {
  test('calendar shows the current month and navigates between months @readonly', async ({ page }) => {
    const month = (d: Date) => d.toLocaleDateString('en-US', { month: 'long', year: 'numeric', timeZone: 'UTC' });
    const now = new Date();
    const next = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() + 1, 1));
    await login(page, ADMIN);
    await page.goto('/Admin/Calendar');
    await expect(page.locator('.calendarhead h2')).toHaveText(month(now));
    await page.getByRole('link', { name: 'Next' }).click();
    await expect(page.locator('.calendarhead h2')).toHaveText(month(next));
    await page.getByRole('link', { name: 'Previous' }).click();
    await page.getByRole('link', { name: 'Previous' }).click();
    await expect(page.locator('.calendarhead h2')).toHaveText(month(new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() - 1, 1))));
  });

  test('calendar shows approved and pending reservations on their day', async ({ page }) => {
    const { title, id } = await pendingRequest();
    const s = slot(45, 13);
    await login(page, ADMIN);
    await page.goto(`/Admin/Calendar?year=${s.start.getUTCFullYear()}&month=${s.start.getUTCMonth() + 1}`);
    const day = page.locator('.calendar .day:not(.muted)', { has: page.locator('b', { hasText: new RegExp(`^${s.start.getUTCDate()}$`) }) });
    await expect(day).toContainText(`${title} · Pending`);

    const admin = await Api.as(ADMIN);
    await admin.approve(id);
    await admin.dispose();
    await page.reload();
    await expect(day).toContainText(`${title} · Approved`);
  });

  test('an invalid month is rejected @readonly', async ({ page }) => {
    await login(page, ADMIN);
    const res = await page.goto('/Admin/Calendar?year=2026&month=13');
    expect(res!.status()).toBe(400);
  });
});
