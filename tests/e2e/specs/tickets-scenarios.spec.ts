import { expect, test, type Page } from '@playwright/test';
import { login } from './helpers';

const FAN_WEB = process.env.FAN_URL ?? 'http://localhost:5174';
const STAFF_WEB = process.env.STAFF_URL ?? 'http://localhost:5173';
const MAILPIT = process.env.MAILPIT_URL ?? 'http://localhost:8025';
const PASSWORD = 'Fan-password-2026!';
const unique = () => `E2E${Date.now().toString(36)}`.toUpperCase();
const localInput = (d: Date) => new Date(d.getTime() - d.getTimezoneOffset() * 60_000).toISOString().slice(0, 16);

/** Листи Mailpit, адресовані одержувачу (очікує появи до 30 с). */
async function mailsTo(email: string, subjectPart: string): Promise<{ ID: string; Subject: string }[]> {
  for (let i = 0; i < 30; i++) {
    const r = await fetch(`${MAILPIT}/api/v1/search?query=${encodeURIComponent(`to:${email}`)}`);
    const j = (await r.json()) as { messages?: { ID: string; Subject: string }[] };
    const m = (j.messages ?? []).filter((x) => x.Subject.toLowerCase().includes(subjectPart.toLowerCase()));
    if (m.length > 0) return m;
    await new Promise((res) => setTimeout(res, 1000));
  }
  return [];
}

/** Реєстрація вболівальника через Identity з fan-web. */
async function registerFan(page: Page, email: string) {
  await page.goto(FAN_WEB);
  await page.getByRole('button', { name: /Увійти/ }).click();
  await page.getByRole('link', { name: /Реєстрація вболівальника/ }).click();
  await page.getByPlaceholder('Email').fill(email);
  await page.locator('input[type=password]').fill(PASSWORD);
  await page.getByRole('button', { name: 'Зареєструватися' }).click();
  await expect(page.getByRole('link', { name: 'Мої квитки' })).toBeVisible({ timeout: 20_000 });
}

/** Створює домашній матч у staff-web від імені Admin; повертає назву суперника. */
async function createHomeMatch(page: Page, opponent: string) {
  await page.goto('/matches');
  await page.getByRole('button', { name: 'Додати матч' }).click();
  await page.getByLabel('Змагання').fill('Е2Е Кубок');
  await page.getByLabel('Суперник').fill(opponent);
  await page.getByLabel('Початок', { exact: true }).fill(localInput(new Date(Date.now() + 14 * 86_400_000)));
  await page.getByRole('button', { name: 'Зберегти' }).click();
  await expect(page.getByText(opponent)).toBeVisible();
}

test.describe.configure({ mode: 'serial' });

let opponent = '';
const fanEmail = `${unique().toLowerCase()}@fans.test`;

test('13.6: створення матчу → sale event → черга → місце → оплата → квиток з QR і лист', async ({ browser }) => {
  test.setTimeout(150_000);
  opponent = `Е2Е-${unique()}`;
  const admin = await (await browser.newContext({ baseURL: STAFF_WEB })).newPage();
  await login(admin, 'ticketmanager@demo.local');
  await createHomeMatch(admin, opponent);

  const tm = await (await browser.newContext({ baseURL: STAFF_WEB })).newPage();
  await login(tm, 'ticketmanager@demo.local');
  await expect(async () => {
    await tm.goto('/tickets');
    await expect(tm.getByText(opponent)).toBeVisible({ timeout: 2_000 });
  }).toPass({ timeout: 60_000 });

  const fan = await (await browser.newContext()).newPage();
  await registerFan(fan, fanEmail);
  await fan.goto(FAN_WEB);
  await fan.getByRole('link', { name: opponent }).click();
  await expect(fan.getByTestId('sale-status')).toHaveText('Продаж відкрито');
  await fan.getByRole('button', { name: 'Стати в чергу' }).click();
  await expect(fan.getByRole('heading', { name: 'Схема стадіону' })).toBeVisible({ timeout: 30_000 });
  await fan.getByRole('button', { name: /^B \(/ }).click();
  await fan.getByRole('button', { name: 'ряд 1 місце 1', exact: true }).click();
  await fan.getByRole('button', { name: 'ряд 1 місце 2', exact: true }).click();
  await fan.getByRole('button', { name: /Забронювати \(2\)/ }).click();
  await expect(fan.getByTestId('hold-box')).toContainText('Місця утримуються ще 9:');
  await fan.getByRole('button', { name: 'Перейти до оплати' }).click();
  await fan.getByRole('button', { name: 'Оплатити успішно' }).click();
  await expect(fan.getByTestId('order-status')).toHaveText('Оплачено', { timeout: 20_000 });
  await fan.getByRole('link', { name: 'До моїх квитків' }).click();
  await expect(fan.getByTestId('ticket')).toHaveCount(2);
  await expect(fan.locator('img.qr').first()).toBeVisible();
  expect((await mailsTo(fanEmail, 'квит')).length + (await mailsTo(fanEmail, 'ticket')).length).toBeGreaterThan(0);

  await tm.goto('/tickets');
  await tm.getByRole('row', { name: new RegExp(opponent) }).getByRole('button', { name: 'Деталі' }).click();
  await expect(tm.getByText('Продано').first()).toBeVisible();
});

test('13.7: перенесення матчу → лист → рішення «повернути кошти»', async ({ browser }) => {
  test.setTimeout(150_000);
  const admin = await (await browser.newContext({ baseURL: STAFF_WEB })).newPage();
  await login(admin, 'ticketmanager@demo.local');
  await admin.goto('/matches');
  const row = admin.getByRole('row', { name: new RegExp(opponent) });
  await row.getByRole('button', { name: 'Перенести' }).click();
  await admin.getByLabel('Нова дата').fill(localInput(new Date(Date.now() + 30 * 86_400_000)));
  await admin.getByLabel('Причина').fill('Е2Е: перенесення');
  await admin.getByRole('button', { name: 'Підтвердити' }).click();

  expect((await mailsTo(fanEmail, 'перен')).length + (await mailsTo(fanEmail, 'postpon')).length).toBeGreaterThan(0);

  const fan = await (await browser.newContext()).newPage();
  await fan.goto(FAN_WEB);
  await fan.getByRole('button', { name: /Увійти/ }).click();
  await fan.getByPlaceholder(/email/i).fill(fanEmail);
  await fan.locator('input[type=password]').fill(PASSWORD);
  await fan.getByRole('button', { name: 'Увійти' }).click();
  await expect(fan.getByRole('link', { name: 'Мої квитки' })).toBeVisible({ timeout: 20_000 });
  await fan.goto(`${FAN_WEB}/tickets`);
  await expect(fan.getByText('Очікує вашого рішення').first()).toBeVisible({ timeout: 30_000 });
  await fan.getByRole('button', { name: 'Повернути кошти' }).first().click();
  await expect(fan.getByText('Повернено')).toHaveCount(1, { timeout: 30_000 });
  await fan.getByRole('button', { name: 'Повернути кошти' }).first().click();
  await expect(fan.getByText('Повернено')).toHaveCount(2, { timeout: 60_000 });
  expect((await mailsTo(fanEmail, 'поверн')).length + (await mailsTo(fanEmail, 'refund')).length).toBeGreaterThan(0);
});
