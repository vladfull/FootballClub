import { describe, expect, it } from 'vitest';
import { isMinor } from '../pages/team/PlayerForm';
import { dayKey, monthCells } from '../pages/matches/MatchesPage';
import { qs } from '../api/client';
import { ApiError } from '../api/client';
import { render, screen } from '@testing-library/react';
import { I18nextProvider } from 'react-i18next';
import i18n, { setLanguage } from '../i18n';
import { ErrorBox } from '../components/common';

describe('форма гравця (FR-03)', () => {
  it('визначає неповнолітнього за датою народження', () => {
    const now = new Date(2026, 5, 1);
    expect(isMinor('2010-06-02', now)).toBe(true);
    expect(isMinor('2008-06-01', now)).toBe(false);
    expect(isMinor('', now)).toBe(false);
  });
});

describe('календар матчів', () => {
  it('будує сітку з понеділка, кратну 7', () => {
    const cells = monthCells(2026, 11);
    expect(cells.length % 7).toBe(0);
    expect(cells[0]).toBeNull();
    expect(cells[1]?.getDate()).toBe(1);
    expect(cells.filter(Boolean).length).toBe(31);
  });
  it('форматує ключ дня', () => expect(dayKey(new Date(2026, 0, 5))).toBe('2026-01-05'));
});

describe('клієнт API', () => {
  it('qs пропускає порожні значення', () => expect(qs({ a: 'x', b: '', c: undefined, d: 2 })).toBe('?a=x&d=2'));
  it('ErrorBox показує локалізований текст за code помилки', async () => {
    await setLanguage('uk');
    render(<I18nextProvider i18n={i18n}><ErrorBox error={new ApiError(409, 'team.player.shirt_number_taken', 'x')} /></I18nextProvider>);
    expect(screen.getByRole('alert').textContent).toBe('Цей ігровий номер у команді вже зайнятий.');
  });
  it('ErrorBox для невідомого коду показує заголовок сервера', async () => {
    render(<I18nextProvider i18n={i18n}><ErrorBox error={new ApiError(400, 'x.unknown', 'Server title')} /></I18nextProvider>);
    expect(screen.getByRole('alert').textContent).toBe('Server title');
  });
});
