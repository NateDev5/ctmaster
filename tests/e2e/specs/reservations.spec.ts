import { expect, test, type Page } from '@playwright/test';
import { ADMIN, LIAM, MAYA } from '../support/env';
import { Api, hoursFromNow, inputValue, login, slot, unique, venueWithApprovedBooking, type Slot } from '../support/helpers';

async function openRequestForm(page: Page, venueName: string) {
  await page.getByLabel('Search').fill(venueName);
  await page.getByRole('button', { name: 'Search' }).click();
  await page.locator('.cards article', { hasText: venueName }).getByRole('link', { name: 'Request reservation' }).click();
  await expect(page.getByRole('heading', { name: 'Request a reservation' })).toBeVisible();
}

async function submitRequest(page: Page, title: string, s: Slot, notes = '') {
  await page.getByLabel('Event title').fill(title);
  await page.getByLabel('Start (UTC)').fill(inputValue(s.start));
  await page.getByLabel('End (UTC)').fill(inputValue(s.end));
  if (notes) await page.getByLabel('Notes').fill(notes);
  await page.getByRole('button', { name: 'Submit request' }).click();
}

const reservationCard = (page: Page, title: string) => page.locator('.cards article', { hasText: title });

async function newVenue(label = 'Room') {
  const admin = await Api.as(ADMIN);
  const venue = await admin.createVenue(unique(label));
  await admin.dispose();
  return venue;
}

