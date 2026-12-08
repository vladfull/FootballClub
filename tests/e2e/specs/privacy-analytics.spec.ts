import { expect, test, type BrowserContext, type Page } from '@playwright/test';
import { login } from './helpers';

const FAN_WEB = process.env.FAN_URL ?? 'http://localhost:5174';
const STAFF_WEB = process.env.STAFF_URL ?? 'http://localhost:5173';
const API = process.env.API_URL ?? 'http://localhost:5000';
const PASSWORD = 'Fan-password-2026!';
const FIRST_TEAM = '0196b0a0-0000-7000-8000-000000000001';
const unique = () => `E2E${Date.now().toString(36)}`.toUpperCase();
const localInput = (d: Date) => new Date(d.getTime() - d.getTimezoneOffset() * 60_000).toISOString().slice(0, 16);

/** Access-токен поточного користувача з sessionStorage (oidc-client-ts). */
async function token(page: Page): Promise<string> {
  return page.evaluate(() => {
    for (let i = 0; i < sessionStorage.length; i++) {
      const k = sessionStorage.key(i)!;
      if (k.startsWith('oidc.user:')) return JSON.parse(sessionStorage.getItem(k)!).access_token as string;
    }
    throw new Error('Немає oidc-користувача в sessionStorage');
  });
}

/** Ідентифікатор користувача (`sub`) із access-токена. */
function subOf(jwt: string): string {
  return JSON.parse(Buffer.from(jwt.split('.')[1], 'base64url').toString('utf8')).sub as string;
}

async function newStaff(browser: import('@playwright/test').Browser, email: string): Promise<{ page: Page; ctx: BrowserContext }> {
  const ctx = await browser.newContext({ baseURL: STAFF_WEB, acceptDownloads: true });
  const page = await ctx.newPage();
  await login(page, email);
  return { page, ctx };
}

async function registerFan(page: Page, email: string) {
  await page.goto(FAN_WEB);
  await page.getByRole('button', { name: /Увійти/ }).click();
  await page.getByRole('link', { name: /Реєстрація вболівальника/ }).click();
  await page.getByPlaceholder('Email').fill(email);
  await page.locator('input[type=password]').fill(PASSWORD);
  await page.getByRole('button', { name: 'Зареєструватися' }).click();
  await expect(page.getByRole('link', { name: 'Мої квитки' })).toBeVisible({ timeout: 20_000 });
}

test.describe.configure({ mode: 'serial' });

const fanEmail = `${unique().toLowerCase()}@fans.test`;
const opponent = `Е2Е-${unique()}`;
const playerLast = `Е2Е${unique()}`;
let playerId = '';
let fanId = '';

test('13.5: готовність складу — Coach бачить гравців, Executive лише агрегат', async ({ browser }) => {
  test.setTimeout(180_000);
  const legal = await newStaff(browser, 'e2e-legal@test.local');
  const lt = await token(legal.page);
  const h = { Authorization: `Bearer ${lt}` };
  const created = await legal.page.request.post(`${API}/api/v1/players`, {
    headers: h,
    data: { firstName: 'Аналітичний', lastName: playerLast, firstNameEn: 'Analytic', lastNameEn: 'Player', birthDate: '2001-03-04', nationalities: ['UA'], positions: ['CM'], teamId: FIRST_TEAM, passportNo: 'AN123456' },
  });
  expect(created.status()).toBe(201);
  const p = (await created.json()) as { id: string; version: number };
  playerId = p.id;
  const act = await legal.page.request.patch(`${API}/api/v1/players/${p.id}`, { headers: h, data: { version: p.version, status: 'Active' } });
  expect(act.status()).toBe(200);

  const coach = await newStaff(browser, 'coach@demo.local');
  await expect(async () => {
    await coach.page.goto('/analytics');
    await expect(coach.page.getByRole('heading', { name: 'Аналітика' })).toBeVisible();
    await expect(coach.page.getByRole('img', { name: 'Готовність складу за статусами допуску' })).toBeVisible();
    await expect(coach.page.getByRole('row', { name: new RegExp(playerLast) })).toBeVisible({ timeout: 2_000 });
  }).toPass({ timeout: 60_000 });
  await expect(coach.page.getByRole('button', { name: 'Витрати на контракти' })).toHaveCount(0);

  const exec = await newStaff(browser, 'executive@demo.local');
  await exec.page.goto('/analytics');
  await expect(exec.page.getByText('Показано лише агреговані дані без імен гравців.')).toBeVisible();
  await expect(exec.page.getByText(playerLast)).toHaveCount(0);
  await exec.page.getByRole('button', { name: 'Травми' }).click();
  await expect(exec.page.getByText('Показано лише агреговані дані без імен гравців.')).toBeVisible();
});

