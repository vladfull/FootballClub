import { expect, test, type Page } from '@playwright/test';
import { login } from './helpers';

const unique = () => `СК${Date.now().toString(36)}`.toUpperCase();

/** Створює кандидата через форму розділу «Скаутинг» і повертає прізвище. */
async function addCandidate(page: Page, last: string, birth = '2003-03-03') {
  await page.getByRole('link', { name: 'Скаутинг', exact: true }).click();
  await page.getByRole('button', { name: 'Додати кандидата' }).click();
  await page.getByLabel("Ім'я", { exact: true }).fill('Кандидат');
  await page.getByLabel('Прізвище', { exact: true }).fill(last);
  await page.getByLabel('Дата народження').fill(birth);
  await page.getByLabel('Громадянства').fill('UA');
  await page.getByRole('button', { name: 'Зберегти' }).click();
  await expect(page.getByRole('heading', { name: new RegExp(last, 'i') })).toBeVisible();
}

test('13.2: наявний кандидат → пропозиція створити гравця з кандидата', async ({ browser }) => {
  test.setTimeout(120_000);
  const last = unique();
  const sd = await (await browser.newContext()).newPage();
  await login(sd, 'e2e-sportingdirector@test.local');
  await addCandidate(sd, last, '2002-02-02');

  const legal = await (await browser.newContext()).newPage();
  await login(legal, 'e2e-legal@test.local');
  await legal.goto('/team/new');
  await legal.getByLabel("Ім'я", { exact: true }).fill('Кандидат');
  await legal.getByLabel('Прізвище', { exact: true }).fill(last);
  await legal.getByLabel("Ім'я (латиницею)").fill('Candidate');
  await legal.getByLabel('Прізвище (латиницею)').fill('Scouted');
  await legal.getByLabel('Дата народження').fill('2002-02-02');
  await legal.getByLabel('Команда').selectOption({ label: 'Перша команда' });
  await legal.getByRole('button', { name: 'Зберегти' }).click();
  await expect(legal.getByRole('alert')).toContainText('У скаутській базі знайдено кандидата');
  await legal.getByRole('button', { name: 'Створити з кандидата' }).click();
  await expect(legal.getByRole('heading', { name: new RegExp(last, 'i') })).toBeVisible();
  await expect(legal.getByText('Очікує реєстрації')).toBeVisible();

  await sd.getByRole('link', { name: 'Скаутинг', exact: true }).click();
  await sd.getByLabel('Пошук').fill(last);
  await expect(sd.getByRole('row', { name: new RegExp(last, 'i') })).toContainText('Гравець');
});

test('FR-10: звіт, створений офлайн, синхронізується без дублів', async ({ browser }) => {
  test.setTimeout(180_000);
  const last = unique();
  const context = await browser.newContext();
  const page = await context.newPage();
  await login(page, 'scout@demo.local');
  await addCandidate(page, last);
  const candidateUrl = page.url();

  await page.getByRole('link', { name: 'Новий звіт' }).click();
  await expect(page.getByRole('heading', { name: 'Новий звіт' })).toBeVisible();
  await expect(page.getByLabel('Кандидат').locator('option', { hasText: last })).toHaveCount(1);
  await page.evaluate(() => navigator.serviceWorker.ready);
  await page.waitForTimeout(1500);

  await context.setOffline(true);
  await page.reload();
  await expect(page.getByRole('heading', { name: 'Новий звіт' })).toBeVisible();
  await expect(page.getByTestId('net-banner')).toContainText('Немає з\'єднання');
  await page.getByLabel('Кандидат').selectOption({ label: `${last} Кандидат` });
  await page.getByLabel('Матч').fill('Динамо — Шахтар (офлайн)');
  await page.getByLabel('Загальна оцінка').fill('8');
  await page.getByLabel('Потенціал').fill('9');
  await page.getByRole('button', { name: 'Зберегти звіт' }).click();
  await expect(page.getByTestId('report-queued')).toBeVisible();

  await page.getByRole('link', { name: 'Матчі' }).click();
  await expect(page.getByRole('alert').first()).toContainText("Немає з'єднання", { timeout: 20_000 });

  await context.setOffline(false);
  await page.goto('/scouting');
  await page.getByRole('tab', { name: /Мої звіти/ }).click();
  await expect(page.getByTestId('queue-table')).toContainText('Синхронізовано', { timeout: 40_000 });

  await page.reload();
  await page.getByRole('tab', { name: /Мої звіти/ }).click();
  await page.goto(candidateUrl);
  await expect(page.getByText('Динамо — Шахтар (офлайн)')).toHaveCount(1);
  await expect(page.getByText('створено офлайн')).toHaveCount(1);
});
