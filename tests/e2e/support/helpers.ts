import { expect, request, type APIRequestContext, type Page } from '@playwright/test';
import { ADMIN, API_URL, MAYA, PASSWORD } from './env';

export const unique = (label: string) => `E2E ${label} ${Date.now().toString(36)}${Math.floor(Math.random() * 1e4)}`;

export async function login(page: Page, email: string) {
  await page.goto('/Account/Login');
  await page.getByLabel('Email').fill(email);
  await page.getByLabel('Password').fill(PASSWORD);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'Explore campus venues' })).toBeVisible();
}

export async function logout(page: Page) {
  await page.getByRole('button', { name: 'Sign out' }).click();
  await expect(page.getByRole('heading', { name: 'Welcome back.' })).toBeVisible();
}

export async function flash(page: Page) {
  return page.locator('p.success, p.error[role=alert]').first();
}

export type Slot = { start: Date; end: Date };

// Whole UTC hours, so values round-trip through datetime-local inputs and the API unchanged.
export function slot(daysAhead: number, hourUtc: number, hours = 2): Slot {
  const start = new Date();
  start.setUTCHours(0, 0, 0, 0);
  start.setUTCDate(start.getUTCDate() + daysAhead);
  start.setUTCHours(hourUtc);
  return { start, end: new Date(start.getTime() + hours * 3_600_000) };
}

export function hoursFromNow(hours: number, length = 1): Slot {
  const start = new Date(Date.now() + hours * 3_600_000);
  start.setUTCMinutes(0, 0, 0);
  return { start, end: new Date(start.getTime() + length * 3_600_000) };
}

export const iso = (d: Date) => d.toISOString().replace('.000Z', 'Z');
export const inputValue = (d: Date) => d.toISOString().slice(0, 16);
export const dateValue = (d: Date) => d.toISOString().slice(0, 10);

export class Api {
  private constructor(readonly ctx: APIRequestContext) {}

  static async as(email: string) {
    const anon = await request.newContext({ baseURL: API_URL });
    const res = await anon.post('/api/auth/token', { data: { email, password: PASSWORD } });
    expect(res.status(), await res.text()).toBe(200);
    const { accessToken } = await res.json();
    await anon.dispose();
    return new Api(await request.newContext({ baseURL: API_URL, extraHTTPHeaders: { Authorization: `Bearer ${accessToken}` } }));
  }

  async categoryId(name = 'Studios') {
    const all: { id: number; name: string }[] = await (await this.ctx.get('/api/categories')).json();
    return all.find(c => c.name === name)!.id;
  }

  async createVenue(name: string, overrides: Record<string, unknown> = {}) {
    const res = await this.ctx.post('/api/venues', {
      data: { name, description: 'Created by the end-to-end tests.', location: 'Test Wing T-1', capacity: 40, categoryId: await this.categoryId(), isActive: true, ...overrides },
    });
    expect(res.status(), await res.text()).toBe(201);
    return (await res.json()) as { id: number; name: string };
  }

  async requestReservation(venueId: number, title: string, s: Slot) {
    const res = await this.ctx.post('/api/reservations', { data: { venueId, title, startTime: iso(s.start), endTime: iso(s.end) } });
    expect(res.status(), await res.text()).toBe(201);
    return (await res.json()) as { id: number };
  }

  async approve(id: number) {
    const res = await this.ctx.post(`/api/admin/reservations/${id}/approve`);
    expect(res.status(), await res.text()).toBe(200);
  }

  async dispose() {
    await this.ctx.dispose();
  }
}

export async function venueWithApprovedBooking(s: Slot, title = unique('approved booking')) {
  const admin = await Api.as(ADMIN);
  const venue = await admin.createVenue(unique('Hall'));
  const maya = await Api.as(MAYA);
  const booking = await maya.requestReservation(venue.id, title, s);
  await admin.approve(booking.id);
  await Promise.all([admin.dispose(), maya.dispose()]);
  return { venue, title, bookingId: booking.id };
}