test('13.5/FR-19: членство, бали за покупку, продаж за секторами в аналітиці', async ({ browser }) => {
  test.setTimeout(240_000);
  const tm = await newStaff(browser, 'ticketmanager@demo.local');
  await tm.page.goto('/matches');
  await tm.page.getByRole('button', { name: 'Додати матч' }).click();
  await tm.page.getByLabel('Змагання').fill('Е2Е Кубок');
  await tm.page.getByLabel('Суперник').fill(opponent);
  await tm.page.getByLabel('Початок', { exact: true }).fill(localInput(new Date(Date.now() + 14 * 86_400_000)));
  await tm.page.getByRole('button', { name: 'Зберегти' }).click();
  await expect(tm.page.getByText(opponent)).toBeVisible();
  await expect(async () => {
    await tm.page.goto('/tickets');
    await expect(tm.page.getByText(opponent)).toBeVisible({ timeout: 2_000 });
  }).toPass({ timeout: 60_000 });

  const fan = await (await browser.newContext()).newPage();
  await registerFan(fan, fanEmail);
  fanId = subOf(await token(fan));
  await fan.goto(`${FAN_WEB}/membership`);
  await fan.getByRole('button', { name: 'Вступити до клубу' }).click();
  await expect(fan.getByTestId('tier')).toHaveText('Член клубу');
  await fan.goto(FAN_WEB);
  await fan.getByRole('link', { name: opponent }).click();
  await fan.getByRole('button', { name: 'Стати в чергу' }).click();
  await expect(fan.getByRole('heading', { name: 'Схема стадіону' })).toBeVisible({ timeout: 30_000 });
  await fan.getByRole('button', { name: /^B \(/ }).click();
  await fan.getByRole('button', { name: 'ряд 1 місце 1', exact: true }).click();
  await fan.getByRole('button', { name: 'ряд 1 місце 2', exact: true }).click();
  await fan.getByRole('button', { name: /Забронювати \(2\)/ }).click();
  await fan.getByRole('button', { name: 'Перейти до оплати' }).click();
  await fan.getByRole('button', { name: 'Оплатити успішно' }).click();
  await expect(fan.getByTestId('order-status')).toHaveText('Оплачено', { timeout: 20_000 });

  await fan.goto(`${FAN_WEB}/membership`);
  await expect(async () => {
    await fan.reload();
    expect(Number(await fan.getByTestId('balance').innerText())).toBeGreaterThan(0);
  }).toPass({ timeout: 30_000 });
  await expect(fan.getByTestId('history').getByRole('listitem').first()).toContainText('Покупка');

  await fan.goto(`${FAN_WEB}/profile`);
  await fan.getByTestId('marketing-consent').click();
  await expect(fan.getByTestId('marketing-consent')).toBeChecked({ timeout: 10_000 });
  await expect(fan.getByText(/змінено/)).toBeVisible({ timeout: 10_000 });

  await expect(async () => {
    await tm.page.goto('/analytics');
    await tm.page.getByRole('button', { name: 'Продаж квитків' }).click();
    await expect(tm.page.getByRole('row', { name: new RegExp(`${opponent}.*B`) })).toBeVisible({ timeout: 2_000 });
  }).toPass({ timeout: 60_000 });
  await tm.page.getByRole('button', { name: 'Членство' }).click();
  await expect(tm.page.getByText(/Активних членів: [1-9]/)).toBeVisible({ timeout: 20_000 });
  await tm.page.getByRole('button', { name: 'Відвідуваність' }).click();
  await expect(tm.page.getByRole('row', { name: new RegExp(opponent) })).toBeVisible();
});

test('FR-22: Finance експортує CSV для бухгалтерії; повторний експорт не дублює рядки', async ({ browser }) => {
  test.setTimeout(120_000);
  const fin = await newStaff(browser, 'e2e-finance@test.local');
  await expect(async () => {
    await fin.page.goto('/finance');
    await expect(fin.page.getByRole('heading', { name: 'Фінанси' })).toBeVisible();
    await expect(fin.page.getByRole('table').last().getByRole('row')).not.toHaveCount(1, { timeout: 2_000 });
  }).toPass({ timeout: 60_000 });
  const first = fin.page.waitForEvent('download');
  await fin.page.getByRole('button', { name: 'Експортувати CSV' }).click();
  const csv = await (await first).path();
  const text = (await import('node:fs')).readFileSync(csv!, 'utf8');
  expect(text).toContain('row_id;posted_on;entry_type;direction;amount;currency;reference;description');
  expect(text).toContain('TicketSale;Income');
  const second = fin.page.waitForEvent('download');
  await fin.page.getByRole('button', { name: 'Експортувати CSV' }).click();
  const text2 = (await import('node:fs')).readFileSync((await (await second).path())!, 'utf8');
  expect(text2.trim().split('\n').length).toBe(1);
  await expect(fin.page.getByText('Пакети експорту')).toBeVisible();
});

test('FR-23: експорт гравця чекає підтвердження Medical', async ({ browser }) => {
  test.setTimeout(150_000);
  const admin = await newStaff(browser, 'e2e-admin@test.local');
  await admin.page.goto('/admin/privacy');
  await admin.page.getByLabel(/^Суб.єкт/).selectOption('Player');
  await admin.page.getByLabel(/Ідентифікатор суб/).fill(playerId);
  await admin.page.getByLabel('Дія').selectOption('Export');
  await admin.page.getByRole('button', { name: 'Створити запит' }).click();
  const row = admin.page.getByRole('row', { name: /Експорт даних/ }).filter({ hasText: playerId.slice(0, 8) }).first();
  await expect(row.getByText('Чекає підтвердження лікаря')).toBeVisible();

  const med = await newStaff(browser, 'e2e-medical@test.local');
  await med.page.goto('/medical');
  const panel = med.page.getByRole('region', { name: 'Запити на експорт медичних даних' });
  await expect(panel).toContainText(playerId.slice(0, 8));
  const before = await panel.getByRole('listitem').count();
  await panel.getByRole('listitem').first().getByRole('button', { name: 'Підтвердити медичну частину' }).click();
  await expect(async () => {
    const n = await med.page.getByRole('region', { name: 'Запити на експорт медичних даних' }).getByRole('listitem').count();
    expect(n).toBeLessThan(before);
  }).toPass({ timeout: 15_000 });

  await expect(async () => {
    await admin.page.goto('/admin/privacy');
    await expect(row.getByText('Виконано')).toBeVisible({ timeout: 2_000 });
  }).toPass({ timeout: 30_000 });
  await expect(row.getByRole('button', { name: 'Завантажити архів' })).toBeVisible();
});

test('FR-23: експорт і анонімізація вболівальника; аналітика зберігається', async ({ browser }) => {
  test.setTimeout(150_000);
  const admin = await newStaff(browser, 'e2e-admin@test.local');
  await admin.page.goto('/admin/privacy');
  const fill = async (kind: 'Export' | 'Anonymize') => {
    await admin.page.getByLabel(/^Суб.єкт/).selectOption('Fan');
    await admin.page.getByLabel(/Ідентифікатор суб/).fill(fanId);
    await admin.page.getByLabel('Дія').selectOption(kind);
    if (kind === 'Anonymize') await admin.page.getByLabel(/Розумію/).check();
    await admin.page.getByRole('button', { name: 'Створити запит' }).click();
    await expect(admin.page.getByLabel(/Ідентифікатор суб/)).toHaveValue('');
  };
  await fill('Export');
  const rows = admin.page.getByRole('row').filter({ hasText: 'Вболівальник' }).filter({ hasText: fanId.slice(0, 8) });
  await expect(rows.filter({ hasText: 'Експорт даних' }).getByText('Виконано')).toBeVisible({ timeout: 20_000 });
  await fill('Anonymize');
  await expect(rows.filter({ hasText: 'Анонімізація' }).getByText('Виконано')).toBeVisible({ timeout: 20_000 });

  const fan = await (await browser.newContext()).newPage();
  await fan.goto(FAN_WEB);
  await fan.getByRole('button', { name: /Увійти/ }).click();
  await fan.getByPlaceholder(/email/i).fill(fanEmail);
  await fan.locator('input[type=password]').fill(PASSWORD);
  await fan.getByRole('button', { name: 'Увійти' }).click();
  await expect(fan.getByRole('link', { name: 'Мої квитки' })).toHaveCount(0, { timeout: 8_000 });

  const tm = await newStaff(browser, 'ticketmanager@demo.local');
  await tm.page.goto('/analytics');
  await tm.page.getByRole('button', { name: 'Продаж квитків' }).click();
  await expect(tm.page.getByRole('row', { name: new RegExp(`${opponent}.*B`) })).toBeVisible({ timeout: 20_000 });
});
