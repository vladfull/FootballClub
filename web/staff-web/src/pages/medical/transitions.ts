import type { ClearanceState } from '../../api/types';

/** Дозволені переходи статусу допуску — дзеркало серверного автомата; остаточну перевірку робить API (422 `medical.invalid_transition`). */
export const TRANSITIONS: Record<ClearanceState, ClearanceState[]> = {
  Cleared: ['NotCleared', 'LimitedClearance'],
  NotCleared: ['IndividualTraining', 'Cleared'],
  IndividualTraining: ['LimitedClearance'],
  LimitedClearance: ['Cleared'],
};

/** Статуси, при яких гравця не можна ставити в заявку на матч. */
export const BLOCKS_SQUAD: ClearanceState[] = ['NotCleared', 'IndividualTraining'];

/** Тон бейджа статусу допуску. */
export function clearanceTone(s: ClearanceState): 'ok' | 'warn' | 'bad' | 'neutral' {
  return s === 'Cleared' ? 'ok' : s === 'LimitedClearance' ? 'warn' : 'bad';
}

/** Скільки днів до дати повернення (від сьогодні), `null`, якщо дати немає. */
export function daysUntil(date: string | null, now = new Date()): number | null {
  if (!date) return null;
  const d = new Date(`${date}T00:00:00`);
  const t = new Date(now.getFullYear(), now.getMonth(), now.getDate());
  return Math.round((d.getTime() - t.getTime()) / 86_400_000);
}
