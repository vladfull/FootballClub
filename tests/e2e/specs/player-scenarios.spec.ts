import { expect, test } from '@playwright/test';
import { login } from './helpers';

const unique = () => `Е2Е${Date.now().toString(36)}`.toUpperCase();

test('13.2: Legal додає гравця; дублікат блокується з попередженням', async ({ page }) => {
  const last = unique();
  await login(page, 'e2e-legal@test.local');
  await page.getByRole('link', { name: 'Команда' }).click();
  await page.getByRole('link', { name: 'Додати гравця' }).click();

  const fill = async () => {
    await page.getByLabel("Ім'я", { exact: true }).fill('Тест');
    await page.getByLabel('Прізвище', { exact: true }).fill(last);
    await page.getByLabel("Ім'я (латиницею)").fill('Test');
    await page.getByLabel('Прізвище (латиницею)').fill('Player');
    await page.getByLabel('Дата народження').fill('1999-04-12');
    await page.getByLabel('Команда').selectOption({ label: 'Перша команда' });
  };
  await fill();
  await page.getByRole('button', { name: 'Зберегти' }).click();
  await expect(page.getByRole('heading', { name: new RegExp(last, 'i') })).toBeVisible();
  await expect(page.getByText('Очікує реєстрації')).toBeVisible();

  await page.goto('/team/new');
  await fill();
  await page.getByRole('button', { name: 'Зберегти' }).click();
  await expect(page.getByRole('alert')).toContainText('вже існує');
  await expect(page.getByRole('link', { name: 'Відкрити наявний профіль' })).toBeVisible();
});


test('13.4: SportingDirector бачить історію змін гравця', async ({ page, browser }) => {
  const last = unique();
  await login(page, 'e2e-legal@test.local');
  await page.goto('/team/new');
  await page.getByLabel("Ім'я", { exact: true }).fill('Історія');
  await page.getByLabel('Прізвище', { exact: true }).fill(last);
  await page.getByLabel("Ім'я (латиницею)").fill('History');
  await page.getByLabel('Прізвище (латиницею)').fill('Case');
  await page.getByLabel('Дата народження').fill('1998-02-02');
  await page.getByLabel('Команда').selectOption({ label: 'Перша команда' });
  await page.getByRole('button', { name: 'Зберегти' }).click();
  await page.getByRole('button', { name: /Зареєструвати/ }).click();
  await expect(page.getByText('Активний')).toBeVisible();
  const profile = page.url();

  const ctx = await browser.newContext();
  const sd = await ctx.newPage();
  await login(sd, 'e2e-sportingdirector@test.local');
  await sd.goto(profile);
  await sd.getByRole('tab', { name: 'Історія' }).click();
  await expect(sd.getByText('Створено')).toBeVisible();
  await expect(sd.getByText('Зміна статусу')).toBeVisible();
  await ctx.close();
});

for (const width of [360, 768, 1440]) {
  test(`NFR-14: список команди на ${width} px`, async ({ page }) => {
    await page.setViewportSize({ width, height: 900 });
    await login(page, 'coach@demo.local');
    await page.getByRole('link', { name: 'Команда' }).click();
    await expect(page.getByRole('link', { name: /Бондаренко/ })).toBeVisible();
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(overflow).toBeLessThanOrEqual(0);
    await page.screenshot({ path: `screenshots/team-${width}.png` });
  });
}
