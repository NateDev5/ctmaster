import { expect, test } from '@playwright/test';
import { ADMIN, MAYA, PASSWORD } from '../support/env';
import { login, logout } from '../support/helpers';

test.describe('Authentication and access control', () => {
  for (const path of ['/Venues', '/Reservations', '/Admin/Venues', '/Admin/Requests', '/Admin/Calendar']) {
    test(`anonymous visitor is sent to login from ${path} @readonly`, async ({ page }) => {
      await page.goto(path);
      await expect(page).toHaveURL(/\/Account\/Login/);
      await expect(page.getByRole('heading', { name: 'Welcome back.' })).toBeVisible();
    });
  }

  test('wrong password is rejected with a clear message @readonly', async ({ page }) => {
    await page.goto('/Account/Login');
    await page.getByLabel('Email').fill(ADMIN);
    await page.getByLabel('Password').fill(`${PASSWORD}-wrong`);
    await page.getByRole('button', { name: 'Sign in' }).click();
    await expect(page.getByText('Invalid email or password.')).toBeVisible();
    await expect(page).toHaveURL(/\/Account\/Login/);
  });

  test('unknown user is rejected with the same message @readonly', async ({ page }) => {
    await page.goto('/Account/Login');
    await page.getByLabel('Email').fill('nobody@ctmaster.local');
    await page.getByLabel('Password').fill(PASSWORD);
    await page.getByRole('button', { name: 'Sign in' }).click();
    await expect(page.getByText('Invalid email or password.')).toBeVisible();
  });

  test('empty login form shows validation errors @readonly', async ({ page }) => {
    await page.goto('/Account/Login');
    await page.getByRole('button', { name: 'Sign in' }).click();
    await expect(page.locator('.error')).toContainText('Email');
    await expect(page.locator('.error')).toContainText('Password');
  });

  test('member sees member navigation only @readonly', async ({ page }) => {
    await login(page, MAYA);
    const nav = page.locator('header nav');
    await expect(nav.getByRole('link', { name: 'My reservations' })).toBeVisible();
    await expect(nav.getByRole('link', { name: 'Manage venues' })).toHaveCount(0);
    await expect(nav.getByRole('link', { name: 'Requests' })).toHaveCount(0);
    await expect(nav.getByRole('link', { name: 'Calendar' })).toHaveCount(0);
  });

  test('admin (seeded with Admin and Member roles) sees admin and member navigation @readonly', async ({ page }) => {
    await login(page, ADMIN);
    const nav = page.locator('header nav');
    await expect(nav.getByRole('link', { name: 'Manage venues' })).toBeVisible();
    await expect(nav.getByRole('link', { name: 'Requests' })).toBeVisible();
    await expect(nav.getByRole('link', { name: 'Calendar' })).toBeVisible();
    await expect(nav.getByRole('link', { name: 'My reservations' })).toBeVisible();
  });

  for (const path of ['/Admin/Venues', '/Admin/Requests', '/Admin/Calendar', '/Admin/Edit']) {
    test(`member is denied ${path} @readonly`, async ({ page }) => {
      await login(page, MAYA);
      await page.goto(path);
      await expect(page).toHaveURL(/\/Account\/Denied/);
      await expect(page.getByText('You do not have permission to access this page.')).toBeVisible();
    });
  }

  test('admin can also use the member reservation pages @readonly', async ({ page }) => {
    await login(page, ADMIN);
    await page.goto('/Reservations');
    await expect(page.getByRole('heading', { name: 'My reservations' })).toBeVisible();
  });

  test('sign out ends the session @readonly', async ({ page }) => {
    await login(page, MAYA);
    await logout(page);
    await page.goto('/Reservations');
    await expect(page).toHaveURL(/\/Account\/Login/);
  });

  test('a forged session cookie is not accepted @readonly', async ({ page, context, baseURL }) => {
    await context.addCookies([{ name: '.AspNetCore.Cookies', value: 'CfDJ8forged-cookie-value', url: baseURL! }]);
    await page.goto('/Venues');
    await expect(page).toHaveURL(/\/Account\/Login/);
  });

  test('login cookie is HttpOnly, and Secure over HTTPS @readonly', async ({ page, context, baseURL }) => {
    await login(page, MAYA);
    const cookie = (await context.cookies()).find(c => c.name === '.AspNetCore.Cookies');
    expect(cookie, 'login cookie').toBeTruthy();
    expect(cookie!.httpOnly).toBe(true);
    if (baseURL!.startsWith('https')) expect(cookie!.secure).toBe(true);
  });
});
