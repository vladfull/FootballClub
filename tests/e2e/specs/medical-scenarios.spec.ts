import { expect, test, type Browser, type Page } from '@playwright/test';
import { login } from './helpers';

const unique = () => `Е2Е${Date.now().toString(36)}`.toUpperCase();
const plusDays = (n: number) => new Date(Date.now() + n * 86_400_000);
const isoDate = (d: Date) => d.toISOString().slice(0, 10);
const localInput = (d: Date) => new Date(d.getTime() - d.getTimezoneOffset() * 60_000).toISOString().slice(0, 16);

/** Виконує запит до API від імені користувача сторінки (токен із sessionStorage oidc-client-ts); повертає статус і JSON. */
async function apiAs(page: Page, method: string, path: string, body?: unknown): Promise<{ status: number; json: any }> {
  return page.evaluate(async ([m, p, b]) => {
    const key = Object.keys(sessionStorage).find((k) => k.startsWith('oidc.user'))!;
    const token = JSON.parse(sessionStorage.getItem(key)!).access_token as string;
    const r = await fetch(`http://localhost:5000${p}`, {
      method: m as string,
      headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
      body: b ? JSON.stringify(b) : undefined,
    });
    const t = await r.text();
    return { status: r.status, json: t ? JSON.parse(t) : null };
  }, [method, path, body] as const);
}

const subOf = (page: Page) => page.evaluate(() => {
  const key = Object.keys(sessionStorage).find((k) => k.startsWith('oidc.user'))!;
  return JSON.parse(sessionStorage.getItem(key)!).profile.sub as string;
});

async function as(browser: Browser, email: string): Promise<Page> {
  const page = await (await browser.newContext()).newPage();
  await login(page, email);
  return page;
}

test('13.1: лікар входить з TOTP і бачить активні випадки та огляди на сьогодні', async ({ browser }) => {
  const doctor = await as(browser, 'e2e-medical@test.local');
  await expect(doctor.getByRole('heading', { name: 'Активні медичні випадки' })).toBeVisible();
  await expect(doctor.getByRole('heading', { name: 'Огляди на сьогодні' })).toBeVisible();
  await expect(doctor.getByRole('link', { name: 'Медицина' })).toBeVisible();
  const coach = await as(browser, 'coach@demo.local');
  await expect(coach.getByRole('link', { name: 'Медицина' })).toHaveCount(0);
  await coach.goto('/medical');
  await expect(coach.getByText('Немає доступу до розділу')).toBeVisible();
});

