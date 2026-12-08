import { describe, expect, it } from 'vitest';
import { BLOCKS_SQUAD, TRANSITIONS, clearanceTone, daysUntil } from './transitions';
import type { ClearanceState } from '../../api/types';

describe('допуск (FR-09, розд. 8.1)', () => {
  it('граф переходів збігається з ТЗ: рівно 6 ребер', () => {
    const edges = Object.entries(TRANSITIONS).flatMap(([from, tos]) => tos.map((to) => `${from}>${to}`)).sort();
    expect(edges).toEqual([
      'Cleared>LimitedClearance', 'Cleared>NotCleared', 'IndividualTraining>LimitedClearance',
      'LimitedClearance>Cleared', 'NotCleared>Cleared', 'NotCleared>IndividualTraining',
    ]);
  });

  it('до заявки не можна додавати NotCleared та IndividualTraining (FR-04)', () => {
    const all: ClearanceState[] = ['Cleared', 'LimitedClearance', 'IndividualTraining', 'NotCleared'];
    expect(all.filter((s) => BLOCKS_SQUAD.includes(s))).toEqual(['IndividualTraining', 'NotCleared']);
  });

  it('тон бейджа: зелений / жовтий / червоний', () => {
    expect(clearanceTone('Cleared')).toBe('ok');
    expect(clearanceTone('LimitedClearance')).toBe('warn');
    expect(clearanceTone('NotCleared')).toBe('bad');
  });

  it('daysUntil рахує календарні дні й дозволяє порівняння з порогом 21 день', () => {
    const now = new Date(2026, 0, 10, 15, 30);
    expect(daysUntil('2026-01-10', now)).toBe(0);
    expect(daysUntil('2026-01-31', now)).toBe(21);
    expect(daysUntil('2026-02-07', now)).toBe(28);
    expect(daysUntil(null, now)).toBeNull();
  });
});
