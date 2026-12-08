import { createHmac } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { expect, type Page } from '@playwright/test';

/** Пароль демо-користувачів (лише локальна розробка). */
export const DEMO_PASSWORD = 'Demo-password-2026';

const KEYS_DIR = '.totp';

/** Поточний TOTP-код (RFC 6238: SHA-1, 6 цифр, крок 30 с) за base32-ключем. */
export function totp(base32: string, now = Date.now()): string {
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  const bits = base32.replace(/[\s=]/g, '').toUpperCase().split('').map((c) => alphabet.indexOf(c).toString(2).padStart(5, '0')).join('');
  const key = Buffer.from(bits.match(/.{8}/g)!.map((b) => parseInt(b, 2)));
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(Math.floor(now / 30_000)));
  const h = createHmac('sha1', key).update(counter).digest();
  const o = h[h.length - 1] & 0xf;
  return String(((h.readUInt32BE(o) & 0x7fffffff) % 1_000_000)).padStart(6, '0');
}

const keyFile = (email: string) => `${KEYS_DIR}/${email}.txt`;

/**
 * Вхід через Identity (authorization code + PKCE) у справжньому браузері.
 * Для ролей з обов'язковим TOTP: при першому вході налаштовує TOTP і зберігає ключ у `.totp/`, далі вводить код.
 * Якщо TOTP уже ввімкнено, а ключа немає, тест падає з підказкою (скиньте TOTP тестового користувача, див. README).
 */
export async function login(page: Page, email: string): Promise<void> {
  mkdirSync(KEYS_DIR, { recursive: true });
  await page.goto('/');
  await page.getByPlaceholder(/email/i).fill(email);
  await page.locator('input[type=password]').fill(DEMO_PASSWORD);
  await page.getByRole('button', { name: /Увійти/ }).click();

  await page.waitForURL(/Setup2fa|LoginWith2fa|localhost:5173/);
  if (/Setup2fa|LoginWith2fa/.test(page.url()) && !email.endsWith('@test.local'))
    throw new Error(`e2e не працює з TOTP облікового запису ${email}: використайте e2e-<роль>@test.local`);
  if (page.url().includes('Setup2fa')) {
    const key = (await page.locator('b').first().innerText()).replace(/\s/g, '');
    writeFileSync(keyFile(email), key);
    await page.locator('input[name="Code"]').fill(totp(key));
    await page.getByRole('button', { name: /Увімкнути/ }).click();
    await page.goto('/');
    await page.getByPlaceholder(/email/i).fill(email);
    await page.locator('input[type=password]').fill(DEMO_PASSWORD);
    await page.getByRole('button', { name: /Увійти/ }).click();
    await page.waitForURL(/LoginWith2fa/);
  }
  if (page.url().includes('LoginWith2fa')) {
    if (!existsSync(keyFile(email))) throw new Error(`TOTP для ${email} уже ввімкнено, але ключа в ${KEYS_DIR}/ немає. Скиньте TOTP цього тестового користувача в базі Identity (README e2e)`);
    await page.locator('input[name="Code"]').fill(totp(readFileSync(keyFile(email), 'utf8').trim()));
    await page.getByRole('button', { name: /Підтвердити/ }).click();
  }
  await expect(page.getByRole('navigation', { name: 'main' })).toBeVisible();
}