test('13.3: NotCleared оновлює заявку тренера в реальному часі, SportingDirector отримує сповіщення; пряме Cleared відхиляється', async ({ browser }) => {
  test.setTimeout(240_000);
  const last = unique();

  const legal = await as(browser, 'e2e-legal@test.local');
  await legal.goto('/team/new');
  await legal.getByLabel("Ім'я", { exact: true }).fill('Травмований');
  await legal.getByLabel('Прізвище', { exact: true }).fill(last);
  await legal.getByLabel("Ім'я (латиницею)").fill('Injured');
  await legal.getByLabel('Прізвище (латиницею)').fill('Player');
  await legal.getByLabel('Дата народження').fill('1998-03-03');
  await legal.getByLabel('Команда').selectOption({ label: 'Перша команда' });
  await legal.getByRole('button', { name: 'Зберегти' }).click();
  await legal.getByRole('button', { name: /Зареєструвати/ }).click();
  await expect(legal.getByText('Активний')).toBeVisible();

  const sd = await as(browser, 'e2e-sportingdirector@test.local');
  const sdId = await subOf(sd);
  const hr = await as(browser, 'hr@demo.local');
  const staff = await apiAs(hr, 'GET', '/api/v1/staff');
  expect(staff.status).toBe(200);
  if (!staff.json.some((s: any) => s.userId === sdId)) {
    const created = await apiAs(hr, 'POST', '/api/v1/staff', { userId: sdId, firstName: 'Е2Е', lastName: 'Директор', position: 'Спортивний директор', department: 'Management', teamIds: [] });
    expect(created.status).toBe(201);
  }
  await sd.goto('/');
  const bell = sd.getByTestId('bell-count');
  const before = (await bell.count()) ? Number(await bell.innerText()) : 0;

  const opponent = `Е2Е-${Date.now().toString(36)}`;
  const coach = await as(browser, 'coach@demo.local');
  await coach.getByRole('link', { name: 'Матчі' }).click();
  await coach.getByRole('button', { name: 'Додати матч' }).click();
  await coach.getByLabel('Змагання').fill('Е2Е Ліга');
  await coach.getByLabel('Суперник').fill(opponent);
  await coach.getByLabel(/Початок|Час/).fill(localInput(plusDays(6)));
  await coach.getByRole('button', { name: 'Зберегти' }).click();
  const row = coach.getByRole('row', { name: new RegExp(opponent) });
  await expect(row).toBeVisible();
  await row.getByRole('link', { name: 'Заявка' }).click();
  await coach.getByRole('combobox', { name: 'Команда' }).selectOption({ label: 'Перша команда' });
  await coach.locator('li', { hasText: last }).getByRole('button', { name: 'Додати' }).click();
  await coach.getByRole('button', { name: 'Зберегти заявку' }).click();
  await coach.getByRole('button', { name: 'Подати заявку' }).click();
  await expect(coach.getByText('Подана', { exact: true })).toBeVisible();
  await expect(coach.getByTestId('needs-review')).toHaveCount(0);

  const doctor = await as(browser, 'e2e-medical@test.local');
  await doctor.getByRole('link', { name: 'Медицина' }).click();
  await doctor.getByRole('combobox', { name: 'Команда' }).selectOption({ label: 'Перша команда' });
  await doctor.getByRole('link', { name: new RegExp(last) }).click();
  await doctor.getByRole('button', { name: 'Новий випадок' }).click();
  await doctor.getByLabel('Діагноз', { exact: true }).fill('Розрив м’яза (внутрішній діагноз)');
  await doctor.getByLabel('Ділянка тіла').fill('Стегно');
  await doctor.locator('form').filter({ has: doctor.getByLabel('Діагноз', { exact: true }) }).getByRole('button', { name: 'Зберегти' }).click();
  await expect(doctor.getByRole('link', { name: 'Стегно' })).toBeVisible();

  const cf = doctor.locator('form').filter({ has: doctor.getByLabel('Новий статус') });
  await cf.getByLabel('Новий статус').selectOption({ label: 'Не допущений' });
  await cf.getByLabel('Причина (без діагнозу)').fill('травма стегна');
  await cf.getByLabel('Очікуване повернення').fill(isoDate(plusDays(28)));
  const t0 = Date.now();
  await cf.getByRole('button', { name: 'Змінити допуск' }).click();

  await expect(coach.getByTestId('needs-review')).toBeVisible({ timeout: 5_000 });
  const latency = Date.now() - t0;
  console.log(`NeedsReview з'явився у тренера через ${latency} мс після кліку лікаря (включно з запитом)`);
  await expect(coach.getByText('Потребує перегляду', { exact: true })).toBeVisible();
  await expect(coach.locator('li', { hasText: last }).getByText('Не допущений')).toBeVisible();

  await expect.poll(async () => ((await bell.count()) ? Number(await bell.innerText()) : 0), { timeout: 8_000 }).toBeGreaterThan(before);
  await sd.getByRole('button', { name: 'Сповіщення' }).click();
  await expect(sd.getByRole('dialog', { name: 'Сповіщення' }).getByText(new RegExp(`${last}.*тривала відсутність`))).toBeVisible();

  await expect(cf.getByLabel('Новий статус')).toContainText('Допущений');
  await cf.getByLabel('Новий статус').selectOption({ label: 'Допущений' });
  await cf.getByRole('button', { name: 'Змінити допуск' }).click();
  await expect(doctor.getByRole('alert').filter({ hasText: 'легкою тяжкістю' })).toBeVisible();
  await expect(doctor.getByText('Не допущений').first()).toBeVisible();

  await coach.goto('/team');
  await coach.getByRole('link', { name: new RegExp(last) }).click();
  await coach.getByRole('tab', { name: 'Допуск' }).click();
  await expect(coach.getByText('травма стегна')).toBeVisible();
  await expect(coach.getByText('внутрішній діагноз')).toHaveCount(0);
});

test('NFR-14: Медицина на 360 px без горизонтального прокручування', async ({ browser }) => {
  const doctor = await as(browser, 'e2e-medical@test.local');
  await doctor.setViewportSize({ width: 360, height: 900 });
  await doctor.getByRole('link', { name: 'Медицина' }).click();
  await expect(doctor.getByRole('heading', { name: 'Допуск команди' })).toBeVisible();
  expect(await doctor.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
});
