import { expect, test, type Page } from '@playwright/test';
import { resolve } from 'node:path';
import { login } from './helpers';

const SAMPLES = process.env.SAMPLES_DIR ?? resolve('../../docs/samples');

/** Виконує запит до API від імені користувача сторінки (токен із sessionStorage oidc-client-ts). */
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

test('M3: імпорт демо-CSV, звіт, ідемпотентність і прапорці ACWR на вкладці «Навантаження»', async ({ browser }) => {
  test.setTimeout(240_000);
  const coach = await (await browser.newContext()).newPage();
  await login(coach, 'coach@demo.local');
  await coach.getByRole('link', { name: 'Тренування' }).click();
  await coach.getByRole('combobox', { name: 'Команда' }).selectOption({ label: 'Перша команда' });
  await coach.getByRole('tab', { name: 'Імпорт' }).click();
  await coach.getByTestId('csv-file').setInputFiles(resolve(SAMPLES, 'load-demo.csv'));
  await coach.getByRole('button', { name: 'Завантажити' }).click();
  const report = coach.getByTestId('import-report').first();
  await expect(report).toBeVisible();
  const ok = Number(await report.getByTestId('rows-ok').innerText());
  const failed = Number(await report.getByTestId('rows-failed').innerText());
  expect(ok).toBeGreaterThan(100);
  expect(failed).toBeGreaterThan(0);
  await expect(report.getByText('import.player_out_of_scope').first()).toBeVisible();
  await coach.screenshot({ path: 'screenshots/m3-import-report.png', fullPage: true });

  await coach.getByTestId('csv-file').setInputFiles(resolve(SAMPLES, 'load-demo.csv'));
  await coach.getByRole('button', { name: 'Завантажити' }).click();
  await expect(coach.getByTestId('import-report').first().getByTestId('rows-ok')).toHaveText(String(ok));

  await coach.getByRole('tab', { name: 'Навантаження' }).click();
  const table = coach.getByTestId('readiness');
  await expect(table).toBeVisible();
  await expect(table.getByTestId('row-Ткаченко Денис')).toContainText('Перевантаження');
  await expect(table.getByTestId('row-Шевченко Андрій')).toContainText('Недовантаження');
  await expect(table.getByTestId('row-Бондаренко Максим')).toContainText('Норма');
  await coach.screenshot({ path: 'screenshots/m3-load-flags-1440.png', fullPage: true });

  await coach.setViewportSize({ width: 360, height: 800 });
  const overflow = await coach.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  expect(overflow).toBeLessThanOrEqual(1);
  await coach.screenshot({ path: 'screenshots/m3-load-flags-360.png', fullPage: true });
});