test.describe('Member reservations', () => {
  test('member requests a slot and sees it pending in My reservations', async ({ page }) => {
    const venue = await newVenue();
    const title = unique('Club meeting');
    await login(page, MAYA);
    await openRequestForm(page, venue.name);
    await submitRequest(page, title, slot(30, 15), 'Projector needed');

    await expect(page).toHaveURL(/\/Reservations/);
    await expect(page.getByText('Reservation requested.')).toBeVisible();
    const card = reservationCard(page, title);
    await expect(card.locator('.status')).toHaveText('Pending');
    await expect(card).toContainText(venue.name);
    await expect(card).toContainText('Projector needed');
    await expect(card).toContainText('UTC');
  });

  test('times entered are kept in UTC', async ({ page }) => {
    const venue = await newVenue();
    const title = unique('UTC check');
    const s = slot(31, 9);
    await login(page, MAYA);
    await openRequestForm(page, venue.name);
    await submitRequest(page, title, s);
    const day = s.start.toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric', timeZone: 'UTC' });
    await expect(reservationCard(page, title)).toContainText(`${day} 09:00`);
  });

  test('end time before start time is refused', async ({ page }) => {
    const venue = await newVenue();
    const s = slot(30, 15);
    await login(page, MAYA);
    await openRequestForm(page, venue.name);
    await submitRequest(page, unique('Backwards'), { start: s.end, end: s.start });
    await expect(page.locator('.error')).toContainText('End must follow start.');
  });

  test('a start time in the past is refused', async ({ page }) => {
    const venue = await newVenue();
    await login(page, MAYA);
    await openRequestForm(page, venue.name);
    await submitRequest(page, unique('Yesterday'), slot(-1, 10));
    await expect(page.locator('.error')).toContainText('The start time must be in the future.');
  });

  test('a title shorter than 3 characters is refused', async ({ page }) => {
    const venue = await newVenue();
    await login(page, MAYA);
    await openRequestForm(page, venue.name);
    await submitRequest(page, 'ab', slot(30, 15));
    await expect(page.locator('.error')).toContainText('Title');
    await expect(page).toHaveURL(/\/Reservations\/Create/);
  });

  test('missing times are refused', async ({ page }) => {
    const venue = await newVenue();
    await login(page, MAYA);
    await openRequestForm(page, venue.name);
    await page.getByLabel('Event title').fill(unique('No times'));
    await page.getByRole('button', { name: 'Submit request' }).click();
    await expect(page.locator('.error')).toContainText('StartTime');
  });

  test('a request overlapping an approved reservation is refused', async ({ page }) => {
    const booked = slot(32, 14, 3);
    const { venue } = await venueWithApprovedBooking(booked);
    await login(page, LIAM);
    await openRequestForm(page, venue.name);
    await submitRequest(page, unique('Clash'), slot(32, 15, 1));
    await expect(page.locator('.error')).toContainText(`${venue.name} is already booked for part of this time slot.`);
  });

  test('a request that only partly overlaps an approved reservation is refused', async ({ page }) => {
    const booked = slot(33, 14, 2);
    const { venue } = await venueWithApprovedBooking(booked);
    await login(page, LIAM);
    await openRequestForm(page, venue.name);
    await submitRequest(page, unique('Partial clash'), slot(33, 15, 2));
    await expect(page.locator('.error')).toContainText('is already booked');
  });

  test('a request right after an approved reservation (touching, not overlapping) is accepted', async ({ page }) => {
    const booked = slot(34, 14, 2);
    const { venue } = await venueWithApprovedBooking(booked);
    await login(page, LIAM);
    await openRequestForm(page, venue.name);
    await submitRequest(page, unique('Back to back'), slot(34, 16, 2));
    await expect(page.getByText('Reservation requested.')).toBeVisible();
  });

  test('a request overlapping only a pending request is accepted', async ({ page }) => {
    const venue = await newVenue();
    const s = slot(35, 14, 2);
    const maya = await Api.as(MAYA);
    await maya.requestReservation(venue.id, unique('Pending first'), s);
    await maya.dispose();
    await login(page, LIAM);
    await openRequestForm(page, venue.name);
    await submitRequest(page, unique('Pending second'), s);
    await expect(page.getByText('Reservation requested.')).toBeVisible();
  });

  test('the request form lists existing bookings for the venue', async ({ page }) => {
    const { venue } = await venueWithApprovedBooking(slot(5, 14, 2));
    await login(page, LIAM);
    await openRequestForm(page, venue.name);
    const panel = page.locator('section.panel', { hasText: 'Existing requests' });
    await expect(panel).toContainText('Approved');
  });

  test('an inactive venue does not accept requests, even by direct link', async ({ page }) => {
    const admin = await Api.as(ADMIN);
    const venue = await admin.createVenue(unique('Inactive'), { isActive: false });
    await admin.dispose();
    await login(page, MAYA);
    await page.goto(`/Reservations/Create/${venue.id}`);
    await submitRequest(page, unique('Should fail'), slot(30, 10));
    await expect(page.locator('.error')).toContainText(`${venue.name} is not accepting reservations.`);
  });

  test('cancelling more than 48 hours ahead works', async ({ page }) => {
    const venue = await newVenue();
    const title = unique('Cancel me');
    const maya = await Api.as(MAYA);
    await maya.requestReservation(venue.id, title, slot(20, 12));
    await maya.dispose();

    await login(page, MAYA);
    await page.goto('/Reservations');
    await reservationCard(page, title).getByRole('button', { name: 'Cancel reservation' }).click();
    await expect(page.getByText('Reservation cancelled.')).toBeVisible();
    await expect(reservationCard(page, title).locator('.status')).toHaveText('Cancelled');
    await expect(reservationCard(page, title).getByRole('button', { name: 'Cancel reservation' })).toHaveCount(0);
  });

  test('an approved reservation can also be cancelled more than 48 hours ahead', async ({ page }) => {
    const { title } = await venueWithApprovedBooking(slot(21, 12));
    await login(page, MAYA);
    await page.goto('/Reservations');
    await reservationCard(page, title).getByRole('button', { name: 'Cancel reservation' }).click();
    await expect(reservationCard(page, title).locator('.status')).toHaveText('Cancelled');
  });

  test('inside the 48-hour window there is no cancel button and the API refuses', async ({ page }) => {
    const venue = await newVenue();
    const title = unique('Too late');
    const maya = await Api.as(MAYA);
    const { id } = await maya.requestReservation(venue.id, title, hoursFromNow(24));

    await login(page, MAYA);
    await page.goto('/Reservations');
    await expect(reservationCard(page, title)).toBeVisible();
    await expect(reservationCard(page, title).getByRole('button', { name: 'Cancel reservation' })).toHaveCount(0);

    const res = await maya.ctx.post(`/api/reservations/${id}/cancel`);
    expect(res.status()).toBeGreaterThanOrEqual(400);
    expect(await res.text()).toContain('at least 48 hours before the event');
    await maya.dispose();
  });

  test('a member cannot cancel someone else’s reservation', async () => {
    const venue = await newVenue();
    const maya = await Api.as(MAYA);
    const { id } = await maya.requestReservation(venue.id, unique('Not yours'), slot(25, 10));
    await maya.dispose();
    const liam = await Api.as(LIAM);
    const res = await liam.ctx.post(`/api/reservations/${id}/cancel`);
    expect(res.status()).toBe(403);
    await liam.dispose();
  });

  test('My reservations only shows the signed-in member’s own reservations', async ({ page }) => {
    const venue = await newVenue();
    const title = unique('Liam only');
    const liam = await Api.as(LIAM);
    await liam.requestReservation(venue.id, title, slot(26, 10));
    await liam.dispose();
    await login(page, MAYA);
    await page.goto('/Reservations');
    await expect(page.getByRole('heading', { name: 'My reservations' })).toBeVisible();
    await expect(reservationCard(page, title)).toHaveCount(0);
  });
});
