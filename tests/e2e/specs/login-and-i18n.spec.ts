import { expect, test } from '@playwright/test';
import { login } from './helpers';

test('Admin входить з TOTP і бачить розділ «Адміністрування»', async ({ page }) => {
  await login(page, 'e2e-admin@test.local');
  await expect(page.getByRole('link', { name: 'Адміністрування' })).toBeVisible();
});

test('Coach не бачить Адміністрування; перемикання мови uk ↔ en (NFR-13)', async ({ page }) => {
  await login(page, 'coach@demo.local');
  await expect(page.getByRole('link', { name: 'Адміністрування' })).toHaveCount(0);
  await page.getByRole('combobox', { name: 'Мова' }).selectOption('en');
  await expect(page.getByRole('link', { name: 'Team' })).toBeVisible();
  await page.getByRole('combobox', { name: 'Language' }).selectOption('uk');
  await expect(page.getByRole('link', { name: 'Команда' })).toBeVisible();
});

test('Вихід: після «Вийти» показується форма входу, а не кабінет', async ({ page }) => {
  await login(page, 'coach@demo.local');
  await page.getByRole('button', { name: 'Вийти' }).click();
  await expect(page.getByRole('heading', { name: 'Вхід' })).toBeVisible();
  expect(await page.evaluate(() => Object.keys(sessionStorage).filter((k) => k.startsWith('oidc.user')))).toHaveLength(0);
  await page.goto('/');
  await expect(page.getByRole('heading', { name: 'Вхід' })).toBeVisible();
  await expect(page.getByRole('navigation', { name: 'main' })).toHaveCount(0);
});
