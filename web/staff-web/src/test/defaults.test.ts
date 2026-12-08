import { describe, expect, it } from 'vitest';
import { defaultTeamId } from '../pages/training/defaultTeam';
import { clearanceOf } from '../pages/matches/squadClearance';
import type { Clearance } from '../api/types';

const teams = [{ id: 'u19' }, { id: 'first' }];

describe('команда за замовчуванням у «Тренуваннях»', () => {
  it('тренер бачить свою команду, а не першу в довіднику', () => {
    expect(defaultTeamId(teams, 'first')).toBe('first');
    expect(defaultTeamId(teams, ['first'])).toBe('first');
  });
  it('без призначень — перша в довіднику', () => {
    expect(defaultTeamId(teams, undefined)).toBe('u19');
    expect(defaultTeamId([], 'first')).toBe('');
  });
});

describe('допуск у заявці на матч (FR-04)', () => {
  const list = [{ playerId: 'p1', status: 'NotCleared' }] as Clearance[];
  it('бере статус з даних будь-якої команди', () => expect(clearanceOf('p1', [undefined, list])).toBe('NotCleared'));
  it('доки дані не отримано, статус невідомий, а не «Допущений»', () => expect(clearanceOf('p1', [undefined])).toBeUndefined());
});
